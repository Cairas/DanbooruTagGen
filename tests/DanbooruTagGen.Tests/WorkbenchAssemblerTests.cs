using System.Text.Json;
using DanbooruTagGen.Core.Generation;
using DanbooruTagGen.Core.Models;
using DanbooruTagGen.Core.Persistence;
using DanbooruTagGen.Core.Workbench;
using DanbooruTagGen.Core.Workbench.Reading;
using static DanbooruTagGen.Tests.TagJudgeTests;

namespace DanbooruTagGen.Tests;

public class WorkbenchAssemblerTests
{
    private static WorkbenchContext Ctx(params Pool[] pools) =>
        new(Lookup(), new HashSet<string>(), pools.ToDictionary(p => p.Id));

    private static WorkbenchMeta Meta(params AnalyzedImage[] images)
    {
        var meta = new WorkbenchMeta { AnalysisBorn = true };
        meta.Images.AddRange(images);
        return meta;
    }

    private static void Apply(Recipe r, WorkbenchMeta m, WorkbenchContext ctx) =>
        WorkbenchAssembler.ApplyNew(r, m, TagJudge.Judge(m.Images, m.Settings, ctx.Lookup, ctx.AppearanceKeys), ctx);

    private static FixedSlot FixedOf(Recipe r) => r.Slots.OfType<FixedSlot>().First();
    private static AlternativeSlot SceneOf(Recipe r, int ordinal = 0) => r.Slots.OfType<AlternativeSlot>().ElementAt(ordinal);
    private static AlternativeGroup Card(Recipe r, string label) => r.Slots.OfType<AlternativeSlot>().SelectMany(s => s.Groups).Single(g => g.Label == label);

    [Fact]
    public void ApplyNew_ThreeImages_BuildsFixedSceneAndAxes_InOrder()
    {
        var meta = Meta(
            Image("a", ("maid", .9f), ("beach", .9f), ("smile", .9f), ("sitting", .9f)),
            Image("b", ("maid", .9f), ("bedroom", .9f), ("blush", .9f)),
            Image("c", ("maid", .9f), ("night", .9f), ("sitting", .9f)));
        var r = new Recipe();
        Apply(r, meta, Ctx());

        Assert.Collection(r.Slots,
            s => { var f = Assert.IsType<FixedSlot>(s); Assert.Equal("고정", f.Label); Assert.Equal(new[] { "maid" }, f.Tags); },
            s =>
            {
                var a = Assert.IsType<AlternativeSlot>(s);
                Assert.Equal("장면", a.Label);
                Assert.Equal(new[] { "a", "b", "c" }, a.Groups.Select(g => g.Label));
                Assert.Equal(new[] { "beach", "sitting" }, a.Groups[0].Tags.Order());
                Assert.Equal(new[] { "bedroom" }, a.Groups[1].Tags);
                Assert.Equal(new[] { "night", "sitting" }, a.Groups[2].Tags.Order());
                Assert.All(a.Groups, g => Assert.Equal(1, g.Weight));
            },
            s =>
            {
                var p = Assert.IsType<RandomPoolSlot>(s);
                Assert.Equal("표정", p.Label);
                Assert.Equal(new[] { "blush", "smile" }, p.Tags.Order());
                Assert.Equal((1, 1, 100), (p.MinCount, p.MaxCount, p.ChancePercent));
            });

        Assert.Equal(3, meta.SceneLinks.Count);
        Assert.Equal(new SceneLink(0, 1, "b", meta.Images[1].Id), meta.SceneLinks[1]);
    }

    [Fact]
    public void ApplyNew_SingleImage_CreatesNoSceneBundle()
    {
        var meta = Meta(Image("a", ("maid", .9f), ("beach", .9f), ("smile", .9f)));
        var r = new Recipe();
        Apply(r, meta, Ctx());
        Assert.Empty(r.Slots.OfType<AlternativeSlot>());
        Assert.Equal(new[] { "beach", "maid" }, FixedOf(r).Tags.Order());
        Assert.Empty(meta.SceneLinks);
    }

