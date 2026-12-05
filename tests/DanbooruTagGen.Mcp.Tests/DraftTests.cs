using System.Text.Json;
using DanbooruTagGen.Core.Models;
using DanbooruTagGen.Mcp.Services;

namespace DanbooruTagGen.Mcp.Tests;

public class DraftTests
{
    private sealed record Kit(Library Lib, WorkLog Work, DraftStore Drafts, DraftEditor Editor);

    private static Kit Make(TestRepo t)
    {
        var gate = new WriteGate(t.Paths);
        var lib = new Library(t.Paths);
        var drafts = new DraftStore(t.Paths, gate, lib);
        return new Kit(lib, new WorkLog(t.Paths, gate), drafts, new DraftEditor(lib, drafts, gate));
    }

    private static DraftOp Op(string op) => new() { Op = op };

    [Fact]
    public void NextId_NeverReuses()
    {
        using var t = new TestRepo();
        var k = Make(t);
        Assert.Equal("preset-r-n4", k.Drafts.NextRecipeId());
        File.WriteAllText(t.SettingsPath, File.ReadAllText(t.SettingsPath).Replace("\"pool-place\",", "\"pool-place\", \"preset-r-n40\","));
        Assert.Equal("preset-r-n41", k.Drafts.NextRecipeId());
        TestRepo.Write(Path.Combine(t.Paths.Sub("trash"), "20260101-000000", "preset-r-n50-v2.json"), "{}");
        Assert.Equal("preset-r-n51", k.Drafts.NextRecipeId());
        TestRepo.Write(t.OutputPath("preset-r-n60"), TestRepo.RecipeJson("preset-r-n60", "출력에만"));
        Assert.Equal("preset-r-n61", k.Drafts.NextRecipeId());
        TestRepo.Write(Path.Combine(t.AppData, "recipes.json"), "[" + TestRepo.RecipeJson("preset-r-n70", "앱") + "]");
        Assert.Equal("preset-r-n71", k.Drafts.NextRecipeId());
        Assert.Equal("preset-r-n71", k.Drafts.New("가", "나", null).TargetId);
        Assert.Equal("preset-r-n72", k.Drafts.New("다", "라", null).TargetId);
    }

    [Fact]
    public void NextId_DiscardedDraft_IsNotReused()
    {
        using var t = new TestRepo();
        var k = Make(t);
        var d = k.Drafts.New("가", "나", null);
        k.Drafts.Discard(d.Id);
        Assert.NotEqual(d.TargetId, k.Drafts.NextRecipeId());
        Assert.Throws<ToolError>(() => k.Drafts.Get(d.Id));
    }

    [Fact]
    public void Drafts_StayInHome()
    {
        using var t = new TestRepo();
        var before = t.Snapshot();
        var k = Make(t);
        var d = k.Drafts.From(k.Lib.Find("n1"));
        k.Editor.Apply(d.Id, [Op("add_tags") with { Slot = 0, Tags = ["umbrella"] }], []);
        k.Drafts.New("새 것", "야외", null);
        Assert.Equal(before, t.Snapshot());
        Assert.Equal(2, Directory.GetFiles(t.Paths.Sub("drafts"), "*.json").Length);
    }

    [Fact]
    public void Draft_SurvivesRestart()
    {
        using var t = new TestRepo();
        var d = Make(t).Drafts.From(new Library(t.Paths).Find("n1"));
        var again = Make(t).Drafts.Get(d.Id);
        Assert.Equal(d.ContentHash, again.ContentHash);
        Assert.Equal(t.ReadSource("preset-r-n1"), again.Doc.ToText());
        Assert.False(again.IsNew);
    }

