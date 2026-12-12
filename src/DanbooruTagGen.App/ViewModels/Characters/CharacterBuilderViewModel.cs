using System.Collections.ObjectModel;
using System.IO;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using DanbooruTagGen.App.Services;
using DanbooruTagGen.Core.Characters;
using DanbooruTagGen.Core.Generation;
using DanbooruTagGen.Core.Models;

namespace DanbooruTagGen.App.ViewModels.Characters;

/// <summary>캐릭터 만들기(설계 2026-12-12): 이름을 생김새 문장으로 늘리거나, 주제 하나에서 서로 다른 인물을 여럿 만든다.
/// 특징을 찾고 섞는 일은 앱이, 문장으로 잇는 일만 로컬 모델이 한다.</summary>
public sealed partial class CharacterBuilderViewModel : ObservableObject
{
    public const int MaxRows = 200;
    public const int MaxPeople = 100;

    private const string NamesGuide = "이름을 붙여 넣고 [특징 찾기]를 누르세요. 특징을 찾는 데는 모델을 켜지 않습니다.";
    private const string ThemeGuide = "어떤 인물인지와 인원을 적고 [조합 만들기]를 누르세요. 조합을 본 뒤 [문장 만들기]를 누릅니다.";

    private readonly ICharacterHost _host;
    private readonly Random _random = new();
    private readonly Dictionary<string, string> _english = new(StringComparer.Ordinal);   // 옮긴 말 — 같은 말을 다시 묻지 않는다
    private readonly Dictionary<TraitKind, IReadOnlyList<MixValue>> _beforeHints = new();
    private string _hintedTheme = "";
    private CancellationTokenSource? _cts;
    private Pool? _source;
    private Func<string>? _takeBack;
    private string? _axis;
    private int _done, _total;
    private bool _finishedUnseen;

    public CharacterBuilderViewModel(ICharacterHost host)
    {
        _host = host;
        foreach (var kind in MixValues.Kinds) Kinds.Add(new MixKindItem(kind, PersonSex.Female));
    }

    /// <summary>0 이름 늘리기, 1 백지부터.</summary>
    [ObservableProperty] private int _tabIndex;
    [ObservableProperty] private string _namesText = "";
    /// <summary>이름 늘리기의 모든 줄에 넣을 말(인종 등, 한국어 가능).</summary>
    [ObservableProperty] private string _common = "";
    [ObservableProperty] private bool _withOutfit;
    [ObservableProperty] private string _theme = "";
    [ObservableProperty] private string _countText = "10";
    [ObservableProperty] private int _themeSexIndex;
    [ObservableProperty] private bool _isLonger = true;

    [ObservableProperty, NotifyCanExecuteChangedFor(nameof(FindCommand), nameof(ImportPoolCommand), nameof(MixCommand), nameof(WriteCommand), nameof(RewriteCommand),
        nameof(RemixCommand), nameof(StopCommand), nameof(SaveNewPoolCommand), nameof(AddToPoolCommand), nameof(AddToWorkbenchCommand), nameof(TakeBackCommand)), NotifyPropertyChangedFor(nameof(TabHeader))]
    private bool _isBusy;
    [ObservableProperty] private string _status = NamesGuide;

    public ObservableCollection<PersonRow> NamedRows { get; } = new();
    public ObservableCollection<PersonRow> MixedRows { get; } = new();
    public ObservableCollection<MixKindItem> Kinds { get; } = new();
    private ObservableCollection<PersonRow> Rows => TabIndex == 0 ? NamedRows : MixedRows;

    /// <summary>메인 탭 이름: 만드는 동안 몇 명째인지, 다른 탭에 있는 사이 끝났으면 ✓.</summary>
    public string TabHeader => IsBusy && _total > 0 ? $"  캐릭터 만들기 {_done}/{_total}  " : _finishedUnseen ? "  캐릭터 만들기 ✓  " : "  캐릭터 만들기  ";

    /// <summary>이 탭이 보이는가(메인이 알려 준다).</summary>
    public bool IsShown
    {
        get;
        set
        {
            field = value;
            if (!value || !_finishedUnseen) return;
            _finishedUnseen = false;
            OnPropertyChanged(nameof(TabHeader));
        }
    }

    /// <summary>작업대의 [+ 인물…]에서 왔다: [작업대에 넣기…]가 그 축을 먼저 권한다.</summary>
    public void PrepareFor(string? axis)
    {
        _axis = axis;
        if (axis is not null && !IsBusy) Status = $"작업대의 '{axis}' 축에 넣을 인물을 만듭니다. 문장을 만든 뒤 [작업대에 넣기…]를 누르세요.";
    }

