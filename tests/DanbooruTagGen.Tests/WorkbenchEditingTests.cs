using System.Text.Json;
using DanbooruTagGen.Core.Generation;
using DanbooruTagGen.Core.Models;
using DanbooruTagGen.Core.Persistence;
using DanbooruTagGen.Core.Workbench;
using DanbooruTagGen.Core.Workbench.Reading;
using DanbooruTagGen.Core.Workbench.Writing;
using static DanbooruTagGen.Tests.TagJudgeTests;

namespace DanbooruTagGen.Tests;

public class WorkbenchEditingTests
{
    private static WorkbenchContext Ctx(params Pool[] pools) =>
        new(Lookup(), new HashSet<string>(), pools.ToDictionary(p => p.Id));

    [Fact]
    public void PickWeights_GetSet_Roundtrip()
    {
        Assert.Equal(1, PickWeights.Get("kneeling"));
        Assert.Equal("3::kneeling", PickWeights.Set("kneeling", 3));
        Assert.Equal(3, PickWeights.Get("3::kneeling"));
        Assert.Equal("kneeling", PickWeights.Set("3::kneeling", 1));
        Assert.Equal("0::kneeling", PickWeights.Set("kneeling", 0));
        Assert.Equal(0, PickWeights.Get("0::kneeling"));
        Assert.Throws<ArgumentOutOfRangeException>(() => PickWeights.Set("kneeling", 10));
        Assert.Throws<ArgumentOutOfRangeException>(() => PickWeights.Set("kneeling", -1));
    }

    [Fact]
    public void PickWeights_PreservesImpliesAndWeightRange()
    {
        Assert.Equal("(smile:1.1~1.3)", PickWeights.Set("2::(smile:1.1~1.3)", 1));
        Assert.Equal("4::kneeling, implies:n1_a", PickWeights.Set("kneeling, implies:n1_a", 4));
    }

    [Fact]
    public void CountPresets_MapBothWays()
    {
        foreach (var (p, min, max) in new[] { (CountPreset.One, 1, 1), (CountPreset.OneToTwo, 1, 2), (CountPreset.Two, 2, 2), (CountPreset.Sometimes, 0, 1) })
        {
            Assert.Equal((min, max), CountPresets.Range(p));
            Assert.Equal(p, CountPresets.Of(min, max));
        }
        Assert.Equal(CountPreset.Custom, CountPresets.Of(0, 3));
        Assert.Throws<ArgumentOutOfRangeException>(() => CountPresets.Range(CountPreset.Custom));
    }

    [Theory]
    [InlineData(1, 1, "1개")]
    [InlineData(1, 2, "1~2개")]
    [InlineData(2, 2, "2개")]
    [InlineData(0, 1, "가끔(0~1)")]
    [InlineData(3, 3, "3개")]
    [InlineData(0, 3, "0~3개")]
    public void AxisRowChoices_CountText(int min, int max, string expected) => Assert.Equal(expected, AxisRowChoices.CountText(min, max));

    [Fact]
    public void AxisRowChoices_CountChoices_ShowCurrentCustomValue()
    {
        Assert.Equal(["1개", "1~2개", "2개", "가끔(0~1)", AxisRowChoices.Custom], AxisRowChoices.CountChoices(1, 1));
        Assert.Equal(["0~3개", AxisRowChoices.Custom], AxisRowChoices.CountChoices(0, 3).TakeLast(2));
        Assert.Equal(6, AxisRowChoices.CountChoices(0, 3).Count);
    }

    [Fact]
    public void AxisRowChoices_CountRange_OnlyPresets()
    {
        Assert.Equal((1, 2), AxisRowChoices.CountRange("1~2개"));
        Assert.Equal((0, 1), AxisRowChoices.CountRange("가끔(0~1)"));
        Assert.Null(AxisRowChoices.CountRange("0~3개"));
        Assert.Null(AxisRowChoices.CountRange(AxisRowChoices.Custom));
    }

    [Fact]
    public void AxisRowChoices_Chance()
    {
        Assert.Equal("40%", AxisRowChoices.ChanceText(40));
        Assert.Equal(["100%", "75%", "50%", "25%", AxisRowChoices.Custom], AxisRowChoices.ChanceChoices(100));
        Assert.Contains("40%", AxisRowChoices.ChanceChoices(40));
        Assert.Equal(25, AxisRowChoices.ChanceOf("25%"));
        Assert.Equal(40, AxisRowChoices.ChanceOf("40%"));
        Assert.Null(AxisRowChoices.ChanceOf(AxisRowChoices.Custom));
    }

