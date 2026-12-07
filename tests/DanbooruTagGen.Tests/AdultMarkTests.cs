using DanbooruTagGen.Core.Models;
using Xunit;

namespace DanbooruTagGen.Tests;

public class AdultMarkTests
{
    [Theory]
    [InlineData("🔞 촉수", true)]
    [InlineData(" 🔞촉수", true)]
    [InlineData("촉수 🔞", false)]
    [InlineData("", false)]
    public void HasMark(string name, bool expected) => Assert.Equal(expected, AdultMark.HasMark(name));

    [Theory]
    [InlineData("촉수", "🔞 촉수")]
    [InlineData("🔞 촉수", "🔞 촉수")]
    [InlineData("  촉수 ", "🔞 촉수")]
    public void Add(string name, string expected) => Assert.Equal(expected, AdultMark.Add(name));

    [Theory]
    [InlineData("🔞 촉수", "촉수")]
    [InlineData("🔞촉수", "촉수")]
    [InlineData("촉수", "촉수")]
    [InlineData("🔞", "")]
    [InlineData("🔞🔞 촉수", "🔞 촉수")]
    public void Remove(string name, string expected) => Assert.Equal(expected, AdultMark.Remove(name));

    private static readonly FakeTagLookup Lookup = new FakeTagLookup().AddNsfw("sex").Add("smile", 100);

    [Fact]
    public void IsAdult_ByName()
    {
        var recipe = new Recipe { Name = "🔞 x" };
        Assert.True(AdultMark.IsAdult(recipe, null, []));
    }

    [Fact]
    public void IsAdult_ByCardTag()
    {
        var bundle = new AlternativeSlot();
        bundle.Groups.Add(new AlternativeGroup { Label = "a", Tags = { "smile" } });
        bundle.Groups.Add(new AlternativeGroup { Label = "b", Tags = { "sex" } });
        var recipe = new Recipe { Name = "x", Slots = { bundle } };
        Assert.True(AdultMark.IsAdult(recipe, Lookup, []));
    }

    [Fact]
    public void IsAdult_ByExtraPool()
    {
        var plain = new Pool { Id = "p1", Candidates = { "smile" } };
        var adult = new Pool { Id = "p2", Candidates = { "sex" } };
        var slot = new RandomPoolSlot { PoolId = "p1", ExtraPoolIds = { "p2" } };
        var recipe = new Recipe { Name = "x", Slots = { slot } };
        Assert.True(AdultMark.IsAdult(recipe, Lookup, [plain, adult]));
        Assert.False(AdultMark.IsAdult(recipe, Lookup, [plain]));
    }

    [Fact]
    public void IsAdult_DisabledSlotCounts()
    {
        var recipe = new Recipe { Name = "x", Slots = { new FixedSlot { IsEnabled = false, Tags = { "sex" } } } };
        Assert.True(AdultMark.IsAdult(recipe, Lookup, []));
    }

    [Fact]
    public void IsAdult_SentenceOnlyNoMark()
    {
        var recipe = new Recipe { Name = "x", Slots = { new FixedSlot { Tags = { "she slowly opens her eyes in the warm morning light" } } } };
        Assert.False(AdultMark.IsAdult(recipe, Lookup, []));
    }
}
