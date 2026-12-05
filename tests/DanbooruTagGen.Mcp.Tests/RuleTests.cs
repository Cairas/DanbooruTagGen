using System.Reflection;
using System.Text.RegularExpressions;
using DanbooruTagGen.Mcp.Services;
using ModelContextProtocol.Server;

namespace DanbooruTagGen.Mcp.Tests;

public class RuleTests
{
    private static RuleBook Make(TestRepo t) => new(t.Paths, new WriteGate(t.Paths));

    internal static IReadOnlyList<string> ToolNames { get; } = typeof(McpPaths).Assembly.GetTypes()
        .SelectMany(x => x.GetMethods(BindingFlags.Public | BindingFlags.Instance | BindingFlags.Static))
        .Select(m => m.GetCustomAttribute<McpServerToolAttribute>()?.Name).OfType<string>().ToList();

    [Fact]
    public void Core_Under2000()
    {
        using var t = new TestRepo();
        Assert.InRange(Make(t).Core.Length, 300, 2000);
        Assert.DoesNotContain("stage:", Make(t).Core);
    }

    [Fact]
    public void Core_IsServerInstructions()
    {
        using var t = new TestRepo();
        using var c = new StdioClient(t);
        Assert.Equal(Make(t).Core, c.Initialize.GetProperty("instructions").GetString());
    }

    [Fact]
    public void TrackedRules_CoverStages()
    {
        using var t = new TestRepo();
        foreach (var stage in new[] { "core", "flow", "safety", "verify", "format", "talk" })
            Assert.Contains(Make(t).For(stage), r => !r.Local);
    }

    [Fact]
    public void ToolNamesInRules_Exist()
    {
        using var t = new TestRepo();
        var mentioned = RuleBook.Stages.SelectMany(s => Make(t).For(s)).Where(r => !r.Local)
            .SelectMany(r => Regex.Matches(r.Text, "`([a-z]+(?:_[a-z]+)*)`").Select(m => m.Groups[1].Value))
            .Where(n => n.Contains('_') || n is "status" or "check" or "sample" or "stats" or "undo" or "usage" or "impact" or "history" or "restore")
            .Distinct().ToList();
        Assert.NotEmpty(mentioned);
        Assert.Empty(mentioned.Except(ToolNames));
    }

    [Fact]
    public void For_UnknownStage_Throws()
    {
        using var t = new TestRepo();
        Assert.Contains("verify", Assert.Throws<ToolError>(() => Make(t).For("엉뚱")).Message);
    }

    [Fact]
    public void Add_WritesLocalOnly()
    {
        using var t = new TestRepo();
        var before = t.Snapshot();
        var rule = Make(t).Add("우산은 손에 든다", "design", "우산을 넣으면 손이 하나 찬다.", "손이 셋이 된 적이 있음", force: false);
        Assert.Equal(before, t.Snapshot());
        var file = Assert.Single(Directory.GetFiles(t.Paths.Sub("rules")));
        var text = File.ReadAllText(file);
        Assert.Contains("stage: design", text);
        Assert.Contains(DateTime.Now.ToString("yyyy-MM-dd"), text);
        Assert.Contains("손이 셋이 된 적이 있음", text);
        var got = Make(t).Get(rule.Id)!;
        Assert.True(got.Local);
        Assert.Equal("우산은 손에 든다", got.Title);
        Assert.Contains("손이 하나 찬다", got.Text);
    }

    [Fact]
    public void Add_ShowsSimilarFirst()
    {
        using var t = new TestRepo();
        var first = Make(t).Add("우산은 손에 든다", "design", "우산을 넣으면 손이 하나 찬다.", "이유", false);
        var ex = Assert.Throws<ToolError>(() => Make(t).Add("우산을 손에 들면", "design", "우산을 넣으면 손이 하나 찬다고 본다.", "이유", false));
        Assert.Contains(first.Id, ex.Message);
        Make(t).Add("우산을 손에 들면", "design", "우산을 넣으면 손이 하나 찬다고 본다.", "이유", true);
        Assert.Equal(2, Make(t).For("design").Count(r => r.Local));
    }

    [Fact]
    public void Add_RejectsCoreStageAndEmpty()
    {
        using var t = new TestRepo();
        Assert.Throws<ToolError>(() => Make(t).Add("제목", "core", "본문", "이유", false));
        Assert.Throws<ToolError>(() => Make(t).Add("", "design", "본문", "이유", false));
        Assert.Throws<ToolError>(() => Make(t).Add("제목", "design", " ", "이유", false));
    }

    [Fact]
    public void Search_FindsByWords()
    {
        using var t = new TestRepo();
        Make(t).Add("우산은 손에 든다", "design", "우산을 넣으면 손이 하나 찬다.", "이유", false);
        Assert.Contains(Make(t).Search("우산 손"), r => r.Title == "우산은 손에 든다");
        Assert.DoesNotContain(Make(t).Search("우산 낙타"), r => r.Title == "우산은 손에 든다");
    }

    [Fact]
    public void Edit_ChangesTextAndKeepsHistory()
    {
        using var t = new TestRepo();
        var id = Make(t).Add("우산은 손에 든다", "design", "원래 본문", "이유", false).Id;
        var before = t.Snapshot();
        Make(t).Edit(id, null, null, "새 본문", "고친 이유");
        var got = Make(t).Get(id)!;
        Assert.Equal("새 본문", got.Text);
        Assert.Equal("우산은 손에 든다", got.Title);
        Assert.Equal("design", got.Stage);
        var old = Assert.Single(Directory.GetFiles(t.Paths.Sub(Path.Combine("rules-history", id))));
        Assert.Contains("원래 본문", File.ReadAllText(old));
        Assert.Contains("고친 이유", File.ReadAllText(Path.Combine(t.Paths.Sub("rules"), id + ".md")));
        Assert.Equal(before, t.Snapshot());
    }

