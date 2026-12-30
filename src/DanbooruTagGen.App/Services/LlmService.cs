using System.IO;
using System.Net.Http;
using DanbooruTagGen.Core.Workbench.Reading;
using DanbooruTagGen.Llm;

namespace DanbooruTagGen.App.Services;

/// <summary>언어 모델을 어떤 차림으로 켤지. 그림 읽기는 그림 투영(mmproj)을 싣고 짧은 문맥,
/// 종합(사실·전제·장면 문장)은 글만, 긴 문맥(모든 쪽의 대사). 그림 묘사는 고른 모델이 아니라 JoyCaption을 그림 읽기 차림으로.</summary>
public enum LlmPhase { Pages, Text, Caption }

/// <summary>GPU 메모리가 모자라 서버를 켜지 않았다. 게임·다른 프로그램을 줄이고 다시 시도하게 한다.</summary>
public sealed class LlmMemoryException(int freeMb, int needMb) : Exception($"GPU 메모리 {freeMb} MB 비어 있음, 필요 {needMb} MB")
{
    public int FreeMb { get; } = freeMb;
    public int NeedMb { get; } = needMb;
}

/// <summary>문장 분석 언어 모델(고른 모델 — <see cref="Writer"/>, 그림 묘사는 JoyCaption, llama.cpp 서버). 받기·지정, 그리고 한 번의 작업 동안만 서버를 켠다(모델은 한 번에 하나):
/// ComfyUI가 생성 중이면 끝나길 기다리고 → 올려 둔 모델을 내리게 하고 → GPU 메모리를 확인하고 → 켜서 일을 시키고 → 끈다.
/// 서버는 앱의 자식이라 앱이 죽어도 같이 꺼진다(<c>JobObject</c>). 다른 기능(글로 컨셉 만들기 등)도 이 서비스를 쓴다.</summary>
public sealed class LlmService : IDisposable
{
    private static readonly TimeSpan HealthTimeout = TimeSpan.FromSeconds(120);
    private static readonly TimeSpan ComfyPoll = TimeSpan.FromSeconds(5);
    private static readonly TimeSpan AfterFree = TimeSpan.FromSeconds(3);   // ComfyUI가 메모리를 실제로 놓을 때까지(최대)
    private static readonly TimeSpan FreePoll = TimeSpan.FromMilliseconds(250);

    private readonly string _modelsDir;
    private readonly Settings _settings;
    private readonly HttpClient _http = new() { Timeout = TimeSpan.FromSeconds(600) };   // 요청 하나의 제한 시간
    private readonly SemaphoreSlim _gate = new(1, 1);

    /// <summary>다른 일이 GPU 차례를 기다리기 시작했다 — 모델을 쉬면서 켜 둔 쪽(캐릭터 만들기)이 비켜 준다.</summary>
    public event Action? TurnWanted;

    public LlmService(string modelsDir, Settings settings)
    {
        _modelsDir = modelsDir;
        _settings = settings;
    }

    private bool UsesOwnFiles => NonEmpty(_settings.LlmServerPath) is not null && NonEmpty(_settings.LlmModelPath) is not null
                                 && NonEmpty(_settings.LlmProjectorPath) is not null;

    /// <summary>글을 쓰는 모델(문장 분석의 대사 · 글 단계, 문장 만들기, 캐릭터 만들기, 고치기). 설정에 모르는 이름이 있으면 Qwen3-VL 8B.</summary>
    public LlmModelSpec Writer => LlmModels.WriterOf(_settings.LlmModelId);

    /// <summary>글을 쓰는 모델을 바꾸고 저장한다.</summary>
    public void UseWriter(string id)
    {
        if (_settings.LlmModelId == id) return;
        _settings.LlmModelId = id;
        SettingsStore.Save(_settings);
    }

