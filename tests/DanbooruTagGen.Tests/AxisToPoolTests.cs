using DanbooruTagGen.Core.Models;
using DanbooruTagGen.Core.Workbench;

namespace DanbooruTagGen.Tests;

public class AxisToPoolTests
{
    private static RandomPoolSlot Axis(string label, params string[] tags)
    {
        var axis = new RandomPoolSlot { Label = label, PoolId = "attached" };
        foreach (var t in tags) axis.Tags.Add(t);
        return axis;
    }

    // 축이 직접 가진 후보만 — 붙은 풀은 이미 공용 풀이다. 원문(가중치 · 자주도)은 그대로, 순서도 그대로.
    [Fact]
    public void Make_CopiesOwnCandidatesAsTheyAre()
    {
        var pool = AxisToPool.Make(Axis("표정", "(Her face melts into bliss:1.3)", "3::blush", "smile"), "표정", Array.Empty<Pool>());
        Assert.NotNull(pool);
        Assert.Equal("표정", pool!.Name);
        Assert.Equal(new[] { "(Her face melts into bliss:1.3)", "3::blush", "smile" }, pool.Candidates);
    }

    [Fact]
    public void Make_NameTakenGetsNextNumber()
    {
        var existing = new[] { new Pool { Name = "표정" }, new Pool { Name = "표정 2" } };
        Assert.Equal("표정 3", AxisToPool.Make(Axis("x", "smile"), " 표정 ", existing)!.Name);
    }

    [Fact]
    public void Make_BlankNameUsesAxisLabel()
    {
        Assert.Equal("숨", AxisToPool.Make(Axis("숨", "panting"), "  ", Array.Empty<Pool>())!.Name);
        Assert.Equal("풀", AxisToPool.Make(Axis(" ", "panting"), "", Array.Empty<Pool>())!.Name);
    }

    [Fact]
    public void Make_NoOwnCandidatesGivesNothing() =>
        Assert.Null(AxisToPool.Make(Axis("표정"), "표정", Array.Empty<Pool>()));
}
