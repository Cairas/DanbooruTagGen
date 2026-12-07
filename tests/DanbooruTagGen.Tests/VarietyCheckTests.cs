using DanbooruTagGen.Core.Models;
using DanbooruTagGen.Core.Generation;
using DanbooruTagGen.Core.Workbench;
using DanbooruTagGen.Core.Workbench.Reading;

namespace DanbooruTagGen.Tests;

public class VarietyCheckTests
{
    private const string Bed = "A woman kneels on the bed, looking up at the dragon with wide eyes";
    private const string Cave = "She stands at the cave entrance at dawn, wind in her hair";

    private static AlternativeGroup Card(string label, int weight = 1, params string[] tags)
    {
        var g = new AlternativeGroup { Label = label, Weight = weight };
        foreach (var t in tags) g.Tags.Add(t);
        return g;
    }

    private static AlternativeSlot Bundle(string label, params AlternativeGroup[] cards)
    {
        var s = new AlternativeSlot { Label = label };
        foreach (var c in cards) s.Groups.Add(c);
        return s;
    }

    private static RandomPoolSlot Axis(string label, params string[] tags)
    {
        var s = new RandomPoolSlot { Label = label, MinCount = 1, MaxCount = 1, ChancePercent = 100 };
        foreach (var t in tags) s.Tags.Add(t);
        return s;
    }

    private static Recipe RecipeOf(params Slot[] slots)
    {
        var r = new Recipe { Id = "variety-test", Name = "test" };
        r.Slots.AddRange(slots);
        return r;
    }

    [Fact]
    public void OneScene_SuggestsNeighbors()
    {
        var hints = VarietyCheck.Hints(RecipeOf(Bundle("장면", Card("침대", 1, "1girl"), Card("침대 · 2", 1, "1girl"))));
        var one = Assert.Single(hints);
        Assert.Equal(new[] { VarietyFix.Neighbors }, one.Fixes);
        Assert.Contains("'침대' 하나뿐", one.Text);
    }

    [Fact]
    public void SpreadSiblings_CountAsOneScene_ForShare()
    {
        var hints = VarietyCheck.Hints(RecipeOf(Bundle("장면",
            Card("침대", 1, "a"), Card("침대 · 2", 1, "a"), Card("침대 · 3", 1, "a"), Card("소파", 1, "b"), Card("동굴", 1, "c"))));
        var share = Assert.Single(hints);
        Assert.Contains("'침대'", share.Text);
        Assert.Contains("60%", share.Text);
        Assert.Empty(share.Fixes);
    }

    [Fact]
    public void TwoScenes_NoShareHint() =>
        Assert.Empty(VarietyCheck.Hints(RecipeOf(Bundle("장면", Card("침대", 9, "a"), Card("소파", 1, "b")))));

    [Fact]
    public void OffCardsAndBundles_Ignored()
    {
        var off = Bundle("꺼진 묶음", Card("숲", 1, "x"), Card("강", 1, "y"));
        off.IsEnabled = false;
        // 비중 0인 "소파"와 꺼진 묶음은 장면으로 세지 않는다 → 장면은 '침대' 하나
        var hints = VarietyCheck.Hints(RecipeOf(Bundle("장면", Card("침대", 1, "a"), Card("소파", 0, "b")), off));
        Assert.Contains(hints, h => h.Fixes.SequenceEqual(new[] { VarietyFix.Neighbors }) && h.Text.Contains("'침대'"));
    }

    [Fact]
    public void SentenceConcept_WithoutSentenceAxis_SuggestsNewAxis()
    {
        var scenes = Bundle("장면", Card("침대", 1, $"({Bed}:1.7)"), Card("동굴", 1, $"({Cave}:1.7)"));
        Assert.Contains(VarietyCheck.Hints(RecipeOf(scenes)), h => h.Fixes.SequenceEqual(new[] { VarietyFix.NewAxis }));

        var premise = Axis(SentenceAssembler.PremiseLabel, "(A woman who married a dragon lives in its mountain cave:1.3)");
        Assert.Contains(VarietyCheck.Hints(RecipeOf(premise, scenes)), h => h.Fixes.SequenceEqual(new[] { VarietyFix.NewAxis }));
    }

    [Fact]
    public void TagOnlyRecipe_NoSentenceHints()
    {
        var hints = VarietyCheck.Hints(RecipeOf(Bundle("장면", Card("침대", 1, "bed"), Card("동굴", 1, "cave")), Axis("표정", "smile")));
        Assert.DoesNotContain(hints, h => h.Fixes.Contains(VarietyFix.NewAxis) || h.Fixes.Contains(VarietyFix.MoreForAxis));
        Assert.False(VarietyCheck.HasSentences(RecipeOf(Bundle("장면", Card("침대", 1, "bed")))));
    }

    [Fact]
    public void FewSentenceAxis_SuggestsMore()
    {
        var scenes = Bundle("장면", Card("침대", 1, $"({Bed}:1.7)"), Card("동굴", 1, $"({Cave}:1.7)"));
        var breath = Axis("숨결", "(her breath comes out in slow white clouds in the cold air:1.3)", "(she breathes hard with her lips slightly parted and flushed:1.3)");
        var offAxis = Axis("꺼진 축", "(a single candle flickers beside her on the stone floor:1.3)");
        offAxis.IsEnabled = false;
        var hints = VarietyCheck.Hints(RecipeOf(scenes, breath, offAxis));
        var more = Assert.Single(hints, h => h.Fixes.Contains(VarietyFix.MoreForAxis));
        Assert.Equal(1, more.SlotIndex);
        Assert.Contains("'숨결'", more.Text);
        Assert.Contains("2개", more.Text);
        Assert.DoesNotContain(hints, h => h.Fixes.Contains(VarietyFix.NewAxis));
    }

