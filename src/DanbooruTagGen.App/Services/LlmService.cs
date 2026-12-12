using System.IO;
using System.Net.Http;
using DanbooruTagGen.Core.Workbench.Reading;
using DanbooruTagGen.Llm;

namespace DanbooruTagGen.App.Services;

/// <summary>언어 모델을 어떤 차림으로 켤지. 그림 읽기는 그림 투영(mmproj)을 싣고 짧은 문맥,
/// 종합(사실·전제·장면 문장)은 글만, 긴 문맥(모든 쪽의 대사).</summary>
public enum LlmPhase { Pages, Text }

/// <summary>GPU 메모리가 모자라 서버를 켜지 않았다. 게임·다른 프로그램을 줄이고 다시 시도하게 한다.</summary>
public sealed class LlmMemoryException(int freeMb, int needMb) : Exception($"GPU 메모리 {freeMb} MB 비어 있음, 필요 {needMb} MB")
{
    public int FreeMb { get; } = freeMb;
    public int NeedMb { get; } = needMb;
}

/// <summary>문장 분석 언어 모델(Qwen3-VL 8B, llama.cpp 서버). 받기·지정, 그리고 한 번의 작업 동안만 서버를 켠다:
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

    private string DownloadFolder => Path.Combine(_modelsDir, LlmModel.FolderName);

    private bool UsesOwnFiles => NonEmpty(_settings.LlmServerPath) is not null && NonEmpty(_settings.LlmModelPath) is not null
                                 && NonEmpty(_settings.LlmProjectorPath) is not null;

    public string ServerPath => UsesOwnFiles ? _settings.LlmServerPath! : LlmInstaller.ServerPath(DownloadFolder);
    public string ModelPath => UsesOwnFiles ? _settings.LlmModelPath! : LlmInstaller.ModelPath(DownloadFolder);
    public string ProjectorPath => UsesOwnFiles ? _settings.LlmProjectorPath! : LlmInstaller.ProjectorPath(DownloadFolder);

    public bool ModelReady => UsesOwnFiles
        ? File.Exists(ServerPath) && File.Exists(ModelPath) && File.Exists(ProjectorPath)
        : LlmInstaller.IsInstalled(DownloadFolder);

    /// <summary>서버 실행 파일·CUDA 런타임·모델·투영을 받는다(이미 받은 것은 건너뜀). 진행률은 받을 양 기준(0~1).</summary>
    public async Task DownloadAsync(IProgress<double> progress, CancellationToken ct)
    {
        await LlmInstaller.InstallAsync(DownloadFolder, progress, ct);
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
    public Task<T> RunAsync<T>(LlmPhase phase, Func<ILlmChat, Task<T>> work, IProgress<string> status, CancellationToken ct) =>
        RunOnGpuAsync(phase == LlmPhase.Pages ? LlmModel.PageNeedMb : LlmModel.TextNeedMb, async token =>
        {
            status.Report("모델 올리는 중");
            var options = new LlamaServerOptions(ServerPath, ModelPath,
                phase == LlmPhase.Pages ? ProjectorPath : null,
                phase == LlmPhase.Pages ? LlmModel.PageContextSize : LlmModel.TextContextSize,
                TextOnly: phase == LlmPhase.Text,
                Path.Combine(AppPaths.LogsDir, "llama-server.log"));
            await using var server = await LlamaServer.StartAsync(options, HealthTimeout, token);
            return await work(new LlmClient(_http, server.BaseUri));
        }, status, ct);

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
            : LlmInstaller.InstallServerAsync(DownloadFolder, progress, ct);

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
