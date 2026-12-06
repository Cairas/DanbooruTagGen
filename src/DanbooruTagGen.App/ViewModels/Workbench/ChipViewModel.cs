using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using DanbooruTagGen.Core.Generation;
using DanbooruTagGen.Core.Models;
using DanbooruTagGen.Core.Workbench;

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

/// <summary>태그 칩 하나. 원문(<see cref="Raw"/>)을 그대로 들고 다닌다 — 가중치·접두·implies:가 붙어 있어도 잃지 않게.</summary>
public sealed partial class ChipViewModel : ObservableObject
{
    private const int DisplayMaxLength = 48;
    private readonly WorkbenchViewModel _owner;

    public ChipViewModel(WorkbenchViewModel owner, string raw, WorkbenchColumn column, TagLocation? location, string reason,
        ITagLookup lookup, ConflictRules? rules)
    {
        _owner = owner;
        Raw = raw;
        Column = column;
        Location = location;
        Reason = reason;

        var output = TagKey.OutputText(raw);
        Display = Shorten((output.Length > 0 ? output : raw).Replace('_', ' '));
        PickWeight = TagKey.ParsePickWeight(raw).Weight;
        WeightBadge = PickWeight switch { 1 => "", 0 => "꺼짐", _ => $"×{PickWeight}" };
        Tag = CandidateKeys.Of(raw).Select(lookup.Lookup).FirstOrDefault(t => t is not null);
        Meaning = ShortMeaning(Tag);
        Group = AxisGroups.GroupOf(raw, lookup);
        Problem = RecipeValidator.QuickCheck(raw, lookup, rules);
        Tooltip = string.Join("\n", new[]
        {
            raw != Display ? "원문: " + raw : null,
            Tag is { Description.Length: > 0 } t ? t.Description : null,
            "분류: " + (Group ?? "기타") + (Tag is { } tag ? $" · 빈도 {tag.PostCount:N0}" : ""),
            "판단: " + reason,
            Problem,
        }.Where(l => l is not null));
    }

    public string Raw { get; }
    public WorkbenchColumn Column { get; }
    public TagLocation? Location { get; }
    public string Reason { get; }
    public string Display { get; }
    public string Meaning { get; }
    public string? Group { get; }
    public Tag? Tag { get; }
    public string? Problem { get; }
    public bool HasProblem => Problem is not null;
    public int PickWeight { get; }
    public string WeightBadge { get; }
    public string Tooltip { get; }

    [ObservableProperty] private bool _isSelected;

    [RelayCommand]
    private void Remove() => _owner.RemoveChip(this);

    [RelayCommand]
    private void EditRaw() => _owner.EditChipRaw(this);

    [RelayCommand]
    private void Select() => _owner.SelectChip(this);

    /// <summary>짧은 한국어 뜻: 별칭 중 한글이 든 첫 낱말(분류 키워드는 뺀다). 없으면 설명 앞부분.</summary>
    internal static string ShortMeaning(Tag? tag)
    {
        if (tag is null) return "";
        var alias = tag.Aliases.FirstOrDefault(a => !TagGroupKeywords.All.Contains(a) && a.Any(c => c is >= '가' and <= '힣'));
        if (alias is not null) return alias;
        return tag.Description.Length <= 12 ? tag.Description : tag.Description[..12] + "…";
    }

    private static string Shorten(string s) => s.Length <= DisplayMaxLength ? s : s[..DisplayMaxLength] + "…";
}
