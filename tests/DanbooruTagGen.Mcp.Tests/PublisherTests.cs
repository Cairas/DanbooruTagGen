using System.Diagnostics;
using System.Text.Json;
using DanbooruTagGen.Mcp.Services;

namespace DanbooruTagGen.Mcp.Tests;

public class PublisherTests
{
    private static JsonElement Slots(string json = """[{"type":"fixed","label":"기본","tags":["1girl","smile"]}]""") => JsonDocument.Parse(json).RootElement;

    private static string Second(TestRepo t)
    {
        var dir = Path.Combine(t.Repo, "src", "DanbooruTagGen.App", "bin", "Debug", "net10.0-windows", "data");
        TestRepo.Write(Path.Combine(dir, "presets", "pools.json"), File.ReadAllText(t.Paths.PoolsFile));
        return dir;
    }

    [Fact]
    public void Commit_WritesSourceAndOutputs()
    {
        using var t = new TestRepo();
        var other = Second(t);
        var k = new TestKit(t);
        var expected = t.ReadSource("preset-r-n1").Replace("\"smile\"\r\n", "\"smile\",\r\n        \"umbrella\"\r\n");
        k.Committer.Commit(k.Prepared("n1", TestKit.AddTags("umbrella")).Id, null);
        Assert.Equal(expected, t.ReadSource("preset-r-n1"));
        Assert.Equal(expected, t.ReadOutput("preset-r-n1"));
        Assert.Equal(expected, File.ReadAllText(Path.Combine(other, "presets", "recipes", "preset-r-n1.json")));
        Assert.Contains("umbrella", string.Join(",", RecipeText.Keys(k.Lib.Find("n1").Recipe, k.Lib.Get().Pools)));
    }

    [Fact]
    public void Commit_TouchesNothingElse()
    {
        using var t = new TestRepo();
        var k = new TestKit(t);
        var before = t.Snapshot();
        k.Committer.Commit(k.Prepared("n1", TestKit.AddTags("umbrella")).Id, null);
        var changed = t.Snapshot().Where(f => !before.TryGetValue(f.Key, out var v) || v != f.Value).Select(f => Path.GetFileName(f.Key)).Distinct().ToList();
        Assert.Equal(new[] { "preset-r-n1.json" }, changed);
        Assert.Equal(before.Count, t.Snapshot().Count);
    }

    [Fact]
    public void Commit_PoolsBeforeRecipe()
    {
        using var t = new TestRepo();
        var k = new TestKit(t);
        var d = k.Drafts.From(k.Lib.Find("n1"));
        var (after, _) = k.Editor.Apply(d.Id, [new DraftOp { Op = "pool_new", Name = "[축] 소품", Tags = ["umbrella", "book"] }], []);
        k.Editor.Apply(d.Id, [new DraftOp { Op = "add_slot", Type = "randomPool", Label = "소품", PoolId = after.PoolChanges[0].Id, Min = 0, Max = 1 }], []);
        k.MarkReady(d.Id);
        var steps = new List<string>();
        k.Publisher.BeforeStep = steps.Add;
        k.Committer.Commit(d.Id, null);
        Assert.True(steps.FindLastIndex(s => s.Contains("pools.json")) < steps.FindIndex(s => s.Contains("preset-r-n1.json")), string.Join("\n", steps));
        Assert.Equal("[축] 소품", k.Lib.FindPool(after.PoolChanges[0].Id).Name);
        Assert.Equal(File.ReadAllText(t.Paths.PoolsFile), File.ReadAllText(Path.Combine(t.Output, "presets", "pools.json")));
    }

    [Fact]
    public void Commit_AppEditedMeanwhile_Rejects()
    {
        using var t = new TestRepo();
        var k = new TestKit(t);
        var d = k.Prepared("n1", TestKit.AddTags("umbrella"));
        var edited = t.ReadSource("preset-r-n1").Replace("\"walking\"", "\"reading\"");
        TestRepo.Write(t.SourcePath("preset-r-n1"), edited);
        TestRepo.Write(t.OutputPath("preset-r-n1"), edited);
        var before = t.Snapshot();
        var ex = Assert.Throws<ToolError>(() => k.Committer.Commit(d.Id, null));
        Assert.Contains("자세", ex.Message);
        Assert.Contains("reading", ex.Message);
        Assert.Equal(before, t.Snapshot());
        Assert.NotNull(k.Drafts.Get(d.Id));
    }