    /// <summary>받은 뒤 복사하거나 저장하지 않은 문장이 있다(닫기 전에 묻는다).</summary>
    public bool HasUnsaved => NamedRows.Concat(MixedRows).Any(r => r.HasText && !r.IsKept);

    private bool NotBusy => !IsBusy;
    private PersonSex ThemeSex => ThemeSexIndex == 1 ? PersonSex.Male : PersonSex.Female;

    partial void OnCommonChanged(string value) { foreach (var r in NamedRows.Where(r => r.HasText)) r.IsStale = true; }
    partial void OnWithOutfitChanged(bool value) { foreach (var r in NamedRows) r.ShowOutfit = value; }
    partial void OnThemeSexIndexChanged(int value) { foreach (var k in Kinds) k.ChangeSex(ThemeSex); }
    partial void OnTabIndexChanged(int value) { if (!IsBusy) Status = Rows.Count > 0 ? "" : value == 0 ? NamesGuide : ThemeGuide; }

    // ── 이름 늘리기 ─────────────────────────────

    [RelayCommand(CanExecute = nameof(NotBusy))]
    private async Task ImportPool()
    {
        if (_host.PickPool("이름을 가져올 풀 고르기", "가져오기") is not { } pool) return;
        _source = pool;
        NamesText = string.Join(Environment.NewLine, pool.Candidates.Take(MaxRows));
        await Find();
        if (pool.Candidates.Count > MaxRows) Status = $"풀 '{pool.Name}'의 {pool.Candidates.Count}줄 가운데 앞의 {MaxRows}줄만 가져왔습니다. " + Status;
    }

    [RelayCommand(CanExecute = nameof(NotBusy))]
    private async Task Find()
    {
        var inputs = CharacterInput.Parse(NamesText);
        if (inputs.Count == 0) { Status = "이름을 한 줄에 하나씩 적어 주세요."; return; }
        IsBusy = true;
        try
        {
            Status = "자료에서 찾는 중…";
            var data = await _host.DataAsync();
            var known = NamedRows.Where(r => data is null || r.Match is not null).ToDictionary(r => r.Input!.Raw);   // 고른 것과 받은 문장을 지우지 않는다
            NamedRows.Clear();
            foreach (var input in inputs.Take(MaxRows))
                NamedRows.Add(known.GetValueOrDefault(input.Raw) ?? new PersonRow(input, data, _host.KoreanOf) { ShowOutfit = WithOutfit });

            int found = NamedRows.Count(r => r.Match?.State == CharacterState.Found), young = NamedRows.Count(r => r.Match?.State == CharacterState.Young);
            int look = NamedRows.Count(r => r.IsProblem) - young;
            var parts = new List<string> { $"{NamedRows.Count}줄 중 {found}명의 특징을 찾았습니다" };
            if (young > 0) parts.Add($"{young}명은 건너뜁니다");
            if (look > 0) parts.Add($"{look}줄은 확인이 필요합니다");
            if (data is null) parts.Add("자료를 받지 않아 특징을 직접 적어야 합니다");
            if (inputs.Count > MaxRows) parts.Add($"한 번에 {MaxRows}줄까지입니다(뒤의 {inputs.Count - MaxRows}줄은 뺐습니다)");
            Status = string.Join(" · ", parts) + ".";
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            AppLog.Exception("캐릭터 자료를 읽지 못함", ex);
            Status = "캐릭터 자료를 읽지 못했습니다 — " + ex.Message;
        }
        finally { IsBusy = false; }
    }

    // ── 백지부터 ─────────────────────────────

    private List<MixKind> ChosenKinds() => Kinds.Select(k => new MixKind(k.Kind, k.Chosen)).Where(k => k.Values.Count > 0).ToList();

