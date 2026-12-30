using System.Text.Json;
using DanbooruTagGen.Core.Generation;
using DanbooruTagGen.Core.Models;
using DanbooruTagGen.Core.Persistence;
using DanbooruTagGen.Core.Workbench;
using DanbooruTagGen.Core.Workbench.Reading;
using static DanbooruTagGen.Tests.TagJudgeTests;

namespace DanbooruTagGen.Tests;

/// <summary>옷 · 부가 요소를 컨셉 것 · 그림대로 · 빼기로(설계 2026-12-28 Q — 사용자: "의상과 부가적인 것이 컨셉의 일원인지 빼야 할지 넣어야 할지 AI가 보기에 모호하다").</summary>
public class ConceptPartsTests
{
    internal static FakeTagLookup PartsLookup() => Lookup()
        .Add("school_uniform", 100, "교복", "의상")
        .Add("skirt", 100, "의상")
        .Add("choker", 100, "의상")
        .Add("hat", 100, "의상")
        .Add("bikini", 100, "의상")
        .Add("open_shirt", 100, "의상")
        .Add("clothes_pull", 100, "의상")
        .Add("skirt_lift", 100, "노출")
        .Add("cup", 100, "소품")
        .Add("dildo", 100, "도구")
        .Add("body_writing", 100, "노출");

    private static WorkbenchContext Ctx(params Pool[] pools) => new(PartsLookup(), new HashSet<string>(), pools.ToDictionary(p => p.Id));

    private static WorkbenchMeta Meta(params AnalyzedImage[] images)
    {
        var meta = new WorkbenchMeta { AnalysisBorn = true, Settings = SplitSettings.NewConcept };
        meta.Images.AddRange(images);
        return meta;
    }

    private static AnalyzedImage Img(string name, params string[] tags) => Image(name, tags.Select(t => (t, .9f)).ToArray());

    private static IEnumerable<AnalyzedImage> Same(int count, params string[] tags) => Enumerable.Range(0, count).Select(i => Img("s" + i, tags));

    [Theory]
    [InlineData("school_uniform", ConceptPart.Clothing)]
    [InlineData("choker", ConceptPart.Clothing)]
    [InlineData("cup", ConceptPart.Extras)]
    [InlineData("dildo", ConceptPart.Extras)]
    [InlineData("tattoo", ConceptPart.Extras)]        // 사전은 '신체'
    [InlineData("body_writing", ConceptPart.Extras)]  // 사전은 '노출'
    [InlineData("(dildo:1.2)", ConceptPart.Extras)]
    public void PartOf_SortsClothingAndExtras(string tag, ConceptPart part) => Assert.Equal(part, ConceptParts.PartOf(tag, PartsLookup()));

    [Theory]
    [InlineData("open_shirt")]    // 사전은 '의상'이지만 벗은 정도
    [InlineData("clothes_pull")]
    [InlineData("skirt_lift")]
    [InlineData("nude")]
    [InlineData("smile")]
    [InlineData("beach")]
    public void PartOf_UndressStatesAndOthers_AreNoPart(string tag) => Assert.Null(ConceptParts.PartOf(tag, PartsLookup()));

    [Fact]
    public void Elsewhere_OnlyLeaveParts()
    {
        Assert.Equal(Elsewhere.None, ConceptParts.AsPictures.Elsewhere);
        Assert.Equal(Elsewhere.Clothing, new ConceptParts(PartUse.Leave, PartUse.Concept).Elsewhere);
        Assert.Equal(Elsewhere.Props, new ConceptParts(PartUse.Picture, PartUse.Leave).Elsewhere);
        Assert.Equal(Elsewhere.Clothing | Elsewhere.Props, new ConceptParts(PartUse.Leave, PartUse.Leave).Elsewhere);
    }

