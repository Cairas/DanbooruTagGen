using DanbooruTagGen.Core.Workbench;

namespace DanbooruTagGen.Tests;

public class WorkEstimateTests
{
    private static TimeSpan S(double seconds) => TimeSpan.FromSeconds(seconds);

    /// <summary>첫 개가 <paramref name="first"/>초, 그 뒤로 <paramref name="each"/>초씩 걸리는 일을 <paramref name="done"/>개까지 한 모습.</summary>
    private static WorkEstimate Ran(int total, int done, double first, double each)
    {
        var work = new WorkEstimate();
        work.Begin(total, S(0));
        for (int i = 1; i <= done; i++) work.Report(i, S(first + (i - 1) * each));
        return work;
    }

    [Fact]
    public void LongWork_ShowsAsSoonAsItCanBeEstimated()
    {
        var work = Ran(300, 2, 0.4, 0.4);
        Assert.False(work.ShouldShow(S(0.8)));
        Assert.Null(work.Left(S(0.8)));

        work = Ran(300, 3, 0.4, 0.4);
        Assert.True(work.ShouldShow(S(1.2)));
        Assert.Equal(297 * 0.4, work.Left(S(1.2))!.Value.TotalSeconds, 3);
    }

    [Fact]
    public void ShortWork_IsNeverShown()
    {
        var work = Ran(10, 10, 0.4, 0.4);
        foreach (var at in new[] { 0.5, 1.2, 1.9 }) Assert.False(Ran(10, (int)(at / 0.4), 0.4, 0.4).ShouldShow(S(at)));
        Assert.False(work.ShouldShow(S(4)));
    }

    [Fact]
    public void WorkThatCannotBeEstimated_ShowsAfterTwoSeconds()
    {
        var work = new WorkEstimate();
        work.Begin(null, S(0));
        Assert.False(work.ShouldShow(S(1.9)));
        Assert.True(work.ShouldShow(S(2)));
        Assert.Null(work.Left(S(2)));

        // 모델을 올리느라 첫 장이 안 끝난 경우도 같다. 한 번 보이면 어림이 짧게 나와도 사라지지 않는다.
        var counted = new WorkEstimate();
        counted.Begin(4, S(0));
        Assert.True(counted.ShouldShow(S(2.5)));
        for (int i = 1; i <= 3; i++) counted.Report(i, S(3 + i * 0.1));
        Assert.True(counted.ShouldShow(S(3.4)));
    }

    [Fact]
    public void TimeLeft_IgnoresTheSlowFirstItemAndFollowsTheRecentPace()
    {
        Assert.Equal(97, Ran(100, 3, 30, 1).Left(S(32))!.Value.TotalSeconds, 3);

        var slowed = Ran(100, 30, 1, 1);
        for (int i = 31; i <= 60; i++) slowed.Report(i, S(30 + (i - 30) * 5));
        Assert.Equal(40 * 5, slowed.Left(S(180))!.Value.TotalSeconds, 3);
        Assert.Equal(40 * 5 - 3, slowed.Left(S(183))!.Value.TotalSeconds, 3);   // 다음 알림을 기다리는 동안에도 줄어든다
        Assert.Equal(TimeSpan.Zero, slowed.Left(S(9999)));
    }

    [Fact]
    public void NewPhase_StartsCountingAgainButStaysShown()
    {
        var work = Ran(100, 50, 1, 1);
        Assert.True(work.ShouldShow(S(50)));
        work.Begin(20, S(51));
        Assert.Equal(0, work.Done);
        Assert.Null(work.Left(S(51)));
        Assert.True(work.ShouldShow(S(51)));
        work.Report(3, S(52));
        Assert.Null(work.Left(S(52)));   // 한 번에 세 개가 끝났다 — 빠르기를 아직 모른다
        work.Report(6, S(55));
        Assert.Equal(14, work.Left(S(55))!.Value.TotalSeconds, 3);
        work.Report(5, S(56));           // 늦게 온 알림은 버린다
        Assert.Equal(6, work.Done);
    }

    [Theory]
    [InlineData(2, "거의 끝남")]
    [InlineData(6, "약 5초 남음")]
    [InlineData(43, "약 45초 남음")]
    [InlineData(59, "약 1분 남음")]
    [InlineData(78, "약 1분 20초 남음")]
    [InlineData(599, "약 10분 남음")]
    [InlineData(1500, "약 25분 남음")]
    [InlineData(3600, "약 1시간 남음")]
    [InlineData(3900, "약 1시간 5분 남음")]
    public void LeftText_IsRounded(double seconds, string text) => Assert.Equal(text, WorkEstimate.LeftText(S(seconds)));
}
