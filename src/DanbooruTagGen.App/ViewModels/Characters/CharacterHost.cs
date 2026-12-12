using System.IO;
using System.Windows;
using DanbooruTagGen.App.Services;
using DanbooruTagGen.App.Views;
using DanbooruTagGen.App.Views.Characters;
using DanbooruTagGen.App.Views.Workbench;
using DanbooruTagGen.Core.Characters;
using DanbooruTagGen.Core.Models;
using DanbooruTagGen.Core.Workbench;
using DanbooruTagGen.Core.Workbench.Writing;
using DanbooruTagGen.Llm;

namespace DanbooruTagGen.App.ViewModels.Characters;

/// <summary>캐릭터 만들기 창을 앱에 잇는다. 창을 여는 동안만 산다 — 읽어 둔 자료(약 70MB)와 모델은 창을 닫으면 놓는다.</summary>
public sealed class CharacterHost : ICharacterHost
{
    private readonly MainViewModel _main;
    private readonly LlmService _llm;
    private readonly ModelCalls _calls;
    private CharacterData? _data;
    private Window? _window;

    private CharacterHost(MainViewModel main, LlmService llm, WarmSession session)
    {
        (_main, _llm) = (main, llm);
        _calls = new ModelCalls(llm, session, () => _window, "캐릭터 만들기");
    }

    /// <summary>창을 열고 닫힐 때까지 기다린 뒤, 하던 요청이 멈추면 모델을 내린다.</summary>
    internal static async Task OpenAsync(MainViewModel main, LlmService llm, Window? owner)
    {
        CharacterBuilderViewModel? vm = null;
        var status = new Progress<string>(s => { if (vm is { IsBusy: true }) vm.Status = s; });
        var session = ModelCalls.NewSession(llm, status);
        WriterLog.Append("characters open");
        try
        {
            var host = new CharacterHost(main, llm, session);
            vm = new CharacterBuilderViewModel(host);
            host._window = new CharacterBuilderWindow(vm) { Owner = owner };
            host._window.ShowDialog();
            await vm.Pending;
        }
        finally
        {
            await session.DisposeAsync();
            WriterLog.Append("characters close");
        }
    }

    public async Task<CharacterData?> DataAsync()
    {
        if (_data is not null) return _data;
        if (!CharacterDataDialog.EnsureReady(_window, AppPaths.CharactersDir)) return null;
        return _data = await Task.Run(() => CharacterData.LoadFolder(AppPaths.CharactersDir, Adults()));
    }

    /// <summary>예외 목록. 파일이 없으면 예외 없이(표시가 있는 캐릭터는 모두 건너뛴다).</summary>
    private static IEnumerable<string> Adults() =>
        File.Exists(AppPaths.CharacterAdultsFile) ? File.ReadAllLines(AppPaths.CharacterAdultsFile).Skip(1) : [];

    public bool EnsureModel() => LlmSetupDialog.EnsureReady(_window, _llm);

    public Task<WriterCall<IReadOnlyList<string?>>> ToEnglishAsync(IReadOnlyList<string> texts, CancellationToken ct) =>
        _calls.RunAsync((chat, token) => new PersonWriter(chat, WriterLog.Append).ToEnglishAsync(texts, token), ct);

    public async Task<WriterCall<IReadOnlyList<PersonText>>> WriteAsync(IReadOnlyList<PersonSpec> people, bool longer, CancellationToken ct)
    {
        WriterLog.Append($"characters write {people.Count} {(longer ? "long" : "normal")}");
        var call = await _calls.RunAsync((chat, token) => new PersonWriter(chat, WriterLog.Append).WriteAsync(people, longer, token), ct);
        if (call.Value is { } texts) WriterLog.Append($"characters got {texts.Count}, plain {texts.Count(t => t.Plain)}");
        return call;
    }

    public string KoreanOf(string tag) => _main.TagInfo?.Lookup(tag) is { } t ? (t.Description.Length > 0 ? t.Description : string.Join(", ", t.Aliases.Where(a => a.Any(c => c is >= '가' and <= '힣')).Take(3))) : "";

    public Pool? PickPool(string title, string okText) =>
        ListPickerWindow.Pick(_window, _main.Pools, p => $"{p.Name}  ·  후보 {p.Candidates.Count}  ·  {string.Join(", ", p.Candidates.Take(5))}", title, okText);

    public CharacterSaved? SaveNewPool(IReadOnlyList<string> lines, string suggestedName)
    {
        if (NamePromptWindow.Ask("새 풀로 저장", "풀 이름", suggestedName, _window) is not { } name) return null;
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
        if (done.Count == 0) return new CharacterSaved($"풀 '{target.Name}'에서 바꿀 원래 줄을 찾지 못했거나 같은 줄이 이미 있어 바꾸지 않았습니다.", null);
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

    private const string HairNote = "이 풀을 쓰는 레시피에 머리 모양 축이 따로 있으면 머리가 두 번 나옵니다.";

    /// <summary>고칠 풀. 프로그램이 준 풀이면 복사본(아직 목록에 없다), 취소하거나 지워진 풀이면 null.</summary>
    private Pool? Editable(Pool pool, string action)
    {
        if (!_main.Pools.Contains(pool)) return null;
        if (!_main.IsBundled(pool.Id)) return pool;
        return _main.AskCopyBundledPool(_window, pool, action) ? PoolAppend.CopyOf(pool, _main.Pools) : null;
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

    public int Ask(string title, string message, int cancelIndex, params string[] buttons) => ChoiceDialog.Ask(_window, title, message, cancelIndex, buttons);
}