    [Fact]
    public void ApplyNew_AxisReusesExistingSlotWithSameMajorityGroup()
    {
        var face = new Pool { Name = "얼굴 풀", Candidates = { "smile", "2::blush" } };
        var r = new Recipe
        {
            Slots =
            {
                new RandomPoolSlot { Label = "얼굴", Tags = { "blush" } },
                new RandomPoolSlot { Label = "x", PoolId = face.Id },
            },
        };
        var meta = Meta(Image("a", ("smile", .9f), ("from_side", .9f)));
        Apply(r, meta, Ctx(face));

        var axes = r.Slots.OfType<RandomPoolSlot>().ToList();
        Assert.Equal(new[] { "얼굴", "x", "시점" }, axes.Select(s => s.Label));
        Assert.Equal(new[] { "blush", "smile" }, axes[0].Tags);
        Assert.Empty(axes[1].Tags);
    }

    [Fact]
    public void ApplyNew_AxisFoundThroughPoolCandidates_DoesNotDuplicatePoolTag()
    {
        var face = new Pool { Name = "얼굴 풀", Candidates = { "smile", "2::blush" } };
        var r = new Recipe { Slots = { new RandomPoolSlot { Label = "x", PoolId = face.Id } } };
        Apply(r, Meta(Image("a", ("blush", .9f))), Ctx(face));
        var axis = Assert.Single(r.Slots.OfType<RandomPoolSlot>());
        Assert.Empty(axis.Tags);
    }

    [Fact]
    public void ApplyNew_DoesNotDuplicateExistingKey()
    {
        var r = new Recipe { Slots = { new FixedSlot { Label = "기본", Tags = { "(maid:1.2)" } } } };
        var meta = Meta(Image("a", ("maid", .9f), ("apron", .9f)));
        Apply(r, meta, Ctx());
        Assert.Equal(new[] { "(maid:1.2)", "apron" }, FixedOf(r).Tags);
        Assert.DoesNotContain(meta.AutoPlaced, a => a.Tag == "maid");
    }

    [Fact]
    public void ApplyNew_RecordsAutoPlacedWithReason()
    {
        var meta = Meta(Image("a", ("maid", .9f), ("beach", .9f), ("long_hair", .9f)), Image("b", ("maid", .9f), ("long_hair", .9f)));
        Apply(new Recipe(), meta, Ctx());
        Assert.Contains(new AutoPlacedTag("maid", WorkbenchColumn.Fixed, "2장 중 2장 · 의상 → 고정"), meta.AutoPlaced);
        Assert.Contains(new AutoPlacedTag("beach", WorkbenchColumn.Scene, "2장 중 1장 · 배경 → 장면"), meta.AutoPlaced);
        Assert.Equal(new ExcludedTag("long_hair", "외모 → 제외", 2), Assert.Single(meta.Excluded));
    }

    private static (Recipe, WorkbenchMeta) SweatInTwoOfThree()
    {
        var meta = Meta(Image("a", ("sweat", .9f), ("beach", .9f)), Image("b", ("sweat", .9f), ("bedroom", .9f)), Image("c", ("night", .9f)));
        var r = new Recipe();
        Apply(r, meta, Ctx());
        return (r, meta);
    }

    [Fact]
    public void Resplit_ChangingRatioMovesTagsBetweenFixedAndScene()
    {
        var (r, meta) = SweatInTwoOfThree();
        Assert.Contains("sweat", FixedOf(r).Tags);

        WorkbenchAssembler.Resplit(r, meta, new SplitSettings(1.0), Ctx());
        Assert.DoesNotContain("sweat", FixedOf(r).Tags);
        Assert.Equal(new[] { "beach", "sweat" }, Card(r, "a").Tags.Order());
        Assert.Equal(new[] { "bedroom", "sweat" }, Card(r, "b").Tags.Order());
        Assert.Equal(new[] { "night" }, Card(r, "c").Tags);
        Assert.Equal(1.0, meta.Settings.FixedRatio);
        Assert.Single(r.Slots.OfType<AlternativeSlot>());

        WorkbenchAssembler.Resplit(r, meta, new SplitSettings(0.5), Ctx());
        Assert.Contains("sweat", FixedOf(r).Tags);
        Assert.DoesNotContain("sweat", Card(r, "a").Tags);
        Assert.Equal(3, SceneOf(r).Groups.Count);
    }