    [Fact]
    public void Commit_PoolEditedMeanwhile_Rejects()
    {
        using var t = new TestRepo();
        var k = new TestKit(t);
        var d = k.Prepared("n1", new DraftOp { Op = "pool_add", PoolId = "pool-place", Tags = ["bench"] });
        TestRepo.Write(t.Paths.PoolsFile, File.ReadAllText(t.Paths.PoolsFile).Replace("\"garden\"", "\"garden\", \"umbrella\""));
        var before = t.Snapshot();
        Assert.Contains("장소", Assert.Throws<ToolError>(() => k.Committer.Commit(d.Id, null)).Message);
        Assert.Equal(before, t.Snapshot());
    }

    [Fact]
    public void Commit_OtherPoolEdited_IsFine()
    {
        using var t = new TestRepo();
        var k = new TestKit(t);
        var d = k.Prepared("n1", new DraftOp { Op = "pool_add", PoolId = "pool-place", Tags = ["bench"] });
        TestRepo.Write(t.Paths.PoolsFile, File.ReadAllText(t.Paths.PoolsFile).Replace("\"candle\"", "\"lamp\""));
        TestRepo.Write(Path.Combine(t.Output, "presets", "pools.json"), File.ReadAllText(t.Paths.PoolsFile));
        k.Committer.Commit(d.Id, null);
        Assert.Contains("bench", k.Lib.FindPool("pool-place").Candidates);
        Assert.Contains("lamp", k.Lib.FindPool("pool-light").Candidates);
    }

    [Fact]
    public void Commit_OutputNewerThanSource_Rejects()
    {
        using var t = new TestRepo();
        var k = new TestKit(t);
        var d = k.Prepared("n1", TestKit.AddTags("umbrella"));
        TestRepo.Write(t.OutputPath("preset-r-n1"), t.ReadOutput("preset-r-n1").Replace("walking", "reading"));
        File.SetLastWriteTimeUtc(t.SourcePath("preset-r-n1"), DateTime.UtcNow.AddHours(-1));
        var before = t.Snapshot();
        Assert.Contains("앱", Assert.Throws<ToolError>(() => k.Committer.Commit(d.Id, null)).Message);
        Assert.Equal(before, t.Snapshot());
    }

    [Fact]
    public void Commit_StaleOutput_IsUpdated()
    {
        using var t = new TestRepo();
        var k = new TestKit(t);
        TestRepo.Write(t.OutputPath("preset-r-n1"), t.ReadOutput("preset-r-n1").Replace("walking", "reading"));
        File.SetLastWriteTimeUtc(t.OutputPath("preset-r-n1"), DateTime.UtcNow.AddHours(-1));
        k.Committer.Commit(k.Prepared("n1", TestKit.AddTags("umbrella")).Id, null);
        Assert.Equal(t.ReadSource("preset-r-n1"), t.ReadOutput("preset-r-n1"));
    }

    [Fact]
    public void Commit_NotReady_Rejects()
    {
        using var t = new TestRepo();
        var k = new TestKit(t);
        var before = t.Snapshot();
        Assert.Throws<ToolError>(() => k.Committer.Commit(k.Drafts.From(k.Lib.Find("n1")).Id, null));
        Assert.Throws<ToolError>(() => k.Committer.Commit(k.Prepared("n1", TestKit.AddTags("smlie")).Id, null));
        Assert.Contains("바뀐 것이 없", Assert.Throws<ToolError>(() => k.Committer.Commit(k.MarkReady(k.Drafts.From(k.Lib.Find("n1")).Id).Id, null)).Message);
        Assert.Equal(before, t.Snapshot());
    }

    [Fact]
    public void Commit_NewNeedsApproval()
    {
        using var t = new TestRepo();
        var k = new TestKit(t);
        k.Work.Start("시험", null);
        var d = k.MarkReady(k.Drafts.New("새 것", "야외", Slots()).Id);
        Assert.Contains("approval", Assert.Throws<ToolError>(() => k.Committer.Commit(d.Id, " ")).Message);
        Assert.False(File.Exists(t.SourcePath("preset-r-n4")));
        k.Committer.Commit(d.Id, "그래 만들어");
        Assert.Equal(t.ReadSource("preset-r-n4"), t.ReadOutput("preset-r-n4"));
        Assert.Contains(k.Work.Current!.UserQuotes, q => q.Text.Contains("그래 만들어"));
        Assert.Contains("preset-r-n4", k.Work.Current.Touched);
        Assert.Throws<ToolError>(() => k.Drafts.Get(d.Id));
        Assert.Equal("preset-r-n5", k.Drafts.NextRecipeId());
    }