    // 옷은 고르지 않으면 빼기(설계 2026-12-28 R — 사용자: "캐릭터의 의상을 그리게 되어서 아쉬움"). 같은 옷 모음이면 까닭에 컨셉 것으로 바꾸라는 말을 단다.
    [Fact]
    public void Guess_Clothing_SameOutfitInMostPictures_IsLeave_SaysConcept()
    {
        var meta = Meta([.. Same(8, "school_uniform", "skirt", "sitting"), Img("hat", "school_uniform", "skirt", "hat"), Img("x", "bikini")]);
        var (use, why) = ConceptParts.GuessOf(ConceptPart.Clothing, new Recipe(), meta, Ctx());
        Assert.Equal(PartUse.Leave, use);
        Assert.Contains("10장 중 10장", why);
        Assert.Contains("'컨셉 것'으로", why);
    }

    [Fact]
    public void Guess_Clothing_DifferentFewOrNone_IsLeave()
    {
        var choker = Meta(Img("a", "choker", "bikini"), Img("b", "choker", "school_uniform", "skirt"), Img("c", "choker", "maid", "apron"), Img("d", "choker", "dress"));
        var half = Meta([.. Same(5, "school_uniform", "skirt"), .. Same(5, "nude").Select((im, i) => { im.DisplayName = "n" + i; return im; })]);
        foreach (var meta in new[] { choker, half, Meta(Img("a", "school_uniform")), Meta(Img("a", "nude"), Img("b", "nude")) })
        {
            var (use, why) = ConceptParts.GuessOf(ConceptPart.Clothing, new Recipe(), meta, Ctx());
            Assert.Equal(PartUse.Leave, use);
            Assert.Contains("캐릭터 쪽에서", why);
            Assert.DoesNotContain("컨셉 것", why);
        }
    }

    [Fact]
    public void Guess_Extras_SameInMostPictures_IsConcept()
    {
        var (use, why) = ConceptParts.GuessOf(ConceptPart.Extras, new Recipe(), Meta([.. Same(9, "dildo"), Img("x", "cup")]), Ctx());
        Assert.Equal(PartUse.Concept, use);
        Assert.Contains("컨셉 것", why);
    }

    [Fact]
    public void Guess_Extras_DifferInEachPicture_IsPicture()
    {
        var (use, why) = ConceptParts.GuessOf(ConceptPart.Extras, new Recipe(), Meta(Img("a", "cup"), Img("b", "dildo"), Img("c", "tattoo"), Img("d", "body_writing")), Ctx());
        Assert.Equal(PartUse.Picture, use);
        Assert.Contains("그림마다", why);
    }

    [Fact]
    public void Guess_Extras_InHalfThePictures_IsPicture()
    {
        var meta = Meta([.. Same(5, "dildo"), .. Same(5, "nude").Select((im, i) => { im.DisplayName = "n" + i; return im; })]);
        var (use, why) = ConceptParts.GuessOf(ConceptPart.Extras, new Recipe(), meta, Ctx());
        Assert.Equal(PartUse.Picture, use);
        Assert.Contains("10장 중 5장", why);
    }

    [Fact]
    public void Guess_IgnoresTagsTheSplitExcludes()
    {
        // 나누기가 빼는 것(캐릭터 생김새 풀에 든 것 등)은 짐작에서도 세지 않는다 — 남는 것이 한 장에만 있어 그림대로
        var meta = Meta(Img("a", "dildo"), Img("b", "dildo"), Img("c", "dildo", "cup"));
        var looks = new WorkbenchContext(PartsLookup(), new HashSet<string> { "dildo" }, new Dictionary<string, Pool>());
        Assert.Equal(PartUse.Concept, ConceptParts.GuessOf(ConceptPart.Extras, new Recipe(), meta, Ctx()).Use);
        var (use, why) = ConceptParts.GuessOf(ConceptPart.Extras, new Recipe(), meta, looks);
        Assert.Equal(PartUse.Picture, use);
        Assert.Contains("한 장뿐", why);
    }

