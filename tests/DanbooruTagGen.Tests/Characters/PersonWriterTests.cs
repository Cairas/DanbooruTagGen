using System.Text.Json;
using DanbooruTagGen.Core.Characters;
using DanbooruTagGen.Core.Generation;
using DanbooruTagGen.Core.Workbench.Reading;
using DanbooruTagGen.Tests.Reading;

namespace DanbooruTagGen.Tests.Characters;

public class PersonWriterTests
{
    private static readonly PersonSpec Makima = new("a woman",
    [
        new(TraitKind.HairColor, "red hair"), new(TraitKind.HairLength, "long hair"), new(TraitKind.HairStyle, "a braided ponytail"),
        new(TraitKind.EyeColor, "yellow eyes"), new(TraitKind.EyeShape, "ringed eyes"), new(TraitKind.Body, "large breasts"),
    ], PersonSex.Female);

    private const string Good = "a woman with long crimson hair woven into a braided ponytail, ringed golden eyes and a full bust";

    [Theory]
    [InlineData(Good)]
    [InlineData("a woman whose long hair of deep red falls in a braided ponytail, her ringed eyes a piercing yellow, with large breasts")]
    [InlineData("a woman with a long, red braided ponytail, striking amber eyes with ringed irises, and large breasts under pale light")]
    public void GoodSentences_Pass(string text) => Assert.Empty(PersonCheck.Problems(Makima, text));

    [Theory]
    [InlineData("a woman with long red hair in a braided ponytail and ringed yellow eyes", "\"large breasts\" is missing")]
    [InlineData("a woman with long red hair in a braided ponytail, ringed green eyes and large breasts", "\"green\" eyes was not given")]
    [InlineData("a woman with long black hair in a braided ponytail, ringed yellow eyes and large breasts", "\"black\" hair was not given")]
    [InlineData("a woman with long red hair in a braided ponytail, ringed yellow eyes, large breasts and Japanese features", "\"japanese\" was not given")]
    [InlineData("a woman with long red hair in a braided ponytail, ringed yellow eyes, large breasts and a small scar", "\"scar\" was not given")]
    [InlineData("a woman with long red hair in a braided ponytail, ringed yellow eyes like polished amber and large breasts", "do not compare with \"like ...\" or \"as if\"")]
    [InlineData("Long red hair in a braided ponytail, ringed yellow eyes and large breasts", "it must begin with \"a woman\"")]
    public void BadSentences_SayWhy(string text, string problem) => Assert.Contains(problem, PersonCheck.Problems(Makima, text));

    [Fact]
    public void ColorsOfOtherThings_AreNotHairOrEyes()
    {
        var knight = new PersonSpec("a Russian female knight", [new(TraitKind.HairColor, "platinum blonde hair"), new(TraitKind.EyeColor, "icy pale blue eyes"), new(TraitKind.Outfit, "black leather armor")], PersonSex.Female);
        Assert.Empty(PersonCheck.Problems(knight, "a Russian female knight in black leather armor with platinum blonde hair and icy blue eyes"));
        var twoColors = new PersonSpec("a woman", [new(TraitKind.HairColor, "black hair"), new(TraitKind.HairColor, "white hair")], PersonSex.Female);
        Assert.Empty(PersonCheck.Problems(twoColors, "a woman with black and white hair"));
    }

