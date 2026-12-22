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
    private readonly MixChoices _choices;
    private readonly Dictionary<PersonSex, IReadOnlyList<MixKindItem>> _kinds = new();   // 여성과 남성은 목록도 켜고 끈 것도 따로다
    private CancellationTokenSource? _cts, _koreanCts;
    private Task _korean = Task.CompletedTask;
    private Pool? _source;
    private Func<string>? _takeBack;
    private string? _axis;
    private int _done, _total;
    private bool _finishedUnseen;

    public CharacterBuilderViewModel(ICharacterHost host)
    {
        _host = host;
        _choices = host.LoadChoices();
        _choices.Kinds ??= new();
        foreach (var sex in new[] { PersonSex.Female, PersonSex.Male })
            _kinds[sex] = MixValues.Kinds.Select(kind =>
            {
                MixKindItem? item = null;
                return item = new MixKindItem(kind, sex, _choices.Of(sex, kind), () => Remember(sex, item!));
            }).ToList();
        _themeSexIndex = _choices.Male ? 1 : 0;
    }

    /// <summary>켜고 끈 것을 바로 파일에 적는다 — 앱을 껐다 켜도 남는다.</summary>
    private void Remember(PersonSex sex, MixKindItem item)
    {
        var (key, choice) = (MixChoices.Key(sex, item.Kind), item.Choice);
        if (choice.IsDefault) _choices.Kinds.Remove(key);
        else _choices.Kinds[key] = choice;
        _host.SaveChoices(_choices);
    }

    /// <summary>0 이름 늘리기, 1 백지부터.</summary>
    [ObservableProperty] private int _tabIndex;
    [ObservableProperty] private string _namesText = "";
    /// <summary>이름 늘리기의 모든 줄에 넣을 말(인종 등, 한국어 가능).</summary>
    [ObservableProperty] private string _common = "";
    [ObservableProperty] private bool _withOutfit;
    [ObservableProperty] private string _theme = "";
    [ObservableProperty] private string _countText = "10";
    [ObservableProperty, NotifyPropertyChangedFor(nameof(Kinds), nameof(KindsTitle))] private int _themeSexIndex;
    /// <summary>특징 목록에서 찾을 말.</summary>
    [ObservableProperty] private string _kindSearch = "";
    [ObservableProperty] private bool _isLonger = true;

    [ObservableProperty, NotifyCanExecuteChangedFor(nameof(FindCommand), nameof(ImportPoolCommand), nameof(MixCommand), nameof(WriteCommand), nameof(RewriteCommand),
        nameof(RemixCommand), nameof(StopCommand), nameof(SaveNewPoolCommand), nameof(AddToPoolCommand), nameof(AddToWorkbenchCommand), nameof(TakeBackCommand),
        nameof(RefinePersonCommand), nameof(UndoPersonCommand)), NotifyPropertyChangedFor(nameof(TabHeader))]
    private bool _isBusy;
    [ObservableProperty] private string _status = NamesGuide;

    /// <summary>문장을 다 쓴 뒤 한국어 뜻을 이어서 채우는 중("한국어 뜻 12/30"). 그동안에도 저장할 수 있다. 쉬면 빈 글.</summary>
    [ObservableProperty, NotifyCanExecuteChangedFor(nameof(StopCommand))] private string _koreanStatus = "";

    public ObservableCollection<PersonRow> NamedRows { get; } = new();
    public ObservableCollection<PersonRow> MixedRows { get; } = new();
    public IReadOnlyList<MixKindItem> Kinds => _kinds[ThemeSex];
    public string KindsTitle => ThemeSex == PersonSex.Male ? "남성에게 섞을 특징" : "여성에게 섞을 특징";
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
    partial void OnThemeSexIndexChanged(int value)
    {
        _choices.Male = ThemeSex == PersonSex.Male;
        _host.SaveChoices(_choices);
    }

    partial void OnKindSearchChanged(string value) { foreach (var k in _kinds.Values.SelectMany(k => k)) k.Search(value.Trim()); }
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

    /// <summary>켠 값들. 주제에 적은 특징은 켠 값 대신 그것 하나로 고정한다(목록의 켜고 끈 것은 건드리지 않는다).</summary>
    private List<MixKind> ChosenKinds(PersonSex sex, IReadOnlyList<ThemeHint> hints) =>
        _kinds[sex].Select(k => hints.FirstOrDefault(h => h.Kind == k.Kind) is { } h ? new MixKind(k.Kind, [h.Value]) : k.Chosen).OfType<MixKind>().ToList();

    [RelayCommand(CanExecute = nameof(NotBusy))]
    private void Mix()
    {
        if (!int.TryParse(CountText.Trim(), out int count) || count is < 1 or > MaxPeople) { Status = $"인원은 1~{MaxPeople}으로 적어 주세요."; return; }
        if (PersonGuard.Repair(Theme.Trim(), out var word) is not { } theme) { Status = GuardMessage(word); return; }
        var plans = ThemeHints.Plans(theme);
        if (plans.Count > count) { Status = $"역할이 {plans.Count}가지라 인원을 {plans.Count}명 이상으로 적어 주세요."; return; }
        if (ChosenKinds(ThemeSex, plans[0].Hints).Count == 0) { Status = "섞거나 고정할 특징을 하나 이상 켜 주세요."; return; }
        if (MixedRows.Count > 0)
        {
            int kept = MixedRows.Count(r => r.HasText && !r.IsKept);
            int answer = _host.Ask("조합 만들기", $"지금 있는 {MixedRows.Count}명은 어떻게 할까요?" + (kept > 0 ? $"\n저장하지 않은 문장이 {kept}개 있습니다." : ""), 2, "그대로 두고 뒤에 더하기", "지우고 새로", "취소");
            if (answer == 2) return;
            if (answer == 1) MixedRows.Clear();
        }

        // 역할마다 고르게 나눈다. 서로 다른지는 역할이 달라도 본다
        int made = 0;
        var counts = new List<string>();
        for (int i = 0; i < plans.Count; i++)
        {
            int want = count / plans.Count + (i < count % plans.Count ? 1 : 0);
            var people = PersonMixer.Mix(ChosenKinds(ThemeSex, plans[i].Hints), want, _random, MixedRows.Select(r => r.Mix!).ToList());
            foreach (var mix in people) MixedRows.Add(new PersonRow($"{MixedRows.Count + 1}번" + (plans[i].Role.Length > 0 ? " · " + plans[i].Role : ""), mix, ThemeSex, plans[i]));
            made += people.Count;
            var hints = string.Join(", ", plans[i].Hints.Select(h => $"{TraitKinds.Korean(h.Kind)} {h.Value.Ko} 고정"));
            if (plans.Count > 1 || hints.Length > 0) counts.Add((plans[i].Role.Length > 0 ? plans[i].Role + " " : "") + $"{people.Count}명" + (hints.Length > 0 ? $"({hints})" : ""));
        }
        Status = $"{made}명의 조합을 만들었습니다" + (counts.Count > 0 ? " — " + string.Join(", ", counts) : "") +
                 (made < count ? $" · 켠 값으로는 서로 충분히 다른 사람이 더 나오지 않습니다(부탁 {count}명) — 섞을 값을 늘려 주세요" : "") + ".";
    }

    [RelayCommand(CanExecute = nameof(NotBusy))]
    private void Remix(PersonRow? row)
    {
        if (row?.Mix is null) return;
        var kinds = ChosenKinds(row.Sex, row.Fixed);
        // 지금 조합과도 달라야 하므로 자기 것도 넣는다
        if (kinds.Count > 0 && PersonMixer.Mix(kinds, 1, _random, MixedRows.Select(r => r.Mix!).ToList()).FirstOrDefault() is { } mix)
        {
            row.SetMix(mix);
            row.IsChecked = true;
            Status = $"{row.Title}: 조합을 다시 섞었습니다.";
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

    /// <summary>자주 쓰는 말(앱에 하나, 고치기 도구와 같은 목록) — 줄의 ▾가 연다.</summary>
    public FixInstructionsStore Instructions => _host.Instructions;

    /// <summary>말로 고치기(설계 2026-12-22): 줄의 영어 문장 하나를 지시대로 다시 쓴다. 그 문장을 쓴 특징(머리말 · 고른 특징)은 그대로 지키게 한다.
    /// 고치면 새 판(↶로 되돌림)이고 한국어 뜻은 이어서 다시 받는다. 멈춘 뒤에 온 답과, 그사이 손으로 바꾼 줄에 온 답은 넣지 않는다.</summary>
    [RelayCommand(CanExecute = nameof(NotBusy))]
    private async Task RefinePerson(PersonRow? row)
    {
        if (row is null) return;
        var instruction = row.Instruction.Trim();
        var en = row.En.Trim();
        if (instruction.Length == 0) { Status = $"{row.Title}: 어떻게 고칠지 적어 주세요(예: 더 짧게)."; return; }
        if (row.Spec is not { } spec || en.Length == 0) { Status = $"{row.Title}: 고칠 문장이 없습니다 — 먼저 [문장 만들기]를 누르세요."; return; }
        if (PersonGuard.Repair(instruction, out var word) is null) { Status = $"{row.Title}: {GuardMessage(word)}"; return; }
        if (!_host.EnsureModel()) { Status = "언어 모델이 준비되지 않아 고치지 않았습니다."; return; }

        IsBusy = true;
        var cts = _cts = new CancellationTokenSource();
        bool changed = false;
        try
        {
            Status = $"{row.Title}: 지시대로 고치는 중…";
            _koreanCts?.Cancel();   // 뜻을 채우던 중이면 고치기가 먼저다. 못 채운 것은 고친 뒤 함께 채운다
            await _korean;
            var call = await _host.RefineAsync(spec, en, instruction, cts.Token);
            cts.Token.ThrowIfCancellationRequested();
            if (call.Value is not { } text) { Status = $"{row.Title}: {call.Error} 문장은 그대로입니다."; return; }
            if (row.En.Trim() != en) { Status = $"{row.Title}: 고치는 사이 문장을 손으로 바꿔서, 받은 문장은 넣지 않았습니다."; return; }
            if (!row.ApplyRefined(text.En)) { Status = $"{row.Title}: 모델이 같은 문장을 돌려줬습니다 — 지시를 바꿔 보세요."; return; }
            changed = true;
            _host.Instructions.Used(instruction);   // 고쳤을 때만 최근 말에
            row.Instruction = "";
            Status = $"{row.Title}: 지시대로 고쳤습니다(↶로 되돌림). 한국어 뜻은 이어서 채웁니다.";
        }
        catch (OperationCanceledException) when (cts.IsCancellationRequested)
        {
            Status = $"{row.Title}: 멈췄습니다. 문장은 그대로입니다.";
        }
        catch (Exception ex)
        {
            AppLog.Exception("캐릭터 문장 고치기 실패", ex);
            Status = $"{row.Title}: 고치지 못했습니다 — {ex.Message}";
        }
        finally
        {
            _cts = null;
            cts.Dispose();
            IsBusy = false;
            if (changed) _korean = FillKoreanAsync();
            else _host.Rest();
        }
    }

    /// <summary>줄의 ↶: 다시 쓰기 · 말로 고치기 · 손으로 고친 것을 한 판씩 되돌린다.</summary>
    [RelayCommand(CanExecute = nameof(NotBusy))]
    private void UndoPerson(PersonRow? row)
    {
        if (row is not { CanUndo: true }) return;
        row.Undo();
        Status = $"{row.Title}: 앞 문장으로 되돌렸습니다" + (row.IsStale ? " — 그 뒤에 특징이 바뀌어 [문장 만들기]가 다시 씁니다." : ".");
    }

    private bool CanStop => IsBusy || KoreanStatus.Length > 0;

    [RelayCommand(CanExecute = nameof(CanStop))]
    private void Stop()
    {
        _cts?.Cancel();
        _koreanCts?.Cancel();
    }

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
        bool finished = false;
        try
        {
            Status = "모델을 준비하는 중… (처음에는 수십 초)";
            _koreanCts?.Cancel();   // 앞 문장의 뜻을 채우던 중이면 새 문장이 먼저다. 못 채운 것은 이번 것과 함께 채운다
            await _korean;
            if (await TranslateAsync(ready.SelectMany(r => written[r].Append(r.Role).Concat(r.ChosenChips.Select(c => c.En))), cts.Token) is { } failed)
            {
                Status = failed;
                return;
            }
            Status = $"문장 쓰는 중… 0/{ready.Count}";
            var specs = ready.Select(r => PersonSpecs.Build(r.Sex, English(r.Role),
                r.ChosenChips.Select(c => new PersonTrait(c.Kind, English(c.En))).ToList(), written[r].Select(English).ToList())).ToList();
            var edits = ready.Select(r => r.Edits).ToList();
            var common = Common;
            // 다 쓴 묶음부터 화면에 넣는다(이 화면의 스레드로 온다)
            var got = new Progress<(int Start, IReadOnlyList<PersonText> Texts)>(part =>
            {
                for (int i = 0; i < part.Texts.Count; i++)
                {
                    var row = ready[part.Start + i];
                    row.SetText(part.Texts[i], specs[part.Start + i], English(row.Role), edits[part.Start + i]);
                    row.IsStale = row.Edits != edits[part.Start + i] || (row.IsNamed && Common != common);   // 쓰는 사이 바꿨다
                }
                done += part.Texts.Count;
                plain += part.Texts.Count(t => t.Plain);
                if (!IsBusy) return;
                _done = done;
                OnPropertyChanged(nameof(TabHeader));
                Status = $"문장 쓰는 중… {done}/{ready.Count}";
            });
            var call = await _host.WriteAsync(specs, IsLonger, (start, texts) => ((IProgress<(int, IReadOnlyList<PersonText>)>)got).Report((start, texts)), cts.Token);
            if (call.Value is null) { Status = $"{ready.Count}명 중 {done}명에서 멈췄습니다 — {call.Error}"; return; }
            finished = true;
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
            if (finished) _korean = FillKoreanAsync();   // 멈췄거나 모델이 꺼졌으면 다음에 쓸 때 함께 채운다
            else _host.Rest();
        }
    }

    /// <summary>뜻이 빈 줄들의 한국어 뜻을 채운다. 문장은 이미 다 있으므로 그동안 저장하거나 고쳐도 된다. 실패해도 문장은 그대로다.</summary>
    private async Task FillKoreanAsync()
    {
        var rows = NamedRows.Concat(MixedRows).Where(r => r.HasText && (r.Ko.Length == 0 || r.KoIsOld)).ToList();
        var cts = _koreanCts = new CancellationTokenSource();
        string left = "";
        try
        {
            if (rows.Count == 0) return;
            KoreanStatus = $"한국어 뜻 채우는 중 0/{rows.Count} — 영어 문장은 지금 저장해도 됩니다";
            var asked = rows.Select(r => r.En).ToList();
            int done = 0;
            var got = new Progress<(int Start, IReadOnlyList<string> Texts)>(part =>
            {
                for (int i = 0; i < part.Texts.Count; i++)
                    if (rows[part.Start + i] is var row && row.En == asked[part.Start + i]) (row.Ko, row.KoIsOld) = (part.Texts[i], false);   // 그사이 고쳤으면 다른 문장의 뜻이다
                done += part.Texts.Count;
                if (KoreanStatus.Length > 0) KoreanStatus = $"한국어 뜻 채우는 중 {done}/{rows.Count} — 영어 문장은 지금 저장해도 됩니다";
            });
            var call = await _host.ToKoreanAsync(rows.Select(r => new PersonToKorean(r.En, r.HeadKo.Length == 0 && r.Role.Length > 0 && English(r.Role) != r.Role ? r.Notes.Prepend($"{English(r.Role)} = {r.Role}").ToList() : r.Notes, r.Head, r.HeadKo)).ToList(), (start, texts) => ((IProgress<(int, IReadOnlyList<string>)>)got).Report((start, texts)), cts.Token);
            if (call.Value is null) left = "한국어 뜻을 다 채우지 못했습니다 — " + call.Error;
        }
        catch (OperationCanceledException) when (cts.IsCancellationRequested) { }
        catch (Exception ex)
        {
            AppLog.Exception("캐릭터 문장의 한국어 뜻을 채우지 못함", ex);
            left = "한국어 뜻을 다 채우지 못했습니다 — " + ex.Message;
        }
        finally
        {
            _koreanCts = null;
            cts.Dispose();
            KoreanStatus = "";
            if (left.Length > 0) Status = left;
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
