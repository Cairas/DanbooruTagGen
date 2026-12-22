using System.IO;
using System.Windows;
using System.Windows.Threading;
using DanbooruTagGen.App.Services;
using DanbooruTagGen.App.Views;
using DanbooruTagGen.App.Views.Characters;
using DanbooruTagGen.App.Views.Workbench;
using DanbooruTagGen.Core.Characters;
using DanbooruTagGen.Core.Models;
using DanbooruTagGen.Core.Persistence;
using DanbooruTagGen.Core.Workbench.Reading;
using DanbooruTagGen.Core.Workbench.Writing;
using DanbooruTagGen.Llm;

namespace DanbooruTagGen.App.ViewModels.Characters;

/// <summary>캐릭터 만들기 탭을 앱에 잇는다. 자료(약 70MB)는 처음 쓸 때 읽어 두고, 모델은 문장을 쓰는 동안과 그 뒤 잠깐만 켜 둔다 —
/// 탭은 늘 열려 있어 창처럼 닫을 때 내릴 수 없다.</summary>
public sealed class CharacterHost : ICharacterHost
{
    /// <summary>[다시 쓰기]를 이어 누를 때 다시 켜느라 수십 초 기다리지 않게 켜 두는 시간.</summary>
    private static readonly TimeSpan KeepWarm = TimeSpan.FromSeconds(60);

    private readonly MainViewModel _main;
    private readonly LlmService _llm;
    private readonly DispatcherTimer _rest;
    private WarmSession? _session;
    private bool _working, _wanted;
    private CharacterData? _data;

    internal CharacterHost(MainViewModel main, LlmService llm)
    {
        (_main, _llm) = (main, llm);
        _rest = new DispatcherTimer { Interval = KeepWarm };
        _rest.Tick += (_, _) => Release();
        var ui = Dispatcher.CurrentDispatcher;
        llm.TurnWanted += () => ui.InvokeAsync(MakeWay);
    }

    private static Window? Owner => Application.Current?.MainWindow;

    private async Task<WriterCall<T>> CallAsync<T>(Func<ILlmChat, CancellationToken, Task<T>> work, CancellationToken ct) where T : class
    {
        _working = true;
        _rest.Stop();
        _session ??= ModelCalls.NewSession(_llm, new Progress<string>(s => { if (_working && _main.Characters is { IsBusy: true } vm) vm.Status = s; }));
        return await new ModelCalls(_llm, _session, () => Owner, "캐릭터 만들기").RunAsync(work, ct);
    }

    public void Rest()
    {
        _working = false;
        _rest.Stop();
        if (_wanted) Release();
        else if (_session is not null) _rest.Start();
    }

    /// <summary>작업대(문장 분석 · 문장 만들기)가 차례를 기다린다: 쉬는 중이면 바로, 쓰는 중이면 다 쓰고 비켜 준다.</summary>
    private void MakeWay()
    {
        if (_session is null) return;
        if (_working) _wanted = true;   // 기다리는 쪽이 이 탭일 수도 있다 — 그때는 다 쓰고 바로 내릴 뿐이다
        else Release();
    }

    private async void Release()
    {
        _rest.Stop();
        _wanted = false;
        if (_session is not { } session) return;
        _session = null;
        await session.DisposeAsync();   // 끝내는 중의 예외는 안에서 삼킨다
        WriterLog.Append("characters model off");
    }

    public async Task<CharacterData?> DataAsync()
    {
        if (_data is not null) return _data;
        if (!CharacterDataDialog.EnsureReady(Owner, AppPaths.CharactersDir)) return null;
        return _data = await Task.Run(() => CharacterData.LoadFolder(AppPaths.CharactersDir, Adults()));
    }

    /// <summary>예외 목록. 파일이 없으면 예외 없이(표시가 있는 캐릭터는 모두 건너뛴다).</summary>
    private static IEnumerable<string> Adults() =>
        File.Exists(AppPaths.CharacterAdultsFile) ? File.ReadAllLines(AppPaths.CharacterAdultsFile).Skip(1) : [];

    public bool EnsureModel() => LlmSetupDialog.EnsureReady(Owner, _llm);