    // 모든 그림에 나오는 태그는 옷이 아닌 것으로 — 옷은 고르지 않으면 빼기라 다시 나누면 빠진다(설계 2026-12-28 R)
    private static WorkbenchMeta ThreePlaces() => Meta(
        Image("a", ("sweat", .9f), ("beach", .9f)), Image("b", ("sweat", .9f), ("bedroom", .9f)), Image("c", ("sweat", .9f), ("night", .9f)));

    private static HashSet<string> Ids(WorkbenchMeta meta, params string[] names) =>
        meta.Images.Where(i => names.Contains(i.DisplayName)).Select(i => i.Id).ToHashSet();

    [Fact]
    public void ImagesOnlyOn_SkipsPicturesAnotherCardStillUses()
    {
        var meta = ThreePlaces();
        var r = new Recipe();
        Apply(r, meta, Ctx());
        var (a, b) = (meta.Images[0].Id, meta.Images[1].Id);
        meta.SceneLinks.Add(new SceneLink(0, 0, "a", b));   // b는 a 카드에도 붙였다
        meta.Images.Add(Image("d", ("sweat", .9f)));          // 어느 카드에도 이어지지 않은 그림

        Assert.Equal([a], WorkbenchAssembler.ImagesOnlyOn(r, meta, [Card(r, "a")]));
        Assert.Equal(new HashSet<string> { a, b }, WorkbenchAssembler.ImagesOnlyOn(r, meta, [Card(r, "a"), Card(r, "b")]));
        Assert.Empty(WorkbenchAssembler.ImagesOnlyOn(r, meta, []));
    }

    [Fact]
    public void DeleteCardsWithPictures_ResplitsFixedFromTheRest()
    {
        var meta = Meta(Image("a", ("beach", .9f)), Image("b", ("sweat", .9f), ("bedroom", .9f)), Image("c", ("sweat", .9f), ("night", .9f)));
        meta.Settings = meta.Settings with { FixedRatio = 1.0 };   // 모든 그림에 나와야 고정 — a를 빼면 sweat가 고정이 된다
        var r = new Recipe();
        Apply(r, meta, Ctx());
        Assert.DoesNotContain("sweat", r.Slots.OfType<FixedSlot>().SelectMany(f => f.Tags));
        Card(r, "c").Tags.Add("sunset");   // 사용자가 넣은 것은 남아야 한다
        var card = Card(r, "a");
        var ids = WorkbenchAssembler.ImagesOnlyOn(r, meta, [card]);
        int at = SceneOf(r).Groups.IndexOf(card);
        SceneOf(r).Groups.RemoveAt(at);
        SceneLinks.OnGroupRemoved(meta, 0, at);

        WorkbenchAssembler.ForgetImages(r, meta, ids, Ctx());

        Assert.Equal(["b", "c"], meta.Images.Select(i => i.DisplayName));
        Assert.Equal(["b", "c"], SceneOf(r).Groups.Select(g => g.Label));
        Assert.Empty(SceneLinks.Orphans(r, meta));
        Assert.Contains("sweat", FixedOf(r).Tags);
        Assert.DoesNotContain("sweat", Card(r, "c").Tags);
        Assert.Contains("night", Card(r, "c").Tags);
        Assert.Contains("sunset", Card(r, "c").Tags);
    }

    [Fact]
    public void Resplit_DoesNotAddATagTheCardAlreadyHasInAnotherForm()
    {
        var meta = ThreePlaces();
        var r = new Recipe();
        Apply(r, meta, Ctx());
        var c = Card(r, "c");
        c.Tags.Remove("night");
        c.Tags.Add("(night:1.2)");   // 사용자가 세기를 붙여 둔 같은 태그
        c.Tags.Add("night_sky");      // 다른 태그 — 열쇠가 다르다

        WorkbenchAssembler.Resplit(r, meta, meta.Settings, Ctx());

        Assert.DoesNotContain("night", Card(r, "c").Tags);
        Assert.Contains("(night:1.2)", Card(r, "c").Tags);
        Assert.Equal(1, Card(r, "a").Tags.Count(t => t == "beach"));
    }