    [Fact]
    public void Guess_NoTagsOrOnePicture()
    {
        Assert.Equal(PartUse.Picture, ConceptParts.GuessOf(ConceptPart.Extras, new Recipe(), Meta(Img("a", "school_uniform"), Img("b", "school_uniform")), Ctx()).Use);
        Assert.Equal(PartUse.Picture, ConceptParts.GuessOf(ConceptPart.Extras, new Recipe(), Meta(Img("a", "dildo")), Ctx()).Use);
        Assert.Equal(PartUse.Leave, ConceptParts.GuessOf(ConceptPart.Clothing, new Recipe(), Meta(Img("a", "school_uniform")), Ctx()).Use);
    }

    [Fact]
    public void Guess_EnabledClothingAxis_SaysTheAxis_DisabledSaysTheOutfit()
    {
        var outfits = new Pool { Name = "옷", Candidates = { "bikini", "dress", "school_uniform" } };
        var recipe = new Recipe { Slots = { new RandomPoolSlot { Label = "옷 축", PoolId = outfits.Id } } };
        var meta = Meta([.. Same(4, "school_uniform", "skirt")]);
        var (use, why) = ConceptParts.GuessOf(ConceptPart.Clothing, recipe, meta, Ctx(outfits));
        Assert.Equal(PartUse.Leave, use);
        Assert.Contains("옷 축", why);
        Assert.Equal(PartUse.Picture, ConceptParts.GuessOf(ConceptPart.Extras, recipe, meta, Ctx(outfits)).Use);   // 옷 축은 부가 요소가 아니다

        ((RandomPoolSlot)recipe.Slots[0]).IsEnabled = false;
        (use, why) = ConceptParts.GuessOf(ConceptPart.Clothing, recipe, meta, Ctx(outfits));
        Assert.Equal(PartUse.Leave, use);
        Assert.DoesNotContain("옷 축", why);
        Assert.Contains("'컨셉 것'으로", why);
    }

    [Fact]
    public void Guess_ToyAxis_LeavesExtras()
    {
        var toys = new Recipe { Slots = { new RandomPoolSlot { Label = "도구", Tags = { "dildo", "cup" } } } };
        Assert.Equal(PartUse.Leave, ConceptParts.GuessOf(ConceptPart.Extras, toys, Meta([.. Same(3, "dildo")]), Ctx()).Use);
    }

    /// <summary>사전을 찾은 횟수를 센다.</summary>
    private sealed class CountingLookup(ITagLookup inner) : ITagLookup
    {
        public int Calls { get; private set; }

        public Tag? Lookup(string tagName)
        {
            Calls++;
            return inner.Lookup(tagName);
        }
    }

    /// <summary>짐작은 [문제 있는 줄 모두 고치기] 등에서 줄마다 화면 스레드에서 돈다(설계 2026-12-28 AE — 그림 300장에서 한 번 17ms, 줄마다 여러 번).
    /// 같은 태그는 그림이 몇 장이든 사전을 한 번만 찾고, 두 칸(옷 · 부가 요소)을 한 번에 훑는다.</summary>
    [Fact]
    public void Guess_LooksUpEachTagOnce_HoweverManyPictures()
    {
        int CallsFor(int pictures)
        {
            var lookup = new CountingLookup(PartsLookup());
            var meta = Meta([.. Same(pictures, "school_uniform", "skirt", "dildo", "smile", "nude")]);
            var (clothing, extras) = ConceptParts.GuessWhy(new Recipe(), meta, new WorkbenchContext(lookup, new HashSet<string>(), new Dictionary<string, Pool>()));
            Assert.Equal(PartUse.Leave, clothing.Use);
            Assert.Equal(PartUse.Concept, extras.Use);
            return lookup.Calls;
        }
        int few = CallsFor(3);
        Assert.Equal(few, CallsFor(300));
    }

