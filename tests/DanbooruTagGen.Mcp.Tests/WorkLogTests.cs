using System.Diagnostics;
using DanbooruTagGen.Mcp.Services;

namespace DanbooruTagGen.Mcp.Tests;

public class WorkLogTests
{
    private static WorkLog Make(TestRepo t) => new(t.Paths, new WriteGate(t.Paths));

    [Theory]
    [InlineData(WorkStage.상의, "작업: 테스트 · 단계 1/6 상의 · 다음: 사용자 확인 · 룰: talk")]
    [InlineData(WorkStage.피치, "작업: 테스트 · 단계 2/6 피치 · 다음: 사용자 확인 · 룰: talk")]
    [InlineData(WorkStage.승인, "작업: 테스트 · 단계 3/6 승인 · 다음: 사용자 확인 · 룰: talk")]
    [InlineData(WorkStage.초안, "작업: 테스트 · 단계 4/6 초안 · 다음: 사용자 확인 · 룰: format")]
    [InlineData(WorkStage.샘플, "작업: 테스트 · 단계 5/6 샘플 · 다음: 사용자 확인 · 룰: verify")]
    [InlineData(WorkStage.반영, "작업: 테스트 · 단계 6/6 반영 · 다음: 사용자 확인 · 룰: safety")]
    public void Footer_Format(WorkStage stage, string expected)
    {
        using var t = new TestRepo();
        var log = Make(t);
        log.Start("테스트", null);
        log.Update(new WorkUpdate { Stage = stage, Next = "사용자 확인" });
        Assert.Equal(expected, log.Line("check"));
    }

    [Fact]
    public void Footer_NoWork()
    {
        using var t = new TestRepo();
        Assert.Equal("작업 없음 — 컨셉 작업이면 work_start", Make(t).Line("check"));
    }

    [Fact]
    public void SurvivesRestart()
    {
        using var t = new TestRepo();
        var log = Make(t);
        log.Start("먼저", null);
        Thread.Sleep(20);
        var second = log.Start("나중", "목표");
        Assert.Equal(second.Id, Make(t).Current!.Id);
        Assert.Equal("목표", Make(t).Current!.Goal);
    }

    [Fact]
    public void TwoSessions_KeepOwnCurrent()
    {
        using var t = new TestRepo();
        WorkLog a = Make(t), b = Make(t);
        a.Start("가", null);
        Thread.Sleep(20);
        b.Start("나", null);
        b.Update(new WorkUpdate { Next = "b" });
        Assert.Equal("가", a.Current!.Title);
        Assert.Equal("나", b.Current!.Title);
    }

    [Fact]
    public void Update_AppendsNotReplaces()
    {
        using var t = new TestRepo();
        var log = Make(t);
        log.Start("가", null);
        log.Update(new WorkUpdate { Agreed = ["하나"] });
        log.Update(new WorkUpdate { Agreed = ["둘", "하나"], Rejected = [new Rejection("셋", "어색함")] });
        var w = Make(t).Current!;
        Assert.Equal(new[] { "하나", "둘" }, w.Agreed);
        Assert.Equal("어색함", Assert.Single(w.Rejected).Why);
    }

    [Fact]
    public void Update_FromOtherSession_IsMerged()
    {
        using var t = new TestRepo();
        var a = Make(t);
        var item = a.Start("가", null);
        var b = Make(t);
        b.Resume(item.Id);
        a.Update(new WorkUpdate { Agreed = ["a"] });
        b.Update(new WorkUpdate { Agreed = ["b"] });
        Assert.Equal(new[] { "a", "b" }, Make(t).Current!.Agreed);
    }

    [Fact]
    public void Resolved_RemovesOpen()
    {
        using var t = new TestRepo();
        var log = Make(t);
        log.Start("가", null);
        log.Update(new WorkUpdate { Open = ["조명?", "장소?"] });
        log.Update(new WorkUpdate { Resolved = ["조명?"] });
        Assert.Equal(new[] { "장소?" }, log.Current!.Open);
        Assert.Contains("없는 질문", Assert.Throws<ToolError>(() => log.Update(new WorkUpdate { Resolved = ["없는 질문"] })).Message);
    }

    [Fact]
    public void Update_WithoutWork_Throws()
    {
        using var t = new TestRepo();
        Assert.Contains("work_start", Assert.Throws<ToolError>(() => Make(t).Update(new WorkUpdate { Next = "x" })).Message);
    }