    [RelayCommand(CanExecute = nameof(NotBusy))]
    private void Mix()
    {
        if (!int.TryParse(CountText.Trim(), out int count) || count is < 1 or > MaxPeople) { Status = $"인원은 1~{MaxPeople}으로 적어 주세요."; return; }
        if (PersonGuard.Repair(Theme.Trim(), out var word) is not { } theme) { Status = GuardMessage(word); return; }
        bool append = false;
        if (MixedRows.Any(r => r.HasText))
        {
            int answer = _host.Ask("조합 만들기", $"지금 있는 {MixedRows.Count}명은 어떻게 할까요?", 2, "그대로 두고 뒤에 더하기", "지우고 새로", "취소");
            if (answer == 2) return;
            append = answer == 0;
        }
        var hints = ApplyHints(theme);
        var kinds = ChosenKinds();
        if (kinds.Count == 0) { Status = "섞거나 고정할 특징을 하나 이상 켜 주세요."; return; }

        if (!append) MixedRows.Clear();
        var role = ThemeHints.Rest(theme, hints);
        var people = PersonMixer.Mix(kinds, count, _random, MixedRows.Select(r => r.Mix!).ToList());
        foreach (var mix in people) MixedRows.Add(new PersonRow($"{MixedRows.Count + 1}번", mix, ThemeSex, role));

        var parts = new List<string> { $"{people.Count}명의 조합을 만들었습니다" };
        if (people.Count < count) parts.Add($"켠 값으로는 서로 충분히 다른 사람이 더 나오지 않습니다(부탁 {count}명) — 섞을 값을 늘려 주세요");
        if (hints.Count > 0) parts.Add("주제에 든 특징은 고정했습니다(" + string.Join(", ", hints.Select(h => $"{TraitKinds.Korean(h.Kind)} {h.Value.Ko}")) + ")");
        Status = string.Join(" · ", parts) + ".";
    }

    /// <summary>주제에 든 특징(은발)을 고정한다. 주제가 그대로면 다시 하지 않아 사용자가 바꾼 것을 지키고, 바뀌면 앞에 고정했던 것을 푼다.</summary>
    private IReadOnlyList<ThemeHint> ApplyHints(string theme)
    {
        var hints = ThemeHints.Find(theme);
        if (theme == _hintedTheme) return hints;
        foreach (var (kind, values) in _beforeHints) Kinds.First(k => k.Kind == kind).Choose(values);
        _beforeHints.Clear();
        foreach (var hint in hints)
        {
            var kind = Kinds.First(k => k.Kind == hint.Kind);
            _beforeHints[hint.Kind] = kind.Chosen;
            kind.Fix(hint.Value);
        }
        _hintedTheme = theme;
        return hints;
    }

    [RelayCommand(CanExecute = nameof(NotBusy))]
    private void Remix(PersonRow? row)
    {
        if (row?.Mix is null) return;
        var kinds = ChosenKinds();
        // 지금 조합과도 달라야 하므로 자기 것도 넣는다
        if (kinds.Count > 0 && PersonMixer.Mix(kinds, 1, _random, MixedRows.Select(r => r.Mix!).ToList()).FirstOrDefault() is { } mix)
        {
            row.SetMix(mix);
            row.IsChecked = true;
            Status = $"{row.Title}을 다시 섞었습니다.";
        }
        else Status = "켠 값으로는 다른 사람들과 충분히 다른 조합이 더 없습니다.";
    }

    // ── 문장 ─────────────────────────────

    [RelayCommand(CanExecute = nameof(NotBusy))]
    private async Task Write()
    {
        var picked = Rows.Where(r => r.IsChecked).ToList();
        if (picked.Count == 0) { Status = "문장을 만들 줄을 체크해 주세요."; return; }
        var rows = picked.Where(r => !r.HasText || r.IsStale).ToList();
        if (rows.Count == 0) { Status = "체크한 줄에 이미 문장이 있습니다 — 다시 쓰려면 줄의 [다시 쓰기]를 누르세요."; return; }
        await WriteAsync(rows);
    }

    [RelayCommand(CanExecute = nameof(NotBusy))]
    private Task Rewrite(PersonRow? row) => row is null ? Task.CompletedTask : WriteAsync(new[] { row });

    [RelayCommand(CanExecute = nameof(IsBusy))]
    private void Stop() => _cts?.Cancel();

