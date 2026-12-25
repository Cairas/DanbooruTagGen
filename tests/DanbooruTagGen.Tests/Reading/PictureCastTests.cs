using DanbooruTagGen.Core.Workbench;
using DanbooruTagGen.Core.Workbench.Reading;

namespace DanbooruTagGen.Tests.Reading;

/// <summary>태거 점수로 그림 속 사람을 안다(설계 2026-12-25 D): 확신할 때만 "여자 혼자 · 여자만"이라고, 남자는 있을 때만.</summary>
public class PictureCastTests
{
    [Fact]
    public void SoloWoman_WithNoManTag_IsWomanAlone()
    {
        var cast = PictureCast.Of(TagJudgeTests.Image("p", ("1girl", .97f), ("solo", .9f), ("bed", .6f), ("penis", .02f)));
        Assert.Equal(CastKind.WomanAlone, cast.Kind);
        Assert.Equal(new[] { "one woman" }, cast.People);
        Assert.True(cast.NoMan);
        Assert.Equal(1, cast.Persons);
    }

    [Fact]
    public void TwoWomen_IsWomenOnly()
    {
        var cast = PictureCast.Of(TagJudgeTests.Image("p", ("2girls", .9f), ("multiple_girls", .9f), ("yuri", .7f)));
        Assert.Equal(CastKind.WomenOnly, cast.Kind);
        Assert.Equal(new[] { "two women" }, cast.People);   // 2girls에 늘 따라붙는 multiple_girls는 말하지 않는다
        Assert.Equal(2, cast.Persons);
        Assert.True(cast.NoMan);
    }

    [Fact]
    public void ManCounted_IsWithMen()
    {
        var cast = PictureCast.Of(TagJudgeTests.Image("p", ("1girl", .95f), ("1boy", .9f), ("hetero", .8f)));
        Assert.Equal(CastKind.WithMen, cast.Kind);
        Assert.Equal(new[] { "one woman", "one man" }, cast.People);
        Assert.Equal(2, cast.Persons);
        Assert.False(cast.NoMan);
    }

    /// <summary>애매하면 아무 말도 하지 않는다 — 남자 쪽 태그가 조금이라도 있거나, 수를 확신하지 못하거나, 보는 사람의 손이 보이면.</summary>
    [Theory]
    [InlineData("penis", .2f)]
    [InlineData("pov_hands", .5f)]
    public void DoubtfulPictures_AreUnknown(string tag, float score)
    {
        var cast = PictureCast.Of(TagJudgeTests.Image("p", ("1girl", .95f), ("solo", .8f), (tag, score)));
        Assert.Equal(CastKind.Unknown, cast.Kind);
        Assert.False(cast.NoMan);
        Assert.Null(cast.Persons);
    }

    /// <summary>남자 수만 확실하고 여자 수가 불확실하면 말하지 않는다 — "one man"만 말하면 여자를 지운다.</summary>
    [Fact]
    public void ManCountedButNoSureWoman_IsUnknown()
    {
        var cast = PictureCast.Of(TagJudgeTests.Image("p", ("1boy", .9f), ("1girl", .3f), ("penis", .9f)));
        Assert.Equal(CastKind.Unknown, cast.Kind);
        Assert.Equal("", ReadingPrompts.CastLine(cast));
    }

    [Fact]
    public void UnsureCount_OrNoTags_IsUnknown()
    {
        Assert.Equal(CastKind.Unknown, PictureCast.Of(TagJudgeTests.Image("p", ("1girl", .4f), ("solo", .4f))).Kind);
        Assert.Equal(CastKind.Unknown, PictureCast.Of(TagJudgeTests.Image("p")).Kind);
        Assert.Same(PictureCast.Unknown, PictureCast.Of(TagJudgeTests.Image("p")));
    }

    /// <summary>"여럿"은 수를 모른다.</summary>
    [Fact]
    public void SeveralPeople_HaveNoCount()
    {
        var cast = PictureCast.Of(TagJudgeTests.Image("p", ("multiple_girls", .9f)));
        Assert.Equal(CastKind.WomenOnly, cast.Kind);
        Assert.Null(cast.Persons);
    }

    [Fact]
    public void ManTagged_UsesTheLowScore()
    {
        Assert.True(PictureCast.ManTagged(TagJudgeTests.Image("p", ("1girl", .9f), ("faceless_male", .15f))));
        Assert.False(PictureCast.ManTagged(TagJudgeTests.Image("p", ("1girl", .9f), ("faceless_male", .05f))));
    }
}
