using DanbooruTagGen.Core.Workbench;
using DanbooruTagGen.Core.Workbench.Reading;

namespace DanbooruTagGen.Tests.Reading;

public class TagHintsTests
{
    // 장면 문장 질문에 줄 카드 태그: 문장(가중치 붙은 자연어)은 넣지 않는다 — 넣으면 모델이 그대로 베낀다
    [Fact]
    public void Words_SkipsSentencesAndLooks()
    {
        var words = TagHints.Words(new[] { "1girl", "(she kneels on the office floor beside the desk:1.7)", "long_hair", "office" }, t => t == "long_hair");
        Assert.Equal("one woman, office", words);
    }

    [Fact]
    public void Words_StripsWeights_SwapsYouthWords_DropsMetaAndRepeats()
    {
        var words = TagHints.Words(new[] { "(girl_on_top:1.2)", "3::kneeling", "maid, apron", "speech_bubble", "kneeling", " ", "1boy" }, null);
        Assert.Equal("woman on top, kneeling, maid, apron, one man", words);
        Assert.Equal("", TagHints.Words(Array.Empty<string>(), null));
    }

    [Fact]
    public void From_CountTagsBecomePeople()
    {
        var hints = TagHints.From(TagJudgeTests.Image("p", ("1girl", .98f), ("1boy", .95f), ("multiple_girls", .6f)), 0.35f);
        Assert.Equal(new[] { "one woman", "one man", "several women" }, hints.People);
        Assert.DoesNotContain(hints.Other, t => t.Contains("girl") || t.Contains("boy"));
    }

    [Fact]
    public void From_SplitsBySide()
    {
        var hints = TagHints.From(TagJudgeTests.Image("p",
            ("large_breasts", .9f), ("dark-skinned_male", .8f), ("dark_skin", .8f), ("pubic_hair", .7f), ("girl_on_top", .6f),
            ("penis", .7f), ("nipple_piercing", .6f)), 0.35f);
        Assert.Contains("large breasts", hints.Women);
        Assert.Contains("woman on top", hints.Women);
        Assert.Contains("nipple piercing", hints.Women);
        Assert.Contains("dark-skinned male", hints.Men);
        Assert.Contains("dark skin", hints.Men);
        Assert.Contains("penis", hints.Men);
        Assert.Contains("pubic hair", hints.Other);
    }

    /// <summary>캐릭터 생김새는 참고로도 주지 않는다 — 주면 모델이 문장에 옮겨 적는다.</summary>
    [Fact]
    public void From_LeavesOutCharacterLooks()
    {
        var hints = TagHints.From(TagJudgeTests.Image("p", ("1girl", .9f), ("long_hair", .9f), ("cat_ears", .8f), ("dark-skinned_male", .8f), ("navel", .7f)),
            0.35f, tag => TagJudge.IsCharacterLook(tag, TagJudgeTests.Lookup(), new HashSet<string>()));
        var all = hints.Women.Concat(hints.Men).Concat(hints.Other).ToList();
        Assert.DoesNotContain("long hair", all);
        Assert.DoesNotContain("cat ears", all);
        Assert.Contains("dark-skinned male", hints.Men);
        Assert.Contains("navel", all);
    }

    /// <summary>사람 수(설계 2026-12-25 D)는 태그 기준값과 따로 판단해 힌트에 함께 싣는다.</summary>
    [Fact]
    public void From_CarriesWhoIsInThePicture()
    {
        Assert.Equal(CastKind.WomanAlone, TagHints.From(TagJudgeTests.Image("p", ("1girl", .9f), ("solo", .9f)), 0.95f).Cast.Kind);
        Assert.Equal(CastKind.Unknown, new TagHintGroups([], [], [], []).Cast.Kind);
    }

    [Fact]
    public void From_DarkSkinWithoutMale_IsOther()
    {
        var hints = TagHints.From(TagJudgeTests.Image("p", ("dark_skin", .8f)), 0.35f);
        Assert.Contains("dark skin", hints.Other);
    }

    [Fact]
    public void From_DropsYouthMetaAndCensorTags_AndBelowThreshold()
    {
        var hints = TagHints.From(TagJudgeTests.Image("p",
            ("loli", .5f), ("speech_bubble", .9f), ("bar_censor", .8f), ("korean_text", .9f), ("comic", .9f),
            ("monochrome", .9f), ("tattoo", .2f), ("smile", .5f)), 0.35f);
        var all = hints.People.Concat(hints.Women).Concat(hints.Men).Concat(hints.Other).ToList();
        Assert.Equal(new[] { "smile" }, all);
    }