    [Fact]
    public void Guess_TwoAxesOfOnePart_SaysTheFirst()
    {
        var recipe = new Recipe { Slots = { new RandomPoolSlot { Label = "첫 도구", Tags = { "dildo", "cup" } }, new RandomPoolSlot { Label = "둘째 도구", Tags = { "cup" } } } };
        var (_, extras) = ConceptParts.GuessWhy(recipe, Meta([.. Same(3, "dildo")]), Ctx());
        Assert.Equal(PartUse.Leave, extras.Use);
        Assert.Contains("첫 도구", extras.Why);
        Assert.DoesNotContain("둘째 도구", extras.Why);
    }

    [Fact]
    public void Guess_CountsOnlyScoresAboveTheThreshold()
    {
        var meta = Meta();
        float at = meta.Settings.Threshold;
        meta.Images.AddRange(Enumerable.Range(0, 4).Select(i => Image("t" + i, ("dildo", at), ("cup", at + 0.01f))));
        var (_, extras) = ConceptParts.GuessWhy(new Recipe(), meta, Ctx());
        Assert.Equal(PartUse.Concept, extras.Use);
        meta.Images.Clear();
        meta.Images.AddRange(Enumerable.Range(0, 4).Select(i => Image("t" + i, ("dildo", at))));
        Assert.Equal(PartUse.Picture, ConceptParts.GuessWhy(new Recipe(), meta, Ctx()).Extras.Use);
    }

    [Fact]
    public void GuessWhy_SameAsEachPart()
    {
        var outfits = new Pool { Name = "옷", Candidates = { "bikini", "dress", "school_uniform" } };
        var axes = new Recipe { Slots = { new RandomPoolSlot { Label = "옷 축", PoolId = outfits.Id }, new RandomPoolSlot { Label = "도구", Tags = { "dildo", "cup" } } } };
        var off = new Recipe { Slots = { new RandomPoolSlot { Label = "옷 축", PoolId = outfits.Id, IsEnabled = false } } };
        foreach (var (r, meta, ctx) in new[]
        {
            (new Recipe(), Meta([.. Same(9, "dildo", "school_uniform"), Img("x", "cup")]), Ctx()),
            (new Recipe(), Meta(Img("a", "cup"), Img("b", "dildo"), Img("c", "tattoo")), Ctx()),
            (new Recipe(), Meta([.. Same(2, "skirt"), Img("c", "smile"), Img("d", "choker")]), Ctx()),
            (axes, Meta([.. Same(4, "school_uniform", "cup")]), Ctx(outfits)),
            (off, Meta([.. Same(4, "school_uniform", "cup")]), Ctx(outfits)),
            (new Recipe(), Meta(), Ctx()),
        })
        {
            var (clothing, extras) = ConceptParts.GuessWhy(r, meta, ctx);
            Assert.Equal(ConceptParts.GuessOf(ConceptPart.Clothing, r, meta, ctx), clothing);
            Assert.Equal(ConceptParts.GuessOf(ConceptPart.Extras, r, meta, ctx), extras);
            Assert.Equal(new ConceptParts(clothing.Use, extras.Use), ConceptParts.Guess(r, meta, ctx));
        }
    }

    [Fact]
    public void For_ChosenBeatsGuess()
    {
        var meta = Meta([.. Same(4, "school_uniform", "skirt", "dildo")]);
        Assert.Equal(new ConceptParts(PartUse.Leave, PartUse.Concept), ConceptParts.For(new Recipe(), meta, Ctx()));
        meta.Settings = meta.Settings with { Parts = new(PartUse.Concept, PartUse.Leave) };
        Assert.Equal(new ConceptParts(PartUse.Concept, PartUse.Leave), ConceptParts.For(new Recipe(), meta, Ctx()));
    }

    [Fact]
    public void Settings_RoundTripParts_OldFilesHaveNone()
    {
        var settings = SplitSettings.NewConcept with { Parts = new(PartUse.Concept, PartUse.Leave) };
        var back = JsonSerializer.Deserialize<SplitSettings>(JsonSerializer.Serialize(settings, JsonStore.Options), JsonStore.Options);
        Assert.Equal(settings, back);
        var old = JsonSerializer.Deserialize<SplitSettings>("""{"fixedRatio":1,"threshold":0.35}""", JsonStore.Options)!;
        Assert.Null(old.Parts);
        Assert.Contains("\"clothing\": 1", JsonSerializer.Serialize(settings, JsonStore.Options));   // 저장 파일의 숫자 — 바꾸지 않는다
    }

