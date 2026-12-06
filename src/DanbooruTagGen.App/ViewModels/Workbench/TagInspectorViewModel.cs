using CommunityToolkit.Mvvm.Input;
using DanbooruTagGen.Core.Models;
using DanbooruTagGen.Core.Workbench;

namespace DanbooruTagGen.App.ViewModels.Workbench;

/// <summary>추천 태그 하나(누르면 고른 칩이 있는 칸에 넣는다).</summary>
public sealed partial class TagSuggestionViewModel(WorkbenchViewModel owner, ITagTarget target, Tag tag)
{
    public string Display => tag.Name.Replace('_', ' ');
    public string Meaning => ChipViewModel.ShortMeaning(tag);
    public string Tooltip => $"{tag.Name}\n{tag.Description}\n빈도 {tag.PostCount:N0} · 눌러서 '{target.TargetName}'에 넣기";

    [RelayCommand]
    private void Add() => owner.AddTags(target, new[] { tag.Name });
}

/// <summary>⑦ 오른쪽 위: 고른 칩의 정보와 옮기기·추천.</summary>
public sealed partial class TagInspectorViewModel
{
    private readonly WorkbenchViewModel _owner;

    public TagInspectorViewModel(WorkbenchViewModel owner, ChipViewModel? chip, IReadOnlyList<TagSuggestionViewModel> suggestions,
        IReadOnlyList<MoveTargetOption> fixedTargets, IReadOnlyList<MoveTargetOption> sceneTargets, IReadOnlyList<MoveTargetOption> axisTargets)
    {
        _owner = owner;
        Chip = chip;
        Suggestions = suggestions;
        FixedTargets = fixedTargets;
        SceneTargets = sceneTargets;
        AxisTargets = axisTargets;
    }

    public ChipViewModel? Chip { get; }
    public bool HasSelection => Chip is not null;
    public string Title => Chip?.Display ?? "";
    public string Raw => Chip?.Raw ?? "";
    public string Meaning => Chip?.Tag?.Description is { Length: > 0 } d ? d : Chip?.Meaning ?? "";
    public string GroupText => Chip is null ? "" : "분류: " + (Chip.Group ?? "기타") + (Chip.Tag is { } t ? $" · 빈도 {t.PostCount:N0}" : " · 사전에 없음");
    public string ColumnText => Chip?.Column switch
    {
        WorkbenchColumn.Fixed => "지금 칸: 고정",
        WorkbenchColumn.Scene => "지금 칸: 장면",
        WorkbenchColumn.Variation => "지금 칸: 변주",
        WorkbenchColumn.Excluded => "지금 칸: 제외",
        _ => "",
    };
    public string ReasonText => Chip is null ? "" : "판단 이유: " + Chip.Reason;
    public string? Problem => Chip?.Problem;

    public IReadOnlyList<TagSuggestionViewModel> Suggestions { get; }
    public string SuggestionHeader => Chip?.Group is { } g ? $"같은 분류({g})의 다른 태그" : "분류를 몰라 추천이 없습니다";

    public IReadOnlyList<MoveTargetOption> FixedTargets { get; }
    public IReadOnlyList<MoveTargetOption> SceneTargets { get; }
    public IReadOnlyList<MoveTargetOption> AxisTargets { get; }

    [RelayCommand]
    private void MoveTo(MoveTargetOption? option)
    {
        if (Chip is not null && option is not null) _owner.MoveChip(Chip, option.Target);
    }

    [RelayCommand]
    private void MoveToExcluded()
    {
        if (Chip is not null) _owner.MoveChip(Chip, _owner.Excluded);
    }

    [RelayCommand]
    private void EditRaw()
    {
        if (Chip is not null) _owner.EditChipRaw(Chip);
    }
}
