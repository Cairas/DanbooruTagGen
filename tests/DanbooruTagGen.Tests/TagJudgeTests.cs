using DanbooruTagGen.Core.Models;
using DanbooruTagGen.Core.Workbench;

namespace DanbooruTagGen.Tests;

public class TagJudgeTests
{
    internal static FakeTagLookup Lookup() => new FakeTagLookup()
        .Add("1girl", 100, "인원")
        .Add("maid", 100, "메이드", "의상")
        .Add("apron", 100, "의상")
        .Add("beach", 100, "배경")
        .Add("bedroom", 100, "배경")
        .Add("night", 100, "배경")
        .Add("smile", 100, "표정")
        .Add("blush", 100, "표정")
        .Add("from_side", 100, "시점")
        .Add("sitting", 100, "포즈")
        .Add("missionary", 100, "체위")
        .Add("long_hair", 100, "머리")
        .Add("blue_eyes", 100, "눈")
        .Add("large_breasts", 100, "신체")
        .Add("comic", 100, "형식")
        .Add("monochrome", 100, "형식")
        .Add("masterpiece", 100, "품질");

    internal static AnalyzedImage Image(string name, params (string Tag, float Score)[] general) => new()
    {
        DisplayName = name,
        General = general.ToDictionary(g => g.Tag, g => g.Score),
    };

    private static readonly IReadOnlySet<string> NoAppearance = new HashSet<string>();

    private static IReadOnlyList<TagPlacement> Judge(SplitSettings settings, params AnalyzedImage[] images) =>
        TagJudge.Judge(images, settings, Lookup(), NoAppearance, WorkbenchRules.MangaKeys);

    private static TagPlacement One(IEnumerable<TagPlacement> ps, string tag) => Assert.Single(ps, p => p.Tag == tag);

    [Fact]
    public void SingleImage_IdentityTagsAreFixed_NoScene()
    {
        var ps = Judge(new(), Image("a", ("maid", .9f), ("beach", .8f), ("1girl", .99f)));
        Assert.All(ps, p => Assert.Equal(WorkbenchColumn.Fixed, p.Column));
        Assert.Equal(3, ps.Count);
    }

    [Fact]
    public void TwoImages_TagInOnlyOne_GoesToSceneOfThatImage()
    {
        var a = Image("a", ("maid", .9f), ("beach", .8f));
        var b = Image("b", ("maid", .9f), ("bedroom", .8f));
        var ps = Judge(new(), a, b);
        var beach = One(ps, "beach");
        Assert.Equal(WorkbenchColumn.Scene, beach.Column);
        Assert.Equal(new[] { a.Id }, beach.ImageIds);
        Assert.Equal(new[] { b.Id }, One(ps, "bedroom").ImageIds);
    }

    [Fact]
    public void TwoImages_TagInBoth_IsFixed()
    {
        var ps = Judge(new(), Image("a", ("maid", .9f)), Image("b", ("maid", .9f)));
        Assert.Equal(WorkbenchColumn.Fixed, One(ps, "maid").Column);
    }

    [Fact]
    public void ThreeImages_HalfRatio_TwoOfThreeIsFixed()
    {
        var ps = Judge(new(0.5), Image("a", ("apron", .9f)), Image("b", ("apron", .9f)), Image("c"));
        Assert.Equal(WorkbenchColumn.Fixed, One(ps, "apron").Column);
    }

    [Fact]
    public void ThreeImages_AllRatio_TwoOfThreeIsScene()
    {
        var ps = Judge(new(1.0), Image("a", ("apron", .9f)), Image("b", ("apron", .9f)), Image("c"));
        var apron = One(ps, "apron");
        Assert.Equal(WorkbenchColumn.Scene, apron.Column);
        Assert.Equal(2, apron.ImageIds.Count);
    }