    /// <summary>문장 분석의 그림 묘사 모델(저장된다, <see cref="Settings.CaptionModelId"/>, 설계 2026-12-30 AO) — JoyCaption · ToriiGate. 모르는 이름이면 JoyCaption.</summary>
    public LlmModelSpec CaptionModel
    {
        get => LlmModels.DescriberOf(_settings.CaptionModelId);
        set
        {
            if (_settings.CaptionModelId == value.Id) return;
            _settings.CaptionModelId = value.Id;
            SettingsStore.Save(_settings);
        }
    }

    /// <summary>문장 분석의 그림 묘사를 그림 묘사 모델(<see cref="CaptionModel"/>)이 한다(저장된다).</summary>
    public bool Caption
    {
        get => _settings.CaptionInReading;
        set
        {
            if (_settings.CaptionInReading == value) return;
            _settings.CaptionInReading = value;
            SettingsStore.Save(_settings);
        }
    }

    /// <summary>문장 분석을 JoyCaption만으로 한다(저장된다). 글을 쓰는 모델은 바꾸지 않는다 — 문장 만들기 · 고치기는 그대로 그 모델.</summary>
    public bool Direct
    {
        get => _settings.ReadingDirect;
        set
        {
            if (_settings.ReadingDirect == value) return;
            _settings.ReadingDirect = value;
            SettingsStore.Save(_settings);
        }
    }

    /// <summary>문장 쓸 때 그림도 보기(저장된다, <see cref="Settings.LinesSeePicture"/>).</summary>
    public bool LinesSeePicture
    {
        get => _settings.LinesSeePicture;
        set
        {
            if (_settings.LinesSeePicture == value) return;
            _settings.LinesSeePicture = value;
            SettingsStore.Save(_settings);
        }
    }

    /// <summary>그림대로 보강(저장된다, <see cref="Settings.FaithfulReading"/>).</summary>
    public bool FaithfulReading
    {
        get => _settings.FaithfulReading;
        set
        {
            if (_settings.FaithfulReading == value) return;
            _settings.FaithfulReading = value;
            SettingsStore.Save(_settings);
        }
    }

    /// <summary>다 쓴 뒤 그림과 맞대보기(저장된다, <see cref="Settings.CheckWithPicture"/>).</summary>
    public bool CheckWithPicture
    {
        get => _settings.CheckWithPicture;
        set
        {
            if (_settings.CheckWithPicture == value) return;
            _settings.CheckWithPicture = value;
            SettingsStore.Save(_settings);
        }
    }

    /// <summary>장면 문장 길이(저장된다, <see cref="Settings.SceneLength"/> — 모르는 값은 기본으로 읽는다).</summary>
    public SceneLength SceneLength
    {
        get => SceneLengths.Known(_settings.SceneLength);
        set
        {
            if (_settings.SceneLength == value) return;
            _settings.SceneLength = value;
            SettingsStore.Save(_settings);
        }
    }

    /// <summary>JoyCaption에 태그도 주기(저장된다, <see cref="Settings.CaptionTags"/>).</summary>
    public bool CaptionTags
    {
        get => _settings.CaptionTags;
        set
        {
            if (_settings.CaptionTags == value) return;
            _settings.CaptionTags = value;
            SettingsStore.Save(_settings);
        }
    }

    /// <summary>자동 다듬기가 고칠 문제 종류(저장된다, <see cref="Settings.AutoMendKinds"/>). 글에 빠진 것(<see cref="IssueKinds.LeftOut"/>)은
    /// <see cref="Settings.AddLeftOut"/>에 따로 — 예전 설정 파일에서도 켜진 채 읽힌다.</summary>
    public IssueKinds AutoMend
    {
        get => _settings.AutoMendKinds & ~IssueKinds.LeftOut | (_settings.AddLeftOut ? IssueKinds.LeftOut : IssueKinds.None);
        set
        {
            if (AutoMend == value) return;
            _settings.AutoMendKinds = value & ~IssueKinds.LeftOut;
            _settings.AddLeftOut = value.HasFlag(IssueKinds.LeftOut);
            SettingsStore.Save(_settings);
        }
    }

