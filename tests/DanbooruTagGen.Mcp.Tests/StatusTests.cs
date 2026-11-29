using DanbooruTagGen.Mcp.Services;
using DanbooruTagGen.Mcp.Tools;

namespace DanbooruTagGen.Mcp.Tests;

public class StatusTests
{
    private static (StatusTools Status, WorkLog Work) Make(TestRepo t)
    {
        var gate = new WriteGate(t.Paths);
        var work = new WorkLog(t.Paths, gate);
        return (new StatusTools(t.Paths, new Library(t.Paths), work, new HistoryLog(t.Paths, gate), new Reply(t.Paths, gate, work)), work);
    }

    private static void Config(TestRepo t, DateTime stamp) =>
        TestRepo.Write(Path.Combine(t.Home, "config.json"), System.Text.Json.JsonSerializer.Serialize(new { repoRoot = t.Repo, sourceStamp = stamp }));

    [Fact]
    public void Status_ShowsCountsAndWork()
    {
        using var t = new TestRepo();
        var m = Make(t);
        m.Work.Start("형틀", "새로 만들기");
        var text = m.Status.Status();
        Assert.Contains("형틀", text);
        Assert.Contains("레시피 3개", text);
        Assert.Contains("풀 2개", text);
        Assert.Contains("모순 규칙 3개", text);
        Assert.Contains("rules_get", text);
    }

    [Fact]
    public void Status_WarnsStaleBuild()
    {
        using var t = new TestRepo();
        TestRepo.Write(Path.Combine(t.Repo, "mcp", "Services", "a.cs"), "//");
        Config(t, DateTime.UtcNow.AddHours(-1));
        Assert.Contains("install.cmd", Make(t).Status.Status());
        Config(t, DateTime.UtcNow.AddHours(1));
        Assert.DoesNotContain("install.cmd", Make(t).Status.Status());
    }

    [Fact]
    public void Status_BuildOutputs_AreNotSource()
    {
        using var t = new TestRepo();
        TestRepo.Write(Path.Combine(t.Repo, "mcp", "obj", "a.cs"), "//");
        Config(t, DateTime.UtcNow.AddHours(-1));
        Assert.DoesNotContain("install.cmd", Make(t).Status.Status());
    }

    [Fact]
    public void Status_ShowsLibraryWarning()
    {
        using var t = new TestRepo();
        TestRepo.Write(Path.Combine(t.AppData, "hooks.json"), "{");
        Assert.Contains("hooks.json", Make(t).Status.Status());
    }

    [Fact]
    public void Status_WarnsInterruptedPublish()
    {
        using var t = new TestRepo();
        new HistoryLog(t.Paths, new WriteGate(t.Paths)).Begin("draft_commit", null, [new FileChange("recipe", "preset-r-n1", "presets/recipes/preset-r-n1.json", "a", "b")]);
        var text = Make(t).Status.Status();
        Assert.Contains("끊긴", text);
        Assert.Contains("undo", text);
    }

    [Fact]
    public void Status_BrokenRepo_StillShowsWork()
    {
        using var t = new TestRepo();
        var m = Make(t);
        m.Work.Start("형틀", null);
        Directory.Delete(Path.Combine(t.Data, "presets"), true);
        var text = m.Status.Status();
        Assert.Contains("형틀", text);
        Assert.Contains("⚠", text);
        Assert.Contains("install.cmd", text);
    }

    [Fact]
    public void Status_FitsBudget()
    {
        using var t = new TestRepo();
        var m = Make(t);
        m.Work.Start("긴 작업", new string('가', 300));
        for (int i = 0; i < 30; i++) m.Work.Update(new WorkUpdate { Agreed = [$"합의 {i}"], Open = [$"질문 {i}"], Quote = $"말 {i}", Rejected = [new Rejection($"안 {i}", "이유")] });
        var text = m.Status.Status();
        Assert.True(text.Split('\n').Length <= 60, text);
        Assert.Contains("레시피 3개", text);
    }
}
