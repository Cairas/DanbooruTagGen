using DanbooruTagGen.Mcp.Services;

namespace DanbooruTagGen.Mcp.Tests;

public class ReplyTests
{
    private sealed class StubFooter : IFooter { public string Line(string tool) => "꼬리말:" + tool; }

    private static Reply Make(TestRepo t) => new(t.Paths, new WriteGate(t.Paths), new StubFooter());
    private static string[] Reports(TestRepo t) => Directory.Exists(t.Paths.Sub("reports")) ? Directory.GetFiles(t.Paths.Sub("reports")) : [];

    [Fact]
    public void Short_NotSpilled()
    {
        using var t = new TestRepo();
        var body = string.Join("\n", Enumerable.Range(1, 10).Select(i => "줄 " + i));
        Assert.Equal(body + "\n\n꼬리말:check", Make(t).Build("check", body));
        Assert.Empty(Reports(t));
    }

    [Fact]
    public void Long_Spilled()
    {
        using var t = new TestRepo();
        var body = string.Join("\n", Enumerable.Range(1, 200).Select(i => "줄 " + i));
        var text = Make(t).Build("check", body);
        Assert.True(text.Split('\n').Length <= 30, text);
        Assert.True(text.Length <= 4000);
        Assert.EndsWith("꼬리말:check", text);
        var report = Assert.Single(Reports(t));
        Assert.Contains(report, text);
        Assert.Equal(body, File.ReadAllText(report));
    }

    [Fact]
    public void Detail_Budget()
    {
        using var t = new TestRepo();
        var body = string.Join("\n", Enumerable.Range(1, 100).Select(i => "줄 " + i));
        Assert.Contains("줄 100", Make(t).Build("check", body, detail: true));
        Assert.Empty(Reports(t));
        var longer = string.Join("\n", Enumerable.Range(1, 500).Select(i => "줄 " + i));
        var text = Make(t).Build("check", longer, detail: true);
        Assert.InRange(text.Split('\n').Length, 100, 120);
        Assert.True(text.Length <= 12000);
    }

    [Fact]
    public void OneHugeLine_IsCut()
    {
        using var t = new TestRepo();
        var body = new string('가', 100_000);
        var text = Make(t).Build("check", body);
        Assert.True(text.Length <= 4000);
        Assert.Equal(body, File.ReadAllText(Assert.Single(Reports(t))));
    }

    [Fact]
    public void SameSecondReports_DoNotCollide()
    {
        using var t = new TestRepo();
        var reply = Make(t);
        reply.Build("check", new string('가', 9000));
        reply.Build("check", new string('나', 9000));
        Assert.Equal(2, Reports(t).Length);
    }

    [Fact]
    public void Cut_DoesNotSplitEmoji()
    {
        using var t = new TestRepo();
        var text = Make(t).Build("check", "x" + string.Concat(Enumerable.Repeat("🔞", 5000)));
        Assert.DoesNotContain(text.Where((c, i) => char.IsHighSurrogate(c) && (i + 1 >= text.Length || !char.IsLowSurrogate(text[i + 1]))), _ => true);
    }

    [Fact]
    public void CallLog_WritesOneLinePerCall()
    {
        using var t = new TestRepo();
        var log = new CallLog(new WriteGate(t.Paths), t.Paths);
        log.Add("check", "{\"ids\":[\"n1\"]}\n둘째 줄", "ok");
        var line = Assert.Single(File.ReadAllLines(Assert.Single(Directory.GetFiles(t.Paths.Sub("logs")))));
        Assert.Contains("check", line);
        Assert.Contains("ok", line);
    }

    [Fact]
    public void CallLog_Prunes()
    {
        using var t = new TestRepo();
        var now = new DateTime(2026, 11, 30);
        var old = Path.Combine(t.Paths.Sub("logs"), "2026-10-30.log");
        var recent = Path.Combine(t.Paths.Sub("logs"), "2026-11-01.log");
        var other = Path.Combine(t.Paths.Sub("logs"), "메모.txt");
        foreach (var f in new[] { old, recent, other }) TestRepo.Write(f, "x");
        new CallLog(new WriteGate(t.Paths), t.Paths).Prune(now);
        Assert.False(File.Exists(old));
        Assert.True(File.Exists(recent));
        Assert.True(File.Exists(other));
    }

    [Fact]
    public void EveryToolCall_IsLogged()
    {
        using var t = new TestRepo();
        using (var c = new StdioClient(t)) c.Call("status", new { });
        var text = File.ReadAllText(Assert.Single(Directory.GetFiles(t.Paths.Sub("logs"))));
        Assert.Contains("status", text);
    }
}