    [Fact]
    public void LocalCopy_CandidatesIdenticalToGenerator()
    {
        var a = new Pool { Name = "풀A", Candidates = { "kneeling", "2::sitting" } };
        var b = new Pool { Name = "풀B", Candidates = { "sitting", "standing" } };
        var pools = new Dictionary<string, Pool> { [a.Id] = a, [b.Id] = b };
        var slot = new RandomPoolSlot { Label = "포즈", Tags = { "squatting" }, PoolId = a.Id, ExtraPoolIds = { b.Id } };
        var before = WildcardGenerator.ResolveCandidates(slot, pools).ToList();

        Assert.Equal("풀A + 풀B", LocalCopy.MakeLocal(slot, pools));
        Assert.Equal(before, WildcardGenerator.ResolveCandidates(slot, pools));
        Assert.Equal(before, slot.Tags);
        Assert.Equal("", slot.PoolId);
        Assert.Empty(slot.ExtraPoolIds);
        Assert.Equal(new[] { "kneeling", "2::sitting" }, a.Candidates); // 공용 풀은 그대로
    }

    [Fact]
    public void LocalCopy_NoPool_ReturnsNullAndNoChange()
    {
        var slot = new RandomPoolSlot { Tags = { "a" } };
        Assert.Null(LocalCopy.MakeLocal(slot, new Dictionary<string, Pool>()));
        Assert.Equal(new[] { "a" }, slot.Tags);

        var dangling = new RandomPoolSlot { Tags = { "a" }, PoolId = "missing" };
        Assert.Null(LocalCopy.MakeLocal(dangling, new Dictionary<string, Pool>()));
        Assert.Equal("missing", dangling.PoolId);
    }

    [Fact]
    public void SceneGroups_DisableThenEnable_RestoresWeight()
    {
        var meta = new WorkbenchMeta();
        var g = new AlternativeGroup { Label = "a", Weight = 2 };
        var key = SceneGroups.Key(0, 3);
        Assert.Equal("0/3", key);
        SceneGroups.Disable(g, key, meta);
        Assert.Equal(0, g.Weight);
        SceneGroups.Disable(g, key, meta); // 두 번 꺼도 기억이 0으로 덮이지 않는다
        SceneGroups.Enable(g, key, meta);
        Assert.Equal(2, g.Weight);
        Assert.Empty(meta.DisabledGroupWeights);
    }

    [Fact]
    public void SceneGroups_EnableWithoutMemory_IsOne()
    {
        var g = new AlternativeGroup { Label = "a", Weight = 0 };
        SceneGroups.Enable(g, "0/0", new WorkbenchMeta());
        Assert.Equal(1, g.Weight);
    }

    private static Recipe TwoBundles() => new()
    {
        Slots =
        {
            new FixedSlot { Label = "고정", Tags = { "maid" } },
            new AlternativeSlot { Label = "A", Groups = { new AlternativeGroup { Label = "x" } } },
            new AlternativeSlot { Label = "B", Groups = { new AlternativeGroup { Label = "beach" }, new AlternativeGroup { Label = "pool", Tags = { "water" } } } },
        },
    };

    [Fact]
    public void Resolve_ByIndexAndLabel()
    {
        var r = TwoBundles();
        Assert.Same(r.Slots.OfType<AlternativeSlot>().Last().Groups[1], SceneLinks.Resolve(r, new SceneLink(1, 1, "pool", "img")));
    }

    [Fact]
    public void Resolve_FallsBackToUniqueLabel_WhenReordered()
    {
        var r = TwoBundles();
        var b = r.Slots.OfType<AlternativeSlot>().Last();
        b.Groups.Move(1, 0);
        Assert.Same(b.Groups[0], SceneLinks.Resolve(r, new SceneLink(1, 1, "pool", "img")));
    }

    [Fact]
    public void Resolve_DuplicateLabelsAndIndexMismatch_ReturnsNull()
    {
        var r = TwoBundles();
        var b = r.Slots.OfType<AlternativeSlot>().Last();
        b.Groups.Add(new AlternativeGroup { Label = "pool" });
        b.Groups.Move(1, 0); // 인덱스 1은 이제 "beach"
        Assert.Null(SceneLinks.Resolve(r, new SceneLink(1, 1, "pool", "img")));
        Assert.Null(SceneLinks.Resolve(r, new SceneLink(5, 0, "pool", "img")));
    }

