using DanbooruTagGen.Core.Characters;

namespace DanbooruTagGen.Tests.Characters;

public class TraitPickerTests
{
    private static CharacterEntry Entry(params (string Tag, double? Share)[] tags) =>
        new("x", "", 1, PersonSex.Female, tags.Select(t => new CharacterTrait(t.Tag, t.Share)).ToList());

    private static string? Slot(string tag) => FakeCharacters.Data.SlotOf(tag);

    private static string On(TraitPick pick) => string.Join(" ", pick.Traits.Where(t => t.On).Select(t => t.Tag));

    [Fact]
    public void Makima_KeepsTheSpecificBraid_AndNothingLewd()
    {
        var pick = TraitPicker.Pick(FakeCharacters.Data.Find("makima_(chainsaw_man)")!, Slot, PersonSex.Female);
        Assert.Equal("red_hair long_hair sidelocks braided_ponytail yellow_eyes ringed_eyes white_shirt", On(pick));
        Assert.DoesNotContain(pick.Traits, t => t.Tag is "nipples" or "penis" or "braid" or "school_uniform");
        Assert.Contains(pick.Traits, t => t is { Tag: "medium_hair", On: false });   // 바꿀 수 있게 보인다
        Assert.Empty(pick.Unsure);
    }

    [Fact]
    public void CloseValues_AreUnsure()
    {
        var pick = TraitPicker.Pick(FakeCharacters.Data.Find("bulma")!, Slot, PersonSex.Female);
        Assert.Equal([TraitKind.HairLength], pick.Unsure);
        Assert.Contains("short_hair", On(pick));
        Assert.DoesNotContain("long_hair", On(pick));
    }

    [Fact]
    public void SecondSource_TwoInOneKind_IsUnsure()
    {
        var pick = TraitPicker.Pick(FakeCharacters.Data.Find("gwen_(league_of_legends)")!, Slot, PersonSex.Female);
        Assert.Equal([TraitKind.EyeColor], pick.Unsure);
        Assert.Equal("blue_hair long_hair green_eyes", On(pick));
    }

    [Fact]
    public void TwoColors_StayTogether_WhenMarked()
    {
        Assert.Equal("white_hair black_hair red_eyes blue_eyes heterochromia",
            On(TraitPicker.Pick(Entry(("white_hair", .6), ("black_hair", .5), ("multicolored_hair", .5), ("red_eyes", .6), ("blue_eyes", .55), ("heterochromia", .6)), Slot, PersonSex.Female)));
        Assert.Equal("very_long_hair", On(TraitPicker.Pick(Entry(("long_hair", .87), ("very_long_hair", .56)), Slot, PersonSex.Female)));
        Assert.Equal("long_hair", On(TraitPicker.Pick(Entry(("long_hair", .87), ("very_long_hair", .3)), Slot, PersonSex.Female)));
    }

    [Fact]
    public void BreastSize_OnlyForWomen_TopOne()
    {
        var entry = Entry(("large_breasts", .22), ("medium_breasts", .19), ("flat_chest", .5), ("muscular", .5));
        Assert.Equal("muscular large_breasts", On(TraitPicker.Pick(entry, Slot, PersonSex.Female)));
        Assert.Equal("muscular", On(TraitPicker.Pick(entry, Slot, PersonSex.Male)));
    }

    [Fact]
    public void Words_AreReadable()
    {
        Assert.Equal("a mole under her eye", TraitWords.English("mole_under_eye", PersonSex.Female, FakeCharacters.Data.PhraseOf));
        Assert.Equal("long sidelocks framing his face", TraitWords.English("sidelocks", PersonSex.Male));
        Assert.Equal("red hair", TraitWords.English("red_hair", PersonSex.Female, FakeCharacters.Data.PhraseOf));
    }
}