    [Fact]
    public void FiveImages_ThirdRatio_TwoOfFiveIsFixed()
    {
        var ps = Judge(new(1 / 3.0), Image("a", ("apron", .9f)), Image("b", ("apron", .9f)), Image("c"), Image("d"), Image("e"));
        Assert.Equal(WorkbenchColumn.Fixed, One(ps, "apron").Column);
    }

    [Fact]
    public void ExpressionViewpointPosePosition_AreVariation_EvenWhenInAllImages()
    {
        var tags = new[] { ("smile", .9f), ("from_side", .9f), ("sitting", .9f), ("missionary", .9f) };
        var ps = Judge(new(), Image("a", tags), Image("b", tags));
        foreach (var (tag, group) in new[] { ("smile", "표정"), ("from_side", "시점"), ("sitting", "포즈"), ("missionary", "체위") })
        {
            var p = One(ps, tag);
            Assert.Equal(WorkbenchColumn.Variation, p.Column);
            Assert.Equal(group, p.Group);
            Assert.Equal($"{group} → 변주", p.Reason);
        }
    }

    /// <summary>사용자 결정(2026-12-06): 외모 중 머리·눈만 뺀다. 체형·가슴·피부·문신 같은 몸 특징은 빈도대로 고정이나 장면에 남는다.</summary>
    [Fact]
    public void HairEyesAndHairstylePoolTags_AreExcluded_BodyTagsGoByFrequency()
    {
        var keys = TagJudge.AppearanceKeys(AppearancePools());
        var ps = TagJudge.Judge(new[] { Image("a", ("long_hair", .9f), ("blue_eyes", .9f), ("ponytail", .9f), ("large_breasts", .9f), ("tattoo", .9f)) },
            new(), Lookup(), keys, WorkbenchRules.MangaKeys);
        foreach (var tag in new[] { "long_hair", "blue_eyes", "ponytail" })
        {
            Assert.Equal(WorkbenchColumn.Excluded, One(ps, tag).Column);
            Assert.Equal("외모 → 제외", One(ps, tag).Reason);
        }
        Assert.Equal(WorkbenchColumn.Fixed, One(ps, "large_breasts").Column);
        Assert.Equal(WorkbenchColumn.Fixed, One(ps, "tattoo").Column);
    }

    [Fact]
    public void BodyTagInOneOfTwoImages_GoesToThatScene()
    {
        var keys = TagJudge.AppearanceKeys(AppearancePools());
        var a = Image("a", ("maid", .9f), ("dark_skin", .9f));
        var b = Image("b", ("maid", .9f));
        var ps = TagJudge.Judge(new[] { a, b }, new(), Lookup(), keys, WorkbenchRules.MangaKeys);
        var dark = One(ps, "dark_skin");
        Assert.Equal(WorkbenchColumn.Scene, dark.Column);
        Assert.Equal(new[] { a.Id }, dark.ImageIds);
    }

    /// <summary>작업대가 외모 판단에 쓰는 실제 풀 이름들(후보는 시험용 일부).</summary>
    private static Pool[] AppearancePools() =>
    [
        new Pool { Name = "[축] 헤어스타일", Candidates = { "ponytail", "long_hair" } },
        new Pool { Name = "[축] 신체 특징", Candidates = { "tattoo", "dark_skin" } },
        new Pool { Name = "[축🔞] 가슴 크기", Candidates = { "large_breasts" } },
        new Pool { Name = "[축🔞] 몸매", Candidates = { "curvy" } },
    ];

    [Fact]
    public void MangaFormatTags_AreExcluded()
    {
        var ps = Judge(new(), Image("a", ("comic", .9f), ("monochrome", .9f), ("speech_bubble", .9f), ("masterpiece", .9f)));
        Assert.All(ps, p => Assert.Equal(WorkbenchColumn.Excluded, p.Column));
        Assert.Equal("만화 형식 → 제외", One(ps, "comic").Reason);
        Assert.Equal("만화 형식 → 제외", One(ps, "speech_bubble").Reason); // 사전 그룹이 없어도 목록으로 잡힌다
        Assert.Equal("품질 → 제외", One(ps, "masterpiece").Reason);
    }