    [Fact]
    public void Commit_NewIdTaken_Rejects()
    {
        using var t = new TestRepo();
        var k = new TestKit(t);
        var d = k.MarkReady(k.Drafts.New("새 것", "야외", Slots()).Id);
        t.AddRecipe("preset-r-n4", "", TestRepo.RecipeJson("preset-r-n4", "먼저 생김"));
        var before = t.Snapshot();
        Assert.Contains("preset-r-n4", Assert.Throws<ToolError>(() => k.Committer.Commit(d.Id, "그래")).Message);
        Assert.Equal(before, t.Snapshot());
    }

    [Fact]
    public void Commit_HardlinkedOutput()
    {
        using var t = new TestRepo();
        File.Delete(t.OutputPath("preset-r-n1"));
        var p = Process.Start(new ProcessStartInfo("cmd.exe") { ArgumentList = { "/c", "mklink", "/H", t.OutputPath("preset-r-n1"), t.SourcePath("preset-r-n1") }, RedirectStandardOutput = true, CreateNoWindow = true })!;
        p.WaitForExit();
        Assert.True(File.Exists(t.OutputPath("preset-r-n1")));
        var k = new TestKit(t);
        k.Committer.Commit(k.Prepared("n1", TestKit.AddTags("umbrella")).Id, null);
        Assert.Contains("umbrella", t.ReadSource("preset-r-n1"));
        Assert.Equal(t.ReadSource("preset-r-n1"), t.ReadOutput("preset-r-n1"));
    }