    [Fact]
    public void Resolve_RenamedElsewhere_ReturnsNull_AndOrphansListsImage()
    {
        var r = TwoBundles();
        var img = Image("p");
        var meta = new WorkbenchMeta { Images = { img, Image("free") }, SceneLinks = { new SceneLink(1, 1, "pool", img.Id) } };
        r.Slots.OfType<AlternativeSlot>().Last().Groups[1].Label = "swimming pool";
        Assert.Null(SceneLinks.Resolve(r, meta.SceneLinks[0]));
        Assert.Equal(new[] { "p", "free" }, SceneLinks.Orphans(r, meta).Select(i => i.DisplayName));
    }

    [Fact]
    public void OnGroupRenamed_UpdatesLink()
    {
        var r = TwoBundles();
        var img = Image("p");
        var meta = new WorkbenchMeta { Images = { img }, SceneLinks = { new SceneLink(1, 1, "pool", img.Id) } };
        r.Slots.OfType<AlternativeSlot>().Last().Groups[1].Label = "swimming pool";
        SceneLinks.OnGroupRenamed(meta, 1, 1, "swimming pool");
        Assert.NotNull(SceneLinks.Resolve(r, meta.SceneLinks[0]));
        Assert.Empty(SceneLinks.Orphans(r, meta));
    }

    [Fact]
    public void OnGroupRemoved_DropsItsLinks_AndShiftsLaterOnes()
    {
        var r = TwoBundles();
        var meta = new WorkbenchMeta
        {
            SceneLinks = { new SceneLink(1, 0, "beach", "i0"), new SceneLink(1, 1, "pool", "i1"), new SceneLink(0, 0, "x", "i2") },
            DisabledGroupWeights = { ["1/1"] = 3, ["1/0"] = 2, ["0/0"] = 4 },
        };
        r.Slots.OfType<AlternativeSlot>().Last().Groups.RemoveAt(0);
        SceneLinks.OnGroupRemoved(meta, 1, 0);
        Assert.Equal(new[] { new SceneLink(1, 0, "pool", "i1"), new SceneLink(0, 0, "x", "i2") }, meta.SceneLinks);
        Assert.Equal(new Dictionary<string, int> { ["1/0"] = 3, ["0/0"] = 4 }, meta.DisabledGroupWeights);
        Assert.NotNull(SceneLinks.Resolve(r, meta.SceneLinks[0]));
    }

    [Fact]
    public void OnBundleRemoved_DropsItsLinks_AndShiftsLaterBundles()
    {
        var meta = new WorkbenchMeta
        {
            SceneLinks = { new SceneLink(0, 0, "x", "i0"), new SceneLink(1, 1, "pool", "i1") },
            DisabledGroupWeights = { ["0/0"] = 2, ["1/1"] = 3 },
        };
        SceneLinks.OnBundleRemoved(meta, 0);
        Assert.Equal(new[] { new SceneLink(0, 1, "pool", "i1") }, meta.SceneLinks);
        Assert.Equal(new Dictionary<string, int> { ["0/1"] = 3 }, meta.DisabledGroupWeights);
    }

    [Fact]
    public void MoveTag_FixedToSceneGroup()
    {
        var r = TwoBundles();
        Assert.True(RecipeEdits.MoveTag(r, new TagLocation(0), new TagLocation(2, 1), "maid"));
        Assert.Empty(((FixedSlot)r.Slots[0]).Tags);
        Assert.Equal(new[] { "water", "maid" }, ((AlternativeSlot)r.Slots[2]).Groups[1].Tags);
        Assert.False(RecipeEdits.MoveTag(r, new TagLocation(0), new TagLocation(2, 1), "maid")); // 원래 자리에 없음
    }

    [Fact]
    public void MoveTag_TargetAlreadyHasKey_MergesIntoTarget()
    {
        var r = TwoBundles();
        ((AlternativeSlot)r.Slots[2]).Groups[0].Tags.Add("(maid:1.2)");
        Assert.True(RecipeEdits.MoveTag(r, new TagLocation(0), new TagLocation(2, 0), "maid"));
        Assert.Empty(((FixedSlot)r.Slots[0]).Tags);
        Assert.Equal(new[] { "(maid:1.2)" }, ((AlternativeSlot)r.Slots[2]).Groups[0].Tags);
    }