    // ───── 실측 보고서 ─────

    private static readonly IReadOnlyDictionary<string, Pool> NoPools = new Dictionary<string, Pool>();

    private static VarietyReport Measure(Recipe recipe) =>
        VarietyCheck.Measure(recipe, NoPools, new GenerationOptions { Seed = 7 }, null, null);

    [Fact]
    public void Overlap_NearSameSentence()
    {
        Assert.True(VarietyCheck.Overlap(Bed, Bed.Replace("wide eyes", "teary eyes")) >= VarietyCheck.SimilarAt);
        Assert.True(VarietyCheck.Overlap(Bed, Cave) < 0.2);
    }

    [Fact]
    public void SimilarPairs_SkipsSiblings()
    {
        var near = Bed.Replace("wide eyes", "teary eyes");
        var siblingsOnly = RecipeOf(Bundle("장면", Card("침대", 1, $"({Bed}:1.7)"), Card("침대 · 2", 1, $"({near}:1.7)"), Card("동굴", 1, $"({Cave}:1.7)")));
        Assert.Empty(VarietyCheck.SimilarPairs(siblingsOnly));

        var otherScene = RecipeOf(Bundle("장면", Card("침대", 1, $"({Bed}:1.7)"), Card("소파", 1, $"({near}:1.7)"), Card("동굴", 1, $"({Cave}:1.7)")));
        var pair = Assert.Single(VarietyCheck.SimilarPairs(otherScene));
        Assert.Contains("침대", pair.WhereA + pair.WhereB);
        Assert.Contains("소파", pair.WhereA + pair.WhereB);
        Assert.DoesNotContain(":1.7", pair.TextA + pair.TextB);
    }

    [Fact]
    public void Measure_SceneShares()
    {
        var report = Measure(RecipeOf(Bundle("장면", Card("침대", 1, "bed"), Card("침대 · 2", 1, "bed, pillow"), Card("동굴", 2, "cave"))));
        Assert.Equal(VarietyCheck.SampleLines, report.Lines);
        Assert.Equal(new[] { "침대", "동굴" }.OrderBy(x => x), report.Scenes.Select(s => s.Scene).OrderBy(x => x));   // 형제는 한 줄
        Assert.All(report.Scenes, s => Assert.InRange(s.Percent, 40, 60));
        Assert.All(report.Scenes, s => Assert.Equal("장면", s.Bundle));
    }

    [Fact]
    public void Measure_FewSentenceCombos_GivesHint()
    {
        var report = Measure(RecipeOf(Bundle("장면", Card("침대", 1, $"({Bed}:1.7)")),
            Axis("숨결", "(her breath comes out in slow white clouds in the cold air:1.3)", "(she breathes hard with her lips slightly parted and flushed:1.3)")));
        Assert.True(report.HasSentences);
        Assert.InRange(report.SentenceCombos, 1.5, 2.5);
        Assert.NotNull(report.ComboHint);
        Assert.Equal(new[] { VarietyFix.SpreadFirstCard, VarietyFix.NewAxis }, report.ComboHint!.Fixes);
        Assert.Contains("30줄", report.ComboHint.Text);
    }

    [Fact]
    public void Measure_ManyCombos_NoHint()
    {
        var places = new[] { "cave", "river", "forest", "tower", "beach", "cliff", "garden", "temple", "market", "library" };
        var actions = new[] { "sleeps", "reads", "dances", "sings" };
        var cards = places.SelectMany(p => actions.Select(a => Card($"{p} {a}", 1, $"(The woman {a} quietly alone near the old {p} under the evening sky:1.7)"))).ToArray();
        var report = Measure(RecipeOf(Bundle("장면", cards)));
        Assert.True(report.SentenceCombos >= VarietyCheck.TestPackLines);
        Assert.Null(report.ComboHint);
    }

    [Fact]
    public void Measure_TagOnly_NoSentenceStats()
    {
        var report = Measure(RecipeOf(Bundle("장면", Card("침대", 1, "bed"), Card("동굴", 1, "cave"))));
        Assert.False(report.HasSentences);
        Assert.Null(report.ComboHint);
        Assert.Empty(report.Similar);
    }

    // 사용자: 설명은 말로 — 태그 이름이나 가중치 문법을 보이지 않는다
    [Fact]
    public void HintTexts_NoTagSyntax()
    {
        var recipe = RecipeOf(Bundle("장면", Card("침대", 1, $"({Bed}:1.7)"), Card("침대 · 2", 1, $"({Bed}:1.7)")),
            Axis("숨결", "(her breath comes out in slow white clouds in the cold air:1.3)"));
        var texts = VarietyCheck.Hints(recipe).Select(h => h.Text)
            .Concat(Enum.GetValues<VarietyFix>().Select(VarietyCheck.LabelOf)).ToList();
        Assert.NotEmpty(texts);
        Assert.All(texts, t => { Assert.DoesNotContain("_", t); Assert.DoesNotContain("::", t); });
    }
}
