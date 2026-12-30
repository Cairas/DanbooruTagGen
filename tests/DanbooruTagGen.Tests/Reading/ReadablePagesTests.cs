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

    /// <summary>그림 묘사 모델 고르기(설계 2026-12-30 AO): 다른 묘사 모델이 쓴 장면은 다르게 읽은 것(묘사만 다시), ToriiGate가 쓴 장면도 끝난 읽기.</summary>
    [Fact]
    public void Needs_OtherDescriber_DescribesAgain_AndToriiScenesAreFinished()
    {
        var torii = new ReadMode("qwen3.5-9b", Caption: true) { CaptionModel = ReadMode.ToriiId };
        Assert.Equal(new ReadNeeds(Qwen: false, Caption: true), ReadablePages.Needs(Read("qwen3.5-9b", "joycaption"), torii, ImagesKind.Story));
        Assert.False(ReadablePages.Needs(Read("qwen3.5-9b", ReadMode.ToriiId), torii, ImagesKind.Story).Any);
        Assert.Equal(new ReadNeeds(Qwen: false, Caption: true), ReadablePages.Needs(Read("qwen3.5-9b", ReadMode.ToriiId), new ReadMode("qwen3.5-9b", Caption: true), ImagesKind.Separate));
        Assert.False(ReadablePages.Unfinished(Read("qwen3.5-9b", ReadMode.ToriiId)));
        Assert.Equal("qwen3.5-9b+toriigate-0.5", torii.Id);
        Assert.Equal(ReadMode.ToriiId, torii.Describer);
        Assert.Equal("qwen3.5-9b", (torii with { Caption = false }).Describer);   // 묘사를 끄면 고른 묘사 모델은 쓰지 않는다
        Assert.True(ReadMode.IsCaptionModel(ReadMode.ToriiId) && ReadMode.IsCaptionModel(ReadMode.CaptionId) && !ReadMode.IsCaptionModel("qwen3.5-9b"));
        Assert.Equal(ReadMode.CaptionId, ReadMode.JoyCaptionOnly.CaptionModel);

        var pages = new[] { new PageNote("t", "t", Read("qwen3.5-9b", ReadMode.ToriiId)), new PageNote("q", "q", Read("qwen3.5-9b", "qwen3.5-9b")) };
        Assert.Single(SentenceReading.UnmeantScenes(pages));   // ToriiGate가 쓴 장면도 뜻을 채운다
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

    // 묘사 길이(설계 2026-12-27 N): 고른 길이와 다른 길이로 물은 묘사는 다르게 읽은 것 — 묘사 단계만 다시. 표시 전에 읽은 것은 그때 묻던 짧게로 본다.
    // 길이를 주지 않으면 길이는 보지 않는다(예전 부름 그대로).
    [Fact]
    public void Needs_DescribedAtAnotherLength_RedoesOnlyTheDescription()
    {
        var caption = new ReadMode("qwen3.5-9b", Caption: true);
        var joy = Read("qwen3.5-9b", ReadMode.CaptionId);
        Assert.Equal(new ReadNeeds(Qwen: false, Caption: true), ReadablePages.Needs(joy, caption, ImagesKind.Story, SceneLength.Detailed));
        Assert.False(ReadablePages.Needs(joy, caption, ImagesKind.Story, SceneLength.Short).Any);
        Assert.False(ReadablePages.Needs(joy, caption, ImagesKind.Story).Any);
        joy.DescribedAs = SceneLength.Detailed;
        Assert.False(ReadablePages.Needs(joy, caption, ImagesKind.Story, SceneLength.Detailed).Any);
        Assert.Equal(new ReadNeeds(Qwen: false, Caption: true), ReadablePages.Needs(joy, caption, ImagesKind.Separate, SceneLength.Full));

        var qwen = Read("qwen3-vl-8b", "qwen3-vl-8b");
        qwen.DescribedAs = SceneLength.Short;
        Assert.Equal(new ReadNeeds(Qwen: true, Caption: false), ReadablePages.Needs(qwen, Mode, ImagesKind.Story, SceneLength.Detailed));
        Assert.Equal(new ReadNeeds(Qwen: true, Caption: false), ReadablePages.Needs(qwen, Mode, ImagesKind.Separate, SceneLength.Detailed));
        Assert.False(ReadablePages.Needs(qwen, Mode, ImagesKind.Story, SceneLength.Short).Any);
        Assert.Equal(default, ReadablePages.Needs(qwen, ReadMode.JoyCaptionOnly, ImagesKind.Story, SceneLength.Full));
        // 이어지는 작품 + JoyCaption: 대사는 읽은 모델 그대로면 다시 읽지 않는다 — 길이는 묘사만의 일
        Assert.Equal(new ReadNeeds(Qwen: false, Caption: true), ReadablePages.Needs(Read("qwen3.5-9b", ReadMode.CaptionId), caption, ImagesKind.Story, SceneLength.Full));
    }

    [Fact]
    public void Plan_AnotherLength_IsDifferent_AndRereadOnlyWhenAsked()
    {
        var shortly = Img("short", @"C:\x\short.png");
        shortly.Reading = Read("qwen3-vl-8b", "qwen3-vl-8b");
        var detailed = Img("detailed", @"C:\x\detailed.png");
        detailed.Reading = Read("qwen3-vl-8b", "qwen3-vl-8b");
        detailed.Reading.DescribedAs = SceneLength.Detailed;
        var meta = new WorkbenchMeta { Images = { shortly, detailed } };
        var plan = ReadablePages.Plan(meta, _ => true, rereadAll: false, Mode, ImagesKind.Story, size: SceneLength.Detailed);
        Assert.Equal(new[] { "detailed", "short" }, plan.AlreadyRead.Select(i => i.DisplayName));
        Assert.Equal(new[] { "short" }, plan.Different.Select(i => i.DisplayName));
        var again = ReadablePages.Plan(meta, _ => true, rereadAll: false, Mode, ImagesKind.Story, rereadDifferent: true, size: SceneLength.Detailed);
        Assert.Equal(new[] { "short" }, again.ToRead.Select(i => i.DisplayName));
        Assert.Empty(ReadablePages.Plan(meta, _ => true, rereadAll: false, Mode, ImagesKind.Story).Different);

        // 기록에 남는다(작업대 부가 파일) — 계산한 길이는 쓰지 않는다
        var json = System.Text.Json.JsonSerializer.Serialize(detailed.Reading, DanbooruTagGen.Core.Persistence.JsonStore.Options);
        Assert.DoesNotContain("describedLength", json);
        var back = System.Text.Json.JsonSerializer.Deserialize<ImageReading>(json, DanbooruTagGen.Core.Persistence.JsonStore.Options)!;
        Assert.Equal(SceneLength.Detailed, back.DescribedAs);
        Assert.Equal(SceneLength.Detailed, back.Copy().DescribedLength);
        var old = System.Text.Json.JsonSerializer.Deserialize<ImageReading>("{\"scene\":\"s\"}", DanbooruTagGen.Core.Persistence.JsonStore.Options)!;
        Assert.Null(old.DescribedAs);
        Assert.Equal(SceneLength.Short, old.DescribedLength);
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