    public Task<WriterCall<IReadOnlyList<string?>>> ToEnglishAsync(IReadOnlyList<string> texts, CancellationToken ct) =>
        CallAsync((chat, token) => new PersonWriter(chat, WriterLog.Append).ToEnglishAsync(texts, token), ct);

    public async Task<WriterCall<IReadOnlyList<PersonText>>> WriteAsync(IReadOnlyList<PersonSpec> people, bool longer, Action<int, IReadOnlyList<PersonText>> got, CancellationToken ct)
    {
        WriterLog.Append($"characters write {people.Count} {(longer ? "long" : "normal")}");
        var call = await CallAsync((chat, token) => new PersonWriter(chat, WriterLog.Append).WriteAsync(people, longer, token, got), ct);
        if (call.Value is { } texts) WriterLog.Append($"characters got {texts.Count}, plain {texts.Count(t => t.Plain)}");
        return call;
    }

    public async Task<WriterCall<IReadOnlyList<string>>> ToKoreanAsync(IReadOnlyList<PersonToKorean> sentences, Action<int, IReadOnlyList<string>> got, CancellationToken ct)
    {
        var call = await CallAsync((chat, token) => new PersonWriter(chat, WriterLog.Append).ToKoreanAsync(sentences, token, got), ct);
        if (call.Value is { } texts) WriterLog.Append($"characters korean {texts.Count}, empty {texts.Count(t => t.Length == 0)}");
        return call;
    }

    public async Task<WriterCall<PersonText>> RefineAsync(PersonSpec person, string en, string instruction, CancellationToken ct)
    {
        WriterLog.Append("characters refine");
        var call = await CallAsync(async (chat, token) => new[] { await new PersonWriter(chat, WriterLog.Append).RefineAsync(person, en, instruction, token) }, ct);
        return call.Value is null ? new WriterCall<PersonText>(null, call.Error)
            : call.Value[0] is { } text ? new WriterCall<PersonText>(text, null)
            : new WriterCall<PersonText>(null, "모델이 고른 특징을 지키면서 지시대로 고치지 못했습니다 — 지시를 바꿔 보세요.");
    }

    public FixInstructionsStore Instructions => _main.FixInstructions;

    public MixChoices LoadChoices()
    {
        try { return JsonStore.LoadOrDefault(AppPaths.MixChoicesFile, new MixChoices()); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            AppLog.Exception("캐릭터 만들기에서 고른 값을 읽지 못함", ex);
            return new MixChoices();
        }
    }

