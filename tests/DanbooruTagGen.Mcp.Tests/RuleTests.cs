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
        ### 1) 태그 검증
        사전에 있는 태그가 우선이라는 원칙은 그대로 둔다. 짧아도 뜻이 남으면 옮긴다.

        `anima-only:` 접두어를 붙인다.

        아래 스크립트를 돌린다:

        ```python
        import csv
        ```

        - 남는 항목: 읽고 나서 판단한다.
        - 빠지는 항목: `python tools/conflict_scan.py`를
          매번 돌린다.
        - 남는 항목 둘: 저빈도는 받친다.
        ### 4) 테스트
        본문 B
        ### 5) 실제 샘플 생성
        `_TempSampleDump.cs`를 만든다.
        ## 9. 설계 원칙
        머리 문장
        ### 얼굴을 가리지 않는다 (2026-08-01)
        본문 C
        ```
        ### 코드 안의 제목 아님
        ```
        ### 없어진 것만 있는 조각
        Anima 출력 모드에서는 AnimaPhraseBook이 문장을 만든다.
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
        ### 1) 태그 검증
        이 문서에만 있는 원칙은 남아야 한다고 적어 둔다.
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
        Assert.Equal(new[] { "1) 태그 검증", "1) 태그 검증", "11. 체크리스트", "9. 설계 원칙", "새로운 원칙", "얼굴을 가리지 않는다 (2026-08-01)", "왜 필요한가" }.Order(), all.Select(r => r.Title).Order());
        Assert.Equal("본문 A\n둘째 줄", all.Single(r => r.Title == "왜 필요한가").Text);
        Assert.Equal("flow", all.Single(r => r.Title == "왜 필요한가").Stage);
        Assert.Equal("design", all.Single(r => r.Title.StartsWith("얼굴")).Stage);
        Assert.Contains("### 코드 안의 제목 아님", all.Single(r => r.Title.StartsWith("얼굴")).Text);
        Assert.Contains(report.Excluded, e => e.StartsWith("5) 실제 샘플 생성"));
        Assert.Contains(report.Excluded, e => e.StartsWith("4) 테스트"));
        Assert.Contains(report.Excluded, e => e.StartsWith("없어진 것만 있는 조각"));
        Assert.Contains("얼굴을 가리지 않는다", report.Duplicates);
    }

    [Fact]
    public void Import_TrimsOnlyDeadBlocks()
    {
        using var t = new TestRepo();
        TestRepo.Write(Path.Combine(t.Repo, "guide.md"), Guide);
        var report = new RuleImporter(t.Paths, new WriteGate(t.Paths)).Run(force: false);
        var rule = Make(t).All().Single(r => r.Title == "1) 태그 검증");
        Assert.Equal("verify", rule.Stage);
        Assert.Equal("사전에 있는 태그가 우선이라는 원칙은 그대로 둔다. 짧아도 뜻이 남으면 옮긴다.\n\n- 남는 항목: 읽고 나서 판단한다.\n- 남는 항목 둘: 저빈도는 받친다.", rule.Text);
        Assert.Contains(report.Trimmed, x => x.Contains("1) 태그 검증") && x.Contains("anima-only:"));
        var file = File.ReadAllText(Path.Combine(t.Paths.Sub("reports"), "import-excluded.md"));
        Assert.Contains("anima-only:", file);
        Assert.Contains("_TempSampleDump", file);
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
