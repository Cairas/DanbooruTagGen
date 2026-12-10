using DanbooruTagGen.Core.Logging;

namespace DanbooruTagGen.Tests;

public class SlowRecordTests
{
    [Fact]
    public void Fast_runs_are_never_logged()
    {
        var record = new SlowRecord(300);
        Assert.False(record.IsNewWorst(0));
        Assert.False(record.IsNewWorst(299));
    }

    [Fact]
    public void Only_a_run_slower_than_every_earlier_one_is_logged()
    {
        var record = new SlowRecord(300);
        Assert.True(record.IsNewWorst(300));
        Assert.False(record.IsNewWorst(300));
        Assert.False(record.IsNewWorst(250));
        Assert.True(record.IsNewWorst(800));
        Assert.False(record.IsNewWorst(500));
        Assert.True(record.IsNewWorst(801));
    }
}
