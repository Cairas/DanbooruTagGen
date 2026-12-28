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
        .Add("sweat", 100, "땀", "분비물")
        .Add("dress", 100, "의상")
        .Add("nude", 100)
        .Add("cat_ears", 100, "신체")
        .Add("tail", 100, "신체")
        .Add("freckles", 100, "신체")
        .Add("dark_skin", 100, "신체")
        .Add("dark-skinned_male", 100, "신체")
        .Add("navel", 100, "신체")
        .Add("tattoo", 100, "신체")
        .Add("curvy", 100, "신체")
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
        var ps = Judge(new(0.5), Image("a", ("sweat", .9f)), Image("b", ("sweat", .9f)), Image("c"));
        Assert.Equal(WorkbenchColumn.Fixed, One(ps, "sweat").Column);
    }

    [Fact]
    public void ThreeImages_AllRatio_TwoOfThreeIsScene()
    {
        var ps = Judge(new(1.0), Image("a", ("sweat", .9f)), Image("b", ("sweat", .9f)), Image("c"));
        var sweat = One(ps, "sweat");
        Assert.Equal(WorkbenchColumn.Scene, sweat.Column);
        Assert.Equal(2, sweat.ImageIds.Count);
    }

    [Fact]
    public void FiveImages_ThirdRatio_TwoOfFiveIsFixed()
    {
        var ps = Judge(new(1 / 3.0), Image("a", ("sweat", .9f)), Image("b", ("sweat", .9f)), Image("c"), Image("d"), Image("e"));
        Assert.Equal(WorkbenchColumn.Fixed, One(ps, "sweat").Column);
    }

    /// <summary>옷 · 장소 · 입었는지는 체위처럼: 모든 그림에 있어야 고정, 아니면 나온 그림의 카드에(절반 기준이어도).
    /// 절반 기준으로 고정하면 그 옷이 아닌 그림의 장면 문장과 한 줄에서 부딪힌다.</summary>
    [Theory]
    [InlineData("dress")]
    [InlineData("beach")]
    [InlineData("nude")]
    public void ClothesPlaceAndNudity_AreFixedOnlyWhenInAllImages(string tag)
    {
        var two = One(Judge(new(0.5), Image("a", (tag, .9f)), Image("b", (tag, .9f)), Image("c")), tag);
        Assert.Equal(WorkbenchColumn.Scene, two.Column);
        Assert.Equal(2, two.ImageIds.Count);
        Assert.Equal(WorkbenchColumn.Fixed, One(Judge(new(0.5), Image("a", (tag, .9f)), Image("b", (tag, .9f))), tag).Column);
    }

    /// <summary>캐릭터의 몸 특징은 빼고, 같은 "신체" 분류의 노출 · 꾸밈과 남자 쪽 특징은 남긴다.</summary>
    [Fact]
    public void BodyTraits_AreExcluded_ButExposureDecorationAndPartnerStay()
    {
        var all = new[] { ("cat_ears", .9f), ("tail", .9f), ("freckles", .9f), ("dark_skin", .9f), ("dark-skinned_male", .9f), ("navel", .9f), ("tattoo", .9f) };
        var ps = Judge(new(), Image("a", all), Image("b", all));
        foreach (var tag in new[] { "cat_ears", "tail", "freckles", "dark_skin" })
            Assert.Equal((WorkbenchColumn.Excluded, "몸 특징 → 제외"), (One(ps, tag).Column, One(ps, tag).Reason));
        foreach (var tag in new[] { "dark-skinned_male", "navel", "tattoo" })
            Assert.Equal(WorkbenchColumn.Fixed, One(ps, tag).Column);
    }

    [Theory]
    [InlineData("long_hair", true)]
    [InlineData("blue_eyes", true)]
    [InlineData("cat_ears", true)]
    [InlineData("dark_skin", true)]
    [InlineData("dark-skinned_male", false)]
    [InlineData("navel", false)]
    [InlineData("closed_eyes", false)]
    [InlineData("maid", false)]
    public void IsCharacterLook(string tag, bool look) =>
        Assert.Equal(look, TagJudge.IsCharacterLook(tag, Lookup(), NoAppearance));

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

    /// <summary>사용자 결정(2026-12-06, 12-22에 바꿈): 머리 · 눈 · 머리 모양에 더해 체형 같은 몸 특징도 뺀다. 문신 같은 꾸밈은 빈도대로 남는다.</summary>
    [Fact]
    public void HairEyesHairstyleAndBodyTraits_AreExcluded_DecorationGoesByFrequency()
    {
        var keys = TagJudge.AppearanceKeys(AppearancePools());
        var ps = TagJudge.Judge(new[] { Image("a", ("long_hair", .9f), ("blue_eyes", .9f), ("ponytail", .9f), ("curvy", .9f), ("tattoo", .9f)) },
            new(), Lookup(), keys);
        foreach (var tag in new[] { "long_hair", "blue_eyes", "ponytail" })
        {
            Assert.Equal(WorkbenchColumn.Excluded, One(ps, tag).Column);
            Assert.Equal("외모 → 제외", One(ps, tag).Reason);
        }
        Assert.Equal(WorkbenchColumn.Excluded, One(ps, "curvy").Column);
        Assert.Equal("몸 특징 → 제외", One(ps, "curvy").Reason);
        Assert.Equal(WorkbenchColumn.Fixed, One(ps, "tattoo").Column);
    }

    /// <summary>사용자 결정(2026-12-22): 몸 특징(피부색 등)은 빼고, 드러난 몸(배꼽 등)은 나온 그림의 장면으로 간다.</summary>
    [Fact]
    public void ExposureTagInOneOfTwoImages_GoesToThatScene_BodyTraitIsExcluded()
    {
        var keys = TagJudge.AppearanceKeys(AppearancePools());
        var a = Image("a", ("sweat", .9f), ("navel", .9f), ("dark_skin", .9f));
        var b = Image("b", ("sweat", .9f));
        var ps = TagJudge.Judge(new[] { a, b }, new(), Lookup(), keys);
        var navel = One(ps, "navel");
        Assert.Equal(WorkbenchColumn.Scene, navel.Column);
        Assert.Equal(new[] { a.Id }, navel.ImageIds);
        Assert.Equal(WorkbenchColumn.Excluded, One(ps, "dark_skin").Column);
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
        var ps = Judge(new(0.5), Image("a", ("sweat", .9f)), Image("b", ("sweat", .9f)), Image("c"));
        var p = One(ps, "sweat");
        Assert.Equal("3장 중 2장 · 분비물 → 고정", p.Reason);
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

    // 몸속 보기(설계 2026-12-25): x-ray · cross-section은 프로젝트에서 쓰지 않기로 했다(2026-08-02) — 기본은 제외, 까닭을 보인다(옮기면 쓸 수 있다)
    [Theory]
    [InlineData("x-ray")]
    [InlineData("cross-section")]
    [InlineData("uterus")]
    [InlineData("sperm_cell")]
    [InlineData("impregnation")]
    [InlineData("internal_cumshot")]   // 단부루 위키: "cross-sectional or x-ray view" (D 작업 조사)
    [InlineData("anal_cross-section")]
    public void InsideViewTags_AreExcludedWithTheReason(string tag)
    {
        var p = One(Judge(new(), Image("a", (tag, .9f)), Image("b", (tag, .9f))), tag);
        Assert.Equal(WorkbenchColumn.Excluded, p.Column);
        Assert.Equal("몸속 보기 → 제외", p.Reason);
        Assert.False(TagJudge.IsCharacterLook(tag, Lookup(), NoAppearance));   // 묘사 힌트에는 남는다 — 묘사가 알아야 뺀다
    }

    [Fact]
    public void WombTattoo_IsNotAnInsideView() =>
        Assert.NotEqual(WorkbenchColumn.Excluded, One(Judge(new(), Image("a", ("womb_tattoo", .9f))), "womb_tattoo").Column);

    [Fact]
    public void AppearanceKeys_IgnoreBodyPools()
    {
        var keys = TagJudge.AppearanceKeys(AppearancePools());
        Assert.Equal(new HashSet<string> { "ponytail", "long_hair" }, keys);
    }

    /// <summary>사전 분류로 걸러지지 않던 생김새 · 캐릭터 특징(설계 2026-12-28 R — 사용자 "머리색 및 특징"): 분류 없는 머리색 · 눈썹 모양은 외모,
    /// 헤일로 · 송곳니 · 피부색 · 몸 주근깨 · 마른 체형 · 한쪽 날개는 몸 특징. 표정인 눈썹 · 형식 · 음모 · 가짜 날개는 그대로.</summary>
    [Theory]
    [InlineData("light_brown_hair", null, "외모")]
    [InlineData("dark_blue_hair", null, "외모")]
    [InlineData("thick_eyebrows", "표정", "외모")]
    [InlineData("short_eyebrows", "표정", "외모")]
    [InlineData("forked_eyebrows", "표정", "외모")]
    [InlineData("curly_eyebrows", "표정", "외모")]
    [InlineData("halo", "소품", "몸 특징")]
    [InlineData("blue_halo", "의상", "몸 특징")]
    [InlineData("broken_halo", "의상", "몸 특징")]
    [InlineData("fang", "표정", "몸 특징")]
    [InlineData("fangs", "표정", "몸 특징")]
    [InlineData("skin_fang", "표정", "몸 특징")]
    [InlineData("fang_out", "표정", "몸 특징")]
    [InlineData("very_dark_skin", "신체", "몸 특징")]
    [InlineData("black_skin", "신체", "몸 특징")]
    [InlineData("pink_skin", "신체", "몸 특징")]
    [InlineData("yellow_skin", "신체", "몸 특징")]
    [InlineData("orange_skin", "신체", "몸 특징")]
    [InlineData("gradient_skin", "신체", "몸 특징")]
    [InlineData("patchwork_skin", "신체", "몸 특징")]
    [InlineData("body_freckles", "신체", "몸 특징")]
    [InlineData("skinny", "신체", "몸 특징")]
    [InlineData("single_wing", "신체", "몸 특징")]
    public void Classify_ExcludesLeakedLooks(string tag, string? group, string reason)
    {
        var lookup = new FakeTagLookup();
        if (group is not null) lookup.Add(tag, 100, group); else lookup.Add(tag, 100);
        var c = TagJudge.Classify(tag, lookup, NoAppearance);
        Assert.Equal((TagKind.Excluded, reason), (c.Kind, c.ExcludeReason));
        Assert.True(TagJudge.IsCharacterLook(tag, lookup, NoAppearance));
    }

    [Theory]
    [InlineData("v-shaped_eyebrows", "표정", TagKind.Variation)]
    [InlineData("raised_eyebrows", "표정", TagKind.Variation)]
    [InlineData("no_halo", "형식", TagKind.ByFrequency)]
    [InlineData("blonde_pubic_hair", "노출", TagKind.ByFrequency)]
    [InlineData("pubic_hair", "신체", TagKind.ByFrequency)]
    [InlineData("fake_wings", "의상", TagKind.SceneBound)]
    [InlineData("hair_brush", "소품", TagKind.ByFrequency)]
    public void Classify_KeepsLookAlikes(string tag, string group, TagKind kind)
    {
        var lookup = new FakeTagLookup().Add(tag, 100, group);
        Assert.Equal(kind, TagJudge.Classify(tag, lookup, NoAppearance).Kind);
    }

    // 헤일로 · 송곳니는 캐릭터 표식 — 없음 · 가짜(머리띠 소품)는 아니다.
    [Theory]
    [InlineData("halo", true)]
    [InlineData("broken_halo", true)]
    [InlineData("fangs_out", true)]
    [InlineData("no_halo", false)]
    [InlineData("fake_halo", false)]
    [InlineData("halo_(object)", false)]
    public void CharacterMark_HaloAndFangsOnly(string key, bool mark) => Assert.Equal(mark, WorkbenchRules.IsCharacterMark(key));
}