    [Fact]
    public void WordsOf_ConceptPartsOnly_FromEnabledFixedTags()
    {
        var recipe = new Recipe { Slots =
        {
            new FixedSlot { Tags = { "(A woman waits by the window:1.5)", "maid", "school_uniform", "(skirt:1.1)", "smile", "dildo", "nude" } },
            new FixedSlot { Tags = { "hat" }, IsEnabled = false },
        } };
        var words = ConceptParts.WordsOf(recipe, new(PartUse.Concept, PartUse.Picture), PartsLookup());
        Assert.Equal("maid, skirt", words.Clothing);   // 문장에 못 쓰는 낱말(school uniform)은 낱말 힌트와 같이 빠진다
        Assert.Equal("", words.Extras);
        Assert.Equal(new ConceptWords("", "dildo"), ConceptParts.WordsOf(recipe, new(PartUse.Leave, PartUse.Concept), PartsLookup()));
        Assert.Same(ConceptWords.None, ConceptParts.WordsOf(recipe, ConceptParts.AsPictures, PartsLookup()));
    }

    /// <summary>컨셉 핵심(설계 2026-12-30 AN): 켜진 고정 태그 가운데 장면이 보여 줄 것만, 레시피 순서로. 옷 · 부가 요소 · 벗은 정도 · 사람 수 · 장소 · 생김새 ·
    /// 몸속 보기 · 등급 · 문장은 빼고, 켜진 축이 고르는 칸도 뺀다.</summary>
    [Fact]
    public void CoreOf_KeepsWhatTheSceneShows_AndDropsPartsLooksPlacesAndAxes()
    {
        var recipe = new Recipe { Slots =
        {
            new FixedSlot { Tags = { "(A woman waits by the window:1.5)", "1girl", "maid", "dildo", "nude", "bedroom", "long_hair", "x-ray", "explicit",
                "(sweat:1.2)", "smile", "missionary", "after_sex" } },
            new FixedSlot { Tags = { "trembling" }, IsEnabled = false },
        } };
        var ctx = new WorkbenchContext(PartsLookup(), new HashSet<string>(), new Dictionary<string, Pool>());
        Assert.Equal("sweat, smile, missionary, after sex", ConceptParts.CoreOf(recipe, ctx, Elsewhere.None));
        Assert.Equal("sweat, after sex", ConceptParts.CoreOf(recipe, ctx, Elsewhere.Expression | Elsewhere.Position));
        var many = new Recipe { Slots = { new FixedSlot { Tags = { "trembling", "heavy_breathing", "steam", "saliva", "tears", "wet", "drooling", "panting" } } } };
        Assert.Equal("trembling, heavy breathing, steam, saliva, tears, wet", ConceptParts.CoreOf(many, ctx, Elsewhere.None));
        Assert.Equal("", ConceptParts.CoreOf(new Recipe { Slots = { new FixedSlot { Tags = { "1girl", "maid", "bedroom" } } } }, ctx, Elsewhere.None));
    }

    [Fact]
    public void Leaves_OnlyTheLeftPart()
    {
        var parts = new ConceptParts(PartUse.Leave, PartUse.Concept);
        Assert.True(parts.Leaves("school_uniform", PartsLookup()));
        Assert.False(parts.Leaves("open_shirt", PartsLookup()));   // 벗은 정도는 남는다
        Assert.False(parts.Leaves("dildo", PartsLookup()));        // 컨셉 것은 빼지 않는다
        Assert.False(parts.Leaves("smile", PartsLookup()));
        Assert.True(new ConceptParts(PartUse.Picture, PartUse.Leave).Leaves("tattoo", PartsLookup()));
    }