    [Fact]
    public void AddTag_SameKeyWithWeight_IsRejected()
    {
        var r = TwoBundles();
        Assert.False(RecipeEdits.AddTag(r, new TagLocation(0), "(maid:1.3)"));
        Assert.False(RecipeEdits.AddTag(r, new TagLocation(0), "2::maid"));
        Assert.True(RecipeEdits.AddTag(r, new TagLocation(0), "apron"));
        Assert.True(RecipeEdits.RemoveTag(r, new TagLocation(0), "apron"));
        Assert.False(RecipeEdits.RemoveTag(r, new TagLocation(0), "apron"));
        Assert.False(RecipeEdits.AddTag(r, new TagLocation(1), "x")); // 대안 슬롯은 그룹 인덱스가 있어야 한다
        Assert.False(RecipeEdits.AddTag(r, new TagLocation(9), "x"));
    }

    [Fact]
    public void CopySlotFrom_DeepCopiesAndSuffixesLabel()
    {
        var source = new Recipe
        {
            Slots =
            {
                new RandomPoolSlot { Label = "포즈", Tags = { "2::kneeling" }, PoolId = "p", ExtraPoolIds = { "q" }, MinCount = 0, MaxCount = 2, ChancePercent = 50 },
            },
        };
        var target = new Recipe
        {
            Slots =
            {
                new FixedSlot { Label = "고정" },
                new RandomPoolSlot { Label = "포즈" },
                new RandomPoolSlot { Label = "포즈 2" },
                new FixedSlot { Label = "꼬리" },
            },
        };
        var copy = Assert.IsType<RandomPoolSlot>(RecipeEdits.CopySlotFrom(source, 0, target));
        Assert.Equal("포즈 3", copy.Label);
        Assert.Same(copy, target.Slots[3]);
        var src = (RandomPoolSlot)source.Slots[0];
        Assert.NotSame(src.Tags, copy.Tags);
        copy.Label = src.Label;
        Assert.Equal(JsonSerializer.Serialize<Slot>(src, JsonStore.Options), JsonSerializer.Serialize<Slot>(copy, JsonStore.Options));

        var alt = RecipeEdits.CopySlotFrom(new Recipe { Slots = { new AlternativeSlot { Label = "장면" } } }, 0, target);
        Assert.Same(alt, target.Slots[5]); // 대안 슬롯이 없으면 마지막 고정 슬롯 뒤(조립 순서: 고정 → 장면 → 변주)
        var fx = RecipeEdits.CopySlotFrom(new Recipe { Slots = { new FixedSlot { Label = "새 고정" } } }, 0, new Recipe { Slots = { new RandomPoolSlot() } });
        Assert.IsType<FixedSlot>(fx);
    }

    [Fact]
    public void FixedBandTooLarge_TrueAbove10()
    {
        var f = new FixedSlot { Label = "고정" };
        foreach (var i in Enumerable.Range(0, 10)) f.Tags.Add($"t{i}");
        var r = new Recipe { Slots = { f, new FixedSlot { IsEnabled = false, Tags = { "off" } } } };
        Assert.False(WorkbenchWarnings.FixedBandTooLarge(r));
        r.Slots.Add(new FixedSlot { Tags = { "t10" } });
        Assert.True(WorkbenchWarnings.FixedBandTooLarge(r));
    }

    private static Recipe SmileInScene(bool axisOn) => new()
    {
        Slots =
        {
            new AlternativeSlot { Label = "장면", Groups = { new AlternativeGroup { Label = "a", Tags = { "beach", "(smile:1.1)" } } } },
            new RandomPoolSlot { Label = "얼굴", Tags = { "blush", "smile" }, IsEnabled = axisOn },
        },
    };

    [Fact]
    public void ExpressionOverlap_SceneHasSmileAndExpressionAxisOn_IsTrue() =>
        Assert.True(WorkbenchWarnings.ExpressionOverlap(SmileInScene(true), Ctx()));

    [Fact]
    public void ExpressionOverlap_AxisDisabled_IsFalse()
    {
        Assert.False(WorkbenchWarnings.ExpressionOverlap(SmileInScene(false), Ctx()));
        var r = SmileInScene(true);
        ((AlternativeSlot)r.Slots[0]).Groups[0].Weight = 0; // 꺼진 카드
        Assert.False(WorkbenchWarnings.ExpressionOverlap(r, Ctx()));
    }

