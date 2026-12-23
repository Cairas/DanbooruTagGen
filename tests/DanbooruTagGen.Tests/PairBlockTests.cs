using System.Text.Json;
using DanbooruTagGen.Core.Generation;
using DanbooruTagGen.Core.Models;
using DanbooruTagGen.Core.Persistence;
using DanbooruTagGen.Core.Workbench;
using Xunit;

namespace DanbooruTagGen.Tests;

/// <summary>찾은 짝 막기(설계 2026-12-24): [어긋난 조합 찾기]에서 [같이 안 나오게]를 누른 카드 × 후보는 한 줄에 같이 나오지 않는다.</summary>
public class PairBlockTests
{
    private static Dictionary<string, Pool> NoPools() => new();

    private static AlternativeSlot Bundle() => new()
    {
        Label = "장면",
        Groups =
        {
            new AlternativeGroup { Label = "가", Tags = { "carda" }, Weight = 1 },
            new AlternativeGroup { Label = "나", Tags = { "cardb" }, Weight = 2 },
        },
    };

    private static RandomPoolSlot Axis() => new() { Label = "체위", Tags = { "optx", "opty", "optz" } };

    private static Recipe CardThenAxis() => new() { Slots = { Bundle(), Axis() } };

    private static Recipe AxisThenCard() => new() { Slots = { Axis(), Bundle() } };

    private static GenerationResult Run(Recipe recipe, int lines = 2000, int seed = 7) =>
        new WildcardGenerator().Generate(recipe, NoPools(),
            new GenerationOptions { LineCount = lines, Seed = seed, AvoidDuplicateLines = false });

    private static bool Has(string line, string tag) => line.Split(", ").Contains(tag);

    [Fact]
    public void BlockedOptionNeverFollowsItsCard()
    {
        var recipe = CardThenAxis();
        recipe.PairBlocks = new() { new PairBlock("carda", "optx") };
        var lines = Run(recipe).Lines;
        Assert.DoesNotContain(lines, l => Has(l, "carda") && Has(l, "optx"));
        Assert.Contains(lines, l => Has(l, "carda"));
        Assert.Contains(lines, l => Has(l, "cardb") && Has(l, "optx"));
    }

    [Fact]
    public void BlockedCardNeverFollowsItsOption()
    {
        var recipe = AxisThenCard();
        recipe.PairBlocks = new() { new PairBlock("carda", "optx") };
        var lines = Run(recipe).Lines;
        Assert.DoesNotContain(lines, l => Has(l, "carda") && Has(l, "optx"));
        Assert.Contains(lines, l => Has(l, "carda"));
        Assert.Contains(lines, l => Has(l, "optx"));
    }

    [Fact]
    public void BlockingKeepsTheCardAtItsNominalShare()
    {
        // 뽑는 순간 빼므로 카드 비율은 그대로(가 1 : 나 2 → 가 ⅓). 줄 전체를 다시 뽑으면 가가 줄어든다.
        var recipe = CardThenAxis();
        recipe.PairBlocks = new() { new PairBlock("carda", "optx"), new PairBlock("carda", "opty") };
        var lines = Run(recipe, lines: 6000).Lines;
        double share = lines.Count(l => Has(l, "carda")) / (double)lines.Count;
        Assert.InRange(share, 0.30, 0.37);
        Assert.All(lines.Where(l => Has(l, "carda")), l => Assert.Equal("carda, optz", l));
    }

    [Fact]
    public void BlocksMatchTextWithoutWeights()
    {
        var recipe = new Recipe
        {
            Slots =
            {
                new AlternativeSlot
                {
                    Label = "장면",
                    Groups =
                    {
                        new AlternativeGroup { Label = "가", Tags = { "(a quiet altar:1.2)", "implies:lying" }, Weight = 1 },
                        new AlternativeGroup { Label = "나", Tags = { "cardb" }, Weight = 1 },
                    },
                },
                new RandomPoolSlot { Label = "체위", Tags = { "3::(standing sex:1.1)", "opty" } },
            },
        };
        recipe.PairBlocks = new() { new PairBlock("a quiet altar", "standing sex") };
        var lines = Run(recipe).Lines;
        Assert.DoesNotContain(lines, l => l.Contains("altar") && l.Contains("standing sex"));
        Assert.Contains(lines, l => l.Contains("altar"));
        Assert.Contains(lines, l => l.Contains("standing sex"));
    }

