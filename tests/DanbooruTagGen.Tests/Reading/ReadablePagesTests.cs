using DanbooruTagGen.Core.Workbench;
using DanbooruTagGen.Core.Workbench.Reading;

namespace DanbooruTagGen.Tests.Reading;

public class ReadablePagesTests
{
    private static readonly ReadMode Mode = new("qwen3-vl-8b", Caption: false);

    private static ImageReading Read(string readBy, string describedBy) => new() { Scene = "s", ReadBy = readBy, DescribedBy = describedBy };

    [Fact]
    public void Needs_Legacy_IsDifferent_ButStaysRead()
    {
        var meta = new WorkbenchMeta { Images = { Img("old", @"C:\x\old.png", read: true) } };
        var plan = ReadablePages.Plan(meta, _ => true, rereadAll: false, Mode, ImagesKind.Story);
        Assert.Equal(new[] { "old" }, plan.AlreadyRead.Select(i => i.DisplayName));
        Assert.Equal(new[] { "old" }, plan.Different.Select(i => i.DisplayName));
        Assert.Empty(plan.ToRead);
    }

    [Fact]
    public void Needs_StoryCaption_AfterQwenOnly_NeedsOnlyCaption()
    {
        var needs = ReadablePages.Needs(Read("qwen3.5-9b", "qwen3.5-9b"), new ReadMode("qwen3.5-9b", Caption: true), ImagesKind.Story);
        Assert.Equal(new ReadNeeds(Qwen: false, Caption: true), needs);
        Assert.True(needs.Any);
    }

    [Fact]
    public void Needs_SameMode_NothingToDo()
    {
        Assert.False(ReadablePages.Needs(Read("qwen3.5-9b", "joycaption"), new ReadMode("qwen3.5-9b", Caption: true), ImagesKind.Story).Any);
        Assert.False(ReadablePages.Needs(Read("qwen3-vl-8b", "qwen3-vl-8b"), Mode, ImagesKind.Story).Any);
        Assert.Equal(new ReadNeeds(Qwen: true, Caption: false), ReadablePages.Needs(Read("qwen3-vl-8b", "joycaption"), Mode, ImagesKind.Story));
    }

    [Fact]
    public void Needs_SeparateCaption_IgnoresReadBy()
    {
        Assert.False(ReadablePages.Needs(Read("qwen3-vl-8b", "joycaption"), new ReadMode("qwen3.5-9b", Caption: true), ImagesKind.Separate).Any);
        Assert.Equal(new ReadNeeds(Qwen: true, Caption: false), ReadablePages.Needs(Read("qwen3.5-9b", "joycaption"), new ReadMode("qwen3.5-9b", Caption: false), ImagesKind.Separate));
    }

    [Fact]
    public void Needs_StoryCaption_TextOnly()
    {
        var story = ReadablePages.Needs(null, new ReadMode("qwen3.5-9b", Caption: true), ImagesKind.Story);
        Assert.Equal(new ReadNeeds(Qwen: true, Caption: true), story);
        Assert.True(story.TextOnly);
        Assert.False(ReadablePages.Needs(null, Mode, ImagesKind.Story).TextOnly);
        Assert.Equal(new ReadNeeds(Qwen: false, Caption: true), ReadablePages.Needs(null, new ReadMode("qwen3.5-9b", Caption: true), ImagesKind.Separate));
    }

    [Fact]
    public void Plan_RereadDifferent_MovesThemToRead()
    {
        var a = Img("a", @"C:\x\a.png", read: true);
        var b = Img("b", @"C:\x\b.png", read: true);
        var same = Img("c", @"C:\x\c.png");
        same.Reading = Read("qwen3-vl-8b", "qwen3-vl-8b");
        var meta = new WorkbenchMeta { Images = { a, b, same } };
        var plan = ReadablePages.Plan(meta, _ => true, rereadAll: false, Mode, ImagesKind.Story, rereadDifferent: true);
        Assert.Equal(new[] { "a", "b" }, plan.ToRead.Select(i => i.DisplayName));
        Assert.Equal(new[] { "c" }, plan.AlreadyRead.Select(i => i.DisplayName));
        Assert.Empty(plan.Different);
        Assert.Equal("qwen3.5-9b+joycaption", new ReadMode("qwen3.5-9b", Caption: true).Id);
        Assert.Equal("joycaption", new ReadMode("qwen3.5-9b", Caption: true).Describer);
    }

    [Fact]
    public void Needs_Direct_NeedsNoReading()
    {
        // JoyCaption만: 그림은 문장 단계에서 바로 본다 — 읽기 단계가 없다
        Assert.Equal(default, ReadablePages.Needs(null, ReadMode.JoyCaptionOnly, ImagesKind.Story));
        Assert.Equal(default, ReadablePages.Needs(Read("qwen3-vl-8b", "qwen3-vl-8b"), ReadMode.JoyCaptionOnly, ImagesKind.Separate));
        Assert.True(ReadMode.JoyCaptionOnly.Direct);
        Assert.False(new ReadMode("qwen3.5-9b", Caption: true).Direct);
    }