    [Fact]
    public void Edit_EveryOp()
    {
        using var t = new TestRepo();
        var k = Make(t);
        var d = k.Drafts.From(k.Lib.Find("n1"));
        var (after, _) = k.Editor.Apply(d.Id,
        [
            Op("set_meta") with { Name = "새 이름", Category = "새 분류", Labels = ["가", "나"], LineCount = 30 },
            Op("add_tags") with { SlotLabel = "기본", Tags = ["umbrella"] },
            Op("remove_tags") with { Slot = 0, Tags = ["smile"] },
            Op("replace_tag") with { Slot = 0, From = "1girl", To = "2girls" },
            Op("set_slot") with { Slot = 1, Label = "장소", Min = 0, Max = 2, Chance = 80, PoolIds = ["pool-light"], Enabled = false },
            Op("add_group") with { SlotLabel = "자세", Label = "서기", Tags = ["standing"], Weight = 3 },
            Op("set_group") with { SlotLabel = "자세", GroupLabel = "앉음", Label = "벤치", Weight = 5 },
            Op("add_tags") with { SlotLabel = "자세", GroupLabel = "걷기", Tags = ["park"] },
            Op("add_slot") with { Type = "randomPool", Label = "표정", Tags = ["smile", "smirk"], Min = 1, Max = 1, At = 1 },
            Op("add_slot") with { Type = "fixed", Label = "끝", Tags = ["solo"] },
            Op("move_slot") with { SlotLabel = "끝", At = 0 },
            Op("remove_group") with { SlotLabel = "자세", GroupLabel = "서기" },
        ], []);
        var r = after.Doc.ToRecipe();
        Assert.Equal(("새 이름", "새 분류", 30), (r.Name, r.Category, r.DefaultLineCount));
        Assert.Equal(new[] { "가", "나" }, r.Labels);
        Assert.Equal(new[] { "끝", "기본", "표정", "장소", "자세" }, r.Slots.Select(s => s.Label));
        Assert.Equal(new[] { "2girls", "umbrella" }, ((FixedSlot)r.Slots[1]).Tags);
        var pool = (RandomPoolSlot)r.Slots[3];
        Assert.Equal((0, 2, 80, "pool-place", false), (pool.MinCount, pool.MaxCount, pool.ChancePercent, pool.PoolId, pool.IsEnabled));
        Assert.Equal(new[] { "pool-light" }, pool.ExtraPoolIds);
        var alt = (AlternativeSlot)r.Slots[4];
        Assert.Equal(new[] { ("벤치", 5), ("걷기", 1) }, alt.Groups.Select(g => (g.Label, g.Weight)));
        Assert.Equal(new[] { "walking", "park" }, alt.Groups[1].Tags);
        Assert.Equal("preset-r-n1", r.Id);
    }

    [Fact]
    public void Edit_KeepsUntouchedBytes()
    {
        using var t = new TestRepo();
        var k = Make(t);
        var d = k.Drafts.From(k.Lib.Find("n1"));
        var (after, _) = k.Editor.Apply(d.Id, [Op("replace_tag") with { Slot = 0, From = "smile", To = "smirk" }], []);
        Assert.Equal(t.ReadSource("preset-r-n1").Replace("\"smile\"", "\"smirk\""), after.Doc.ToText());
    }

    [Fact]
    public void PoolOnlyEdit_LeavesRecipeTextAlone()
    {
        // 손으로 쓴 서식(한 줄 배열)은 다시 쓰면 글자가 바뀐다 — 레시피를 안 고쳤으면 그대로 둬야 한다.
        using var t = new TestRepo();
        const string inline = """{"id":"preset-r-n9","name":"한 줄","slots":[{"type":"fixed","label":"기본","tags":["1girl"]}]}""";
        t.AddRecipe("preset-r-n9", "", inline);
        var k = Make(t);
        var d = k.Drafts.From(k.Lib.Find("n9"));
        var (after, _) = k.Editor.Apply(d.Id, [Op("pool_add") with { PoolId = "pool-light", Tags = ["umbrella"] }], []);
        Assert.Equal(inline, after.DocText);
    }

    [Fact]
    public void Edit_AllOrNothing()
    {
        using var t = new TestRepo();
        var k = Make(t);
        var d = k.Drafts.From(k.Lib.Find("n1"));
        var ex = Assert.Throws<ToolError>(() => k.Editor.Apply(d.Id,
        [
            Op("add_tags") with { Slot = 0, Tags = ["umbrella"] }, Op("add_tags") with { Slot = 0, Tags = ["lamp"] }, Op("remove_slot") with { Slot = 99 },
        ], []));
        Assert.Contains("3번째", ex.Message);
        Assert.Equal(d.ContentHash, k.Drafts.Get(d.Id).ContentHash);
    }