    [Fact]
    public void Close_HidesFromCurrent()
    {
        using var t = new TestRepo();
        var log = Make(t);
        var w = log.Start("가", null);
        log.Close("완료");
        Assert.Null(log.Current);
        Assert.Null(Make(t).Current);
        Assert.Empty(log.List(includeClosed: false));
        Assert.Equal("완료", Assert.Single(log.List(includeClosed: true)).Result);
        Assert.Equal(w.Id, log.Resume(w.Id).Id);
        Assert.Null(log.Current!.ClosedAt);
    }

    [Fact]
    public void Touch_RecordsIdsOnce()
    {
        using var t = new TestRepo();
        var log = Make(t);
        log.Touch("preset-r-n1");
        log.Start("가", null);
        log.Touch("preset-r-n1");
        log.Touch("preset-r-n1");
        Assert.Equal(new[] { "preset-r-n1" }, log.Current!.Touched);
    }

    [Fact]
    public void Resume_Unknown_Throws()
    {
        using var t = new TestRepo();
        Assert.Throws<ToolError>(() => Make(t).Resume("없음"));
        Assert.Throws<ToolError>(() => Make(t).Resume(@"..\..\settings"));
    }

    [Fact]
    public void CorruptFile_IsSkipped()
    {
        using var t = new TestRepo();
        var log = Make(t);
        log.Start("가", null);
        TestRepo.Write(Path.Combine(t.Paths.Sub("work"), "broken.json"), "{");
        Assert.Equal("가", Make(t).Current!.Title);
    }

    [Fact]
    public void Brief_HasEverySection_AndLimit()
    {
        using var t = new TestRepo();
        var log = Make(t);
        log.Start("테스트 컨셉", "목표 문장");
        for (int i = 0; i < 40; i++)
            log.Update(new WorkUpdate
            {
                Agreed = [$"합의 {i} " + new string('가', 100)], Rejected = [new Rejection($"기각 {i}", new string('나', 100))],
                Open = [$"질문 {i} " + new string('다', 100)], Quote = $"인용 {i} " + new string('라', 100),
            });
        log.Update(new WorkUpdate { Stage = WorkStage.초안, Next = "다음 할 일" });
        var brief = log.Brief();
        Assert.True(brief.Length <= 1500, brief.Length.ToString());
        foreach (var s in new[] { "테스트 컨셉", "초안", "목표 문장", "합의 39", "기각 39", "질문 39", "인용 39", "다음 할 일", "더" })
            Assert.Contains(s, brief);
    }

    [Fact]
    public void Brief_NoWork_IsEmpty()
    {
        using var t = new TestRepo();
        Assert.Equal("", Make(t).Brief());
    }

    [Fact]
    public void Brief_PrintsAndExits()
    {
        using var t = new TestRepo();
        Make(t).Start("형틀 컨셉", null);
        var watch = Stopwatch.StartNew();
        using var p = StdioClient.Start(t, StdioClient.ServerExe, "--brief");
        var text = p.StandardOutput.ReadToEnd();
        p.WaitForExit();
        Assert.Contains("형틀 컨셉", text);
        Assert.Equal(0, p.ExitCode);
        Assert.True(watch.Elapsed < TimeSpan.FromSeconds(2), watch.Elapsed.ToString());
    }

    [Fact]
    public void Brief_NoRepo_StillExitsCleanly()
    {
        using var t = new TestRepo();
        Directory.Delete(t.Repo, true);
        using var p = StdioClient.Start(t, StdioClient.ServerExe, "--brief");
        Assert.Equal("", p.StandardOutput.ReadToEnd());
        p.WaitForExit();
        Assert.Equal(0, p.ExitCode);
    }

    [Fact]
    public void Tools_OverStdio()
    {
        using var t = new TestRepo();
        using var c = new StdioClient(t);
        Assert.Contains("형틀", c.Call("work_start", new { title = "형틀", goal = "새로 만들기" }).Text);
        var (isError, text) = c.Call("work_update", new { stage = "초안", agreed = new[] { "야외" }, rejected = new[] { new { what = "실내", why = "답답함" } }, quote = "그래 그렇게 해" });
        Assert.False(isError, text);
        Assert.Contains("단계 4/6 초안", text);
        Assert.Contains("상의, 피치, 승인, 초안, 샘플, 반영", c.Call("work_update", new { stage = "엉뚱" }).Text);
        Assert.Contains("형틀", c.Call("work_list", new { }).Text);
        Assert.Contains("작업 없음", c.Call("work_close", new { result = "끝" }).Text);
    }
}