    [Fact]
    public void Plan_StoppedBeforeCaption_IsReadAgainNextTime()
    {
        // 대사는 읽었는데 그림 묘사 전에 멈춘 그림: 장면이 없으니 "읽은 것"이 아니다 — 다음 [시작]에서 이어 읽는다
        var half = Img("half", @"C:\x\half.png");
        half.Reading = new ImageReading { ReadBy = "qwen3.5-9b" };
        var gone = Img("gone", @"C:\x\gone.png");
        gone.Reading = new ImageReading { ReadBy = "qwen3.5-9b" };
        // 전에 다른 모델로 읽은 그림: 대사만 새로 읽고 멈추면 예전 장면이 남는다 — 이것도 읽다 만 것
        var mixed = Img("mixed", @"C:\x\mixed.png");
        mixed.Reading = new ImageReading { Scene = "old", ReadBy = "qwen3.5-9b", DescribedBy = "qwen3-vl-8b" };
        var done = Img("done", @"C:\x\done.png");
        done.Reading = Read("qwen3.5-9b", ReadMode.CaptionId);
        var other = Img("other", @"C:\x\other.png");   // 다 읽었는데 방식만 다름: 저절로 다시 읽지 않는다
        other.Reading = Read("qwen3.5-9b", "qwen3.5-9b");
        var meta = new WorkbenchMeta { Images = { half, gone, mixed, done, other } };
        var caption = new ReadMode("qwen3.5-9b", Caption: true);
        var plan = ReadablePages.Plan(meta, p => !p.Contains("gone"), rereadAll: false, caption, ImagesKind.Story);
        Assert.Equal(new[] { "half", "mixed" }, plan.ToRead.Select(i => i.DisplayName));
        Assert.Equal(new[] { "done", "gone", "other" }, plan.AlreadyRead.Select(i => i.DisplayName));   // 원본이 없으면 기록 그대로
        Assert.Equal(new[] { "gone", "other" }, plan.Different.Select(i => i.DisplayName));
        Assert.Equal(new ReadNeeds(Qwen: false, Caption: true), ReadablePages.Needs(half.Reading, caption, ImagesKind.Story));
        Assert.Equal(new ReadNeeds(Qwen: false, Caption: true), ReadablePages.Needs(mixed.Reading, caption, ImagesKind.Story));
        Assert.True(ReadablePages.Unfinished(half.Reading));
        Assert.False(ReadablePages.Unfinished(new ImageReading { Scene = "s" }));   // 이 기능 전에 읽은 것은 끝난 것
    }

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
        var plan = ReadablePages.Plan(meta, p => !p.Contains("gone"), rereadAll: false, Mode, ImagesKind.Story);
        Assert.Equal(new[] { "new" }, plan.ToRead.Select(i => i.DisplayName));
        Assert.Equal(new[] { "done" }, plan.AlreadyRead.Select(i => i.DisplayName));
        Assert.Equal(new[] { "gone", "old" }, plan.Missing.Select(i => i.DisplayName));
    }

    [Fact]
    public void Plan_RereadAll_PutsReadBackToRead()
    {
        var meta = new WorkbenchMeta { Images = { Img("done", @"C:\x\done.png", read: true), Img("new", @"C:\x\new.png") } };
        var plan = ReadablePages.Plan(meta, _ => true, rereadAll: true, Mode, ImagesKind.Story);
        Assert.Equal(new[] { "done", "new" }, plan.ToRead.Select(i => i.DisplayName));
        Assert.Empty(plan.AlreadyRead);
    }

    [Fact]
    public void Plan_ReadButFileGone_StaysRead()
    {
        var meta = new WorkbenchMeta { Images = { Img("done", @"C:\x\done.png", read: true) } };
        var plan = ReadablePages.Plan(meta, _ => false, rereadAll: true, Mode, ImagesKind.Story);
        Assert.Equal(new[] { "done" }, plan.AlreadyRead.Select(i => i.DisplayName));
        Assert.Empty(plan.Missing);
    }

    [Fact]
    public void Plan_SortedNaturally()
    {
        var meta = new WorkbenchMeta { Images = { Img("000010", @"C:\a"), Img("000002", @"C:\b"), Img("000001", @"C:\c") } };
        var plan = ReadablePages.Plan(meta, _ => true, rereadAll: false, Mode, ImagesKind.Story);
        Assert.Equal(new[] { "000001", "000002", "000010" }, plan.ToRead.Select(i => i.DisplayName));
    }
}
