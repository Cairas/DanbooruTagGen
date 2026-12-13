using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using DanbooruTagGen.Core.Characters;

namespace DanbooruTagGen.App.ViewModels.Characters;

/// <summary>줄 안의 특징 하나. 눌러서 켜고 끈다.</summary>
public sealed partial class TraitChip : ObservableObject
{
    private readonly Action<TraitChip> _changed;

    public TraitChip(TraitKind kind, string en, string label, string tip, bool unsure, bool isOn, Action<TraitChip> changed)
    {
        (Kind, En, Label, Tip, Unsure) = (kind, en, label, tip, unsure);
        _changed = _ => { };
        IsOn = isOn;
        _changed = changed;
    }

    public TraitKind Kind { get; }
    /// <summary>문장에 넣을 말(사용자가 더한 값은 한국어일 수 있다 — 쓸 때 옮긴다).</summary>
    public string En { get; }
    public string Label { get; }
    public string Tip { get; }
    /// <summary>자료에서 1등이 뚜렷하지 않았다("갈림").</summary>
    public bool Unsure { get; }

    [ObservableProperty] private bool _isOn;
    [ObservableProperty] private bool _isShown = true;

    partial void OnIsOnChanged(bool value) => _changed(this);
}

/// <summary>같은 이름의 캐릭터 가운데 하나.</summary>
public sealed record CharacterChoice(CharacterEntry Entry)
{
    public string Text => Entry.Tag.Replace('_', ' ') +
                          (Entry.Copyright.Length > 0 && Entry.Qualifier.Length == 0 ? " — " + Entry.Copyright.Replace('_', ' ') : "") + $" (그림 {Entry.Posts:N0})";
}

/// <summary>만들 사람 한 줄: 이름(늘리기)이나 섞은 조합(백지부터)과 받은 문장.</summary>
public sealed partial class PersonRow : ObservableObject
{
    private readonly CharacterData? _data;
    private readonly Func<string, string> _koreanOf;
    private bool _filling;

    /// <summary>이름 늘리기의 줄.</summary>
    public PersonRow(CharacterInput input, CharacterData? data, Func<string, string> koreanOf)
    {
        (Input, _data, _koreanOf) = (input, data, koreanOf);
        Title = input.Name;
        Hints = input.Written ? Array.Empty<string>() : input.Hints;   // 이미 늘려 둔 문장은 특징이 아니다
        Apply(data is null ? null : CharacterFinder.Find(data, input.Name));
        IsChecked = Blocked is null && !input.Written;
    }

    /// <summary>백지부터의 줄.</summary>
    /// <param name="plan">역할과, 그 역할에 고정한 특징([다시 섞기]도 지킨다).</param>
    public PersonRow(string title, PersonMix mix, PersonSex sex, RolePlan plan)
    {
        Fixed = plan.Hints;
        _koreanOf = _ => "";
        _filling = true;
        (Title, Role, SexIndex) = (title, plan.Role, sex == PersonSex.Male ? 1 : 0);
        _filling = false;
        SetMix(mix);
        IsChecked = true;
    }

    public CharacterInput? Input { get; }
    public PersonMix? Mix { get; private set; }
    public IReadOnlyList<ThemeHint> Fixed { get; } = Array.Empty<ThemeHint>();
    /// <summary>주제에서 특징을 뺀 역할("여기사"). 없으면 빈 글.</summary>
    public string Role { get; } = "";
    public IReadOnlyList<string> Hints { get; } = Array.Empty<string>();
    public string HintText => string.Join(", ", Hints);
    public bool IsNamed => Input is not null;
    public bool IsMixed => Mix is not null;

    [ObservableProperty] private string _title = "";
    [ObservableProperty] private string _state = "";
    [ObservableProperty] private bool _isProblem;
    [ObservableProperty] private bool _isChecked;
    /// <summary>0 여성, 1 남성, -1 모름(골라야 만든다).</summary>
    [ObservableProperty] private int _sexIndex = -1;
    /// <summary>사용자가 직접 더하는 특징(쉼표로 여럿, 한국어 가능).</summary>
    [ObservableProperty] private string _extra = "";
    [ObservableProperty] private CharacterChoice? _selectedChoice;
    [ObservableProperty] private bool _showOutfit;

    [ObservableProperty, NotifyPropertyChangedFor(nameof(HasText))] private string _en = "";
    [ObservableProperty] private string _ko = "";
    [ObservableProperty] private bool _isPlain;
    /// <summary>문장을 받은 뒤 특징이 바뀌었다 — [문장 만들기]가 다시 쓴다.</summary>
    [ObservableProperty] private bool _isStale;

