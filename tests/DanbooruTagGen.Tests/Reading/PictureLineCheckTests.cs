using DanbooruTagGen.Core.Workbench;
using DanbooruTagGen.Core.Workbench.Reading;

namespace DanbooruTagGen.Tests.Reading;

public class PictureLineCheckTests
{
    private const string Good = "A woman baker in a white apron kneads dough on a steel counter in a small kitchen";

    private static AnalyzedImage Image(string id, params (string Tag, float Score)[] tags) =>
        new() { Id = id, DisplayName = id + ".png", General = tags.ToDictionary(t => t.Tag, t => t.Score) };

    private static IReadOnlyList<string> One(string en, params (string Tag, float Score)[] tags) =>
        PictureLineCheck.Find(new[] { (Image("a", tags), en) })["a"];

    [Fact]
    public void GoodLine_NothingToCheck() => Assert.Empty(PictureLineCheck.Find(new[] { (Image("a"), Good) }));

    [Fact]
    public void NoLine_Flagged() => Assert.Equal(new[] { PictureLineCheck.NoLine }, One(""));

    [Fact]
    public void SameSentence_FlaggedOnEach_WithTheOthersName()
    {
        var found = PictureLineCheck.Find(new[] { (Image("a"), Good), (Image("b"), Good.ToUpperInvariant() + " "), (Image("c"), Good + " at night") });
        Assert.Equal(new[] { "b.png와(과) 문장이 똑같음" }, found["a"]);
        Assert.Equal(new[] { "a.png와(과) 문장이 똑같음" }, found["b"]);
        Assert.False(found.ContainsKey("c"));   // 비슷한 것은 표시하지 않는다 — 다른 그림을 같다고 보지 않게
    }

    [Fact]
    public void SameSentence_ThreeOrMore_SaysHowMany()
    {
        var found = PictureLineCheck.Find(new[] { (Image("a"), Good), (Image("b"), Good), (Image("c"), Good) });
        Assert.Equal(new[] { "b.png 외 1장과 문장이 똑같음" }, found["a"]);
    }

    [Theory]
    [InlineData("A woman smiles", PictureLineCheck.TooShort)]
    [InlineData("A woman with long blonde hair reads a book in a library", PictureLineCheck.Looks)]
    [InlineData("A green-eyed woman reads a thick book in a library", PictureLineCheck.Looks)]
    [InlineData("A woman reads a book in a library, her ponytail over one shoulder", PictureLineCheck.Looks)]
    [InlineData("A woman with cat ears and a tail reads a book in a library", PictureLineCheck.Looks)]
    [InlineData("A woman kneels on the bed by the window, not wearing any panties", PictureLineCheck.Absent)]
    [InlineData("A woman seems to kneel on the bed by the window in a quiet room", PictureLineCheck.Vague)]
    [InlineData("A woman kneels on the bed while an x-ray inset shows the inside", PictureLineCheck.Inside)]
    public void Doubts_Found(string en, string reason) => Assert.Equal(new[] { reason }, One(en));

    [Theory]
    [InlineData("A woman in a blue dress sleeps on a bench, eyes closed, near a park gate")]
    [InlineData("A woman in a blue dress ties her hair in front of a mirror in a bathroom")]
    [InlineData("A woman in a red dress sits on the lap of a man with short black hair")]
    public void HairEyesStateOrHisLooks_IsFine(string en) => Assert.Empty(PictureLineCheck.Find(new[] { (Image("a"), en) }));

    // 짧게는 그림 문장을 60낱말까지 쓰라고 묻는다 — 80낱말까지는 괜찮고 넘으면 표시(고른 길이마다 — SceneLengthTests)
    [Fact]
    public void TooLong_Flagged()
    {
        Assert.Empty(PictureLineCheck.Find(new[] { (Image("a"), string.Join(' ', Enumerable.Repeat("word", 80))) }, SceneLength.Short));
        Assert.Equal(new[] { PictureLineCheck.TooLong }, PictureLineCheck.Find(new[] { (Image("a"), string.Join(' ', Enumerable.Repeat("word", 81))) }, SceneLength.Short)["a"]);
    }