    public void SaveChoices(MixChoices choices)
    {
        if (AppWriteGuard.Frozen) return;   // 백업 복원 후 재시작 중
        try
        {
            AppPaths.EnsureAppDataDir();
            JsonStore.SaveAtomic(choices, AppPaths.MixChoicesFile);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { AppLog.Exception("캐릭터 만들기에서 고른 값을 저장하지 못함", ex); }
    }

    public string KoreanOf(string tag) => _main.TagInfo?.Lookup(tag) is { } t ? (t.Description.Length > 0 ? t.Description : string.Join(", ", t.Aliases.Where(a => a.Any(c => c is >= '가' and <= '힣')).Take(3))) : "";

    public Pool? PickPool(string title, string okText) =>
        ListPickerWindow.Pick(Owner, _main.Pools, p => $"{p.Name}  ·  후보 {p.Candidates.Count}  ·  {string.Join(", ", p.Candidates.Take(5))}", title, okText);

    public CharacterSaved? SaveNewPool(IReadOnlyList<string> lines, string suggestedName)
    {
        if (NamePromptWindow.Ask("새 풀로 저장", "풀 이름", suggestedName, Owner) is not { } name) return null;
        var pool = new Pool { Name = name };
        int placed = PoolAppend.AddLines(pool, lines).Count;
        AddPool(pool);
        _main.SavePoolEdit(pool);
        return new CharacterSaved($"새 풀 '{name}'에 {placed}줄을 저장했습니다. {HairNote}", () =>
        {
            if (!_main.Pools.Contains(pool)) return $"풀 '{pool.Name}'이 이미 없습니다.";
            int removed = PoolAppend.Remove(pool, lines);
            _main.SavePoolEdit(pool);
            return $"풀 '{pool.Name}'에서 {removed}줄을 뺐습니다. 빈 풀은 풀 라이브러리에서 지울 수 있습니다.";
        });
    }

    public CharacterSaved? AddTo(Pool pool, IReadOnlyList<string> lines)
    {
        if (Editable(pool, "추가") is not { } target) return null;
        var placed = PoolAppend.AddLines(target, lines);
        if (placed.Count == 0) return new CharacterSaved($"풀 '{target.Name}'에 이미 있는 줄이라 넣은 것이 없습니다.", null);
        Store(pool, target);
        int skipped = lines.Count - placed.Count;
        return new CharacterSaved($"풀 '{target.Name}' 뒤에 {placed.Count}줄을 추가하고 저장했습니다(모두 {target.Candidates.Count}줄)" + (skipped > 0 ? $" — {skipped}줄은 이미 있어 건너뜀" : "") + $". {HairNote}", () =>
        {
            if (!_main.Pools.Contains(target)) return $"풀 '{target.Name}'이 지워졌거나 바뀌어 뺄 것이 없습니다.";
            int removed = PoolAppend.Remove(target, placed);
            _main.SavePoolEdit(target);
            return $"풀 '{target.Name}'에서 방금 추가한 {removed}줄을 뺐습니다.";
        });
    }

    public CharacterSaved? Replace(Pool pool, IReadOnlyList<(string Old, string New)> lines)
    {
        if (Editable(pool, "수정") is not { } target) return null;
        var done = PoolAppend.Replace(target, lines);
        if (done.Count == 0) return new CharacterSaved($"풀 '{target.Name}'에서 바꿀 원래 줄을 찾지 못했거나 같은 줄이 이미 있어 바꾸지 않았습니다.", null, Kept: false);
        Store(pool, target);
        int skipped = lines.Count - done.Count;
        return new CharacterSaved($"풀 '{target.Name}'의 {done.Count}줄을 바꾸고 저장했습니다" + (skipped > 0 ? $" — {skipped}줄은 원래 줄이 없거나 같은 줄이 이미 있어 건너뜀" : "") + $". {HairNote}", () =>
        {
            if (!_main.Pools.Contains(target)) return $"풀 '{target.Name}'이 지워졌거나 바뀌어 되돌릴 것이 없습니다.";
            int back = PoolAppend.Replace(target, done.Select(d => (d.New, d.Old)).ToList()).Count;
            _main.SavePoolEdit(target);
            return $"풀 '{target.Name}'의 {back}줄을 원래대로 되돌렸습니다.";
        });
    }

    public CharacterSaved? AddToWorkbench(IReadOnlyList<string> lines, string? preferred, string newAxisLabel) =>
        _main.Workbench?.AddPeople(lines, preferred, newAxisLabel);

    private const string HairNote = "이 풀을 쓰는 레시피에 머리 모양 축이 따로 있으면 머리가 두 번 나옵니다.";

    /// <summary>고칠 풀. 프로그램이 준 풀이면 복사본(아직 목록에 없다), 취소하거나 지워진 풀이면 null.</summary>
    private Pool? Editable(Pool pool, string action)
    {
        if (!_main.Pools.Contains(pool)) return null;
        if (!_main.IsBundled(pool.Id)) return pool;
        return _main.AskCopyBundledPool(Owner, pool, action) ? PoolAppend.CopyOf(pool, _main.Pools) : null;
    }

    private void Store(Pool original, Pool target)
    {
        if (target != original) AddPool(target);
        _main.SavePoolEdit(target);
    }

    private void AddPool(Pool pool)
    {
        _main.Pools.Add(pool);
        _main.PoolLibrary.AddExistingPool(pool);
    }

    public void Copy(string text)
    {
        try { Clipboard.SetText(text); }
        catch (System.Runtime.InteropServices.COMException ex) { AppLog.Exception("클립보드에 복사하지 못함", ex); }
    }

    public int Ask(string title, string message, int cancelIndex, params string[] buttons) => ChoiceDialog.Ask(Owner, title, message, cancelIndex, buttons);
}