    private async Task WriteAsync(IReadOnlyList<PersonRow> rows)
    {
        var ready = rows.Where(r => r.Blocked is null).ToList();
        int blocked = rows.Count - ready.Count;
        if (ready.Count == 0) { Status = rows.Count == 1 ? rows[0].Blocked + "." : "체크한 줄에 만들 수 있는 것이 없습니다 — 줄마다 적힌 까닭을 봐 주세요."; return; }

        // 나이 · 어린 쪽 낱말은 모델에 보내기 전에 막는다
        var written = new Dictionary<PersonRow, List<string>>();
        foreach (var row in ready)
        {
            written[row] = new List<string>();
            foreach (var text in row.Hints.Concat(Pieces(row.Extra)).Concat(row.IsNamed ? Pieces(Common) : []))
            {
                if (PersonGuard.Repair(text, out var word) is not { } repaired) { Status = $"{row.Title}: {GuardMessage(word)}"; return; }
                written[row].Add(repaired);
            }
            foreach (var chip in row.ChosenChips)
                if (PersonGuard.Repair(chip.En, out var word) is null) { Status = $"{row.Title}: {GuardMessage(word)}"; return; }
        }
        if (!_host.EnsureModel()) { Status = "언어 모델이 준비되지 않아 문장을 만들지 않았습니다."; return; }

        (_done, _total) = (0, ready.Count);
        IsBusy = true;
        var cts = _cts = new CancellationTokenSource();
        int done = 0, plain = 0;
        try
        {
            Status = "모델을 준비하는 중… (처음에는 수십 초)";
            if (await TranslateAsync(ready.SelectMany(r => written[r].Append(r.Role).Concat(r.ChosenChips.Select(c => c.En))), cts.Token) is { } failed)
            {
                Status = failed;
                return;
            }
            foreach (var part in ready.Chunk(PersonWriter.ChunkSize))
            {
                if (done > 0) Status = $"문장 쓰는 중… {done}/{ready.Count}";
                var specs = part.Select(r => PersonSpecs.Build(r.Sex, English(r.Role),
                    r.ChosenChips.Select(c => new PersonTrait(c.Kind, English(c.En))).ToList(), written[r].Select(English).ToList())).ToList();
                var edits = part.Select(r => r.Edits).ToList();
                var common = Common;
                var call = await _host.WriteAsync(specs, IsLonger, cts.Token);
                if (call.Value is not { } texts) { Status = $"{ready.Count}명 중 {done}명에서 멈췄습니다 — {call.Error}"; return; }
                for (int i = 0; i < part.Length; i++)
                {
                    part[i].SetText(texts[i]);
                    part[i].IsStale = part[i].Edits != edits[i] || (part[i].IsNamed && Common != common);   // 쓰는 사이 바꿨다
                }
                _done = done += part.Length;
                OnPropertyChanged(nameof(TabHeader));
                plain += texts.Count(t => t.Plain);
            }
            Status = $"{done}명의 문장을 만들었습니다" + (plain > 0 ? $" · {plain}명은 모델이 특징을 자꾸 틀려 단순하게 이어 썼습니다([다시 쓰기] 가능)" : "") +
                     (blocked > 0 ? $" · {blocked}줄은 만들 수 없어 건너뜀" : "") + ".";
        }
        catch (OperationCanceledException) when (cts.IsCancellationRequested)
        {
            Status = $"멈췄습니다. 받은 {done}명은 그대로 있습니다.";
        }
        catch (Exception ex)
        {
            // 탭이라 여기서 새면 앱의 "처리하지 못한 오류" 창으로 간다 — 받은 문장은 그대로 두고 까닭만 적는다
            AppLog.Exception("캐릭터 문장 만들기 실패", ex);
            Status = $"{ready.Count}명 중 {done}명에서 멈췄습니다 — {ex.Message}";
        }
        finally
        {
            _cts = null;
            cts.Dispose();
            _total = 0;
            _finishedUnseen = !IsShown;
            IsBusy = false;
            _host.Rest();
        }
    }

    private static IReadOnlyList<string> Pieces(string text) =>
        text.Trim().Length == 0 ? Array.Empty<string>() : TagKey.SplitList(text).Select(t => t.Trim()).Where(t => t.Length > 0).ToList();

    private string English(string text) => _english.GetValueOrDefault(text, text);

    /// <summary>한국어로 적은 말을 한 번에 옮긴다. 못 하면 까닭(한국어).</summary>
    private async Task<string?> TranslateAsync(IEnumerable<string> texts, CancellationToken ct)
    {
        var need = texts.Where(t => PersonWriter.NeedsTranslation(t) && !_english.ContainsKey(t)).Distinct(StringComparer.Ordinal).ToList();
        if (need.Count == 0) return null;
        var call = await _host.ToEnglishAsync(need, ct);
        if (call.Value is not { } got) return call.Error;
        for (int i = 0; i < need.Count; i++)
            if (got[i] is { } en) _english[need[i]] = en;
        var missed = need.Where(t => !_english.ContainsKey(t)).ToList();
        return missed.Count == 0 ? null : $"영어로 옮기지 못한 말이 있습니다: {string.Join(", ", missed)} — 다르게 적거나 영어로 적어 주세요.";
    }