    [Fact]
    public void Edit_RequiresSomeChange()
    {
        using var t = new TestRepo();
        var id = Make(t).Add("우산은 손에 든다", "design", "본문", "이유", false).Id;
        Assert.Throws<ToolError>(() => Make(t).Edit(id, null, null, null, "이유"));
        Assert.Throws<ToolError>(() => Make(t).Edit(id, null, "core", null, "이유"));
    }

    [Fact]
    public void Edit_RejectsTrackedRule()
    {
        using var t = new TestRepo();
        var text = Make(t).Get("10-flow")!.Text;
        Assert.Contains("mcp/rules", Assert.Throws<ToolError>(() => Make(t).Edit("10-flow", null, null, "x", "이유")).Message);
        Assert.Throws<ToolError>(() => Make(t).Archive("10-flow", "이유"));
        Assert.Equal(text, Make(t).Get("10-flow")!.Text);
    }

    [Fact]
    public void Archive_HidesFromForAndSimilar()
    {
        using var t = new TestRepo();
        var id = Make(t).Add("우산은 손에 든다", "design", "우산을 넣으면 손이 하나 찬다.", "이유", false).Id;
        Make(t).Archive(id, "안 씀");
        Assert.DoesNotContain(Make(t).For("design"), r => r.Id == id);
        Assert.Null(Make(t).Get(id));
        Assert.Contains(Make(t).Archived(), r => r.Id == id);
        Make(t).Add("우산을 손에 들면", "design", "우산을 넣으면 손이 하나 찬다고 본다.", "이유", force: false);
        var archived = File.ReadAllText(Path.Combine(t.Paths.Sub("rules-archive"), id + ".md"));
        Assert.Contains($"archived: {DateTime.Now:yyyy-MM-dd} 안 씀", archived);
        Assert.Single(Directory.GetFiles(t.Paths.Sub(Path.Combine("rules-history", id))));
    }

    [Fact]
    public void Restore_BringsBack()
    {
        using var t = new TestRepo();
        var id = Make(t).Add("우산은 손에 든다", "design", "본문\narchived: 본문의 줄", "이유", false).Id;
        Make(t).Archive(id, "안 씀");
        var back = Make(t).Restore(id);
        Assert.Equal("우산은 손에 든다", back.Title);
        Assert.Equal("본문\narchived: 본문의 줄", back.Text);
        Assert.DoesNotContain("archived: 20", File.ReadAllText(Path.Combine(t.Paths.Sub("rules"), id + ".md")));
        Assert.Contains(Make(t).For("design"), r => r.Id == id);
        Assert.Empty(Make(t).Archived());
    }

    [Fact]
    public void Restore_RefusesWhenActiveExists()
    {
        using var t = new TestRepo();
        var id = Make(t).Add("우산은 손에 든다", "design", "본문", "이유", false).Id;
        Make(t).Archive(id, "안 씀");
        TestRepo.Write(Path.Combine(t.Paths.Sub("rules"), id + ".md"), "---\ntitle: 새것\nstage: design\n---\n본문");
        Assert.Throws<ToolError>(() => Make(t).Restore(id));
        Assert.True(File.Exists(Path.Combine(t.Paths.Sub("rules-archive"), id + ".md")));
    }

    [Fact]
    public void Ids_WithPathCharacters_Rejected()
    {
        using var t = new TestRepo();
        Assert.Throws<ToolError>(() => Make(t).Edit("..\\x", null, null, "x", "이유"));
        Assert.Throws<ToolError>(() => Make(t).Archive("../x", "이유"));
        Assert.Throws<ToolError>(() => Make(t).Restore("a/b"));
        Assert.Throws<ToolError>(() => Make(t).Edit("없는-룰", null, null, "x", "이유"));
    }

    [Fact]
    public void Tools_OverStdio()
    {
        using var t = new TestRepo();
        using var c = new StdioClient(t);
        Assert.Contains("verify", c.Call("rules_get", new { }).Text);
        var (isError, text) = c.Call("rules_get", new { stage = "safety" });
        Assert.False(isError, text);
        Assert.Contains("쓸 수 있는 곳", text);
        Assert.False(c.Call("rule_add", new { title = "우산", stage = "design", text = "우산은 손에", reason = "시험" }).IsError);
        Assert.Contains("우산은 손에", c.Call("rules_get", new { query = "우산" }).Text);

        var id = Regex.Match(c.Call("rules_get", new { query = "우산" }).Text, @"rule-[0-9a-f-]+").Value;
        Assert.NotEmpty(id);
        var edited = c.Call("rule_edit", new { id, reason = "시험", text = "우산은 왼손에" });
        Assert.False(edited.IsError, edited.Text);
        Assert.Contains(id, c.Call("rules_get", new { query = "왼손" }).Text);
        Assert.False(c.Call("rule_archive", new { id, reason = "시험" }).IsError);
        Assert.Contains("맞는 룰이 없습니다", c.Call("rules_get", new { query = "왼손" }).Text);
        Assert.Contains(id, c.Call("rules_get", new { archived = true }).Text);
        Assert.False(c.Call("rule_restore", new { id }).IsError);
        Assert.Contains(id, c.Call("rules_get", new { query = "왼손" }).Text);
        Assert.Contains("보관한 룰이 없습니다", c.Call("rules_get", new { archived = true }).Text);
        Assert.True(c.Call("rule_edit", new { id = "10-flow", reason = "x", text = "x" }).IsError);
    }
}