    /// <summary>이 문장을 복사하거나 저장했다. 새로 받거나 고치면 풀린다.</summary>
    public bool IsKept { get; set; }
    partial void OnEnChanged(string value) => IsKept = false;

    public ObservableCollection<TraitChip> Chips { get; } = new();
    public ObservableCollection<CharacterChoice> Choices { get; } = new();
    public bool HasChoices => Choices.Count > 1 || (Choices.Count > 0 && Match?.Entry is null);
    public CharacterMatch? Match { get; private set; }

    public bool HasText => En.Trim().Length > 0;
    public PersonSex Sex => SexIndex switch { 0 => PersonSex.Female, 1 => PersonSex.Male, _ => PersonSex.Unknown };
    public IEnumerable<TraitChip> ChosenChips => Chips.Where(c => c.IsOn && c.IsShown);

    /// <summary>저장할 한 줄. 이름은 사용자가 쓴 글자 그대로.</summary>
    public string Line => Input is null ? En.Trim() : $"{Input.Name}, {En.Trim()}";

    /// <summary>만들 수 없는 까닭. 만들 수 있으면 null.</summary>
    public string? Blocked =>
        Match?.State == CharacterState.Young ? "어린 모습으로 표시된 캐릭터라 만들지 않습니다"
        : Match?.State == CharacterState.Several ? "어느 캐릭터인지 골라 주세요"
        : Sex == PersonSex.Unknown ? "여성인지 남성인지 골라 주세요"
        : ChosenChips.Any() || Hints.Count > 0 || Extra.Trim().Length > 0 ? null
        : Match?.State == CharacterState.AdultOnly ? "원작의 성인 때 외형을 직접 적어 주세요"
        : "특징을 직접 적어 주세요";

    internal void SetMix(PersonMix mix)
    {
        Mix = mix;
        Chips.Clear();
        foreach (var kind in MixValues.Kinds)
            if (mix.Values.TryGetValue(kind, out var value))
                Chips.Add(new TraitChip(kind, value.En, LabelOf(kind, value.Ko), $"{TraitKinds.Korean(kind)}: {value.En}", false, true, OnChip));
        ClearText();
        Refresh();
    }

    /// <summary>색과 길이는 무엇의 것인지 붙인다("은색 머리", "금색 눈").</summary>
    private static string LabelOf(TraitKind kind, string ko) => kind switch
    {
        TraitKind.HairColor or TraitKind.HairLength when !ko.Contains("머리") => ko + " 머리",
        TraitKind.EyeColor when !ko.Contains('눈') => ko + " 눈",
        _ => ko,
    };

    /// <summary>찾은 캐릭터를 줄에 채운다.</summary>
    private void Apply(CharacterMatch? match)
    {
        _filling = true;
        Match = match;
        if (Choices.Count == 0 && match is not null)
            foreach (var c in match.Choices.Take(30)) Choices.Add(new CharacterChoice(c));
        SelectedChoice = match?.Entry is { } found ? Choices.FirstOrDefault(c => c.Entry.Tag == found.Tag) : null;
        SexIndex = match?.Entry is null ? 0   // 자료가 없으면 여성으로 두고 바꾸게 한다
            : match.Entry.Sex switch { PersonSex.Female => 0, PersonSex.Male => 1, _ => -1 };
        FillChips();
        _filling = false;
        Refresh();
        OnPropertyChanged(nameof(HasChoices));
    }

    private void FillChips()
    {
        var was = Chips.ToDictionary(c => c.Tip, c => c.IsOn);   // 성별만 바꿨을 때 고른 것을 지킨다
        Chips.Clear();
        if (_data is null || Match is not { State: CharacterState.Found, Entry: { } entry }) return;
        var pick = TraitPicker.Pick(entry, _data.SlotOf, Sex);
        foreach (var t in pick.Traits)
        {
            var en = TraitWords.English(t.Tag, Sex, _data.PhraseOf);
            var ko = _koreanOf(t.Tag);
            var tip = $"{TraitKinds.Korean(t.Kind)} · {t.Tag.Replace('_', ' ')}" + (t.Share is { } share ? $" · 그림의 {share:P0}" : "") + (ko.Length > 0 ? $"\n{ko}" : "");
            Chips.Add(new TraitChip(t.Kind, en, en, tip, t.On && pick.Unsure.Contains(t.Kind), was.GetValueOrDefault(tip, t.On), OnChip)
            {
                IsShown = t.Kind != TraitKind.Outfit || ShowOutfit,
            });
        }
    }

