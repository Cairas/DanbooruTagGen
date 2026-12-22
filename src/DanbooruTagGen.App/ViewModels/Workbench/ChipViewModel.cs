using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using DanbooruTagGen.Core.Generation;
using DanbooruTagGen.Core.Models;
using DanbooruTagGen.Core.Workbench;
using DanbooruTagGen.Core.Workbench.Writing;

namespace DanbooruTagGen.App.ViewModels.Workbench;

/// <summary>칩을 놓거나 태그를 넣을 수 있는 자리(고정 줄·장면 카드·변주 축·제외 칸).</summary>
public interface ITagTarget
{
    WorkbenchColumn Column { get; }

    /// <summary>레시피 안의 자리. 제외 칸이면 null, 아직 슬롯이 없는 고정 줄이면 SlotIndex −1.</summary>
    TagLocation? Location { get; }

    /// <summary>입력칸 커서 복원용 이름(<see cref="Views.Workbench.TagAutocompleteBox.FocusKey"/>).</summary>
    string FocusKey { get; }

    /// <summary>옮기기 메뉴에 보일 이름.</summary>
    string TargetName { get; }
}

/// <summary>원문 하나에서 나오는 칩 표시 정보(사전 찾기 · 분류 · 빠른 검사). 편집마다 보드를 통째로 다시 만들어서,
/// 같은 원문은 작업대가 이걸 기억해 두고 다시 계산하지 않는다(큰 레시피에서 편집 한 번이 느려지던 원인 중 하나).</summary>
internal sealed record ChipFacts(string Display, int PickWeight, string WeightBadge, Tag? Tag, string Meaning, string? Group, string? Problem,
    double? Strength)
{
    private const int DisplayMaxLength = 48;

    public static ChipFacts Of(string raw, ITagLookup lookup, ConflictRules? rules)
    {
        var output = TagKey.OutputText(raw);
        var display = Shorten((output.Length > 0 ? output : raw).Replace('_', ' '));
        int weight = TagKey.ParsePickWeight(raw).Weight;
        var tag = CandidateKeys.Of(raw).Select(lookup.Lookup).FirstOrDefault(t => t is not null);
        return new ChipFacts(display, weight, weight switch { 1 => "", 0 => "꺼짐", _ => $"×{weight}" },
            tag, ChipViewModel.ShortMeaning(tag), AxisGroups.GroupOf(raw, lookup), RecipeValidator.QuickCheck(raw, lookup, rules),
            SentenceStrength.Of(raw));
    }

    private static string Shorten(string s) => s.Length <= DisplayMaxLength ? s : s[..DisplayMaxLength] + "…";
}

/// <summary>태그 칩 하나. 원문(<see cref="Raw"/>)을 그대로 들고 다닌다 — 가중치·접두·implies:가 붙어 있어도 잃지 않게.</summary>
public sealed partial class ChipViewModel : ObservableObject
{
    private readonly WorkbenchViewModel _owner;
    private readonly ChipFacts _facts;

    internal ChipViewModel(WorkbenchViewModel owner, string raw, WorkbenchColumn column, TagLocation? location, string reason, ChipFacts facts,
        string? cardNote = null)
    {
        _owner = owner;
        _facts = facts;
        Raw = raw;
        Column = column;
        Location = location;
        Reason = reason;
        CardNote = cardNote;
    }

    /// <summary>이 내용으로 다시 만들어도 지금 칩과 똑같은가 — 그러면 만들어 둔 칩을 다시 쓴다(고른 표시는 따로 맞춘다).</summary>
    internal bool Shows(string raw, WorkbenchColumn column, TagLocation? location, string reason, ChipFacts facts, string? cardNote) =>
        Raw == raw && Column == column && Location == location && Reason == reason && ReferenceEquals(_facts, facts) && CardNote == cardNote;

    public string Raw { get; }
    public WorkbenchColumn Column { get; }
    public TagLocation? Location { get; }
    public string Reason { get; }
    public string Display => _facts.Display;
    public string Meaning => _facts.Meaning;
    public string? Group => _facts.Group;
    public Tag? Tag => _facts.Tag;
    public string? Problem => _facts.Problem;
    public bool HasProblem => Problem is not null;
    public int PickWeight => _facts.PickWeight;
    public string WeightBadge => _facts.WeightBadge;

    /// <summary>문장 세기(강조 가중치). 세기를 고칠 수 있는 문장 칩만 값이 있다 — 태그·범위 가중치·문장 여럿 묶음은 null.</summary>
    public double? Strength => _facts.Strength;
    /// <summary>−/+를 보일까: 레시피 안의 문장 칩만(제외 칸은 레시피 밖이다).</summary>
    public bool CanAdjustStrength => Strength is not null && Column != WorkbenchColumn.Excluded && Location is not null;

    /// <summary>고치기 도구로 고칠 수 있는 문장 칩(세기를 조절할 수 있는 문장과 같다).</summary>
    public bool CanFix => CanAdjustStrength;
    public string StrengthText => Strength is { } w ? w.ToString("0.0#", System.Globalization.CultureInfo.InvariantCulture) : "";

    /// <summary>변주 축 후보가 켜진 장면 카드와 겹칠 때의 알림("카드 3장에도 있음 · 카드 2장과 모순"). 없으면 null.</summary>
    public string? CardNote { get; }
    public bool HasCardNote => CardNote is not null;

    public string Tooltip => string.Join("\n", new[]
    {
        Raw != Display ? "원문: " + Raw : null,
        Tag is { Description.Length: > 0 } t ? t.Description : null,
        "분류: " + (Group ?? "기타") + (Tag is { } tag ? $" · 빈도 {tag.PostCount:N0}" : ""),
        "판단: " + Reason,
        Problem,
        CardNote is null ? null : "⚠ " + CardNote,
    }.Where(l => l is not null));

    [ObservableProperty] private bool _isSelected;

    [RelayCommand]
    private void Remove() => _owner.RemoveChip(this);

    [RelayCommand]
    private void EditRaw() => _owner.EditChipRaw(this);

    /// <summary>문장 칩 [고치기…]: 손으로 · 다시 받기 · 말로 고치기 · ↶.</summary>
    [RelayCommand]
    private Task Fix() => _owner.FixChipAsync(this);

    [RelayCommand]
    private void Select() => _owner.SelectChip(this);

    [RelayCommand]
    private void Stronger() => _owner.StepChipStrength(this, +1);

    [RelayCommand]
    private void Weaker() => _owner.StepChipStrength(this, -1);

    /// <summary>짧은 한국어 뜻: 별칭 중 한글이 든 첫 낱말(분류 키워드는 뺀다). 없으면 설명 앞부분.</summary>
    internal static string ShortMeaning(Tag? tag)
    {
        if (tag is null) return "";
        var alias = tag.Aliases.FirstOrDefault(a => !TagGroupKeywords.All.Contains(a) && a.Any(c => c is >= '가' and <= '힣'));
        if (alias is not null) return alias;
        return tag.Description.Length <= 12 ? tag.Description : tag.Description[..12] + "…";
    }
}