    [Fact]
    public void Plain_IsReadable_AndPassesItsOwnCheck()
    {
        Assert.Equal("a woman with long red hair, a braided ponytail, yellow eyes, ringed eyes and large breasts", Makima.Plain());
        Assert.Empty(PersonCheck.Problems(Makima, Makima.Plain()));
        foreach (var sex in new[] { PersonSex.Female, PersonSex.Male })
        {
            var kinds = MixValues.Kinds.Where(k => k != TraitKind.Ethnicity).Select(k => new MixKind(k, MixValues.For(k, sex))).ToList();
            foreach (var mix in PersonMixer.Mix(kinds, 60, new Random(5)))
            {
                var spec = new PersonSpec(PersonSpec.MakeHead(sex, "Korean", "knight"), mix.Values.Select(v => new PersonTrait(v.Key, v.Value.En)).ToList(), sex);
                Assert.Empty(PersonCheck.Problems(spec, spec.Plain()));
                Assert.NotNull(PersonGuard.Repair(spec.Plain(), out _));
                Assert.Single(TagKey.Split("3::some name \\(series\\), " + spec.Plain()));   // 생성 때 쪼개지지 않는다
            }
        }
    }

    [Theory]
    [InlineData(PersonSex.Female, null, null, "a woman")]
    [InlineData(PersonSex.Male, "Arab", "", "an Arab man")]
    [InlineData(PersonSex.Female, "Russian", "a knight", "a Russian female knight")]
    [InlineData(PersonSex.Female, "Asian", "female knight", "an Asian female knight")]
    [InlineData(PersonSex.Female, null, "elven witch", "an elven witch")]
    public void Heads(PersonSex sex, string? ethnicity, string? role, string head) => Assert.Equal(head, PersonSpec.MakeHead(sex, ethnicity, role));

    [Fact]
    public void UserWords_ReplaceTheSameKind()
    {
        PersonTrait[] data = [new(TraitKind.HairColor, "blue hair"), new(TraitKind.HairLength, "short hair"), new(TraitKind.EyeColor, "blue eyes"), new(TraitKind.Body, "large breasts")];
        var spec = PersonSpecs.Build(PersonSex.Female, null, data, ["asian", "long black hair"]);
        Assert.Equal("an Asian woman", spec.Head);
        Assert.Equal(["blue eyes", "large breasts", "long black hair"], spec.Traits.Select(t => t.En));
        Assert.Equal("a Middle Eastern woman", PersonSpecs.Build(PersonSex.Female, null, [], ["middle eastern woman"]).Head);
        Assert.Equal("a woman", PersonSpecs.Build(PersonSex.Female, null, [], ["asian woman in a red dress"]).Head);   // 한 덩어리 말은 쪼개지 않는다
        Assert.Equal(["green hair", "teal eyes"], PersonSpecs.Build(PersonSex.Female, null, [new(TraitKind.HairColor, "green"), new(TraitKind.EyeColor, "teal")], []).Traits.Select(t => t.En));
        Assert.Equal("a Russian female knight", PersonSpecs.Build(PersonSex.Female, "female knight", [new(TraitKind.Ethnicity, "Russian")], []).Head);
    }

    /// <summary>모델에게 맡기지 않는 가슴 크기를 뺀 답.</summary>
    private const string GoodAnswer = "a woman with long crimson hair woven into a braided ponytail and ringed golden eyes";

    private static string Answer(params string[] en) =>
        JsonSerializer.Serialize(en.Select((e, i) => (Key: $"p{i + 1}", e)).ToDictionary(p => p.Key, p => new { en = p.e, ko = "붉은 머리 여자" }));

    [Fact]
    public async Task Writes_RetriesOnlyTheWrongOnes_ThenFallsBackToPlain()
    {
        const string bad = "a woman with blue hair";
        var chat = new ScriptedChat(ScriptedChat.Ok(Answer(GoodAnswer + ".", bad, bad)), ScriptedChat.Ok(Answer(GoodAnswer, bad)), ScriptedChat.Ok(Answer(bad)));
        var texts = await new PersonWriter(chat).WriteAsync([Makima, Makima, Makima], false, default);
        Assert.Equal([false, false, true], texts.Select(t => t.Plain));
        Assert.Equal(GoodAnswer + ", with large breasts", texts[0].En);
        Assert.EndsWith("큰 가슴", texts[0].Ko);
        Assert.DoesNotContain("breasts", chat.Asks[0].User);
        Assert.Contains("long red hair;", chat.Asks[0].User);
        Assert.Equal(Makima.Plain(), texts[2].En);
        Assert.Equal(3, chat.Asks.Count);
        Assert.Contains("was wrong", chat.Asks[1].User);
        Assert.DoesNotContain("p3", chat.Asks[1].User);
    }

