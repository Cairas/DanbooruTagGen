using DanbooruTagGen.Core.Workbench.Reading;

namespace DanbooruTagGen.Tests.Reading;

public class LineIssuesTests
{
    // 고칠 것은 세 가지(설계 2026-12-24): 지우고 남은 생김새, 없는 것을 말하는 말, 추측 · 추상 말
    [Fact]
    public void Of_FindsLooksAbsentAndGuessWords()
    {
        var issues = LineIssues.Of("A woman with long blonde hair kneels on the bed. She is not wearing panties and seems eager in this taboo moment");
        Assert.Equal(new[] { "long blonde hair" }, issues.Looks);
        Assert.Equal(new[] { "not" }, issues.Absent);
        Assert.Equal(new[] { "seems", "taboo" }, issues.Vague);
        Assert.Equal(4, issues.Count);
        Assert.True(issues.Any);
    }

    [Fact]
    public void Of_ContractionsWithoutAndNothing_AreAbsent() =>
        Assert.Equal(new[] { "doesn't", "without", "nothing" }, LineIssues.Of("She doesn't wear a bra, stands without shoes and holds nothing").Absent);

    [Theory]
    [InlineData("She appears to enjoy it, as if she wants more", new[] { "appears to", "as if" })]
    [InlineData("Maybe she is probably waiting for something", new[] { "Maybe", "probably", "something" })]
    [InlineData("A forbidden, secret affair in an intimate atmosphere", new[] { "forbidden", "secret", "intimate", "atmosphere" })]
    public void Of_GuessAndAbstractWords_AreVague(string en, string[] vague) => Assert.Equal(vague, LineIssues.Of(en).Vague);

    // 낱말 안에 든 no · not, 보이는 대로 쓴 appear, 남자의 생김새는 문제가 아니다
    [Theory]
    [InlineData("Her nose touches his knee and a knot of rope binds her wrists")]
    [InlineData("She notices the camera now and takes a note from the table")]
    [InlineData("A man appears in the doorway behind her")]
    [InlineData("A man with short black hair holds her waist")]
    [InlineData("A woman in a violet dress kneels on the bed")]
    public void Of_LookAlikeWords_AreFine(string en) => Assert.False(LineIssues.Of(en).Any);

    // 돌려 말하기(설계 2026-12-25): 그림 모델은 돌려 말한 것을 그리지 못한다 — 바로 이름으로 쓰게 짚어 준다
    [Theory]
    [InlineData("They are making love on the sofa", new[] { "making love" })]
    [InlineData("His hand moves to her private parts", new[] { "private parts" })]
    [InlineData("He touches her nether regions and her most sensitive spot", new[] { "nether regions", "most sensitive spot" })]
    [InlineData("She strokes his manhood", new[] { "manhood" })]
    public void Of_Euphemisms_AreVague(string en, string[] vague) => Assert.Equal(vague, LineIssues.Of(en).Vague);

    // 몸속 보기(x-ray · 단면): 그림 모델이 몸에 뚫린 구멍처럼 그린다 — 겉에서 본 것만 남기게
    [Theory]
    [InlineData("An x-ray inset shows his penis inside her womb", new[] { "x-ray", "inside her womb" })]
    [InlineData("A cross-section view of her belly", new[] { "cross-section" })]
    [InlineData("A cutaway reveals sperm cells reaching an egg cell", new[] { "cutaway", "sperm cells", "egg cell" })]
    [InlineData("The tip presses against her cervix", new[] { "cervix" })]
    // 설계 D: 자연어로 쓴 몸속 보기
    [InlineData("Her inner walls clench around his penis", new[] { "inner walls" })]
    [InlineData("The walls of her pussy stretch around the toy", new[] { "walls of her pussy" })]
    [InlineData("His penis is visible through her belly", new[] { "visible through her belly" })]
    [InlineData("The interior of her pussy glistens", new[] { "interior of her pussy" })]
    [InlineData("Cum fills her insides", new[] { "insides" })]
    [InlineData("Her gaping hole shows the inside, deep into the vaginal canal", new[] { "shows the inside", "vaginal canal" })]
    [InlineData("A view inside her body shows his penis", new[] { "view inside her body" })]
    public void Of_InsideViews_AreInside(string en, string[] inside) => Assert.Equal(inside, LineIssues.Of(en).Inside);