    // 켜진 변주 축이 맡은 시각 칸 — 장면 문장에는 그 칸의 내용을 쓰지 않게 한다
    [Fact]
    public void VisualElsewhere_EnabledAxesOnly()
    {
        Recipe Axes(bool viewOn) => new()
        {
            Slots =
            {
                new AlternativeSlot { Label = "장면", Groups = { new AlternativeGroup { Label = "a", Tags = { "beach" } } } },
                new RandomPoolSlot { Label = "시점", Tags = { "from_side" }, IsEnabled = viewOn },
            },
        };
        Assert.Equal(Elsewhere.Viewpoint, WorkbenchWarnings.VisualElsewhere(Axes(true), Ctx()));
        Assert.Equal(Elsewhere.None, WorkbenchWarnings.VisualElsewhere(Axes(false), Ctx()));

        var all = Axes(true);
        all.Slots.Add(new RandomPoolSlot { Label = "얼굴", Tags = { "smile", "blush" } });
        all.Slots.Add(new RandomPoolSlot { Label = "자세", Tags = { "sitting" } });
        all.Slots.Add(new RandomPoolSlot { Label = "체위", Tags = { "missionary", "cowgirl_position" } });
        Assert.Equal(Elsewhere.Expression | Elsewhere.Viewpoint | Elsewhere.Pose | Elsewhere.Position, WorkbenchWarnings.VisualElsewhere(all, Ctx()));
    }

    // 축에 문장을 쓸 때는 그 축 자신이 맡은 칸을 빼야 한다(설계 2026-12-29 AG — 표정 축에 "표정을 쓰지 마라"가 붙지 않게)
    [Fact]
    public void VisualElsewhere_LeavesOutTheAxisBeingWritten()
    {
        var face = new RandomPoolSlot { Label = "얼굴", Tags = { "smile", "blush" } };
        var view = new RandomPoolSlot { Label = "시점", Tags = { "from_side" } };
        var recipe = new Recipe { Slots = { face, view } };
        Assert.Equal(Elsewhere.Expression | Elsewhere.Viewpoint, WorkbenchWarnings.VisualElsewhere(recipe, Ctx()));
        Assert.Equal(Elsewhere.Viewpoint, WorkbenchWarnings.VisualElsewhere(recipe, Ctx(), except: [face]));
        Assert.Equal(Elsewhere.None, WorkbenchWarnings.VisualElsewhere(recipe, Ctx(), except: [face, view]));
    }

    // 공용 풀에 쓸 때는 이 컨셉에서 그 풀을 쓰는 축이 "지금 쓰는 축"이다(표정 풀에 표정을 더하는데 표정 칸을 맡았다고 막지 않게)
    [Fact]
    public void AxesBeingWritten_TheAxisItself_OrTheAxesUsingThePool()
    {
        var pool = new Pool { Id = "p-face" };
        var face = new RandomPoolSlot { Label = "얼굴", PoolId = "p-face" };
        var chained = new RandomPoolSlot { Label = "덧붙임", ExtraPoolIds = { "p-face" } };
        var other = new RandomPoolSlot { Label = "다른 축", Tags = { "from_side" } };
        var recipe = new Recipe { Slots = { face, chained, other } };

        Assert.Equal([face], ConceptBase.AxesBeingWritten(recipe, new WriteToAxis(face)));
        Assert.Equal([face, chained], ConceptBase.AxesBeingWritten(recipe, new WriteToPool(pool)));
        Assert.Empty(ConceptBase.AxesBeingWritten(recipe, new WriteToNewAxis()));
        Assert.Empty(ConceptBase.AxesBeingWritten(recipe, null));
    }

    [Fact]
    public void GapWarning_PoseSometimes_Warns_ExpressionAlways_DoesNot()
    {
        Assert.Equal("이 축이 빠진 줄이 생깁니다", WorkbenchWarnings.GapWarning(new RandomPoolSlot { MinCount = 0, MaxCount = 1 }, "포즈"));
        Assert.Equal("이 축이 빠진 줄이 생깁니다", WorkbenchWarnings.GapWarning(new RandomPoolSlot { ChancePercent = 75 }, "시점"));
        Assert.Null(WorkbenchWarnings.GapWarning(new RandomPoolSlot(), "표정"));
        Assert.Null(WorkbenchWarnings.GapWarning(new RandomPoolSlot { MinCount = 0 }, "소품"));
        Assert.Null(WorkbenchWarnings.GapWarning(new RandomPoolSlot { MinCount = 0 }, null));
    }
}