    [Fact]
    public void ForgetImages_EmptySet_ChangesNothing()
    {
        var meta = ThreePlaces();
        var r = new Recipe();
        Apply(r, meta, Ctx());
        Card(r, "a").Tags.Add("sweat");   // 다시 나누면 걷힐 수 있는 모양 — 비면 다시 나누지 않아야 그대로다
        var before = JsonSerializer.Serialize(r.Slots.Select(s => s switch
        {
            FixedSlot f => f.Tags.ToList(),
            AlternativeSlot a => a.Groups.SelectMany(g => g.Tags).ToList(),
            RandomPoolSlot p => p.Tags.ToList(),
            _ => [],
        }));
        var placed = meta.AutoPlaced.Count;

        WorkbenchAssembler.ForgetImages(r, meta, new HashSet<string>(), Ctx());

        Assert.Equal(3, meta.Images.Count);
        Assert.Equal(placed, meta.AutoPlaced.Count);
        Assert.Equal(before, JsonSerializer.Serialize(r.Slots.Select(s => s switch
        {
            FixedSlot f => f.Tags.ToList(),
            AlternativeSlot a => a.Groups.SelectMany(g => g.Tags).ToList(),
            RandomPoolSlot p => p.Tags.ToList(),
            _ => [],
        })));
    }

    [Fact]
    public void RemoveImages_TakesTheirCardsToo_AndKeepsTheOthersLinked()
    {
        var meta = ThreePlaces();
        var r = new Recipe();
        Apply(r, meta, Ctx());
        var b = meta.Images[1].Id;
        meta.AutoSentences.Add(new AutoSentence(b, "a sentence", "문장"));
        meta.KeptTogether[b] = 1;
        Card(r, "c").Tags.Add("sunset");   // 사용자가 넣은 것은 남아야 한다

        WorkbenchAssembler.RemoveImages(r, meta, Ids(meta, "b"), Ctx());

        Assert.Equal(["a", "c"], SceneOf(r).Groups.Select(g => g.Label));
        Assert.Equal(["a", "c"], meta.Images.Select(i => i.DisplayName));
        Assert.Empty(SceneLinks.Orphans(r, meta));
        Assert.Contains("night", Card(r, "c").Tags);
        Assert.Contains("sunset", Card(r, "c").Tags);
        Assert.Equal(["sweat"], FixedOf(r).Tags);
        Assert.Empty(meta.AutoSentences);
        Assert.Empty(meta.KeptTogether);
    }

    [Fact]
    public void RemoveImages_DoesNotMakeCardsForPicturesWhoseCardWasDeleted()
    {
        var meta = ThreePlaces();
        var r = new Recipe();
        Apply(r, meta, Ctx());
        SceneOf(r).Groups.RemoveAt(0);
        SceneLinks.OnGroupRemoved(meta, 0, 0);

        WorkbenchAssembler.RemoveImages(r, meta, Ids(meta, "b"), Ctx());

        Assert.Equal(["c"], SceneOf(r).Groups.Select(g => g.Label));
        Assert.Equal(["a"], SceneLinks.Orphans(r, meta).Select(i => i.DisplayName));
    }

    [Fact]
    public void RemoveImages_InAnOpenedRecipe_LeavesTheUsersOwnPartsAlone()
    {
        var r = new Recipe();
        r.Slots.Add(new FixedSlot { Label = "기본", Tags = { "1girl" } });
        r.Slots.Add(new AlternativeSlot { Label = "내 장면", Groups = { new AlternativeGroup { Label = "직접", Weight = 2, Tags = { "apron" } } } });
        var images = ThreePlaces().Images;
        var meta = new WorkbenchMeta();
        WorkbenchAssembler.AddAnalyzed(r, meta, images, 0, Ctx());
        Assert.Equal(["직접", "a", "b", "c"], SceneOf(r).Groups.Select(g => g.Label));

        WorkbenchAssembler.RemoveImages(r, meta, Ids(meta, "a", "c"), Ctx());

        Assert.Equal(["직접", "b"], SceneOf(r).Groups.Select(g => g.Label));
        Assert.Equal(["apron"], Card(r, "직접").Tags);
        Assert.Equal(["1girl"], FixedOf(r).Tags);
        Assert.Equal(["bedroom", "sweat"], Card(r, "b").Tags.Order());
        Assert.Empty(SceneLinks.Orphans(r, meta));
    }