    // ───── 나누기 ─────

    private static IReadOnlyList<TagPlacement> Judge(ConceptParts parts, params AnalyzedImage[] images) =>
        TagJudge.Judge(images, SplitSettings.NewConcept, PartsLookup(), new HashSet<string>(), parts);

    private static TagPlacement One(IReadOnlyList<TagPlacement> ps, string tag) => ps.Single(p => p.Tag == tag);

    [Fact]
    public void Judge_Concept_HalfOrMoreToFixed_RestExcluded_UndressStaysOnCards()
    {
        var ps = Judge(new(PartUse.Concept, PartUse.Concept),
            Img("a", "school_uniform", "skirt", "hat", "open_shirt", "dildo"), Img("b", "school_uniform", "skirt", "dildo"),
            Img("c", "school_uniform", "nude", "dildo"), Img("d", "school_uniform", "cup"));
        Assert.Equal(WorkbenchColumn.Fixed, One(ps, "school_uniform").Column);
        Assert.Equal(WorkbenchColumn.Fixed, One(ps, "skirt").Column);   // 4장 중 2장 = 절반
        Assert.Equal("4장 중 2장 · 옷(컨셉 것) → 고정", One(ps, "skirt").Reason);
        Assert.Equal(WorkbenchColumn.Excluded, One(ps, "hat").Column);
        Assert.Equal("4장 중 1장 · 옷(컨셉 것, 절반 미만) → 제외", One(ps, "hat").Reason);
        Assert.Equal(WorkbenchColumn.Fixed, One(ps, "dildo").Column);
        Assert.Equal(WorkbenchColumn.Excluded, One(ps, "cup").Column);
        Assert.Equal(WorkbenchColumn.Scene, One(ps, "open_shirt").Column);
        Assert.Equal(WorkbenchColumn.Scene, One(ps, "nude").Column);
    }

    [Fact]
    public void Judge_Leave_AllOfThatPartExcluded_OthersAsBefore()
    {
        var images = new[] { Img("a", "school_uniform", "open_shirt", "dildo", "beach"), Img("b", "school_uniform", "dildo", "bedroom") };
        var ps = Judge(new(PartUse.Leave, PartUse.Picture), images);
        Assert.Equal(WorkbenchColumn.Excluded, One(ps, "school_uniform").Column);
        Assert.Equal("옷(빼기) → 제외", One(ps, "school_uniform").Reason);
        Assert.Equal(WorkbenchColumn.Scene, One(ps, "open_shirt").Column);
        Assert.Equal(WorkbenchColumn.Fixed, One(ps, "dildo").Column);   // 그림대로: 모든 그림이면 고정(예전 그대로)
        Assert.Equal(WorkbenchColumn.Scene, One(ps, "beach").Column);

        var both = Judge(new(PartUse.Leave, PartUse.Leave), images);
        Assert.Equal("부가 요소(빼기) → 제외", One(both, "dildo").Reason);
    }

    [Fact]
    public void Judge_NoParts_IsAsBefore_AndSettingsPartsAreUsed()
    {
        var images = new[] { Img("a", "school_uniform", "skirt"), Img("b", "school_uniform") };
        var before = TagJudge.Judge(images, SplitSettings.NewConcept, PartsLookup(), new HashSet<string>());
        Assert.Equal(before.Select(p => (p.Tag, p.Column, p.Reason)), Judge(ConceptParts.AsPictures, images).Select(p => (p.Tag, p.Column, p.Reason)));
        Assert.Equal(WorkbenchColumn.Fixed, One(before, "school_uniform").Column);
        Assert.Equal(WorkbenchColumn.Scene, One(before, "skirt").Column);
        var left = TagJudge.Judge(images, SplitSettings.NewConcept with { Parts = new(PartUse.Leave, PartUse.Picture) }, PartsLookup(), new HashSet<string>());
        Assert.Equal(WorkbenchColumn.Excluded, One(left, "school_uniform").Column);
    }