    [Fact]
    public void CharacterOutputAboveThreshold_IsExcluded()
    {
        var img = Image("a", ("maid", .9f));
        img.Character["hatsune_miku"] = 0.9f;
        img.Character["kagamine_rin"] = 0.85f; // 엄격한 > 라 빠진다
        var ps = Judge(new(), img);
        Assert.Equal("작품·캐릭터 이름 → 제외", One(ps, "hatsune_miku").Reason);
        Assert.DoesNotContain(ps, p => p.Tag == "kagamine_rin");
    }

    [Fact]
    public void ScoreEqualToThreshold_IsDropped()
    {
        var ps = Judge(new(0.5, 0.35f), Image("a", ("maid", 0.35f), ("apron", 0.36f)));
        Assert.DoesNotContain(ps, p => p.Tag == "maid");
        Assert.Contains(ps, p => p.Tag == "apron");
    }

    [Fact]
    public void UnknownTag_IsJudgedByFrequencyAsEtc()
    {
        var ps = Judge(new(), Image("a", ("mystery_tag", .9f)), Image("b", ("mystery_tag", .9f)));
        var p = One(ps, "mystery_tag");
        Assert.Equal(WorkbenchColumn.Fixed, p.Column);
        Assert.Null(p.Group);
        Assert.Equal("2장 중 2장 · 기타 → 고정", p.Reason);
    }

    [Fact]
    public void Reason_FixedShowsCountAndGroup()
    {
        var ps = Judge(new(0.5), Image("a", ("maid", .9f)), Image("b", ("maid", .9f)), Image("c"));
        var p = One(ps, "maid");
        Assert.Equal("3장 중 2장 · 의상 → 고정", p.Reason);
        Assert.Equal(2, p.Count);
        Assert.Equal(3, p.Total);
    }

    [Theory]
    [InlineData(1, 0.5, 1)]
    [InlineData(2, 0.5, 2)]
    [InlineData(3, 0.5, 2)]
    [InlineData(3, 1.0, 3)]
    [InlineData(5, 1 / 3.0, 2)]
    [InlineData(6, 1 / 3.0, 2)]
    public void FixedMinCount_Table(int total, double ratio, int expected)
    {
        Assert.Equal(expected, WorkbenchRules.FixedMinCount(total, ratio));
    }

    [Fact]
    public void MajorityGroup_PicksMostCommon_TieGoesToFirstSeen()
    {
        var lookup = Lookup();
        Assert.Equal("표정", AxisGroups.MajorityGroup(new[] { "sitting", "smile", "blush" }, lookup));
        Assert.Equal("포즈", AxisGroups.MajorityGroup(new[] { "sitting", "smile", "unknown" }, lookup));
        Assert.Null(AxisGroups.MajorityGroup(new[] { "unknown" }, lookup));
        Assert.Equal("표정", AxisGroups.GroupOf("2::(smile:1.2)", lookup));
    }

    [Fact]
    public void AppearanceKeys_ComeFromNamedPools()
    {
        var pools = new[]
        {
            new Pool { Name = "[축] 헤어스타일", Candidates = { "ponytail", "2::twintails" } },
            new Pool { Name = "[축] 장소", Candidates = { "beach" } },
        };
        var keys = TagJudge.AppearanceKeys(pools);
        Assert.Contains("ponytail", keys);
        Assert.Contains("twintails", keys);
        Assert.DoesNotContain("beach", keys);
    }

    [Fact]
    public void AppearanceKeys_IgnoreBodyPools()
    {
        var keys = TagJudge.AppearanceKeys(AppearancePools());
        Assert.Equal(new HashSet<string> { "ponytail", "long_hair" }, keys);
    }
}