    [Fact]
    public void Commit_FileInSubfolder_StaysThere()
    {
        using var t = new TestRepo();
        var sub = Path.Combine(t.Data, "presets", "recipes", "묶음", "다른이름.json");
        TestRepo.Write(sub, TestRepo.RecipeJson("preset-r-n9", "하위 폴더"));
        var k = new TestKit(t);
        k.Committer.Commit(k.Prepared("n9", TestKit.AddTags("umbrella")).Id, null);
        Assert.Contains("umbrella", File.ReadAllText(sub));
        Assert.True(File.Exists(Path.Combine(t.Output, "presets", "recipes", "묶음", "다른이름.json")));
        Assert.False(File.Exists(t.SourcePath("preset-r-n9")));
    }

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(3)]
    public void Failure_AtAnyStep_RollsBack(int failAt)
    {
        using var t = new TestRepo();
        var k = new TestKit(t);
        var d = k.Drafts.From(k.Lib.Find("n1"));
        k.Editor.Apply(d.Id, [TestKit.AddTags("umbrella"), new DraftOp { Op = "pool_add", PoolId = "pool-place", Tags = ["bench"] }], []);
        k.MarkReady(d.Id);
        var before = t.Snapshot();
        int n = 0;
        k.Publisher.BeforeStep = _ => { if (n++ == failAt) throw new IOException("끊김"); };
        Assert.Contains("되돌렸", Assert.Throws<ToolError>(() => k.Committer.Commit(d.Id, null)).Message);
        Assert.True(n > failAt, "끊기 지점에 닿지 않음");
        Assert.Equal(before, t.Snapshot());
        Assert.Empty(k.History.Pending());
        k.Publisher.BeforeStep = null;
        k.Committer.Commit(d.Id, null);
        Assert.Contains("umbrella", t.ReadSource("preset-r-n1"));
    }

    [Fact]
    public void Crash_LeavesPendingBatch_ThatUndoRepairs()
    {
        using var t = new TestRepo();
        var k = new TestKit(t);
        var before = t.Snapshot();
        var old = t.ReadSource("preset-r-n1");
        var text = old.Replace("walking", "reading");
        // 저장소에 쓴 뒤 출력에 쓰기 전에 프로세스가 죽은 상황: 기록은 시작됐고 저장소만 새 내용이다.
        k.History.Begin("draft_commit", null, [new FileChange("recipe", "preset-r-n1", "presets/recipes/preset-r-n1.json", old, text)]);
        k.Gate.WriteText(t.SourcePath("preset-r-n1"), text);

        var next = new TestKit(t);
        var pending = Assert.Single(next.History.Pending());
        next.Publisher.Undo(pending.Id);
        Assert.Equal(before, t.Snapshot());
        Assert.Empty(next.History.Pending());
    }

    [Fact]
    public void Undo_RestoresBytes()
    {
        using var t = new TestRepo();
        var k = new TestKit(t);
        var d = k.Drafts.From(k.Lib.Find("n1"));
        k.Editor.Apply(d.Id, [TestKit.AddTags("umbrella"), new DraftOp { Op = "pool_add", PoolId = "pool-place", Tags = ["bench"] }], []);
        k.MarkReady(d.Id);
        var before = t.Snapshot();
        var batch = k.Committer.Commit(d.Id, null);
        Assert.NotEqual(before, t.Snapshot());
        k.Publisher.Undo(null);
        Assert.Equal(before, t.Snapshot());
        Assert.Contains(k.History.List(null, 10), b => b.Id == batch && b.Undone);
    }

    [Fact]
    public void Undo_Twice_Redoes()
    {
        using var t = new TestRepo();
        var k = new TestKit(t);
        var batch = k.Committer.Commit(k.Prepared("n1", TestKit.AddTags("umbrella")).Id, null);
        var after = t.Snapshot();
        var undo = k.Publisher.Undo(batch);
        Assert.Throws<ToolError>(() => k.Publisher.Undo(batch));
        k.Publisher.Undo(undo);
        Assert.Equal(after, t.Snapshot());
    }

    [Fact]
    public void Undo_RefusesIfChangedSince()
    {
        using var t = new TestRepo();
        var k = new TestKit(t);
        var batch = k.Committer.Commit(k.Prepared("n1", TestKit.AddTags("umbrella")).Id, null);
        TestRepo.Write(t.SourcePath("preset-r-n1"), t.ReadSource("preset-r-n1").Replace("walking", "reading"));
        var before = t.Snapshot();
        Assert.Contains("preset-r-n1", Assert.Throws<ToolError>(() => k.Publisher.Undo(batch)).Message);
        Assert.Equal(before, t.Snapshot());
    }

    [Fact]
    public void Undo_NewRecipe_GoesToTrash()
    {
        using var t = new TestRepo();
        var k = new TestKit(t);
        var before = t.Snapshot();
        k.Committer.Commit(k.MarkReady(k.Drafts.New("새 것", "야외", Slots()).Id).Id, "그래");
        var text = t.ReadSource("preset-r-n4");
        k.Publisher.Undo(null);
        Assert.Equal(before, t.Snapshot());
        var trashed = Assert.Single(k.Trash.List());
        Assert.Equal(("preset-r-n4", text), (trashed.RecipeId, File.ReadAllText(trashed.File)));
        Assert.Equal("preset-r-n5", k.Drafts.NextRecipeId());
    }

    [Fact]
    public void Undo_NothingToUndo_Throws()
    {
        using var t = new TestRepo();
        Assert.Throws<ToolError>(() => new TestKit(t).Publisher.Undo(null));
        Assert.Throws<ToolError>(() => new TestKit(t).Publisher.Undo("없음"));
        Assert.Throws<ToolError>(() => new TestKit(t).Publisher.Undo(@"..\work"));
    }

    [Fact]
    public void TwoServers_OneWins()
    {
        using var t = new TestRepo();
        TestKit a = new(t), b = new(t);
        var da = a.Prepared("n1", TestKit.AddTags("umbrella"));
        var db = b.Prepared("n1", TestKit.AddTags("book"));
        a.Committer.Commit(da.Id, null);
        Assert.Throws<ToolError>(() => b.Committer.Commit(db.Id, null));
        Assert.Contains("umbrella", t.ReadSource("preset-r-n1"));
        Assert.DoesNotContain("book", t.ReadSource("preset-r-n1"));
    }

    [Fact]
    public void History_ListsByRecipe()
    {
        using var t = new TestRepo();
        var k = new TestKit(t);
        k.Committer.Commit(k.Prepared("n1", TestKit.AddTags("umbrella")).Id, null);
        k.Committer.Commit(k.Prepared("n2", TestKit.AddTags("book")).Id, null);
        Assert.Equal(2, k.History.List(null, 10).Count);
        Assert.Equal("preset-r-n2", Assert.Single(Assert.Single(k.History.List("preset-r-n2", 10)).Items).Id);
        Assert.Single(k.History.List("n2", 10));
    }

    [Fact]
    public void Tools_CommitHistoryUndo()
    {
        using var t = new TestRepo();
        using var c = new StdioClient(t);
        var draft = c.Call("draft_from", new { id = "n1" }).Text.Split('\n')[0].Split(' ')[1];
        c.Call("draft_edit", new { draft, ops = new object[] { new { op = "add_tags", slot = 0, tags = new[] { "umbrella" } } } });
        Assert.True(c.Call("draft_commit", new { draft }).IsError);
        c.Call("draft_check", new { draft, deep = false });
        c.Call("draft_sample", new { draft });
        var (isError, text) = c.Call("draft_commit", new { draft });
        Assert.False(isError, text);
        Assert.Contains("반영", text);
        Assert.Contains("preset-r-n1", c.Call("history", new { }).Text);
        (isError, text) = c.Call("undo", new { });
        Assert.False(isError, text);
        Assert.DoesNotContain("umbrella", t.ReadSource("preset-r-n1"));
    }
}