    [Fact]
    public void RemoveImages_KeepsACardThatAnotherPictureStillUses()
    {
        var meta = ThreePlaces();
        var r = new Recipe();
        Apply(r, meta, Ctx());
        meta.SceneLinks[1] = meta.SceneLinks[1] with { GroupIndex = 0, GroupLabel = "a" };   // b도 a 카드에 붙였다

        WorkbenchAssembler.RemoveImages(r, meta, Ids(meta, "a"), Ctx());

        Assert.Contains(SceneOf(r).Groups, g => g.Label == "a");
        Assert.Equal(["b", "c"], meta.Images.Select(i => i.DisplayName));
        Assert.Empty(SceneLinks.Orphans(r, meta));
    }

    [Fact]
    public void RemoveImages_AllOfThem_LeavesNoCardsAndNoAutoTags()
    {
        var meta = ThreePlaces();
        var r = new Recipe();
        Apply(r, meta, Ctx());

        WorkbenchAssembler.RemoveImages(r, meta, Ids(meta, "a", "b", "c"), Ctx());

        Assert.Empty(SceneOf(r).Groups);
        Assert.Empty(FixedOf(r).Tags);
        Assert.Empty(meta.Images);
        Assert.Empty(meta.SceneLinks);
    }

    [Fact]
    public void Resplit_KeepsPinnedTagsWhereUserPutThem()
    {
        var (r, meta) = SweatInTwoOfThree();
        FixedOf(r).Tags.Remove("sweat");
        Card(r, "c").Tags.Add("sweat");
        meta.Pin("sweat");
        meta.AutoPlaced.RemoveAll(a => a.Tag == "sweat");

        WorkbenchAssembler.Resplit(r, meta, new SplitSettings(0.5), Ctx());
        Assert.DoesNotContain("sweat", FixedOf(r).Tags);
        Assert.Equal(new[] { "sweat" }, Card(r, "c").Tags.Where(t => t == "sweat"));
        Assert.DoesNotContain("sweat", Card(r, "a").Tags);
    }

    [Fact]
    public void Resplit_KeepsUserAddedTagsUntouched()
    {
        var (r, meta) = SweatInTwoOfThree();
        FixedOf(r).Tags.Add("outdoors");
        Card(r, "a").Tags.Add("sunset");

        WorkbenchAssembler.Resplit(r, meta, new SplitSettings(1.0), Ctx());
        Assert.Contains("outdoors", FixedOf(r).Tags);
        Assert.Contains("sunset", Card(r, "a").Tags);
    }

    [Fact]
    public void Resplit_RemovesOnlyTheAnalysisCopy_KeepingAUserDuplicate()
    {
        var (r, meta) = SweatInTwoOfThree();
        WorkbenchAssembler.Resplit(r, meta, new SplitSettings(1.0), Ctx());
        Card(r, "a").Tags.Add("sweat");   // 사용자가 같은 태그를 한 번 더 넣었다

        WorkbenchAssembler.Resplit(r, meta, new SplitSettings(0.5), Ctx());
        Assert.Contains("sweat", FixedOf(r).Tags);
        Assert.Single(Card(r, "a").Tags, t => t == "sweat");
        Assert.DoesNotContain("sweat", Card(r, "b").Tags);
    }

    [Fact]
    public void ApplyNew_RecordsEachTagAndColumnOnce()
    {
        var meta = Meta(Image("a", ("beach", .9f), ("smile", .9f)), Image("b", ("beach", .9f), ("bedroom", .9f)), Image("c", ("night", .9f)));
        var r = new Recipe();
        Apply(r, meta, Ctx());

        Assert.Equal(meta.AutoPlaced.Count, meta.AutoPlaced.Select(a => (a.Tag, a.Column)).Distinct().Count());
        Assert.Single(meta.AutoPlaced, a => a.Tag == "beach");
    }

    [Fact]
    public void Resplit_ExcludedTrayIsRebuilt_KeepingPinnedEntries()
    {
        var meta = Meta(Image("a", ("long_hair", .9f), ("maid", .9f)));
        var r = new Recipe();
        Apply(r, meta, Ctx());
        FixedOf(r).Tags.Remove("maid");
        meta.Excluded.Add(new ExcludedTag("maid", "손으로 뺌", 1));
        meta.Pin("maid");

        WorkbenchAssembler.Resplit(r, meta, new SplitSettings(0.5, 0.95f), Ctx());
        Assert.Equal(new[] { "maid" }, meta.Excluded.Select(e => e.Tag));
        Assert.DoesNotContain("maid", FixedOf(r).Tags);
    }