    [Fact]
    public void Man_OnlyInSentence_Flagged()
    {
        const string en = "A woman pours coffee for a man in a grey suit in a small cafe";
        Assert.Equal(new[] { PictureLineCheck.ManNotTagged }, One(en, ("1girl", 0.99f), ("cup", 0.8f)));
        Assert.Empty(PictureLineCheck.Find(new[] { (Image("a", ("1girl", 0.99f), ("1boy", 0.2f)), en) }));
        Assert.Empty(PictureLineCheck.Find(new[] { (Image("a", ("1girl", 0.99f), ("dark-skinned_male", 0.3f)), en) }));
        Assert.Empty(PictureLineCheck.Find(new[] { (Image("a"), en) }));   // 점수가 없으면 판단하지 않는다
    }

    // he · himself · guy도 남자다(2026-12-28 V). she · the · her 속의 he는 아니다.
    [Theory]
    [InlineData("He holds her hips from behind as she kneels on the bed", true)]
    [InlineData("She kneels on the bed while he's behind her", true)]
    [InlineData("A guy watches her from the doorway", true)]
    [InlineData("She kneels on the bed and touches herself in the shower", false)]
    [InlineData("The woman lies there with her head on the pillow", false)]
    public void MentionsMan_HeAndGuy(string en, bool man) => Assert.Equal(man, PictureLineCheck.MentionsMan(en));

    /// <summary>설계 D: 한 사람에 손은 둘 — 사람 수를 아는 그림에서 문장의 손이 더 많으면 보인다(고치지는 않는다).</summary>
    [Fact]
    public void TooManyHands_FlaggedOnlyWhenThePeopleAreKnown()
    {
        const string three = "She grips the sheets with both hands while her hand spreads her pussy on the bed by the window";
        Assert.Equal(new[] { PictureLineCheck.TooManyHands }, One(three, ("1girl", .95f), ("solo", .9f)));
        const string four = "His hands hold her hips from behind while her hands grip the sheets of the bed by the window";
        Assert.Empty(PictureLineCheck.Find(new[] { (Image("a", ("1girl", .95f), ("1boy", .9f)), four) }));
        Assert.Empty(PictureLineCheck.Find(new[] { (Image("a"), three) }));                          // 모르는 그림은 세지 않는다
        Assert.Empty(PictureLineCheck.Find(new[] { (Image("a", ("multiple_girls", .9f)), three) }));  // "여럿"도 수를 모른다
        Assert.Empty(PictureLineCheck.Find(new[] { (Image("a", ("1girl", .95f), ("solo", .9f)), "She gives a handjob with one hand on the bed by the window today") }));
    }

    [Theory]
    [InlineData("her hands rest on her knees", 2)]
    [InlineData("one hand on her breast and the other hand on her thigh", 2)]
    [InlineData("a handjob, hand-held camera", 0)]
    public void Hands_CountsHandWords(string en, int hands) => Assert.Equal(hands, PictureLineCheck.Hands(en));

    /// <summary>설계 E: 같은 손을 두 번 말하면 한 번만 센다(누구의 · 어느 쪽 손인지로 묶는다). 다른 말로 더한 손은 그대로 — 셋째 손일 수 있다.</summary>
    [Theory]
    [InlineData("She cups her breasts with both hands, her hands squeezing them together", 2)]
    [InlineData("Her hands grip the sheets while her hands pull them tight", 2)]
    [InlineData("Her left hand rests on her thigh and her right hand on her breast", 2)]
    [InlineData("Her hands rest on her knees and her left hand grips the edge", 2)]
    [InlineData("The woman's hands rest on the bed while her hands grip the sheets", 2)]
    [InlineData("His hand holds her hip, his other hand grips her hair, and her hands press on the bed", 4)]
    [InlineData("She grips the sheets with both hands while her hand spreads her pussy", 3)]
    [InlineData("His hands hold her waist while her hands grip the sheets", 4)]
    public void Hands_SameHandTwice_CountsOnce(string en, int hands) => Assert.Equal(hands, PictureLineCheck.Hands(en));

    // 옷이 빼기면 남은 옷 이름도 사람이 볼 까닭이다(설계 2026-12-28 R). 기본값이면 지금과 같다.
    [Fact]
    public void ClothingName_FlaggedOnlyWhenOwned()
    {
        var lines = new[] { (Image("a"), "A woman in a white apron kneads dough on a steel counter in a small kitchen") };
        Assert.Empty(PictureLineCheck.Find(lines));
        Assert.Equal([PictureLineCheck.Clothing], PictureLineCheck.Find(lines, owned: new CharacterOwned(Clothing: true, BreastSize: false))["a"]);
    }
}
