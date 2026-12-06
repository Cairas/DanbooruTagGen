using DanbooruTagGen.Core.Generation;
using DanbooruTagGen.Core.Models;

namespace DanbooruTagGen.Core.Workbench;

/// <summary>보드 위 경고 줄. 저장을 막지 않고 알리기만 한다.</summary>
public static class WorkbenchWarnings
{
    public const string GapText = "이 축이 빠진 줄이 생깁니다";

    /// <summary>켜진 고정 슬롯의 태그가 <see cref="WorkbenchRules.FixedBandWarnAbove"/>개를 넘음(고정이 커지면 행위가 묻힌다).</summary>
    public static bool FixedBandTooLarge(Recipe recipe) =>
        recipe.Slots.OfType<FixedSlot>().Where(s => s.IsEnabled).Sum(s => s.Tags.Count) > WorkbenchRules.FixedBandWarnAbove;

    /// <summary>켜진 장면 카드에 표정 태그가 있고 켜진 표정 축도 있음 — 한 줄에 표정이 쌓여 얼굴이 뭉개진다(guide.md 규칙).</summary>
    public static bool ExpressionOverlap(Recipe recipe, WorkbenchContext ctx)
    {
        bool sceneHasExpression = recipe.Slots.OfType<AlternativeSlot>().Where(s => s.IsEnabled)
            .SelectMany(s => s.Groups).Where(g => g.Weight > 0).SelectMany(g => g.Tags)
            .Any(t => AxisGroups.GroupOf(t, ctx.Lookup) == WorkbenchRules.ExpressionGroup);
        if (!sceneHasExpression) return false;
        return recipe.Slots.OfType<RandomPoolSlot>().Where(s => s.IsEnabled)
            .Any(s => AxisGroups.MajorityGroup(WildcardGenerator.ResolveCandidates(s, ctx.PoolsById), ctx.Lookup) == WorkbenchRules.ExpressionGroup);
    }

    /// <summary>시각 축(표정·시점·포즈·체위)이 0개인 줄을 만들 수 있으면 경고 문구(기존 제작 규칙: 시각 축은 매 줄 하나).</summary>
    public static string? GapWarning(RandomPoolSlot slot, string? axisGroup) =>
        axisGroup is not null && WorkbenchRules.VariationGroupsInOrder.Contains(axisGroup) && (slot.MinCount == 0 || slot.ChancePercent < 100)
            ? GapText : null;
}
