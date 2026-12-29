using DanbooruTagGen.Core.Generation;
using DanbooruTagGen.Core.Models;
using DanbooruTagGen.Core.Workbench.Reading;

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
        return sceneHasExpression && HasExpressionAxis(recipe, ctx);
    }

    /// <summary>켜진 표정 축이 있다 — 표정은 거기서 고르니 장면 문장에는 쓰지 않게 한다(사용자 결정 2026-12-06 "줄마다 다양하게"와 같은 뜻).</summary>
    public static bool HasExpressionAxis(Recipe recipe, WorkbenchContext ctx) =>
        recipe.Slots.OfType<RandomPoolSlot>().Where(s => s.IsEnabled)
            .Any(s => AxisGroups.MajorityGroup(WildcardGenerator.ResolveCandidates(s, ctx.PoolsById), ctx.Lookup) == WorkbenchRules.ExpressionGroup);

    /// <summary>켜진 변주 축이 맡은 시각 칸(표정·시점·포즈·체위). 장면 문장에는 그 칸의 내용을 쓰지 않게 한다.
    /// 포즈·체위 축은 그림을 넣어도 저절로 생기지 않는다 — 켜져 있으면 사람이 만든 것이다.
    /// <paramref name="except"/>: 지금 문장을 쓰는 축(<see cref="Writing.ConceptBase.AxesBeingWritten"/>) — 그 축 자신이 맡은 칸은 빼야 한다(설계 2026-12-29 AG).</summary>
    public static Elsewhere VisualElsewhere(Recipe recipe, WorkbenchContext ctx, IReadOnlyCollection<RandomPoolSlot>? except = null)
    {
        var result = Elsewhere.None;
        foreach (var slot in recipe.Slots.OfType<RandomPoolSlot>().Where(s => s.IsEnabled && (except is null || !except.Any(e => ReferenceEquals(e, s)))))
            result |= AxisGroups.MajorityGroup(WildcardGenerator.ResolveCandidates(slot, ctx.PoolsById), ctx.Lookup) switch
            {
                "표정" => Elsewhere.Expression,
                "시점" => Elsewhere.Viewpoint,
                "포즈" => Elsewhere.Pose,
                "체위" => Elsewhere.Position,
                _ => Elsewhere.None,
            };
        return result;
    }

    /// <summary>장면 문장이 쓰지 않을 칸: 켜진 시각 축(<see cref="VisualElsewhere"/>)과 빼기로 고른 옷 · 부가 요소(<see cref="ConceptParts"/>, 설계 2026-12-28 Q).</summary>
    public static Elsewhere SentenceElsewhere(Recipe recipe, WorkbenchMeta meta, WorkbenchContext ctx) =>
        SentenceElsewhere(recipe, ConceptParts.For(recipe, meta, ctx), ctx);

    /// <inheritdoc cref="SentenceElsewhere(Recipe, WorkbenchMeta, WorkbenchContext)"/>
    /// <param name="parts">이미 잡아 둔 옷 · 부가 요소(<see cref="ConceptParts.For"/> — 짐작은 그림을 다 훑는다).</param>
    /// <param name="except">지금 문장을 쓰는 축(<see cref="VisualElsewhere"/>).</param>
    public static Elsewhere SentenceElsewhere(Recipe recipe, ConceptParts parts, WorkbenchContext ctx, IReadOnlyCollection<RandomPoolSlot>? except = null) =>
        VisualElsewhere(recipe, ctx, except) | parts.Elsewhere;

    /// <summary>시각 축(표정·시점·포즈·체위)이 0개인 줄을 만들 수 있으면 경고 문구(기존 제작 규칙: 시각 축은 매 줄 하나).</summary>
    public static string? GapWarning(RandomPoolSlot slot, string? axisGroup) =>
        axisGroup is not null && WorkbenchRules.VisualAxisGroups.Contains(axisGroup) && (slot.MinCount == 0 || slot.ChancePercent < 100)
            ? GapText : null;
}