    [Fact]
    public void KeysFromTheClashCheckBlockTheSamePair()
    {
        var recipe = new Recipe
        {
            Slots =
            {
                new AlternativeSlot
                {
                    Label = "장면",
                    Groups =
                    {
                        new AlternativeGroup { Label = "가", Tags = { "(a quiet altar:1.2)", "candles" }, Weight = 1 },
                        new AlternativeGroup { Label = "나", Tags = { "cardb" }, Weight = 1 },
                    },
                },
                new RandomPoolSlot { Label = "체위", Tags = { "2::(she lies on her back:1.1)", "opty" } },
            },
        };
        var plan = CoherenceCheck.Plan(recipe, NoPools(), new[] { 1 });
        var block = CoherenceCheck.BlockOf(plan.Scenes[0], plan.Axes[0].Options[0]);
        recipe.PairBlocks = new() { block };
        var lines = Run(recipe).Lines;
        Assert.DoesNotContain(lines, l => l.Contains("altar") && l.Contains("lies on her back"));
        Assert.Contains(lines, l => l.Contains("lies on her back"));
        Assert.Equal(CoherenceCheck.OkKey(plan.Scenes[0], plan.Axes[0].Options[0]), CoherenceCheck.KeyOf(block));
    }

    [Fact]
    public void RecipesWithoutMatchingBlocksDrawTheSameLines()
    {
        var plain = Run(CardThenAxis(), lines: 300, seed: 11).Lines;
        var empty = CardThenAxis();
        empty.PairBlocks = new();
        var unrelated = CardThenAxis();
        unrelated.PairBlocks = new() { new PairBlock("nothing here", "optx") };
        Assert.Equal(plain, Run(empty, lines: 300, seed: 11).Lines);
        Assert.Equal(plain, Run(unrelated, lines: 300, seed: 11).Lines);
    }

    [Fact]
    public void FillAfterExhaustionSkipsBlockedCombinations()
    {
        var recipe = new Recipe
        {
            Slots =
            {
                new AlternativeSlot { Label = "장면", Groups = { new() { Tags = { "carda" } }, new() { Tags = { "cardb" } } } },
                new RandomPoolSlot { Label = "체위", Tags = { "optx", "opty" } },
            },
            PairBlocks = new() { new PairBlock("carda", "optx") },
        };
        var result = new WildcardGenerator().Generate(recipe, NoPools(),
            new GenerationOptions { LineCount = 10, Seed = 3, StopWhenExhausted = true });
        Assert.Equal(3, result.Lines.Count);
        Assert.DoesNotContain(result.Lines, l => Has(l, "carda") && Has(l, "optx"));
    }

    [Fact]
    public void BlockingEveryOptionLeavesTheAxisEmptyForThatCard()
    {
        var recipe = CardThenAxis();
        recipe.PairBlocks = new() { new("carda", "optx"), new("carda", "opty"), new("carda", "optz") };
        var lines = Run(recipe, lines: 500).Lines;
        Assert.All(lines.Where(l => Has(l, "carda")), l => Assert.Equal("carda", l));
    }

    [Fact]
    public void BlocksSurviveSavingAndAreLeftOutWhenThereAreNone()
    {
        var none = JsonSerializer.Serialize(CardThenAxis(), JsonStore.Options);
        Assert.DoesNotContain("pairBlocks", none);

        var recipe = CardThenAxis();
        recipe.PairBlocks = new() { new PairBlock("carda", "optx") };
        var json = JsonSerializer.Serialize(recipe, JsonStore.Options);
        Assert.Contains("\"pairBlocks\"", json);
        var back = JsonSerializer.Deserialize<Recipe>(json, JsonStore.Options)!;
        Assert.Equal(recipe.PairBlocks, back.PairBlocks);
    }
}