    // 겉에 있는 것 · 흔한 삽입 묘사는 몸속 보기가 아니다
    [Theory]
    [InlineData("A womb tattoo glows on her lower belly")]
    [InlineData("His penis is deep inside her and cum drips down her thigh")]
    [InlineData("She wears a see-through blouse")]
    [InlineData("Her stomach bulges outward from his thrusts")]
    [InlineData("She leans on the inside wall of the shower")]
    [InlineData("Her gaping pussy drips cum onto the sheets")]
    public void Of_OutsideThings_AreNotInside(string en) => Assert.Empty(LineIssues.Of(en).Inside);

    [Fact]
    public void Of_InsideCounts() => Assert.Equal(2, LineIssues.Of("An x-ray view of her uterus").Count);

    [Fact]
    public void Only_KeepsTheChosenKinds()
    {
        var issues = LineIssues.Of("A woman with long blonde hair is not shy in this taboo x-ray view").Only(IssueKinds.Absent | IssueKinds.Inside);
        Assert.Empty(issues.Looks);
        Assert.Empty(issues.Vague);
        Assert.Equal(new[] { "not" }, issues.Absent);
        Assert.Equal(new[] { "x-ray" }, issues.Inside);
        Assert.Equal(IssueKinds.Looks | IssueKinds.Absent | IssueKinds.Vague | IssueKinds.Inside, IssueKinds.All);
    }

    // 나온 만큼 센다 — 둘 중 하나만 고쳐도 줄어든 것이다
    [Fact]
    public void Of_CountsEachTime() => Assert.Equal(2, LineIssues.Of("She is not tied and not gagged").Count);

    [Fact]
    public void Of_Empty_NothingFound()
    {
        Assert.False(LineIssues.Of("").Any);
        Assert.Equal(0, LineIssues.Of("   ").Count);
    }

    [Fact]
    public void LookWords_Found_GivesHerLeftoverLooks_NotHis() =>
        Assert.Equal(new[] { "green-eyed", "curvy" }, LookWords.Found("A green-eyed, curvy woman kisses a man with short black hair"));

    // 옷 · 가슴 크기(설계 2026-12-28 R): 기본값이면 지금과 같고, 캐릭터 몫으로 덜 때만 짚는다.
    [Fact]
    public void Of_Default_SameAsBefore()
    {
        var issues = LineIssues.Of("She kneels, her large breasts pressed against her school uniform");
        Assert.Empty(issues.Clothing);
        Assert.Empty(issues.Looks);
        Assert.Equal(0, issues.Count);
    }

    // [문제 고치기]가 JoyCaption에게 그림을 다시 보게 할 줄(2026-12-29 AF) — Vague와 같은 낱말.
    [Theory]
    [InlineData("It seems like she is enjoying the moment.", true)]
    [InlineData("The atmosphere is intimate as she kneels.", true)]
    [InlineData("A man appears in the doorway as she kneels.", false)]
    [InlineData("She kneels on the bed and smiles at the camera.", false)]
    public void HasVague_MatchesVagueWords(string en, bool expected)
    {
        Assert.Equal(expected, LineIssues.HasVague(en));
        Assert.Equal(expected, LineIssues.Of(en).Vague.Count > 0);
    }

    [Fact]
    public void Of_Clothing_RespectsKeep()
    {
        const string en = "She kneels on the bed, a black gas mask over her face";
        Assert.Equal(["black gas mask"], LineIssues.Of(en, new CharacterOwned(Clothing: true, BreastSize: false)).Clothing);
        Assert.Empty(LineIssues.Of(en, new CharacterOwned(Clothing: true, BreastSize: false) { Keep = WornKeep.Mask }).Clothing);
    }

    [Fact]
    public void Of_Clothing_FindsWornWords()
    {
        var issues = LineIssues.Of("She kneels, her large breasts pressed against her school uniform", new CharacterOwned(Clothing: true, BreastSize: true));
        Assert.Equal(["school uniform"], issues.Clothing);
        Assert.Equal(["large breasts"], issues.Looks);
        Assert.Equal(2, issues.Count);
    }

    // 옷은 생김새 칸(<see cref="IssueKinds.Looks"/>)이 함께 켠다 — 저장된 설정값은 그대로다.
    [Fact]
    public void Only_Looks_KeepsClothing()
    {
        var issues = LineIssues.Of("She holds the hem of her school uniform", new CharacterOwned(Clothing: true, BreastSize: false));
        Assert.Equal(["school uniform"], issues.Only(IssueKinds.Looks).Clothing);
        Assert.Empty(issues.Only(IssueKinds.Absent | IssueKinds.Vague | IssueKinds.Inside).Clothing);
    }
}
