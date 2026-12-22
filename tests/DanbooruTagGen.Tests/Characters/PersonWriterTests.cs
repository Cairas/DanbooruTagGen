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
    public void CurlsOfPermedHair_AreNotInvented()
    {
        var permed = new PersonSpec("a man", [new(TraitKind.HairStyle, "softly permed hair")], PersonSex.Male);
        Assert.Empty(PersonCheck.Problems(permed, "a man with softly permed hair that falls in loose curls"));
        var straight = new PersonSpec("a man", [new(TraitKind.HairStyle, "straight hair")], PersonSex.Male);
        Assert.Equal(["\"curls\" was not given"], PersonCheck.Problems(straight, "a man with straight hair and loose curls"));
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

    /// <summary>목록의 값 하나라도 검사에 걸리면 모델이 맞게 써도 늘 다시 묻고 단순한 문장이 된다.</summary>
    [Fact]
    public void EveryValue_PassesTheCheck_AndTheGuard()
    {
        var wrong = new List<string>();
        foreach (var sex in new[] { PersonSex.Female, PersonSex.Male })
            foreach (var kind in MixValues.Kinds)
                foreach (var v in MixValues.For(kind, sex))
                {
                    PersonTrait[] traits = kind is TraitKind.HairColor or TraitKind.HairLength ? [new(kind, v.En), new(TraitKind.EyeColor, "green eyes")]
                        : kind == TraitKind.EyeColor ? [new(TraitKind.HairColor, "black hair"), new(kind, v.En)]
                        : [new(TraitKind.HairColor, "blonde hair"), new(TraitKind.EyeColor, "green eyes"), new(kind, v.En)];
                    if (kind == TraitKind.HairColor) traits = [.. traits, new(TraitKind.HairLength, "very long hair")];
                    var spec = PersonSpecs.Build(sex, "knight", traits, []);
                    var plain = spec.Plain();
                    wrong.AddRange(PersonCheck.Problems(spec, plain).Select(p => $"{v.En}: {p}"));
                    if (PersonGuard.Repair(plain, out var word) != plain || PersonGuard.Repair(v.Ko, out word) != v.Ko) wrong.Add($"{v.Ko} / {v.En}: {word}");
                    if (TagKey.Split("name, " + plain).Count() != 1) wrong.Add($"{v.En}: split");
                    if (kind == TraitKind.Ethnicity && PersonCheck.EthnicityOnly(v.En) != v.En) wrong.Add($"{v.En}: not known as an ethnicity");
                    // 흰 머리를 주지 않았는데 쓰면 잡혀야 한다
                    if (kind == TraitKind.HairColor && !v.En.Contains("pale") && !v.En.Contains("silver") && PersonCheck.Problems(spec, plain.Replace("green eyes", "red eyes")).Count == 0) wrong.Add($"{v.En}: hides other colors");
                }
        Assert.True(wrong.Count == 0, string.Join("\n", wrong));
        Assert.Equal("very long black hair fading to red tips", PersonSpec.Merged([new(TraitKind.HairColor, "black hair fading to red tips"), new(TraitKind.HairLength, "very long hair")])[0]);
    }

    [Theory]
    [InlineData("a woman with black hair fading to red tips", true)]
    [InlineData("a woman whose jet black hair fades into crimson tips", true)]
    [InlineData("a woman with black hair", false)]
    public void TwoColors_AreBothNeeded(string text, bool ok) =>
        Assert.Equal(ok, PersonCheck.Problems(new PersonSpec("a woman", [new(TraitKind.HairColor, "black hair fading to red tips")], PersonSex.Female), text).Count == 0);

    [Theory]
    [InlineData(PersonSex.Female, null, null, "a woman")]
    [InlineData(PersonSex.Male, "Arab", "", "an Arab man")]
    [InlineData(PersonSex.Female, "Russian", "a knight", "a Russian female knight")]
    [InlineData(PersonSex.Female, "Asian", "female knight", "an Asian female knight")]
    [InlineData(PersonSex.Female, null, "elven witch", "an elven witch")]
    [InlineData(PersonSex.Male, "Ukrainian", null, "a Ukrainian man")]
    [InlineData(PersonSex.Female, "Uzbek", null, "an Uzbek woman")]
    public void Heads(PersonSex sex, string? ethnicity, string? role, string head) => Assert.Equal(head, PersonSpec.MakeHead(sex, ethnicity, role));

    [Fact]
    public void Age_IsInTheHead_AndIsAlwaysAdult()
    {
        Assert.Equal("a Korean female knight in her early twenties", PersonSpecs.Build(PersonSex.Female, "knight", [new(TraitKind.Age, "early twenties"), new(TraitKind.Ethnicity, "Korean")], []).Head);
        var man = PersonSpecs.Build(PersonSex.Male, null, [new(TraitKind.Age, "thirties"), new(TraitKind.HairColor, "black hair")], []);
        Assert.Equal("a man in his thirties with black hair", man.Plain());
        Assert.Equal(["a man in his thirties"], [man.Head]);

        var on = MixValues.For(TraitKind.Age, PersonSex.Female).Where(v => MixValues.OnByDefault(TraitKind.Age, v)).Select(v => v.En);
        Assert.Equal(["early twenties", "mid-twenties", "late twenties"], on);
        // 목록에 없는 나이는 파일에 적혀 있어도 쓰지 않는다
        var forged = new KindChoice { Added = { ["late teens"] = true } };
        Assert.DoesNotContain(forged.Apply(TraitKind.Age, MixValues.For(TraitKind.Age, PersonSex.Female)), v => v.Added);
        Assert.Contains("\"wrinkles\" was not given", PersonCheck.Problems(man, "a man in his thirties with black hair and fine wrinkles"));
    }

    [Theory]
    [InlineData("female knight in black armor", "a Korean woman in her late twenties, a knight in black armor")]
    [InlineData("queen of the elves", "a Korean woman in her late twenties, a queen of the elves")]
    [InlineData("a woman wearing a red dress", "a Korean woman in her late twenties, wearing a red dress")]
    [InlineData("black-armored female knight", "a Korean black-armored female knight in her late twenties")]
    public void LongRole_DoesNotPushTheAgeBack(string role, string head) => Assert.Equal(head, PersonSpec.MakeHead(PersonSex.Female, "Korean", role, "late twenties"));

    [Fact]
    public async Task LongRole_IsJoinedWithAComma_AndFeaturesKeepOneOrder()
    {
        var spec = PersonSpecs.Build(PersonSex.Female, "knight in black armor", [new(TraitKind.Age, "late twenties"), new(TraitKind.Body, "a slender figure"), new(TraitKind.Skin, "fair skin"), new(TraitKind.EyeColor, "blue eyes"), new(TraitKind.HairColor, "silver hair")], []);
        Assert.Equal(["silver hair", "blue eyes", "fair skin", "a slender figure"], spec.Traits.Select(t => t.En));
        const string text = "a woman in her late twenties, a knight in black armor, with silver hair, blue eyes, fair skin and a slender figure";
        Assert.Equal(text, spec.Plain());
        var got = await new PersonWriter(new ScriptedChat(ScriptedChat.Ok(Answer(text.Replace("armor, with", "armor with"))))).WriteAsync([spec], false, default);
        Assert.Equal((text, false), (got[0].En, got[0].Plain));
    }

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
        JsonSerializer.Serialize(en.Select((e, i) => (Key: $"p{i + 1}", e)).ToDictionary(p => p.Key, p => p.e));

    [Fact]
    public async Task Writes_RetriesOnlyTheWrongOnes_ThenFallsBackToPlain()
    {
        const string bad = "a woman with blue hair";
        var chat = new ScriptedChat(ScriptedChat.Ok(Answer(GoodAnswer + ".", bad, bad)), ScriptedChat.Ok(Answer(GoodAnswer, bad)), ScriptedChat.Ok(Answer(bad)));
        var texts = await new PersonWriter(chat).WriteAsync([Makima, Makima, Makima], false, default);
        Assert.Equal([false, false, true], texts.Select(t => t.Plain));
        Assert.Equal(GoodAnswer + ", with large breasts", texts[0].En);
        Assert.Equal("", texts[0].Ko);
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

    [Theory]
    [InlineData(",")]
    [InlineData(", and ")]
    [InlineData(" and")]
    public async Task DanglingEnd_IsCut(string tail) =>
        Assert.Equal(GoodAnswer + ", with large breasts", Assert.Single(await new PersonWriter(new ScriptedChat(ScriptedChat.Ok(Answer(GoodAnswer + tail)))).WriteAsync([Makima], false, default)).En);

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
    public async Task ManyPeople_ComeBackInOrder_ChunkByChunk()
    {
        // 사람마다 다른 머리색을 주고, 답에도 그 색을 쓰게 한다
        string[] colors = ["black", "blue", "green", "white", "pink", "purple", "orange"];
        var people = colors.Select(c => new PersonSpec("a woman", [new(TraitKind.HairColor, c + " hair")], PersonSex.Female)).ToList();
        var chat = new ScriptedChat((ask, _) => ScriptedChat.Ok(Answer(ask.User.Split('\n').Where(l => l.StartsWith('p')).Select(l => "a woman with smooth " + l.Split("features: ")[1].Split('.')[0]).ToArray())));
        var got = new SortedDictionary<int, IReadOnlyList<PersonText>>();
        var texts = await new PersonWriter(chat).WriteAsync(people, false, default, (start, part) => { lock (got) got[start] = part; });
        Assert.Equal(colors.Select(c => $"a woman with smooth {c} hair"), texts.Select(t => t.En));
        Assert.Equal([0, 3, 6], got.Keys);
        Assert.Equal(texts, got.Values.SelectMany(p => p));
        Assert.Equal(3, chat.Asks.Count);
    }

    [Fact]
    public async Task KoreanMeaning_IsAskedApart_AndSizesAreAddedByTheApp()
    {
        var chat = new ScriptedChat(ScriptedChat.Ok("""{"t1":"붉은 머리를 낮게 올린 여자","t2":"sorry","t3":"긴 漢 머리 여자"}"""));
        var got = await new PersonWriter(chat).ToKoreanAsync([new("a woman with red hair, with large breasts", ["a low bun = 낮게 틀어 올린 머리"]), new("a woman", []), new("a man", [])], default);
        Assert.Equal(["붉은 머리를 낮게 올린 여자, 큰 가슴", "", "긴 머리 여자"], got.Select(g => g.Replace("  ", " ")));
        Assert.DoesNotContain("breasts", chat.Asks[0].User);
        Assert.Contains("a low bun = 낮게 틀어 올린 머리", chat.Asks[0].User);
    }

    [Theory]
    [InlineData("", "", "20대 후반의 한국인 여성")]
    [InlineData("female knight", "여기사", "20대 후반의 한국인 여기사")]
    [InlineData("archer", "궁수", "20대 후반의 한국인 여성 궁수")]
    [InlineData("female knight in black armor", "검은 갑옷을 입은 여기사", "20대 후반의 한국인 여성, 검은 갑옷을 입은 여기사")]
    [InlineData("witch", "witch", "")]
    public void KoreanHead_IsWrittenByTheApp(string en, string ko, string expected)
    {
        MixValue age = new("20대 후반", "late twenties"), korean = new("한국인", "Korean");
        Assert.Equal(expected, PersonKorean.Head(PersonSpec.MakeHead(PersonSex.Female, "Korean", en, "late twenties"), PersonSex.Female, age, korean, (en, ko)));
        Assert.Equal("", PersonKorean.Head("a Russian woman in her late twenties", PersonSex.Female, age, korean, ("", "")));   // 인종을 직접 적었다
    }

    [Fact]
    public async Task KoreanHead_IsNotAsked_UnlessTheSentenceWasEdited()
    {
        const string head = "a Korean woman in her late twenties", ko = "20대 후반의 한국인 여성";
        var chat = new ScriptedChat(ScriptedChat.Ok("""{"t1":"긴 은발을 지녔다.","t2":"키 큰 여성은 은발이다."}"""));
        var got = await new PersonWriter(chat).ToKoreanAsync([new(head + " with long silver hair, with large breasts", [], head, ko), new("a tall woman with silver hair", [], head, ko)], default);
        Assert.Equal([ko + ". 긴 은발을 지녔다, 큰 가슴", "키 큰 여성은 은발이다"], got);
        Assert.Contains("t1: with long silver hair", chat.Asks[0].User);
        Assert.Equal(["very long silver hair = 아주 긴 은색 머리", "a languid look = 나른한 인상"],
            PersonKorean.Notes([(TraitKind.HairColor, "silver hair", "은색 머리"), (TraitKind.HairLength, "very long hair", "아주 긴 머리"), (TraitKind.Look, "a languid look", "나른한"), (TraitKind.Body, "a lean build", "a lean build")]));
        Assert.Equal(["오만한 인상", "허리가 잘록한 체형", "근육질", "두꺼운 눈꺼풀"], [PersonKorean.Note(TraitKind.Look, "오만한"), PersonKorean.Note(TraitKind.Body, "허리가 잘록한"), PersonKorean.Note(TraitKind.Body, "근육질"), PersonKorean.Note(TraitKind.EyeShape, "두꺼운 눈꺼풀")]);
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
    // ── 고치기 도구: 말로 고치기 ──

    [Fact]
    public async Task Refine_KeepsHead_RetriesOnProblem_NullWhenStillWrong()
    {
        var current = Good;
        var better = "a woman with long crimson hair in a sleek braided ponytail, ringed golden eyes and large breasts";
        var chat = new ScriptedChat(ScriptedChat.Ok(Answer("a woman with long blue hair in a braided ponytail, ringed yellow eyes and large breasts")), ScriptedChat.Ok(Answer(better)));
        var text = await new PersonWriter(chat).RefineAsync(Makima, current, "머리를 더 매끈하게", default);
        Assert.Equal(better, text?.En);
        Assert.False(text!.Plain);
        Assert.Equal(2, chat.Asks.Count);
        Assert.Contains(current, chat.Asks[0].User);
        Assert.Contains("머리를 더 매끈하게", chat.Asks[0].User);
        Assert.Contains("\"a woman\"", chat.Asks[0].User);
        Assert.Contains("was wrong", chat.Asks[1].User);
        Assert.Contains("blue", chat.Asks[1].User);

        var wrong = new ScriptedChat(ScriptedChat.Ok(Answer("a man with blue hair")));
        Assert.Null(await new PersonWriter(wrong).RefineAsync(Makima, current, "더 짧게", default));
        Assert.Equal(2, wrong.Asks.Count);

        var once = new ScriptedChat(ScriptedChat.Ok(Answer(better)));
        Assert.Equal(better, (await new PersonWriter(once).RefineAsync(Makima, current, "더 매끈하게", default))?.En);
        Assert.Single(once.Asks);
    }

    [Fact]
    public async Task Refine_SameAnswer_AsksOnceMore_ThenGivesItBack()
    {
        var better = "a woman with long crimson hair in a sleek braided ponytail, ringed golden eyes and large breasts";
        var chat = new ScriptedChat(ScriptedChat.Ok(Answer(Good)), ScriptedChat.Ok(Answer(better)));
        Assert.Equal(better, (await new PersonWriter(chat).RefineAsync(Makima, Good, "더 매끈하게", default))?.En);
        Assert.Equal(2, chat.Asks.Count);
        Assert.Contains("same as the description", chat.Asks[1].User);

        // 두 번 다 같으면 그대로 돌려준다 — 앱이 "같은 문장"이라고 알린다
        var stubborn = new ScriptedChat(ScriptedChat.Ok(Answer(Good)));
        Assert.Equal(Good, (await new PersonWriter(stubborn).RefineAsync(Makima, Good, "더 매끈하게", default))?.En);
        Assert.Equal(2, stubborn.Asks.Count);
    }
}