    /// <summary>문장 확인 창에서 다시 받을 때 고른 모델(저장된다, <see cref="Settings.ReviewRetryModel"/>).</summary>
    public string? RetryModel
    {
        get => _settings.ReviewRetryModel;
        set
        {
            if (_settings.ReviewRetryModel == value) return;
            _settings.ReviewRetryModel = value;
            SettingsStore.Save(_settings);
        }
    }

    /// <summary>"가진 파일 지정"은 처음 모델(Qwen3-VL 8B)의 모델 · mmproj만 바꾼다. 서버는 모든 모델이 같이 쓴다.</summary>
    public bool IsOwn(LlmModelSpec spec) => UsesOwnFiles && spec.Id == LlmModels.Qwen3Vl8B.Id;

    public string ServerPath => UsesOwnFiles ? _settings.LlmServerPath! : LlmInstaller.ServerPath(_modelsDir);
    public string ModelPathOf(LlmModelSpec spec) => IsOwn(spec) ? _settings.LlmModelPath! : LlmInstaller.ModelPath(_modelsDir, spec);
    public string ProjectorPathOf(LlmModelSpec spec) => IsOwn(spec) ? _settings.LlmProjectorPath! : LlmInstaller.ProjectorPath(_modelsDir, spec);

    /// <summary>모델(또는 뜻 비교 색인)이 GPU 차례를 잡고 일하는 중.</summary>
    public bool Busy => _gate.CurrentCount == 0;

    /// <summary>앱 모델 폴더에 받아 둔 그 모델의 크기(가진 파일 지정은 세지 않는다).</summary>
    public long InstalledBytes(LlmModelSpec spec) => LlmInstaller.InstalledBytes(_modelsDir, spec);

    private const string BusyText = "모델이 일하는 중이라 지금은 지울 수 없습니다 — 끝난 뒤에 지우세요.";

    /// <summary>지우지 못하는 까닭, 지울 수 있으면 null.</summary>
    public string? CannotRemove(LlmModelSpec spec) =>
        IsOwn(spec) ? "가진 파일을 지정해 쓰는 모델이라 지우지 않습니다."
        : InstalledBytes(spec) == 0 ? "받지 않은 모델입니다."
        : Busy ? BusyText
        : null;

    /// <summary>받아 둔 그 모델의 파일을 지운다(서버는 남긴다). 지우는 동안에는 모델을 켜지 않게 GPU 차례를 잡는다.
    /// 지금 글을 쓰는 모델이면 받아 둔 다른 글 모델로 바꾸고, 고른 그림 묘사 모델이면 문장 분석의 그림 묘사를, JoyCaption이면 JoyCaption만도 끈다. 사용자에게 알릴 말을 돌려준다.
    /// 지울 수 없으면 <see cref="InvalidOperationException"/>(까닭은 <see cref="CannotRemove"/>), 파일 오류는 그대로 올린다.</summary>
    public string Remove(LlmModelSpec spec)
    {
        if (CannotRemove(spec) is { } why) throw new InvalidOperationException(why);
        if (!_gate.Wait(0)) throw new InvalidOperationException(BusyText);
        long freed;
        try { freed = LlmInstaller.Remove(_modelsDir, spec); }
        finally { _gate.Release(); }
        var notes = new List<string> { $"{spec.Name}을(를) 지웠습니다({freed / 1e9:0.0} GB)." };
        if (Writer.Id == spec.Id)
        {
            if (LlmModels.Writers.FirstOrDefault(w => w.Id != spec.Id && IsReady(w)) is { } other)
            {
                UseWriter(other.Id);
                notes.Add($"글 모델을 {other.Name}(으)로 바꿨습니다.");
            }
            else notes.Add("받아 둔 글 모델이 없어 다음에 쓸 때 받을지 묻습니다.");
        }
        bool describer = spec.Id == CaptionModel.Id && Caption, direct = spec.Id == LlmModels.JoyCaption.Id && Direct;
        if (describer || direct)
        {
            if (describer) Caption = false;
            if (direct) Direct = false;
            var name = spec.Id == LlmModels.JoyCaption.Id ? "JoyCaption" : spec.Name;
            notes.Add($"문장 분석의 {name} 쓰기를 껐습니다.");
        }
        return string.Join(" ", notes);
    }

