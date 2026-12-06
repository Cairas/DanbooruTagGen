using DanbooruTagGen.Core.Workbench;
using DanbooruTagGen.Core.Workbench.Reading;

namespace DanbooruTagGen.Tests.Reading;

public class ReadablePagesTests
{
    private static AnalyzedImage Img(string name, string? path, bool read = false)
    {
        var img = TagJudgeTests.Image(name);
        img.SourcePath = path;
        if (read) img.Reading = new ImageReading { Scene = "s" };
        return img;
    }

    [Fact]
    public void Plan_SplitsMissingReadAndToRead()
    {
        var meta = new WorkbenchMeta { Images = { Img("old", null), Img("gone", @"C:\x\gone.png"), Img("done", @"C:\x\done.png", read: true), Img("new", @"C:\x\new.png") } };
        var plan = ReadablePages.Plan(meta, p => !p.Contains("gone"), rereadAll: false);
        Assert.Equal(new[] { "new" }, plan.ToRead.Select(i => i.DisplayName));
        Assert.Equal(new[] { "done" }, plan.AlreadyRead.Select(i => i.DisplayName));
        Assert.Equal(new[] { "gone", "old" }, plan.Missing.Select(i => i.DisplayName));
    }

    [Fact]
    public void Plan_RereadAll_PutsReadBackToRead()
    {
        var meta = new WorkbenchMeta { Images = { Img("done", @"C:\x\done.png", read: true), Img("new", @"C:\x\new.png") } };
        var plan = ReadablePages.Plan(meta, _ => true, rereadAll: true);
        Assert.Equal(new[] { "done", "new" }, plan.ToRead.Select(i => i.DisplayName));
        Assert.Empty(plan.AlreadyRead);
    }

    [Fact]
    public void Plan_ReadButFileGone_StaysRead()
    {
        var meta = new WorkbenchMeta { Images = { Img("done", @"C:\x\done.png", read: true) } };
        var plan = ReadablePages.Plan(meta, _ => false, rereadAll: true);
        Assert.Equal(new[] { "done" }, plan.AlreadyRead.Select(i => i.DisplayName));
        Assert.Empty(plan.Missing);
    }

    [Fact]
    public void Plan_SortedNaturally()
    {
        var meta = new WorkbenchMeta { Images = { Img("000010", @"C:\a"), Img("000002", @"C:\b"), Img("000001", @"C:\c") } };
        var plan = ReadablePages.Plan(meta, _ => true, rereadAll: false);
        Assert.Equal(new[] { "000001", "000002", "000010" }, plan.ToRead.Select(i => i.DisplayName));
    }
}