    private static string GuardMessage(string? word) => $"'{word}'은(는) 쓸 수 없습니다 — 나이를 말하거나 어려 보이게 하는 말은 넣지 않습니다.";

    // ── 넣기 ─────────────────────────────

    [RelayCommand] private void CheckAll() { foreach (var r in Rows) r.IsChecked = r.Blocked is null; }
    [RelayCommand] private void CheckNone() { foreach (var r in Rows) r.IsChecked = false; }

    /// <summary>체크했고 문장이 있는 줄들. 없거나 쓸 수 없는 낱말이 있으면 까닭을 상태 줄에 적고 null.</summary>
    private List<PersonRow>? Ready()
    {
        var rows = Rows.Where(r => r.IsChecked && r.HasText).ToList();
        if (rows.Count == 0) { Status = "문장이 있는 줄을 체크해 주세요."; return null; }
        foreach (var row in rows)
        {
            if (PersonGuard.Repair(row.En, out var word) is not { } en) { Status = $"{row.Title}: {GuardMessage(word)}"; return null; }
            if (en != row.En) row.En = en;
        }
        return rows;
    }

    [RelayCommand]
    private void Copy()
    {
        if (Ready() is not { } rows) return;
        _host.Copy(string.Join(Environment.NewLine, rows.Select(r => r.Line)));
        Keep(rows);
        Status = $"{rows.Count}줄을 복사했습니다.";
    }

    [RelayCommand(CanExecute = nameof(NotBusy))]
    private void SaveNewPool()
    {
        if (Ready() is not { } rows) return;
        var name = TabIndex == 1 ? (Theme.Trim().Length > 0 ? Theme.Trim() : "인물") : _source is { } source ? source.Name + " (외형)" : "캐릭터";
        Saved(rows, _host.SaveNewPool(rows.Select(r => r.Line).ToList(), name));
    }

    [RelayCommand(CanExecute = nameof(NotBusy))]
    private void AddToPool()
    {
        if (Ready() is not { } rows) return;
        var lines = rows.Select(r => r.Line).ToList();
        if (TabIndex == 0 && _source is { } source && rows.Any(r => source.Candidates.Contains(r.Input!.Raw)))
        {
            int answer = _host.Ask("있는 풀에 추가", $"이름을 가져온 풀 '{source.Name}'에 어떻게 넣을까요?", 3, "뒤에 추가", "원래 줄 바꾸기", "다른 풀 고르기…", "취소");
            if (answer == 3) return;
            if (answer == 0) { Saved(rows, _host.AddTo(source, lines)); return; }
            if (answer == 1) { Saved(rows, _host.Replace(source, rows.Select(r => (r.Input!.Raw, r.Line)).ToList())); return; }
        }
        if (_host.PickPool("추가할 풀 고르기", "추가") is { } pool) Saved(rows, _host.AddTo(pool, lines));
    }

    [RelayCommand(CanExecute = nameof(NotBusy))]
    private void AddToWorkbench()
    {
        if (Ready() is not { } rows) return;
        Saved(rows, _host.AddToWorkbench(rows.Select(r => r.Line).ToList(), _axis, TabIndex == 1 && Theme.Trim().Length > 0 ? Theme.Trim() : "인물"));
    }

    private static void Keep(IEnumerable<PersonRow> rows, bool kept = true) { foreach (var r in rows) r.IsKept = kept; }

    private void Saved(IReadOnlyList<PersonRow> rows, CharacterSaved? saved)
    {
        if (saved is null) return;
        Status = saved.Status;
        if (saved.Kept) Keep(rows);
        if (saved.TakeBack is not { } undo) return;
        SetTakeBack(() =>
        {
            Keep(rows, false);
            return undo();
        });
    }

    public bool CanTakeBack => _takeBack is not null;
    private bool CanTakeBackNow => CanTakeBack && NotBusy;

    [RelayCommand(CanExecute = nameof(CanTakeBackNow))]
    private void TakeBack()
    {
        if (_takeBack is not { } undo) return;
        SetTakeBack(null);
        Status = undo();
    }

    private void SetTakeBack(Func<string>? takeBack)
    {
        _takeBack = takeBack;
        OnPropertyChanged(nameof(CanTakeBack));
        TakeBackCommand.NotifyCanExecuteChanged();
    }
}