    [Fact]
    public void Edit_AmbiguousSlotLabel_Rejects()
    {
        using var t = new TestRepo();
        t.AddRecipe("preset-r-n9", "", TestRepo.RecipeJson("preset-r-n9", "겹침").Replace("\"label\": \"배경\"", "\"label\": \"기본\""));
        var k = Make(t);
        var d = k.Drafts.From(k.Lib.Find("n9"));
        var ex = Assert.Throws<ToolError>(() => k.Editor.Apply(d.Id, [Op("add_tags") with { SlotLabel = "기본", Tags = ["umbrella"] }], []));
        Assert.Contains("[0]", ex.Message);
        Assert.Contains("[1]", ex.Message);
    }

    [Fact]
    public void Edit_AmbiguousGroupLabel_Rejects()
    {
        using var t = new TestRepo();
        t.AddRecipe("preset-r-n9", "", TestRepo.RecipeJson("preset-r-n9", "겹침").Replace("\"걷기\"", "\"앉음\""));
        var k = Make(t);
        var d = k.Drafts.From(k.Lib.Find("n9"));
        Assert.Contains("(1)", Assert.Throws<ToolError>(() => k.Editor.Apply(d.Id, [Op("set_group") with { SlotLabel = "자세", GroupLabel = "앉음", Weight = 2 }], [])).Message);
    }

    /// <summary>조작이 쓰지 않는 칸은 조용히 버리지 않고 거절한다. 예전엔 set_group의 tags가 오류 없이 무시돼
    /// "바꿨다"고 믿은 채 다음 단계로 넘어갔다(2026-12-04).</summary>
    public static IEnumerable<object[]> UnusedFieldOps =>
    [
        [Op("set_group") with { SlotLabel = "자세", Group = 0, Tags = ["smile"] }, "tags"],
        [Op("set_slot") with { Slot = 0, Tags = ["smile"] }, "tags"],
        [Op("remove_slot") with { Slot = 0, Label = "x" }, "label"],
        [Op("replace_tag") with { Slot = 0, From = "a", To = "b", Tags = ["c"] }, "tags"],
        [Op("add_tags") with { Slot = 0, Tags = ["smile"], Weight = 2 }, "weight"],
        [Op("pool_add") with { PoolId = "pool-place", Tags = ["bench"], Slot = 0 }, "slot"],
        [Op("set_meta") with { Name = "x", Tags = ["smile"] }, "tags"],
        [Op("add_slot") with { Type = "fixed", Label = "x", Tags = ["smile"], Min = 1 }, "min"],
        [Op("add_slot") with { Type = "alternative", Label = "x", Tags = ["smile"] }, "tags"],
    ];

    [Theory]
    [MemberData(nameof(UnusedFieldOps))]
    public void Edit_RejectsFieldsTheOpDoesNotUse(DraftOp op, string field)
    {
        using var t = new TestRepo();
        var k = Make(t);
        var d = k.Drafts.From(k.Lib.Find("n1"));
        var ex = Assert.Throws<ToolError>(() => k.Editor.Apply(d.Id, [op], []));
        Assert.Contains(field, ex.Message);
    }

    public static IEnumerable<object[]> BadOps =>
    [
        [Op("set_slot") with { Slot = 1, Chance = 101 }],
        [Op("set_slot") with { Slot = 1, Chance = -1 }],
        [Op("set_slot") with { Slot = 1, Min = 3, Max = 1 }],
        [Op("set_slot") with { Slot = 1, Min = -1 }],
        [Op("set_slot") with { Slot = 1, PoolId = "없는-풀" }],
        [Op("set_slot") with { Slot = 1, PoolIds = ["없는-풀"] }],
        [Op("set_slot") with { Slot = 0, Min = 1 }],
        [Op("set_group") with { SlotLabel = "자세", Group = 0, Weight = -1 }],
        [Op("set_group") with { SlotLabel = "자세", Group = 7, Weight = 1 }],
        [Op("add_group") with { Slot = 0, Label = "x", Tags = ["smile"] }],
        [Op("add_tags") with { SlotLabel = "자세", Tags = ["smile"] }],
        [Op("add_tags") with { Slot = 0, Tags = [" "] }],
        [Op("add_tags") with { Slot = 0 }],
        [Op("remove_tags") with { Slot = 0, Tags = ["없는 태그"] }],
        [Op("replace_tag") with { Slot = 0, From = "없음", To = "smile" }],
        [Op("add_slot") with { Type = "엉뚱", Label = "x" }],
        [Op("add_slot") with { Type = "fixed", Label = "x", Tags = ["smile"], At = 50 }],
        [Op("move_slot") with { Slot = 0, At = 50 }],
        [Op("remove_slot") with { SlotLabel = "없는 라벨" }],
        [Op("remove_slot")],
        [Op("pool_add") with { PoolId = "없는-풀", Tags = ["smile"] }],
        [Op("set_meta") with { Name = " " }],
        [Op("set_meta") with { LineCount = 0 }],
        [Op("엉뚱한 조작")],
    ];

