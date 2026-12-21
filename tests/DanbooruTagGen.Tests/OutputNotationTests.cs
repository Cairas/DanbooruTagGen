using DanbooruTagGen.Core.Generation;
using DanbooruTagGen.Core.Models;
using DanbooruTagGen.Core.Tags;

namespace DanbooruTagGen.Tests;

/// <summary>출력 줄의 표기: 점수 태그는 밑줄을 남기고, Anima용이면 작가 이름 앞에 @를 붙인다.</summary>
public class OutputNotationTests
{
    private static readonly TagDatabase Tags = TagDatabase.FromTags(new[]
    {
        new Tag("long_hair", TagCategory.General, 100, []),
        new Tag("big_chungus", TagCategory.Artist, 100, []),
        new Tag("kouji_(campus_life)", TagCategory.Artist, 100, []),
        new Tag("some_hero", TagCategory.Character, 100, []),
    });

    private static string Line(GenerationOptions options, params string[] tags)
    {
        var recipe = new Recipe { Slots = { new FixedSlot { Label = "f" } } };
        foreach (var t in tags) ((FixedSlot)recipe.Slots[0]).Tags.Add(t);
        options.LineCount = 1;
        options.Seed = 1;
        options.DedupeWithinLine = false;
        return new WildcardGenerator().Generate(recipe, new Dictionary<string, Pool>(), options, tagInfo: Tags).Lines.Single();
    }

    [Theory]
    [InlineData("score_7", "score_7")]
    [InlineData("score_9, score_8_up, long_hair", "score_9, score_8_up, long hair")]
    [InlineData("(score_7:1.2)", "(score_7:1.2)")]
    [InlineData("SCORE_7", "SCORE_7")]
    [InlineData("score_board", "score board")]
    [InlineData("high_score_7x", "high score 7x")]
    [InlineData("score_7_eleven", "score 7 eleven")]
    [InlineData("@_@", "@_@")]
    public void ScoreTags_KeepTheirUnderscore(string tag, string expected) =>
        Assert.Equal(expected, Line(new GenerationOptions(), tag));

    [Theory]
    [InlineData("big_chungus", "@big chungus")]
    [InlineData("(big_chungus:1.2)", "(@big chungus:1.2)")]
    [InlineData("Big Chungus", "@Big Chungus")]
    [InlineData("long_hair, big_chungus", "long hair, @big chungus")]
    [InlineData("kouji_(campus_life)", @"@kouji \(campus life\)")]
    [InlineData("@big_chungus", "@big chungus")]
    [InlineData("some_hero", "some hero")]
    [InlineData("long_hair", "long hair")]
    [InlineData("(painted by big_chungus, softly lit:1.1)", "(painted by big chungus, softly lit:1.1)")]
    public void ArtistNames_GetTheAtMark_WhenAsked(string tag, string expected) =>
        Assert.Equal(expected, Line(new GenerationOptions { MarkArtists = true }, tag));

    [Fact]
    public void ArtistNames_StayAsWritten_ByDefault() =>
        Assert.Equal("big chungus", Line(new GenerationOptions(), "big_chungus"));

    [Fact]
    public void MarkingArtists_WorksWithoutUnderscoreConversion_AndNeedsTheDictionary()
    {
        Assert.Equal("@big_chungus", Line(new GenerationOptions { MarkArtists = true, UnderscoreToSpace = false }, "big_chungus"));
        var recipe = new Recipe { Slots = { new FixedSlot { Tags = { "big_chungus" } } } };
        var noDictionary = new WildcardGenerator().Generate(recipe, new Dictionary<string, Pool>(), new GenerationOptions { LineCount = 1, MarkArtists = true });
        Assert.Equal("big chungus", noDictionary.Lines.Single());
    }

    [Fact]
    public void Marking_DoesNotChangeWhichLinesAreDrawn()
    {
        var recipe = new Recipe { Slots = { new RandomPoolSlot { Tags = { "big_chungus", "long_hair", "some_hero" }, MinCount = 1, MaxCount = 2 } } };
        GenerationResult Run(bool mark) => new WildcardGenerator().Generate(recipe, new Dictionary<string, Pool>(),
            new GenerationOptions { LineCount = 6, Seed = 7, MarkArtists = mark }, tagInfo: Tags);
        Assert.Equal(Run(false).LineKeys, Run(true).LineKeys);
        Assert.Equal(Run(false).Lines, Run(true).Lines.Select(l => l.Replace("@", "")));
    }
}