    private static Recipe Existing() => new()
    {
        Slots =
        {
            new FixedSlot { Label = "기본", Tags = { "1girl", "(maid:1.2)" } },
            new AlternativeSlot { Label = "장면 A", Groups = { new AlternativeGroup { Label = "g1", Tags = { "kitchen" } } } },
            new AlternativeSlot { Label = "장면 B" },
            new RandomPoolSlot { Label = "표정축", Tags = { "blush" } },
        },
    };

    [Fact]
    public void AppendImages_AddsOneCardPerImage_ToChosenBundle()
    {
        var r = Existing();
        var meta = new WorkbenchMeta();
        var imgs = new[] { Image("x", ("beach", .9f)), Image("y", ("bedroom", .9f)) };
        meta.Images.AddRange(imgs);
        WorkbenchAssembler.AppendImages(r, meta, imgs, 1, Ctx());

        Assert.Single(SceneOf(r, 0).Groups);
        Assert.Equal(new[] { "x", "y" }, SceneOf(r, 1).Groups.Select(g => g.Label));
        Assert.Equal(new[] { "beach" }, SceneOf(r, 1).Groups[0].Tags);
        Assert.Equal(new[] { new SceneLink(1, 0, "x", imgs[0].Id), new SceneLink(1, 1, "y", imgs[1].Id) }, meta.SceneLinks);
        Assert.Equal(new[] { "1girl", "(maid:1.2)" }, FixedOf(r).Tags);
    }

    [Fact]
    public void AppendImages_NoBundle_CreatesSceneBundleAfterFixed()
    {
        var r = new Recipe { Slots = { new FixedSlot { Label = "기본", Tags = { "1girl" } }, new RandomPoolSlot { Label = "포즈", Tags = { "standing" } } } };
        var meta = new WorkbenchMeta();
        var img = Image("x", ("beach", .9f));
        meta.Images.Add(img);
        WorkbenchAssembler.AppendImages(r, meta, new[] { img }, -1, Ctx());
        var alt = Assert.IsType<AlternativeSlot>(r.Slots[1]);
        Assert.Equal("장면", alt.Label);
        Assert.Equal(new[] { "beach" }, alt.Groups.Single().Tags);
    }

    [Fact]
    public void AppendImages_SkipsTagAlreadyInFixed_EvenWhenWeighted()
    {
        var r = Existing();
        var meta = new WorkbenchMeta();
        var img = Image("x", ("maid", .9f), ("beach", .9f), ("1girl", .9f));
        meta.Images.Add(img);
        WorkbenchAssembler.AppendImages(r, meta, new[] { img }, 0, Ctx());
        Assert.Equal(new[] { "beach" }, Card(r, "x").Tags);
        Assert.Contains(new AutoPlacedTag("beach", WorkbenchColumn.Scene, "이미지 추가 · 배경 → 장면"), meta.AutoPlaced);
    }

    [Fact]
    public void AppendImages_VariationTagJoinsAxisOfSameGroup_PoseStaysInCard()
    {
        var r = Existing();
        var meta = new WorkbenchMeta();
        var img = Image("x", ("smile", .9f), ("blush", .9f), ("closed_eyes", .9f), ("sitting", .9f), ("long_hair", .9f));
        meta.Images.Add(img);
        WorkbenchAssembler.AppendImages(r, meta, new[] { img }, 0, Ctx());

        var axes = r.Slots.OfType<RandomPoolSlot>().ToList();
        Assert.Equal(new[] { "표정축" }, axes.Select(a => a.Label));
        Assert.Equal(new[] { "blush", "closed_eyes", "smile" }, axes[0].Tags.Order());
        Assert.Equal(new[] { "sitting" }, Card(r, "x").Tags);
        Assert.Equal("long_hair", Assert.Single(meta.Excluded).Tag);
    }

    private static AnalyzedImage Rated(AnalyzedImage img, string rating)
    {
        foreach (var r in new[] { "general", "sensitive", "questionable", "explicit" }) img.Rating[r] = r == rating ? .7f : .1f;
        return img;
    }

