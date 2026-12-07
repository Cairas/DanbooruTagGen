using CommunityToolkit.Mvvm.Input;
using DanbooruTagGen.Core.Workbench;

namespace DanbooruTagGen.App.ViewModels.Workbench;

/// <summary>다양성 점검(설계 2026-12-08): 보드 경고 줄의 고치기 버튼과 [다양성 점검] 보고서 창. 판정과 글은 Core <see cref="VarietyCheck"/>.</summary>
public sealed partial class WorkbenchViewModel
{
    /// <summary>안내의 고치기 버튼들. 누르면 가이드와 같은 기능을 연다.</summary>
    internal IReadOnlyList<FixButtonViewModel> FixButtons(VarietyHint hint) =>
        hint.Fixes.Select(fix => new FixButtonViewModel(VarietyCheck.LabelOf(fix), new AsyncRelayCommand(() => RunVarietyFix(fix, hint.SlotIndex)))).ToList();

    /// <summary>고치기 버튼 하나. 분석 중이면 상태 줄에 까닭만(가이드와 같은 규칙).</summary>
    internal Task RunVarietyFix(VarietyFix fix, int slotIndex) => fix switch
    {
        VarietyFix.Neighbors => RunGuideAction(GuideAction.WriteNeighbors),
        VarietyFix.SpreadFirstCard => RunGuideAction(GuideAction.SpreadFirstCard),
        VarietyFix.NewAxis => RunGuideAction(GuideAction.WriteAxis),
        VarietyFix.MoreForAxis => WriteSentencesForAxis(slotIndex),
        _ => Task.CompletedTask,
    };
}