    /// <summary>사용자가 본 "문장을 받지 못했습니다"(2026-12-27): 못 쓰는 낱말(<see cref="SentenceGuard.Blocking"/>)이 든 태그를 주면 모델이 그대로 옮겨 적어
    /// 답이 통째로 버려졌다 — 그림 읽기 · JoyCaption · 장면 문장 질문 어디에도 주지 않는다. girl/boy는 바꿔 준다. 옷은 다른 태그(세일러복 · 주름치마)가 말한다.</summary>
    [Fact]
    public void BlockedWords_AreNotHandedToTheModels()
    {
        var image = TagJudgeTests.Image("p", ("school_uniform", .95f), ("serafuku", .9f), ("mature_female", .85f), ("pleated_skirt", .8f), ("magical_girl", .7f));
        var hints = TagHints.From(image, 0.35f);
        Assert.Equal(new[] { "magical woman" }, hints.Women);
        Assert.Equal(new[] { "serafuku", "pleated skirt" }, hints.Other);
        Assert.Equal("serafuku, pleated skirt, magical woman", TagHints.ForCaption(image, 0.35f, null));
        Assert.Equal("serafuku, one woman, kneeling", TagHints.Words(new[] { "school_uniform", "serafuku", "(mature_female:1.2)", "1girl", "teenage", "kneeling" }, null));
    }

    [Fact]
    public void From_OrderedByScore()
    {
        var hints = TagHints.From(TagJudgeTests.Image("p", ("smile", .4f), ("tattoo", .9f), ("sweat", .6f)), 0.35f);
        Assert.Equal(new[] { "tattoo", "sweat", "smile" }, hints.Other);
    }
}

public class SentenceGuardTests
{
    [Theory]
    [InlineData("a nude girl stands", "girl")]
    [InlineData("two Boys watch", "Boys")]
    [InlineData("a 31-year-old woman", "31-year-old")]
    [InlineData("an adult woman smiles", "adult")]
    [InlineData("a man in a school uniform", "school uniform")]
    [InlineData("교복 입은 남자", "교복")]
    [InlineData("어린 여자", "어린")]
    public void FindBanned_Matches(string text, string expected) => Assert.Contains(expected, SentenceGuard.FindBanned(text));

    [Theory]
    [InlineData("her boyfriend watches")]
    [InlineData("the old chief grins")]
    [InlineData("a woman straddles a man")]
    [InlineData("girlfriend")]
    public void FindBanned_Clean(string text) => Assert.Empty(SentenceGuard.FindBanned(text));

    [Fact]
    public void Repair_SwapsGirlBoy()
    {
        Assert.Equal("a woman straddles a man", SentenceGuard.Repair("a girl straddles a boy"));
        Assert.Equal("Women and men", SentenceGuard.Repair("Girls and boys"));
        Assert.Equal("여자가 남자 쪽을 본다", SentenceGuard.Repair("소녀가 소년 쪽을 본다"));
    }

    [Fact]
    public void Repair_NullWhenOtherBannedRemain()
    {
        Assert.Null(SentenceGuard.Repair("a young woman"));
        Assert.Null(SentenceGuard.Repair("a girl in a school uniform"));
    }

    [Fact]
    public void Clean_StripsWeightSyntax()
    {
        Assert.Equal("she smiles at camera, waving", SentenceGuard.Clean("(she smiles: at \"camera\"),\n waving.  "));
        Assert.Equal("", SentenceGuard.Clean(" ( ) . "));
    }

    /// <summary>JoyCaption에 줄 태그(설계 2026-12-26 E): 점수순 낱말, 사람 수 · 생김새 · 몸속 보기 · 메타 · 기준 아래는 뺀다.</summary>
    [Fact]
    public void ForCaption_PlainWordsByScore_WithoutCountsLooksInsideOrMeta()
    {
        var image = TagJudgeTests.Image("p", ("1girl", .99f), ("sitting", .95f), ("long_hair", .9f), ("censored", .85f), ("x-ray", .8f), ("spread_legs", .7f),
            ("girl_on_top", .6f), ("internal_cumshot", .5f), ("bed", .2f));
        Assert.Equal("sitting, spread legs, woman on top", TagHints.ForCaption(image, 0.35f, t => t == "long_hair"));
    }

    [Fact]
    public void ForCaption_KeepsTheMost_AndEmptyWhenNothing()
    {
        var image = TagJudgeTests.Image("p", Enumerable.Range(0, 40).Select(i => ($"tag_{i:00}", 0.9f - i * 0.01f)).ToArray());
        var words = TagHints.ForCaption(image, 0.35f, null, most: 30).Split(", ");
        Assert.Equal(30, words.Length);
        Assert.Equal("tag 00", words[0]);
        Assert.Equal("", TagHints.ForCaption(TagJudgeTests.Image("p", ("1girl", .9f), ("solo", .2f)), 0.35f, null));
    }
}
