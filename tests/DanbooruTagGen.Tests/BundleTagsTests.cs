using DanbooruTagGen.Core.Generation;
using DanbooruTagGen.Core.Models;
using DanbooruTagGen.Core.Workbench;

namespace DanbooruTagGen.Tests;

public class BundleTagsTests
{
    private static AlternativeSlot Bundle(params string[][] cards)
    {
        var slot = new AlternativeSlot { Label = "장면" };
        for (int i = 0; i < cards.Length; i++)
        {
            var g = new AlternativeGroup { Label = "c" + i };
            foreach (var t in cards[i]) g.Tags.Add(t);
            slot.Groups.Add(g);
        }
        return slot;
    }

    [Fact]
    public void Of_CountsAcrossCards_SortedByCount_SkipsSentences()
    {
        var slot = Bundle(
            new[] { "(A woman kneels on a bed and smiles at the camera:1.7)", "smile", "nude" },
            new[] { "smile", "bed" },
            new[] { "(smile:1.2)", "nude" , "bed" },
            new[] { "smile" });
        var tags = BundleTags.Of(slot);
        Assert.Equal(new[] { "smile", "bed", "nude" }, tags.Select(t => t.Key));
        Assert.Equal(new[] { 0, 1, 2, 3 }, tags[0].GroupIndexes);
        Assert.Equal(new[] { 1, 2 }, tags[1].GroupIndexes);
        Assert.Equal("smile", tags[0].Raw);
    }

    [Theory]
    [InlineData("(A woman kneels on a bed and smiles:1.7)", true)]
    [InlineData("A woman with tribal tattoos sits smiling", true)]
    [InlineData("looking at another", false)]
    [InlineData("(large breasts:1.2)", false)]
    [InlineData("maid, apron", false)]
    public void IsSentence(string raw, bool expected) => Assert.Equal(expected, BundleTags.IsSentence(raw));

    [Fact]
    public void RemoveFromAll_RemovesWeightVariants_CountsCards()
    {
        var slot = Bundle(new[] { "smile", "nude" }, new[] { "bed" }, new[] { "(smile:1.2)" });
        Assert.Equal(2, BundleTags.RemoveFromAll(slot, "smile"));
        Assert.Equal(new[] { "nude" }, slot.Groups[0].Tags);
        Assert.Empty(slot.Groups[2].Tags);
        Assert.Equal(new[] { "bed" }, slot.Groups[1].Tags);
    }

    [Fact]
    public void OverlapWithCards_CountsSameAndConflicting_OnlyEnabledCards()
    {
        var recipe = new Recipe();
        var slot = Bundle(new[] { "smile", "short_hair" }, new[] { "long_hair" }, new[] { "smile" }, new[] { "smile" });
        slot.Groups[3].Weight = 0;   // 꺼진 카드는 세지 않는다
        recipe.Slots.Add(slot);
        var off = Bundle(new[] { "smile" });
        off.IsEnabled = false;       // 꺼진 묶음도
        recipe.Slots.Add(off);
        var rules = new ConflictRules(new[] { new ConflictGroup("머리 길이", new[] { "short_hair", "long_hair" }) });

        Assert.Equal(new AxisCardOverlap(2, 0), BundleTags.OverlapWithCards("smile", recipe, rules));
        Assert.Equal(new AxisCardOverlap(0, 1), BundleTags.OverlapWithCards("long_hair", recipe, rules) with { Same = 0 });
        Assert.Equal(new AxisCardOverlap(1, 1), BundleTags.OverlapWithCards("long_hair", recipe, rules));
    }

    [Fact]
    public void Overlap_IgnoresConflictsTheCardAlreadyHad()
    {
        var recipe = new Recipe();
        recipe.Slots.Add(Bundle(new[] { "short_hair", "long_hair" }, new[] { "short_hair" }, new[] { "smile" }));
        var rules = new ConflictRules(new[] { new ConflictGroup("머리 길이", new[] { "short_hair", "long_hair", "medium_hair" }) });
        var index = new CardTagIndex(recipe, rules);

        Assert.Equal(new AxisCardOverlap(0, 1), index.Overlap("medium_hair"));
        Assert.Equal(new AxisCardOverlap(1, 1), index.Overlap("(long_hair:1.2)"));
        Assert.False(index.Overlap("blush").Any);
    }
}