    // ───── 다시 나누기 ─────

    private static IEnumerable<string> CardTags(Recipe r) => r.Slots.OfType<AlternativeSlot>().SelectMany(s => s.Groups).SelectMany(g => g.Tags);
    private static IEnumerable<string> FixedTags(Recipe r) => r.Slots.OfType<FixedSlot>().SelectMany(s => s.Tags);

    [Fact]
    public void Resplit_ChoosingParts_MovesTags_AndBackAgain()
    {
        var recipe = new Recipe();
        var meta = Meta(Img("a", "school_uniform", "skirt", "beach"), Img("b", "school_uniform", "bedroom"), Img("c", "bikini", "night"));
        var ctx = Ctx();
        WorkbenchAssembler.Resplit(recipe, meta, meta.Settings, ctx);
        Assert.DoesNotContain(CardTags(recipe).Concat(FixedTags(recipe)), t => t is "school_uniform" or "skirt" or "bikini");   // 짐작: 옷은 빼기
        Assert.Contains(meta.Excluded, e => e.Tag == "school_uniform" && e.Reason == "옷(빼기) → 제외");

        WorkbenchAssembler.Resplit(recipe, meta, meta.Settings with { Parts = new(PartUse.Concept, PartUse.Picture) }, ctx);
        Assert.Contains("school_uniform", FixedTags(recipe));
        Assert.DoesNotContain("school_uniform", CardTags(recipe));
        Assert.DoesNotContain("bikini", CardTags(recipe).Concat(FixedTags(recipe)));
        Assert.Contains(meta.Excluded, e => e.Tag == "bikini" && e.Reason.Contains("컨셉 것, 절반 미만"));
        Assert.Contains("beach", CardTags(recipe));

        WorkbenchAssembler.Resplit(recipe, meta, meta.Settings with { Parts = new(PartUse.Leave, PartUse.Picture) }, ctx);
        Assert.DoesNotContain(CardTags(recipe).Concat(FixedTags(recipe)), t => t is "school_uniform" or "skirt" or "bikini");

        WorkbenchAssembler.Resplit(recipe, meta, meta.Settings with { Parts = ConceptParts.AsPictures }, ctx);
        Assert.Equal(2, CardTags(recipe).Count(t => t == "school_uniform"));
        Assert.DoesNotContain("school_uniform", FixedTags(recipe));
    }

    [Fact]
    public void Resplit_RemembersThePartsItUsed_MetaFilesKeepIt()
    {
        var recipe = new Recipe();
        var meta = Meta([.. Same(4, "school_uniform", "skirt")]);
        Assert.Null(meta.SplitParts);
        WorkbenchAssembler.Resplit(recipe, meta, meta.Settings, Ctx());
        Assert.Equal(new ConceptParts(PartUse.Leave, PartUse.Picture), meta.SplitParts);   // 그때의 짐작
        Assert.Null(meta.Settings.Parts);
        WorkbenchAssembler.Resplit(recipe, meta, meta.Settings with { Parts = new(PartUse.Leave, PartUse.Leave) }, Ctx());
        Assert.Equal(new ConceptParts(PartUse.Leave, PartUse.Leave), meta.SplitParts);

        var opened = new WorkbenchMeta();   // 연 레시피도 다시 나눌 때 남긴다
        opened.Images.Add(Img("a", "school_uniform"));
        WorkbenchAssembler.Resplit(new Recipe(), opened, opened.Settings, Ctx());
        Assert.Equal(new ConceptParts(PartUse.Leave, PartUse.Picture), opened.SplitParts);

        var back = JsonSerializer.Deserialize<WorkbenchMeta>(JsonSerializer.Serialize(meta, JsonStore.Options), JsonStore.Options)!;
        Assert.Equal(meta.SplitParts, back.SplitParts);
        Assert.Null(JsonSerializer.Deserialize<WorkbenchMeta>("""{"schemaVersion":1}""", JsonStore.Options)!.SplitParts);   // 예전 파일
    }