    public bool IsReady(LlmModelSpec spec) => UsesOwnFiles
        ? File.Exists(ServerPath) && File.Exists(ModelPathOf(spec)) && File.Exists(ProjectorPathOf(spec))
        : LlmInstaller.IsInstalled(_modelsDir, spec);

    /// <summary>글을 쓰는 모델이 준비됐다.</summary>
    public bool ModelReady => IsReady(Writer);

    /// <summary>서버 실행 파일·CUDA 런타임(없으면)과 그 모델 · 투영을 받는다(이미 받은 것은 건너뜀). 진행률은 받을 양 기준(0~1).
    /// 처음 모델을 받으면 "가진 파일 지정"을 지운다(받은 것을 쓴다). 다른 모델을 받을 때는 지정한 파일을 그대로 둔다.</summary>
    public async Task DownloadAsync(LlmModelSpec spec, IProgress<double> progress, CancellationToken ct)
    {
        await LlmInstaller.InstallAsync(_modelsDir, spec, progress, ct);
        if (spec.Id != LlmModels.Qwen3Vl8B.Id) return;
        _settings.LlmServerPath = _settings.LlmModelPath = _settings.LlmProjectorPath = null;
        SettingsStore.Save(_settings);
    }

    /// <summary>이미 가진 파일을 복사 없이 그 자리에서 쓴다(경로만 기억).</summary>
    public void UseExistingFiles(string server, string model, string projector)
    {
        _settings.LlmServerPath = server;
        _settings.LlmModelPath = model;
        _settings.LlmProjectorPath = projector;
        SettingsStore.Save(_settings);
    }

    /// <summary>서버를 켜고 <paramref name="work"/>를 시킨 뒤 끈다. 메모리가 모자라면 <see cref="LlmMemoryException"/>,
    /// 서버가 켜지지 않으면 <see cref="LlamaServerException"/>. 취소하면 요청을 끊고 서버를 끈다.</summary>
    /// <param name="spec">켤 모델(없으면 <see cref="SpecFor"/> — 그림 묘사 단계에 고른 묘사 모델을 줄 때, 설계 2026-12-30 AO).</param>
    public Task<T> RunAsync<T>(LlmPhase phase, Func<ILlmChat, Task<T>> work, IProgress<string> status, CancellationToken ct, LlmModelSpec? spec = null)
    {
        spec ??= SpecFor(phase, Writer);
        return RunOnGpuAsync(NeedMb(phase, spec), async token =>
        {
            status.Report($"{spec.Name} 올리는 중");
            var options = OptionsFor(phase, spec, ServerPath, ModelPathOf(spec), ProjectorPathOf(spec), Path.Combine(AppPaths.LogsDir, "llama-server.log"));
            await using var server = await LlamaServer.StartAsync(options, HealthTimeout, token);
            return await work(new LlmClient(_http, server.BaseUri));
        }, status, ct);
    }

    /// <summary>그 단계에 켤 모델: 그림 묘사는 JoyCaption(JoyCaption만 · JoyCaption 다시 받기 — 고른 묘사 모델은 부르는 쪽이 준다), 그 밖에는 글을 쓰는 모델.</summary>
    internal static LlmModelSpec SpecFor(LlmPhase phase, LlmModelSpec writer) => phase == LlmPhase.Caption ? LlmModels.JoyCaption : writer;

    /// <summary>켜기 전에 비어 있어야 할 GPU 메모리(MB, 어림값 — 실제로 써 본 피드백으로 고친다).</summary>
    internal static int NeedMb(LlmPhase phase, LlmModelSpec spec) => phase == LlmPhase.Text ? spec.TextNeedMb : spec.PageNeedMb;

