using DanbooruTagGen.Core.Models;
using DanbooruTagGen.Core.Workbench.Reading;
using DanbooruTagGen.Core.Workbench.Writing;

namespace DanbooruTagGen.Core.Workbench;

/// <summary>안내의 고치기 버튼이 여는 작업대 기능.</summary>
public enum VarietyFix { Neighbors, SpreadFirstCard, NewAxis, MoreForAxis }

/// <summary>다양성 안내 한 줄. <see cref="SlotIndex"/>는 <see cref="VarietyFix.MoreForAxis"/>가 열 축.</summary>
public sealed record VarietyHint(string Text, IReadOnlyList<VarietyFix> Fixes, int SlotIndex = -1);

/// <summary>다양성 점검(설계 2026-12-08). 여기는 레시피 모양만 보는 안내 — 보드 경고 줄에 늘 보인다. 저장은 막지 않는다.
/// "장면" = 켜진 묶음의 비중 &gt; 0 카드를 바탕 이름(넓히기 형제 "침대 · 2" → "침대")으로 묶은 것.
/// 기준값은 이 클래스 상수 한 곳에 둔다.</summary>
public static partial class VarietyCheck
{
    /// <summary>시험팩 장면 수 — 문장 조합이 이보다 적으면 시험팩에서도 되풀이된다.</summary>
    public const int TestPackLines = 30;
    /// <summary>한 장면이 묶음 비중의 이만큼 이상이면 쏠림.</summary>
    public const double MajorShare = 0.5;
    /// <summary>쏠림은 장면이 이만큼 이상일 때만 본다(둘이면 반반이 정상).</summary>
    public const int MinScenesForShare = 3;
    /// <summary>문장 변주 축의 문장 후보가 이 수 이하면 적다.</summary>
    public const int FewAxisSentences = 2;
    /// <summary>낱말 겹침이 이만큼 이상이면 거의 같은 문장.</summary>
    public const double SimilarAt = 0.6;
    public const int SampleLines = 1000;
    public const int MaxPairs = 5;

    public static string LabelOf(VarietyFix fix) => fix switch
    {
        VarietyFix.Neighbors => "이웃 장면 만들기",
        VarietyFix.SpreadFirstCard => "장면 넓히기",
        VarietyFix.NewAxis => "변주 축 만들기",
        VarietyFix.MoreForAxis => "이 축에 더 만들기",
        _ => fix.ToString(),
    };

    /// <summary>켜진 슬롯 어디든(고정·장면 카드·변주 축) 문장이 있나 — 문장 안내는 이런 레시피에서만.</summary>
    public static bool HasSentences(Recipe recipe) =>
        recipe.Slots.Where(s => s.IsEnabled).SelectMany(RawsOf).Any(BundleTags.IsSentence);

    public static IReadOnlyList<VarietyHint> Hints(Recipe recipe)
    {
        var hints = new List<VarietyHint>();
        var bundles = ScenesOf(recipe).Where(b => b.Scenes.Count > 0).ToList();

        if (bundles.Count > 0 && bundles.All(b => b.Scenes.Count == 1))
            hints.Add(new($"장면이 '{NameOr(bundles[0].Scenes[0].Scene, "이름 없음")}' 하나뿐입니다 — 이웃 장면으로 넓혀 보세요.", new[] { VarietyFix.Neighbors }));

        foreach (var (bundle, scenes) in bundles)
        {
            if (scenes.Count < MinScenesForShare) continue;
            var top = scenes.MaxBy(s => s.Weight);
            double share = (double)top.Weight / scenes.Sum(s => s.Weight);
            if (share < MajorShare) continue;
            hints.Add(new($"'{NameOr(top.Scene, "이름 없음")}' 장면이 묶음 '{NameOr(bundle.Label, "장면 묶음")}'에서 {Math.Round(share * 100):0}% 나옵니다 — " +
                          "넓힌 카드 수만큼 자주 나옵니다. 비중(−/+)으로 맞추세요.", Array.Empty<VarietyFix>()));
        }

        var axes = SentenceAxes(recipe);
        if (HasSentences(recipe) && axes.Count == 0)
            hints.Add(new("어느 장면에든 붙는 문장 변주가 없습니다 — 표정 · 숨 · 빛 같은 변주 축을 만들어 보세요.", new[] { VarietyFix.NewAxis }));
        foreach (var (index, axis, count) in axes)
            if (count <= FewAxisSentences)
                hints.Add(new($"'{NameOr(axis.Label, "이름 없음")}' 축의 문장이 {count}개뿐입니다 — 줄마다 거의 같은 문장이 붙습니다.",
                    new[] { VarietyFix.MoreForAxis }, index));
        return hints;
    }

    /// <summary>켜진 묶음마다 장면(바탕 이름, 처음 나온 순)과 그 비중 합. 비중 0 카드는 뺀다.</summary>
    private static List<(AlternativeSlot Bundle, List<(string Scene, int Weight)> Scenes)> ScenesOf(Recipe recipe) =>
        recipe.Slots.OfType<AlternativeSlot>().Where(b => b.IsEnabled)
            .Select(b => (b, b.Groups.Where(g => g.Weight > 0)
                .GroupBy(g => SentenceInsert.BaseLabel(g.Label).Trim())
                .Select(f => (f.Key, f.Sum(g => g.Weight))).ToList()))
            .ToList();

    /// <summary>전제 축을 뺀 켜진 변주 축 중 문장 후보가 있는 것(슬롯 번호, 축, 문장 수).</summary>
    private static List<(int Index, RandomPoolSlot Axis, int Count)> SentenceAxes(Recipe recipe)
    {
        var list = new List<(int, RandomPoolSlot, int)>();
        for (int i = 0; i < recipe.Slots.Count; i++)
            if (recipe.Slots[i] is RandomPoolSlot { IsEnabled: true } axis && axis.Label != SentenceAssembler.PremiseLabel
                && axis.Tags.Count(BundleTags.IsSentence) is var n and > 0)
                list.Add((i, axis, n));
        return list;
    }

    private static IEnumerable<string> RawsOf(Slot slot) => slot switch
    {
        FixedSlot f => f.Tags,
        AlternativeSlot a => a.Groups.SelectMany(g => g.Tags),
        RandomPoolSlot r => r.Tags,
        _ => Enumerable.Empty<string>(),
    };

    private static string NameOr(string? label, string fallback) => string.IsNullOrWhiteSpace(label) ? fallback : label.Trim();
}