    [Fact]
    public async Task ShortAnswer_IsAskedAgain_ButKept()
    {
        var chat = new ScriptedChat(ScriptedChat.Ok(Answer(GoodAnswer)));   // 14낱말 — 여섯 특징이면 길게는 50낱말쯤
        var text = Assert.Single(await new PersonWriter(chat).WriteAsync([Makima], true, default));
        Assert.Equal((GoodAnswer + ", with large breasts", false, 3), (text.En, text.Plain, chat.Asks.Count));
        Assert.Contains("too short", chat.Asks[1].User);
        var normal = new ScriptedChat(ScriptedChat.Ok(Answer(GoodAnswer)));
        await new PersonWriter(normal).WriteAsync([Makima], false, default);
        Assert.Single(normal.Asks);
    }

    [Fact]
    public async Task Comparison_IsAskedAgain_ButBetterThanPlain()
    {
        var text = Assert.Single(await new PersonWriter(new ScriptedChat(ScriptedChat.Ok(Answer(GoodAnswer + " like embers")))).WriteAsync([Makima], false, default));
        Assert.Equal((GoodAnswer + " like embers, with large breasts", false), (text.En, text.Plain));
    }

    [Fact]
    public async Task Unreadable_Answers_BecomePlain()
    {
        var texts = await new PersonWriter(new ScriptedChat(ScriptedChat.Ok("sorry"))).WriteAsync([Makima], true, default);
        Assert.True(Assert.Single(texts).Plain);
    }

    [Fact]
    public async Task AgeWords_InTheAnswer_AreNotUsed()
    {
        var chat = new ScriptedChat(ScriptedChat.Ok(Answer(GoodAnswer + " and a youthful face")));
        Assert.True((await new PersonWriter(chat).WriteAsync([Makima], true, default))[0].Plain);
    }

    [Fact]
    public async Task Korean_IsTranslated_EnglishIsNotAsked()
    {
        var chat = new ScriptedChat(ScriptedChat.Ok("""{"t1":"a scar on her cheek","t2":"볼"}"""));
        var got = await new PersonWriter(chat).ToEnglishAsync(["asian", "볼의 흉터", "볼"], default);
        Assert.Equal(["asian", "a scar on her cheek", null], got);
        Assert.Equal(["female knight"], await new PersonWriter(new ScriptedChat(ScriptedChat.Ok("{}"))).ToEnglishAsync(["여기사"], default));
        var none = new ScriptedChat(ScriptedChat.Ok("{}"));
        await new PersonWriter(none).ToEnglishAsync(["asian"], default);
        Assert.Empty(none.Asks);
    }

    [Theory]
    [InlineData("asian girl", "asian woman")]
    [InlineData("아이라인, 아이섀도", "아이라인, 아이섀도")]
    [InlineData("긴 검은 머리", "긴 검은 머리")]
    [InlineData("a thick braid with beads", "a thick braid with beads")]
    public void Guard_Lets(string text, string result) => Assert.Equal(result, PersonGuard.Repair(text, out _));

    [Theory]
    [InlineData("youthful face")]
    [InlineData("baby-faced")]
    [InlineData("little girl")]
    [InlineData("25 years old")]
    [InlineData("high school uniform")]
    [InlineData("꼬마 마녀")]
    [InlineData("여고생")]
    [InlineData("귀여운 아이")]
    [InlineData("17살")]
    [InlineData("동안의 여자")]
    [InlineData("young woman")]
    public void Guard_Stops(string text)
    {
        Assert.Null(PersonGuard.Repair(text, out var word));
        Assert.False(string.IsNullOrEmpty(word));
    }
}