    /// <summary>서버 차림: 그림 읽기 · 묘사는 그림 투영과 짧은 문맥, 글 단계는 글만 · 긴 문맥. 모델마다 덧붙일 옵션(Qwen3.5의 생각 끄기)은 늘 붙인다.</summary>
    internal static LlamaServerOptions OptionsFor(LlmPhase phase, LlmModelSpec spec, string server, string model, string? projector, string log)
    {
        bool text = phase == LlmPhase.Text;
        return new LlamaServerOptions(server, model, text ? null : projector, text ? LlmModel.TextContextSize : LlmModel.PageContextSize,
            TextOnly: text, log, Extra: spec.Extra);
    }

    /// <summary>GPU를 쓰는 일 하나(언어 모델 · 뜻 비교 색인)를 다른 GPU 일과 겹치지 않게 시킨다: 차례를 기다리고 →
    /// ComfyUI 규칙대로 자리를 만들고 → <paramref name="needMb"/>만큼 비었는지 확인한 뒤 <paramref name="work"/>.
    /// 모자라면 <see cref="LlmMemoryException"/>.</summary>
    public async Task<T> RunOnGpuAsync<T>(int needMb, Func<CancellationToken, Task<T>> work, IProgress<string> status, CancellationToken ct)
    {
        if (!_gate.Wait(0))
        {
            TurnWanted?.Invoke();
            status.Report("다른 모델 작업(문장 만들기 창 등)이 끝나길 기다리는 중");
            await _gate.WaitAsync(ct);
        }
        try
        {
            int? free = await MakeRoomAsync(needMb, status, ct);   // nvidia-smi가 없으면 null — 확인 없이 켜 본다
            if (free is { } f && f < needMb) throw new LlmMemoryException(f, needMb);
            return await work(ct);
        }
        finally { _gate.Release(); }
    }

    /// <summary>서버 실행 파일이 있는가(뜻 비교 모델도 이것으로 띄운다).</summary>
    public bool ServerReady => File.Exists(ServerPath);

    /// <summary>서버 실행 파일만 받는다. 가진 파일을 지정해 쓰는 중이면 받지 않는다(그 경로를 고쳐야 한다).</summary>
    public Task DownloadServerAsync(IProgress<double> progress, CancellationToken ct) =>
        UsesOwnFiles
            ? throw new InvalidOperationException("지정한 언어 모델 서버 파일이 없습니다: " + ServerPath + " — 문장 분석 모델 설정에서 다시 지정하세요.")
            : LlmInstaller.InstallServerAsync(_modelsDir, progress, ct);

    /// <summary>사용자 규칙: ComfyUI가 생성 중이면 대기열이 빌 때까지 기다리고, 쉬고 있으면 올려 둔 모델만 내린다. 꺼져 있으면 그냥 지나간다.
    /// 내리게 한 뒤에는 필요한 만큼 빌 때까지만 기다린다(이미 비어 있으면 바로). 반환: 빈 GPU 메모리(MB), 모르면 null.</summary>
    private async Task<int?> MakeRoomAsync(int needMb, IProgress<string> status, CancellationToken ct)
    {
        if (!Uri.TryCreate(_settings.ComfyUiUrl.TrimEnd('/') + "/", UriKind.Absolute, out var url))   // 끝 '/'가 없으면 하위 경로가 떨어진다
            return await Task.Run(GpuMemory.FreeMb, ct);
        var comfy = new ComfyGate(_http, url);
        if (await comfy.GetQueueAsync(ct) is null) return await Task.Run(GpuMemory.FreeMb, ct);
        await comfy.WaitIdleAsync(status, ComfyPoll, ct);
        status.Report("ComfyUI 모델 내리는 중");
        await comfy.FreeModelsAsync(ct);
        return await GpuMemory.WaitFreeAsync(GpuMemory.FreeMb, needMb, AfterFree, FreePoll, ct);
    }

    public void Dispose() => _http.Dispose();

    private static string? NonEmpty(string? s) => string.IsNullOrWhiteSpace(s) ? null : s;
}