    partial void OnSelectedChoiceChanged(CharacterChoice? value)
    {
        if (_filling || value is null || _data is null) return;
        Chips.Clear();
        ClearText();
        Apply(CharacterFinder.Judge(_data, value.Entry, Choices.Select(c => c.Entry).ToList(), true));
        IsChecked = Blocked is null;
    }

    partial void OnSexIndexChanged(int value)
    {
        if (_filling) return;
        if (IsNamed)
        {
            _filling = true;
            FillChips();
            _filling = false;
        }
        Changed();
    }

    partial void OnExtraChanged(string value) => Changed();

    partial void OnShowOutfitChanged(bool value)
    {
        if (!IsNamed) return;
        foreach (var chip in Chips.Where(c => c.Kind == TraitKind.Outfit)) chip.IsShown = value;
        if (Chips.Any(c => c.Kind == TraitKind.Outfit && c.IsOn)) Changed();
    }

    private void OnChip(TraitChip chip)
    {
        if (_filling) return;
        if (chip.IsOn && TraitKinds.IsExclusive(chip.Kind))
        {
            _filling = true;
            foreach (var other in Chips.Where(c => c != chip && c.Kind == chip.Kind)) other.IsOn = false;
            _filling = false;
        }
        Changed();
    }

    /// <summary>특징이 바뀔 때마다 는다 — 문장을 받는 사이 바뀌었는지 본다.</summary>
    internal int Edits { get; private set; }

    private void Changed()
    {
        Edits++;
        if (HasText) IsStale = true;
        bool was = IsProblem;
        Refresh();
        if (was && !IsProblem) IsChecked = true;   // 막던 것을 풀었다 — 만들려는 것이다
    }

    private void ClearText() => (En, Ko, IsPlain, IsStale) = ("", "", false, false);

    /// <param name="head">이 문장의 머리와 거기 든 역할(영어). 머리의 한국어는 앱이 안다.</param>
    internal void SetText(PersonText text, string head, string role)
    {
        (En, Ko, IsPlain, IsStale) = (text.En, text.Ko, text.Plain, false);
        MixValue? Of(TraitKind kind) => ChosenChips.FirstOrDefault(c => c.Kind == kind) is { } c ? new MixValue(c.Label, c.En) : null;
        (Head, HeadKo) = (head, IsMixed ? PersonKorean.Head(head, Sex, Of(TraitKind.Age), Of(TraitKind.Ethnicity), (role, Role)) : "");
    }

    internal string Head { get; private set; } = "";
    internal string HeadKo { get; private set; } = "";

    /// <summary>한국어 뜻을 옮길 때 쓸 말: 섞은 값은 한국어를 안다("a low bun = 낮게 틀어 올린 머리").</summary>
    internal IReadOnlyList<string> Notes => IsMixed ? PersonKorean.Notes(ChosenChips.Where(c => HeadKo.Length == 0 || c.Kind is not (TraitKind.Age or TraitKind.Ethnicity)).Select(c => (c.Kind, c.En, c.Label)).ToList()) : Array.Empty<string>();

    /// <summary>만들 수 없는 까닭이 먼저, 그다음 어떻게 찾았는지.</summary>
    private void Refresh()
    {
        var blocked = Blocked;
        IsProblem = blocked is not null;
        var notes = new List<string>();
        if (blocked is not null) notes.Add(blocked);
        if (Input is { } input)
        {
            if (input.Written) notes.Add("이미 문장이 붙어 있는 줄입니다 — 새로 쓰려면 체크하세요");
            if (Match is null or { State: CharacterState.None }) notes.Add("자료 없음");
            else if (Match.Entry is { } entry)
            {
                if (!Match.Exact) notes.Add($"찾은 캐릭터: {entry.Tag.Replace('_', ' ')}");
                if (Chips.Any(c => c.Unsure)) notes.Add("갈리는 특징이 있습니다 — 주황 테두리를 확인하세요");
                if (Match.State == CharacterState.AdultOnly) notes.Add("어린 시절 그림이 섞여 있어 자료의 특징은 쓰지 않습니다");
                if (Match is { State: CharacterState.Found, MarkUnknown: true }) notes.Add("어린 모습 표시가 있는지는 확인하지 못했습니다");
            }
        }
        State = string.Join(" · ", notes);
    }
}