    private static WorkbenchMeta RatedPlaces() => Meta(
        Rated(Image("a", ("maid", .9f), ("beach", .9f)), "explicit"),
        Rated(Image("b", ("maid", .9f), ("bedroom", .9f)), "general"),
        Rated(Image("c", ("maid", .9f), ("night", .9f)), "questionable"));

    private static IEnumerable<string> SafetyIn(IEnumerable<string> tags) => tags.Where(AnimaTags.IsSafetyRaw);

    [Fact]
    public void ApplyNew_PutsEachCardsRatingFirstAmongItsTags()
    {
        var meta = RatedPlaces();
        var r = new Recipe();
        Apply(r, meta, Ctx());

        Assert.Equal(new[] { "explicit", "beach" }, Card(r, "a").Tags);
        Assert.Equal(new[] { "safe", "bedroom" }, Card(r, "b").Tags);
        Assert.Equal(new[] { "nsfw", "night" }, Card(r, "c").Tags);
        Assert.Empty(SafetyIn(FixedOf(r).Tags));
        Assert.Contains(meta.AutoPlaced, a => a.Tag == "explicit" && a.Column == WorkbenchColumn.Scene && a.Reason.Contains("등급"));
    }

    [Fact]
    public void ApplyNew_RatingGoesAfterTheCardsSentences()
    {
        var meta = RatedPlaces();
        var r = new Recipe();
        Apply(r, meta, Ctx());
        Card(r, "a").Tags.Insert(0, "(A woman lies on the sand:1.7)");

        WorkbenchAssembler.Resplit(r, meta, meta.Settings, Ctx());
        Assert.Equal(new[] { "(A woman lies on the sand:1.7)", "explicit", "beach" }, Card(r, "a").Tags);
    }

    [Fact]
    public void ApplyNew_CardWithSeveralPictures_TakesTheStrongestRating()
    {
        var meta = RatedPlaces();
        var r = new Recipe { Slots = { new AlternativeSlot { Label = "장면", Groups = { new AlternativeGroup { Label = "ab", Weight = 1 } } } } };
        meta.SceneLinks.Add(new SceneLink(0, 0, "ab", meta.Images[0].Id));
        meta.SceneLinks.Add(new SceneLink(0, 0, "ab", meta.Images[1].Id));
        Apply(r, meta, Ctx());

        Assert.Equal(new[] { "explicit" }, SafetyIn(Card(r, "ab").Tags));
        Assert.Equal(new[] { "nsfw" }, SafetyIn(Card(r, "c").Tags));
    }

    [Fact]
    public void Resplit_TakesTheRatingOutAndPutsItBack_Once()
    {
        var meta = RatedPlaces();
        var r = new Recipe();
        Apply(r, meta, Ctx());

        WorkbenchAssembler.Resplit(r, meta, new SplitSettings(1.0), Ctx());
        WorkbenchAssembler.Resplit(r, meta, new SplitSettings(0.5), Ctx());
        Assert.Equal(new[] { "explicit" }, SafetyIn(Card(r, "a").Tags));
        Assert.Equal(new[] { "safe" }, SafetyIn(Card(r, "b").Tags));
        Assert.Single(meta.AutoPlaced, a => a.Tag == "explicit");
    }

    [Fact]
    public void Resplit_KeepsTheUsersOwnRating()
    {
        var meta = RatedPlaces();
        var r = new Recipe();
        Apply(r, meta, Ctx());
        Card(r, "a").Tags.Remove("explicit");
        Card(r, "a").Tags.Add("sensitive");     // 사용자가 등급을 바꿨다

        WorkbenchAssembler.Resplit(r, meta, meta.Settings, Ctx());
        Assert.Equal(new[] { "sensitive" }, SafetyIn(Card(r, "a").Tags));
        Assert.Equal(new[] { "nsfw" }, SafetyIn(Card(r, "c").Tags));
    }