    [Theory]
    [MemberData(nameof(BadOps))]
    public void Edit_RejectsBadValues(DraftOp op)
    {
        using var t = new TestRepo();
        var k = Make(t);
        var d = k.Drafts.From(k.Lib.Find("n1"));
        Assert.Throws<ToolError>(() => k.Editor.Apply(d.Id, [op], []));
        Assert.Equal(d.ContentHash, k.Drafts.Get(d.Id).ContentHash);
    }

    [Fact]
    public void Edit_DuplicateTag_IsNoted()
    {
        using var t = new TestRepo();
        var k = Make(t);
        var d = k.Drafts.From(k.Lib.Find("n1"));
        var (after, notes) = k.Editor.Apply(d.Id, [Op("add_tags") with { Slot = 0, Tags = ["smile", "umbrella"] }], []);
        Assert.Contains("smile", Assert.Single(notes));
        Assert.Equal(new[] { "1girl", "smile", "umbrella" }, ((FixedSlot)after.Doc.ToRecipe().Slots[0]).Tags);
    }

    [Fact]
    public void Pool_NewAddRemove()
    {
        using var t = new TestRepo();
        var k = Make(t);
        var d = k.Drafts.From(k.Lib.Find("n1"));
        var (after, notes) = k.Editor.Apply(d.Id,
        [
            Op("pool_new") with { Name = "[축] 소품", Tags = ["umbrella", "book"] },
            Op("pool_add") with { PoolId = "장소", Tags = ["bench"] },
            Op("pool_remove") with { PoolId = "pool-place", Tags = ["library"] },
        ], []);
        var id = after.PoolChanges.Single(p => p.BaseHash == null).Id;
        Assert.Contains(id, string.Join(" ", notes));
        var pools = after.EffectivePools(k.Lib.Get().Pools);
        Assert.Equal(new[] { "umbrella", "book" }, pools[id].Candidates);
        Assert.Equal(new[] { "park", "beach", "garden", "bench" }, pools["pool-place"].Candidates);
        Assert.Equal(new[] { "park", "beach", "library", "garden" }, k.Lib.Get().Pools["pool-place"].Candidates);
        (after, _) = k.Editor.Apply(d.Id, [Op("add_slot") with { Type = "randomPool", Label = "소품", PoolId = id, Min = 0, Max = 1 }], []);
        Assert.Contains(after.Doc.ToRecipe().Slots.OfType<RandomPoolSlot>(), s => s.PoolId == id);
    }

    [Fact]
    public void Pool_AppOnly_Rejects()
    {
        using var t = new TestRepo();
        TestRepo.Write(Path.Combine(t.AppData, "pools.json"), """[{"id":"mine","name":"내 풀","candidates":["hat"]}]""");
        var k = Make(t);
        var d = k.Drafts.From(k.Lib.Find("n1"));
        foreach (var op in new[] { Op("pool_add") with { PoolId = "mine", Tags = ["smile"] }, Op("set_slot") with { Slot = 1, PoolId = "mine" }, Op("set_slot") with { Slot = 1, PoolId = "내 풀" } })
        {
            var message = Assert.Throws<ToolError>(() => k.Editor.Apply(d.Id, [op], [])).Message;
            Assert.Contains(Library.AppOnlyRefusal, message);
            Assert.DoesNotContain("hat", message);
        }
    }

    [Fact]
    public void EditInvalidatesChecks()
    {
        using var t = new TestRepo();
        var k = Make(t);
        var d = k.Drafts.From(k.Lib.Find("n1"));
        d.CheckedHash = d.SampledHash = d.ContentHash;
        k.Drafts.Save(d);
        Assert.True(k.Drafts.Get(d.Id).IsChecked);
        var (after, _) = k.Editor.Apply(d.Id, [Op("add_tags") with { Slot = 0, Tags = ["umbrella"] }], []);
        Assert.False(after.IsChecked);
        Assert.False(after.IsSampled);
        (after, _) = k.Editor.Apply(d.Id, [Op("pool_add") with { PoolId = "pool-light", Tags = ["umbrella"] }], []);
        Assert.NotEqual(d.ContentHash, after.ContentHash);
    }

