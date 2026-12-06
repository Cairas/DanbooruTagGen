using DanbooruTagGen.Core.Generation;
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
        .Add("cowgirl_position", 100, "체위")
        .Add("long_hair", 100, "머리")
        .Add("blue_eyes", 100, "눈")
        .Add("closed_eyes", 100, "눈")
        .Add("half-closed_eyes", 100, "눈")
        .Add("jitome", 100, "눈")
        .Add("heart-shaped_pupils", 100, "눈")
        .Add("blank_eyes", 100, "눈")
        .Add("sparkling_eyes", 100, "눈")
        .Add("large_breasts", 100, "신체")
        .Add("comic", 100, "형식")
        .Add("korean_text", 100, "형식")
        .Add("page_number", 100, "형식")
        .Add("motion_lines", 100, "형식")
        .Add("smoke", 100, "형식")
        .Add("faceless_male", 100, "형식")
        .Add("tribal", 100, "형식")
        .Add("monochrome", 100, "형식")
        .Add("masterpiece", 100, "품질");

    internal static AnalyzedImage Image(string name, params (string Tag, float Score)[] general) => new()
    {
        DisplayName = name,
        General = general.ToDictionary(g => g.Tag, g => g.Score),
    };

    private static readonly IReadOnlySet<string> NoAppearance = new HashSet<string>();

    private static IReadOnlyList<TagPlacement> Judge(SplitSettings settings, params AnalyzedImage[] images) =>
        TagJudge.Judge(images, settings, Lookup(), NoAppearance);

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
    public void ExpressionAndViewpoint_AreVariation_EvenWhenInAllImages()
    {
        var tags = new[] { ("smile", .9f), ("from_side", .9f) };
        var ps = Judge(new(), Image("a", tags), Image("b", tags));
        foreach (var (tag, group) in new[] { ("smile", "표정"), ("from_side", "시점") })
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
        var ps = TagJudge.Judge(new[] { Image("a", ("long_hair", .9f), ("blue_eyes", .9f), ("ponytail", .9f), ("curvy", .9f), ("tattoo", .9f)) },
            new(), Lookup(), keys);
        foreach (var tag in new[] { "long_hair", "blue_eyes", "ponytail" })
        {
            Assert.Equal(WorkbenchColumn.Excluded, One(ps, tag).Column);
            Assert.Equal("외모 → 제외", One(ps, tag).Reason);
        }
        Assert.Equal(WorkbenchColumn.Fixed, One(ps, "curvy").Column); // 몸매 풀 후보도 빼지 않는다
        Assert.Equal(WorkbenchColumn.Fixed, One(ps, "tattoo").Column);
    }

    [Fact]
    public void BodyTagInOneOfTwoImages_GoesToThatScene()
    {
        var keys = TagJudge.AppearanceKeys(AppearancePools());
        var a = Image("a", ("maid", .9f), ("dark_skin", .9f));
        var b = Image("b", ("maid", .9f));
        var ps = TagJudge.Judge(new[] { a, b }, new(), Lookup(), keys);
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

    /// <summary>사용자 결정(2026-12-06): 감은 눈은 사전에서 "눈"이지만 생김새가 아니라 표정이다 — 빼지 않고 표정 축으로 보낸다.</summary>
    [Fact]
    public void ClosedEyes_IsExpressionVariation_NotExcluded()
    {
        var tags = new[] { ("closed_eyes", .9f), ("blue_eyes", .9f) };
        var ps = Judge(new(), Image("a", tags), Image("b", tags));
        var closed = One(ps, "closed_eyes");
        Assert.Equal(WorkbenchColumn.Variation, closed.Column);
        Assert.Equal("표정", closed.Group);
        Assert.Equal("표정 → 변주", closed.Reason);
        Assert.Equal(WorkbenchColumn.Excluded, One(ps, "blue_eyes").Column);
    }

    /// <summary>사용자 결정(2026-12-06): 눈 표정은 넣되 다양해지게 — 고정·장면이 아니라 표정 축으로 보내 줄마다 바뀌게 한다.</summary>
    [Theory]
    [InlineData("half-closed_eyes")]
    [InlineData("jitome")]
    [InlineData("heart-shaped_pupils")]
    [InlineData("blank_eyes")]
    [InlineData("sparkling_eyes")]
    public void EyeExpressions_GoToExpressionAxis_EvenWhenInAllImages(string tag)
    {
        var tags = new[] { (tag, .9f) };
        var p = One(Judge(new(), Image("a", tags), Image("b", tags)), tag);
        Assert.Equal(WorkbenchColumn.Variation, p.Column);
        Assert.Equal("표정", p.Group);
    }

    [Fact]
    public void EyeExpressionKeys_ExistInTagDictionary()
    {
        var known = File.ReadLines(Path.Combine(RepoRoot(), "data", "danbooru.csv"))
            .Select(line => line.Split(',')[0]).ToHashSet(StringComparer.Ordinal);
        Assert.DoesNotContain(WorkbenchRules.EyeExpressionKeys, k => !known.Contains(k));
    }

    /// <summary>사용자 결정(2026-12-06): 체위·포즈는 그 장면과 함께 둔다. 공용 축으로 보내면 다른 장면의 체위가 붙는다.</summary>
    [Fact]
    public void PoseAndPosition_StayInTheirImagesScene()
    {
        var a = Image("a", ("sitting", .9f), ("missionary", .9f));
        var b = Image("b", ("missionary", .9f));
        var c = Image("c", ("cowgirl_position", .9f));
        var ps = Judge(new(), a, b, c);
        var sitting = One(ps, "sitting");
        Assert.Equal(WorkbenchColumn.Scene, sitting.Column);
        Assert.Equal(new[] { a.Id }, sitting.ImageIds);
        // 3장 중 2장 — 다른 태그라면 절반 기준으로 고정이지만, 체위는 모든 장에 나와야만 고정이다.
        var missionary = One(ps, "missionary");
        Assert.Equal(WorkbenchColumn.Scene, missionary.Column);
        Assert.Equal(new[] { a.Id, b.Id }, missionary.ImageIds);
        Assert.Equal("3장 중 2장 · 체위 → 장면", missionary.Reason);
        Assert.Equal(new[] { c.Id }, One(ps, "cowgirl_position").ImageIds);
    }

    [Fact]
    public void PoseInEveryImage_IsFixed()
    {
        var tags = new[] { ("sitting", .9f) };
        var p = One(Judge(new(), Image("a", tags), Image("b", tags)), "sitting");
        Assert.Equal(WorkbenchColumn.Fixed, p.Column);
        Assert.Equal("2장 중 2장 · 포즈 → 고정", p.Reason);
    }

    [Fact]
    public void FormatTags_AreExcluded()
    {
        var ps = Judge(new(), Image("a", ("comic", .9f), ("monochrome", .9f), ("speech_bubble", .9f), ("korean_text", .9f),
            ("page_number", .9f), ("masterpiece", .9f)));
        Assert.All(ps, p => Assert.Equal(WorkbenchColumn.Excluded, p.Column));
        Assert.Equal("형식 → 제외", One(ps, "comic").Reason);
        Assert.Equal("형식 → 제외", One(ps, "speech_bubble").Reason); // 사전 그룹이 없어도 목록으로 잡힌다
        Assert.Equal("형식 → 제외", One(ps, "page_number").Reason);
        Assert.Equal("품질 → 제외", One(ps, "masterpiece").Reason);
    }

    /// <summary>사용자 결정(2026-12-06): 사전의 "형식" 분류라도 그림 속에 보이는 것(효과선·연기·얼굴 없는 남자·문양)은 남긴다.</summary>
    [Fact]
    public void VisibleTagsInFormatGroup_AreKept()
    {
        var ps = Judge(new(), Image("a", ("motion_lines", .9f), ("smoke", .9f), ("faceless_male", .9f), ("tribal", .9f)));
        Assert.Equal(4, ps.Count);
        Assert.All(ps, p => Assert.Equal(WorkbenchColumn.Fixed, p.Column));
    }

    [Theory]
    [InlineData("signature", true)]
    [InlineData("Artist Name", true)]
    [InlineData("1990s_(style)", true)]
    [InlineData("dakimakura_(medium)", true)]
    [InlineData("spoken_heart", true)]
    [InlineData("twitter_username", true)]
    [InlineData("white_border", true)]
    [InlineData("2koma", true)]
    [InlineData("name_connection", true)]
    [InlineData("genderswap_(mtf)", true)]
    [InlineData("2021", true)]
    [InlineData("doujin_cover", true)]
    [InlineData("69", false)]               // 체위
    [InlineData("nude_cover", false)]       // 노출
    [InlineData("bun_cover", false)]        // 머리 장식
    [InlineData("jack-o'_challenge", false)] // 자세
    [InlineData("chaldea_logo", false)]     // 옷에 그려진 문장
    [InlineData("motion_lines", false)]
    [InlineData("blood", false)]
    [InlineData("steam", false)]
    public void IsFormat_ListAndNameShapes(string tag, bool expected) =>
        Assert.Equal(expected, FormatTags.IsFormat(TagKey.KeyOf(tag)));

    /// <summary>사용자 요청(2026-12-06): 모자이크 같은 검열 태그는 그림의 처리 방식이라 뺀다. "uncensored"는 반대 뜻이라 남긴다.</summary>
    [Theory]
    [InlineData("censored", true)]
    [InlineData("mosaic_censoring", true)]
    [InlineData("bar_censor", true)]
    [InlineData("heart_censor", true)]
    [InlineData("convenient_censoring", true)]
    [InlineData("censored_nipples", true)]
    [InlineData("identity_censor", true)]
    [InlineData("uncensored", false)]
    [InlineData("nude", false)]
    public void IsCensor_CensorTagsButNotUncensored(string tag, bool expected) =>
        Assert.Equal(expected, FormatTags.IsCensor(TagKey.KeyOf(tag)));

    [Fact]
    public void CensorTags_AreExcludedWithReason()
    {
        var ps = Judge(new(), Image("a", ("mosaic_censoring", .9f), ("bar_censor", .9f), ("uncensored", .9f)));
        Assert.Equal("검열 → 제외", One(ps, "mosaic_censoring").Reason);
        Assert.Equal(WorkbenchColumn.Excluded, One(ps, "bar_censor").Column);
        Assert.Equal(WorkbenchColumn.Fixed, One(ps, "uncensored").Column);
    }

    [Fact]
    public void FormatTagNames_ExistInTagDictionary()
    {
        var known = File.ReadLines(Path.Combine(RepoRoot(), "data", "danbooru.csv"))
            .Select(line => line.Split(',')[0]).ToHashSet(StringComparer.Ordinal);
        Assert.DoesNotContain(FormatTags.Names, n => !known.Contains(n));
    }

    private static string RepoRoot()
    {
        for (var dir = new DirectoryInfo(AppContext.BaseDirectory); dir != null; dir = dir.Parent)
            if (File.Exists(Path.Combine(dir.FullName, "data", "danbooru.csv"))) return dir.FullName;
        throw new DirectoryNotFoundException("data/danbooru.csv를 찾지 못했습니다.");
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