    [Fact]
    public void ApplyNew_SkipsPinnedRatings_AndAllOfThemWhenTheFixedSlotHasOne()
    {
        var meta = RatedPlaces();
        meta.Pin("explicit");
        var r = new Recipe();
        Apply(r, meta, Ctx());
        Assert.Empty(SafetyIn(Card(r, "a").Tags));
        Assert.Equal(new[] { "safe" }, SafetyIn(Card(r, "b").Tags));

        var fixedOne = RatedPlaces();
        var r2 = new Recipe { Slots = { new FixedSlot { Label = "고정", Tags = { "sensitive" } } } };
        Apply(r2, fixedOne, Ctx());
        Assert.All(SceneOf(r2).Groups, g => Assert.Empty(SafetyIn(g.Tags)));
        Assert.Equal(new[] { "sensitive" }, SafetyIn(FixedOf(r2).Tags));
    }

    [Fact]
    public void ApplyNew_NoCards_PutsTheStrongestRatingInFixed()
    {
        var meta = Meta(Rated(Image("a", ("sweat", .9f)), "questionable"));
        var r = new Recipe();
        Apply(r, meta, Ctx());

        Assert.Empty(r.Slots.OfType<AlternativeSlot>());
        Assert.Equal(new[] { "nsfw", "sweat" }, FixedOf(r).Tags);
        Assert.Contains(meta.AutoPlaced, a => a.Tag == "nsfw" && a.Column == WorkbenchColumn.Fixed);

        WorkbenchAssembler.Resplit(r, meta, meta.Settings, Ctx());
        Assert.Equal(new[] { "nsfw", "sweat" }, FixedOf(r).Tags);
    }

    [Fact]
    public void ApplyNew_UnratedPictures_GetNoSafetyTag()
    {
        var meta = ThreePlaces();
        var r = new Recipe();
        Apply(r, meta, Ctx());
        var all = r.Slots.OfType<FixedSlot>().SelectMany(f => f.Tags).Concat(r.Slots.OfType<AlternativeSlot>().SelectMany(a => a.Groups).SelectMany(g => g.Tags));
        Assert.Empty(SafetyIn(all));
    }

    [Fact]
    public void AppendImages_OpenedRecipe_RatesOnlyTheNewCards_AndLeavesFixedAlone()
    {
        var r = new Recipe { Slots = { new FixedSlot { Label = "고정", Tags = { "maid" } }, new AlternativeSlot { Label = "장면", Groups = { new AlternativeGroup { Label = "old", Tags = { "beach" } } } } } };
        var meta = new WorkbenchMeta();
        var img = Rated(Image("x", ("maid", .9f), ("bedroom", .9f)), "sensitive");
        meta.Images.Add(img);
        WorkbenchAssembler.AppendImages(r, meta, new[] { img }, 0, Ctx());

        Assert.Equal(new[] { "sensitive", "bedroom" }, Card(r, "x").Tags);
        Assert.Equal(new[] { "beach" }, Card(r, "old").Tags);
        Assert.Equal(new[] { "maid" }, FixedOf(r).Tags);
    }

    [Fact]
    public void WorkbenchMeta_JsonRoundTrip()
    {
        var img = Image("a", ("maid", .9f));
        img.Character["hatsune_miku"] = .95f;
        img.Rating["general"] = .8f;
        img.Model = "wd";
        img.AnalyzedAt = new DateTime(2026, 12, 6, 10, 0, 0, DateTimeKind.Utc);
        var meta = new WorkbenchMeta
        {
            AnalysisBorn = true,
            Images = { img },
            SceneLinks = { new SceneLink(0, 1, "a", img.Id) },
            AutoPlaced = { new AutoPlacedTag("maid", WorkbenchColumn.Fixed, "1장 중 1장 · 의상 → 고정") },
            Excluded = { new ExcludedTag("long_hair", "외모 → 제외", 1) },
            Settings = new SplitSettings(1 / 3.0, 0.3f),
            DisabledGroupWeights = { ["0/1"] = 3 },
            LocalCopyOrigins = { ["포즈"] = "[축] 포즈" },
        };
        meta.Pin("apron");

        var json = JsonSerializer.Serialize(meta, JsonStore.Options);
        var back = JsonSerializer.Deserialize<WorkbenchMeta>(json, JsonStore.Options)!;
        Assert.Equal(json, JsonSerializer.Serialize(back, JsonStore.Options));
        Assert.True(back.IsPinned("apron"));
        Assert.Equal(meta.Settings, back.Settings);
        Assert.Equal(meta.SceneLinks, back.SceneLinks);
    }
}