    [Fact]
    public void New_FromSlots()
    {
        using var t = new TestRepo();
        var k = Make(t);
        var slots = JsonDocument.Parse("""[{"label":"기본","type":"fixed","tags":["1girl"]},{"type":"randomPool","label":"표정","tags":["smile"],"minCount":1,"maxCount":1}]""").RootElement;
        var d = k.Drafts.New("새 것", "야외", slots);
        var r = d.Doc.ToRecipe();
        Assert.Equal(("새 것", "야외", 2), (r.Name, r.Category, r.Slots.Count));
        Assert.True(d.IsNew);
        Assert.Null(d.BaseHash);
        Assert.Contains("\r\n", d.Doc.ToText());
    }

    [Theory]
    [InlineData("""[{"type":"alternative","label":"x","groups":[{"label":"a","tags":["smile"],"weight":0.3}]}]""")]
    [InlineData("""[{"type":"randomPool","label":"x","tags":["smile"],"chancePercent":0.5}]""")]
    [InlineData("""[{"type":"randomPool","label":"x","poolId":"없는-풀"}]""")]
    [InlineData("""[{"type":"randomPool","label":"x","tags":["smile"],"minCount":3,"maxCount":1}]""")]
    [InlineData("""[{"label":"x","tags":["smile"]}]""")]
    [InlineData("""{"type":"fixed"}""")]
    public void New_RejectsBadSlots(string json)
    {
        using var t = new TestRepo();
        var k = Make(t);
        Assert.Throws<ToolError>(() => k.Drafts.New("새 것", "야외", JsonDocument.Parse(json).RootElement));
        Assert.False(Directory.Exists(t.Paths.Sub("drafts")) && Directory.GetFiles(t.Paths.Sub("drafts"), "*.json").Length > 0);
    }

    [Fact]
    public void FromAppOnly_IsRefused()
    {
        using var t = new TestRepo();
        TestRepo.Write(Path.Combine(t.AppData, "recipes.json"), "[" + TestRepo.RecipeJson("abc123", "내 것") + "]");
        var k = Make(t);
        Assert.Equal(Library.AppOnlyRefusal, Assert.Throws<ToolError>(() => k.Drafts.From(k.Lib.Find("abc123"))).Message);
        Assert.Empty(k.Drafts.List());
    }

    [Fact]
    public void Get_BadId_Throws()
    {
        using var t = new TestRepo();
        Assert.Throws<ToolError>(() => Make(t).Drafts.Get(@"..\work\x"));
        Assert.Throws<ToolError>(() => Make(t).Drafts.Get("없음"));
    }

    [Fact]
    public void Tools_OverStdio()
    {
        using var t = new TestRepo();
        using var c = new StdioClient(t);
        c.Call("work_start", new { title = "시험" });
        var (isError, text) = c.Call("draft_from", new { id = "n1" });
        Assert.False(isError, text);
        var draft = text.Split('\n')[0].Split(' ')[1];
        (isError, text) = c.Call("draft_edit", new { draft, ops = new object[] { new { op = "add_tags", slotLabel = "기본", tags = new[] { "umbrella" } } } });
        Assert.False(isError, text);
        Assert.Contains("+umbrella", text);
        Assert.Contains("[0] fixed 기본: 1girl, smile, umbrella", c.Call("draft_show", new { draft }).Text);
        Assert.Contains("+umbrella", c.Call("draft_diff", new { draft }).Text);
        Assert.Contains("preset-r-n1", c.Call("status", new { }).Text);
        (isError, text) = c.Call("draft_new", new { name = "새 것", category = "야외", slots = new object[] { new { type = "fixed", label = "기본", tags = new[] { "1girl" } } } });
        Assert.False(isError, text);
        Assert.Contains("preset-r-n4", text);
        Assert.False(c.Call("draft_discard", new { draft }).IsError);
        Assert.True(c.Call("draft_show", new { draft }).IsError);
    }
}