    /// <summary>다시 나누기는 분석이 넣은 칸에서만 걷는다 — 사용자가 만든 축의 후보 · 고정에 둔 같은 태그는 남는다(전에는 칸을 가리지 않고 지웠다).</summary>
    [Fact]
    public void Resplit_TakesBackOnlyFromTheColumnItFilled()
    {
        var recipe = new Recipe();
        // 부가 요소로 본다 — 옷은 고르지 않으면 늘 빼기라(설계 2026-12-28 R) 카드에 들어가지 않는다
        var meta = Meta(Img("a", "cup", "beach"), Img("b", "dildo", "bedroom"));
        WorkbenchAssembler.Resplit(recipe, meta, meta.Settings, Ctx());
        Assert.Contains("cup", CardTags(recipe));
        var axis = new RandomPoolSlot { Label = "소품 축", IsEnabled = false, Tags = { "cup", "dildo" } };
        recipe.Slots.Add(axis);
        recipe.Slots.Insert(0, new FixedSlot { Tags = { "beach" } });   // 손으로 둔 것(핀 없이) — 카드에도 분석이 넣었다
        WorkbenchAssembler.Resplit(recipe, meta, meta.Settings, Ctx());
        Assert.Equal(new[] { "cup", "dildo" }, axis.Tags);
        Assert.Contains("beach", FixedTags(recipe));
        Assert.Equal(1, CardTags(recipe).Count(t => t == "cup"));   // 카드에는 다시 한 번만

        axis.IsEnabled = true;   // 켜면 짐작이 빼기 — 다시 나눠도 축의 후보는 그대로, 카드에서만 빠진다
        WorkbenchAssembler.Resplit(recipe, meta, meta.Settings, Ctx());
        Assert.Equal(new[] { "cup", "dildo" }, axis.Tags);
        Assert.DoesNotContain("cup", CardTags(recipe));
        Assert.Equal(new ConceptParts(PartUse.Leave, PartUse.Leave), meta.SplitParts);
    }

    [Fact]
    public void Resplit_Guess_ClothingAxisLeavesCardClothing()
    {
        var outfits = new Pool { Name = "옷", Candidates = { "bikini", "dress" } };
        var recipe = new Recipe { Slots = { new RandomPoolSlot { Label = "옷 축", PoolId = outfits.Id } } };
        var meta = Meta(Img("a", "school_uniform", "beach"), Img("b", "bikini", "bedroom"));
        WorkbenchAssembler.Resplit(recipe, meta, meta.Settings, Ctx(outfits));
        Assert.DoesNotContain(CardTags(recipe), t => t is "school_uniform" or "bikini");
        Assert.Contains("beach", CardTags(recipe));
        Assert.Null(meta.Settings.Parts);   // 짐작은 남기지 않는다
    }

    [Fact]
    public void AppendImages_OpenedRecipe_ConceptAndLeaveKeepCardsFree_FixedIsTheUsers()
    {
        var recipe = new Recipe { Slots = { new FixedSlot { Tags = { "school_uniform" } }, new AlternativeSlot { Label = "장면" } } };
        var meta = new WorkbenchMeta { Settings = new SplitSettings(Parts: new(PartUse.Concept, PartUse.Leave)) };
        var images = new[] { Img("a", "school_uniform", "hat", "dildo", "beach") };
        meta.Images.AddRange(images);
        WorkbenchAssembler.AppendImages(recipe, meta, images, 0, Ctx());
        Assert.Equal(new[] { "school_uniform" }, FixedTags(recipe));
        Assert.Equal(new[] { "beach" }, CardTags(recipe).Where(t => !AnimaTags.IsSafetyRaw(t)));
        Assert.Contains(meta.Excluded, e => e.Tag == "hat" && e.Reason == "옷(컨셉 것, 고정에 없음) → 제외");
        Assert.Contains(meta.Excluded, e => e.Tag == "dildo" && e.Reason == "부가 요소(빼기) → 제외");
    }
}
