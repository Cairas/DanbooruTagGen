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

    private const string Guide = """
        # 가이드
        머리말
        ## 6. 다른 장
        ### 가져오지 않는 제목
        본문 X
        ## 7. 제작 워크플로우
        ### 왜 필요한가
        본문 A
        둘째 줄
        ## 8. 검증 체인
        ### 5) 실제 샘플 생성
        `_TempSampleDump.cs`를 만든다.
        ### 4) 테스트
        본문 B
        ## 9. 설계 원칙
        머리 문장
        ### 얼굴을 가리지 않는다 (2026-08-01)
        본문 C
        ```
        ### 코드 안의 제목 아님
        ```
        ## 10. UI
        ### UI 제목
        본문 Y
        ## 11. 체크리스트
        - 항목
        """;

    private const string Workflow = """
        # 워크플로우
        ### 얼굴을 가리지 않는다
        겹치는 본문
        ### 새로운 원칙
        본문 D
        """;

    [Fact]
    public void Import_SplitsAndExcludes()
    {
        using var t = new TestRepo();
        TestRepo.Write(Path.Combine(t.Repo, "guide.md"), Guide);
        TestRepo.Write(Path.Combine(t.Repo, "docs", "concept-creation-workflow.md"), Workflow);
        var before = t.Snapshot();
        var report = new RuleImporter(t.Paths, new WriteGate(t.Paths)).Run(force: false);
        Assert.Equal(before, t.Snapshot());

        var all = RuleBook.Stages.SelectMany(s => Make(t).For(s)).Where(r => r.Local).ToList();
        Assert.Equal(new[] { "11. 체크리스트", "4) 테스트", "새로운 원칙", "설계 원칙", "얼굴을 가리지 않는다 (2026-08-01)", "왜 필요한가" }.Order(),
            all.Select(r => r.Title == "9. 설계 원칙" ? "설계 원칙" : r.Title).Order());
        Assert.Equal("본문 A\n둘째 줄", all.Single(r => r.Title == "왜 필요한가").Text);
        Assert.Equal("flow", all.Single(r => r.Title == "왜 필요한가").Stage);
        Assert.Equal("verify", all.Single(r => r.Title == "4) 테스트").Stage);
        Assert.Equal("design", all.Single(r => r.Title.StartsWith("얼굴")).Stage);
        Assert.Contains("### 코드 안의 제목 아님", all.Single(r => r.Title.StartsWith("얼굴")).Text);
        Assert.Contains("5) 실제 샘플 생성", report.Excluded.Keys);
        Assert.Contains("_TempSampleDump", report.Excluded["5) 실제 샘플 생성"]);
        Assert.Contains("얼굴을 가리지 않는다", report.Duplicates);
        Assert.Contains("_TempSampleDump", File.ReadAllText(Path.Combine(t.Paths.Sub("reports"), "import-excluded.md")));
    }

    [Fact]
    public void Import_RefusesTwice()
    {
        using var t = new TestRepo();
        TestRepo.Write(Path.Combine(t.Repo, "guide.md"), Guide);
        Make(t).Add("직접 추가", "design", "지워지면 안 된다", "이유", false);
        var importer = new RuleImporter(t.Paths, new WriteGate(t.Paths));
        importer.Run(false);
        Assert.Contains("--force", Assert.Throws<ToolError>(() => importer.Run(false)).Message);
        importer.Run(true);
        var local = RuleBook.Stages.SelectMany(s => Make(t).For(s)).Where(r => r.Local).ToList();
        Assert.Single(local, r => r.Title == "왜 필요한가");
        Assert.Single(local, r => r.Title == "직접 추가");
    }

    [Fact]
    public void Import_MissingSources_Throws()
    {
        using var t = new TestRepo();
        Assert.Throws<ToolError>(() => new RuleImporter(t.Paths, new WriteGate(t.Paths)).Run(false));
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
    }
}
