using System.Net.Http;
using DanbooruTagGen.Core.Workbench;
using DanbooruTagGen.Core.Workbench.Reading;

namespace DanbooruTagGen.Tests.Reading;

/// <summary>그림과 맞대보기(설계 2026-12-26 E): 그림을 실어 문장 가운데 그림에 없는 곳을 베껴 받고, 문장에 있는 것만 남긴다.
/// 고칠 것으로 골랐으면 그 곳만 빼거나 그림대로 바꾸게 한다(그림 · 설명은 틀릴 수 있다는 말과 함께).</summary>
public class PictureCheckTests
{
    private const string Line = "She kneels on the bed, his hand on her breast, a red pillow behind her.";

    private static PageNote Note(string name, string scene = "a woman kneels on a bed") =>
        new("id-" + name, name, new ImageReading { Scene = scene });

    private static readonly Func<PageNote, CancellationToken, Task<byte[]?>> Jpeg = (_, _) => Task.FromResult<byte[]?>(new byte[] { 1, 2 });

    [Fact]
    public void Read_ListOrNullWhenUnreadable()
    {
        Assert.Equal(["his hand on her breast"], PictureCheck.Read("""```json {"not_in_picture": ["his hand on her breast"]} ```"""));
        Assert.Empty(PictureCheck.Read("""{"not_in_picture": []}""")!);
        Assert.Null(PictureCheck.Read("all good"));
        Assert.Null(PictureCheck.Read("""{"line": "x"}"""));
    }

    [Fact]
    public void Phrases_OnlyWhatTheLineHas_AsTheLineWritesIt()
    {
        var found = new[] { "His Hand on her  breast", "\"a red pillow.\"", "a window", "his hand", "he", "his hand on her breast", "bed" };
        Assert.Equal(["his hand on her breast", "a red pillow", "bed"], PictureCheck.Phrases(found, Line));
    }

    [Fact]
    public void Phrases_KeepsTheMost_AndMatchesWholeWords()
    {
        var line = "one two three four five six seven eight";
        Assert.Equal(PictureCheck.Most, PictureCheck.Phrases(["one", "two", "three", "four", "five", "six"], line).Count);
        Assert.Empty(PictureCheck.Phrases(["he kneels", "kne"], Line));   // "She kneels"의 일부일 뿐이다
    }

    [Fact]
    public void Remaining_IsWhatTheTextStillHas()
    {
        Assert.Equal(["a red pillow"], PictureCheck.Remaining("She kneels on the bed, a red pillow behind her.", ["his hand on her breast", "a red pillow"]));
    }

    [Fact]
    public void Prompt_CarriesTheLineAndTheShape()
    {
        var cast = PictureCast.Of(TagJudgeTests.Image("p", ("1girl", .9f), ("solo", .9f)));
        var ask = PictureCheck.Prompt(Line, cast);
        Assert.Contains("text: " + Line, ask);
        Assert.Contains("\"not_in_picture\"", ask);
        Assert.Contains("Copy each such part word for word from the text", ask);
        Assert.Contains("Only one person is in this picture", ask);
    }

    [Fact]
    public void FixPrompt_WithUnseen_AttachesThePictureNote_AndWithoutIsUnchanged()
    {
        var none = new LineIssues([], [], [], []);
        var plain = ReadingPrompts.Fix("scene", Line, none, SceneLength.Short, true);
        Assert.Equal(plain, ReadingPrompts.Fix("scene", Line, none, SceneLength.Short, true, unseen: [], seen: false));
        Assert.DoesNotContain("The picture itself is attached", plain);
        var fix = ReadingPrompts.Fix("scene", Line, none, SceneLength.Short, true, unseen: ["his hand on her breast"], seen: true);
        Assert.Contains("- It describes things the picture does not show: \"his hand on her breast\". Take them out, or change them to what the picture shows.", fix);
        Assert.Contains("The picture itself is attached", fix);
    }

    [Fact]
    public async Task CheckLines_OneByOneWithThePicture_SkipsEmptyAndNotInserted()
    {
        var pages = new[] { Note("a"), Note("b"), Note("c") };
        var lines = new SceneLine?[] { new(true, Line, ""), null, new(false, "She reads a letter.", "") };
        var chat = new ScriptedChat(ScriptedChat.Ok("""{"not_in_picture": ["his hand on her breast", "a lamp"]}"""));
        var done = new List<int>();
        var result = await new SentenceReading(chat).CheckLinesAsync(pages, lines, story: false, Jpeg, new SyncReport(done), CancellationToken.None);
        Assert.Single(chat.Asks);
        Assert.Equal(new byte[] { 1, 2 }, chat.Asks[0].Jpeg);
        Assert.Equal(0.2, chat.Asks[0].Temperature);
        Assert.Equal(["his hand on her breast"], result[0]!.Unseen);
        Assert.Null(result[0]!.Fixed);   // 고칠 것으로 고르지 않았다
        Assert.Null(result[1]);
        Assert.Null(result[2]);
        Assert.Equal([1], done);
        Assert.Equal(1, SentenceReading.ToCheck(lines));
    }

    [Fact]
    public async Task CheckLines_UnreadableTwice_IsUnknown_AndErrorsSkipThatLine()
    {
        var lines = new SceneLine?[] { new(true, Line, ""), new(true, Line, "") };
        var odd = new ScriptedChat(ScriptedChat.Ok("no json"));
        var unknown = await new SentenceReading(odd).CheckLinesAsync([Note("a"), Note("b")], lines, false, Jpeg, null, CancellationToken.None);
        Assert.Equal([0.2, 0.4, 0.2, 0.4], odd.Asks.Select(a => a.Temperature));
        Assert.All(unknown, Assert.Null);

        var flaky = new ScriptedChat((_, i) => i == 0 ? throw new HttpRequestException("down") : ScriptedChat.Ok("""{"not_in_picture": []}"""));
        var some = await new SentenceReading(flaky).CheckLinesAsync([Note("a"), Note("b")], lines, false, Jpeg, null, CancellationToken.None);
        Assert.Null(some[0]);
        Assert.Empty(some[1]!.Unseen);

        var down = new ScriptedChat((_, _) => throw new HttpRequestException("down"));
        var five = Enumerable.Range(0, 5).Select(i => Note("p" + i)).ToArray();
        await new SentenceReading(down).CheckLinesAsync(five, five.Select(_ => (SceneLine?)new SceneLine(true, Line, "")).ToList(), false, Jpeg, null, CancellationToken.None);
        Assert.Equal(SentenceReading.ErrorStreak, down.Asks.Count);   // 서버가 멎었다 — 나머지는 묻지 않는다
    }

    [Fact]
    public async Task CheckLines_FixesWhatThePictureDoesNotShow_WhenChosen()
    {
        const string Fixed = "She kneels on the bed with both hands on her breasts, a red pillow behind her.";
        var chat = new ScriptedChat((ask, _) => ask.User.Contains("not_in_picture", StringComparison.Ordinal)
            ? ScriptedChat.Ok("""{"not_in_picture": ["his hand on her breast"]}""")
            : ask.User.Contains("Translate", StringComparison.Ordinal) ? ScriptedChat.Ok("""{"korean": "침대 위에 무릎 꿇은 여자"}""")
            : ScriptedChat.Ok($$"""{"line": "{{Fixed}}"}"""));
        var reader = new SentenceReading(chat) { Mend = IssueKinds.All | IssueKinds.Unseen };
        var result = await reader.CheckLinesAsync([Note("a")], [new SceneLine(true, Line, "")], false, Jpeg, null, CancellationToken.None);
        Assert.Equal(["his hand on her breast"], result[0]!.Unseen);
        Assert.Equal(LineFinish.En(Fixed), result[0]!.Fixed?.En);
        Assert.Equal("침대 위에 무릎 꿇은 여자", result[0]!.Fixed?.Ko);
        var fix = chat.Asks.Single(a => a.User.Contains("Problems:", StringComparison.Ordinal));
        Assert.Equal(new byte[] { 1, 2 }, fix.Jpeg);
        Assert.Contains("\"his hand on her breast\"", fix.User);
    }

    [Fact]
    public async Task FixUnseen_RejectsAnswersThatKeepItOrLoseTooMuch()
    {
        foreach (var reply in new[] { Line, "She kneels.", "She kneels on the bed, his hand on her breast, behind her a pillow." })
        {
            var chat = new ScriptedChat(ScriptedChat.Ok($$"""{"line": "{{reply}}"}"""));
            Assert.Null(await new SentenceReading(chat).FixUnseenAsync(Note("a"), Line, ["his hand on her breast"], false, new byte[] { 1 }, CancellationToken.None));
            Assert.Equal(2, chat.Asks.Count);   // 0.3 → 0.6
        }
    }

    private const string Grip = "her right hand gripping the sheet";

    [Fact]
    public void Prompt_AsksForWhatTheTextLeavesOut_AndSkipsWhatTheAxesChoose()
    {
        var ask = PictureCheck.Prompt(Line);
        Assert.Contains("\"left_out\"", ask);
        Assert.Contains("at most three important things the picture clearly shows that the text does not say", ask);
        Assert.Contains("how a body is placed or posed", ask);
        Assert.Contains("how the shot is framed", ask);
        Assert.DoesNotContain("chosen separately", ask);
        var axes = PictureCheck.Prompt(Line, null, Elsewhere.Pose | Elsewhere.Viewpoint | Elsewhere.Expression);
        Assert.DoesNotContain("how a body is placed or posed", axes);
        Assert.DoesNotContain("how the shot is framed", axes);
        Assert.Contains("Also do not list her facial expression, the camera angle or framing, her body pose: they are chosen separately.", axes);
    }

    [Fact]
    public void ReadLeftOut_EmptyWhenTheReplyHasNone()
    {
        Assert.Empty(PictureCheck.ReadLeftOut("""{"not_in_picture": []}"""));
        Assert.Empty(PictureCheck.ReadLeftOut("no json"));
        Assert.Equal([Grip], PictureCheck.ReadLeftOut($$"""{"not_in_picture": [], "left_out": ["{{Grip}}"]}"""));
    }

    [Fact]
    public void LeftOutPhrases_DropsWhatTheTextHas_ShortWords_BannedWords_AndRepeats()
    {
        var found = new[] { $"\"{Grip}.\"", "kneeling on the bed", "ok", "the her", "long blonde hair", "her hand grips the sheets", "legs spread wide", "head tilted back",
            "looking at the viewer" };
        Assert.Equal([Grip, "legs spread wide", "head tilted back"], PictureCheck.LeftOutPhrases(found, Line));
    }

    [Fact]
    public void Covered_IgnoresWordEndsAndSmallWords()
    {
        Assert.True(PictureCheck.Covered("She grips the sheets with her right hand.", Grip));
        Assert.False(PictureCheck.Covered("She kneels on the bed.", Grip));
        Assert.True(PictureCheck.Covered("She kneels.", "the her"));   // 내용 낱말이 없다
        Assert.True(PictureCheck.Covered("Her legs are spread.", "legs spreading"));
        Assert.Equal(["head tilted back"], PictureCheck.StillLeftOut("She grips the sheet with her right hand.", [Grip, "head tilted back"]));
    }

    [Fact]
    public void AddLeftOutPrompt_NamesTheItems_KeepsTheRest_AndMakesRoomWhenLong()
    {
        var ask = ReadingPrompts.AddLeftOut("a woman kneels on a bed", Line, [Grip], SceneLength.Short, false);
        Assert.Contains("text: " + Line, ask);
        Assert.Contains($"- \"{Grip}\"", ask);
        Assert.Contains("Keep every other sentence and detail of the text as it is, word for word.", ask);
        Assert.DoesNotContain("make room", ask);
        Assert.DoesNotContain("not_in_picture", ask);
        Assert.DoesNotContain("Problems:", ask);
        var full = string.Join(" ", Enumerable.Repeat("She kneels on the soft bed.", SceneLength.Short.MostWords() / 6 + 1));
        Assert.Contains("shorten small details such as the background to make room", ReadingPrompts.AddLeftOut("", full, [Grip, "head tilted back"], SceneLength.Short, false));
    }

    [Fact]
    public async Task CheckLines_AddsWhatTheTextLeavesOut_OnlyWhenChosen()
    {
        const string Added = "She kneels on the bed, his hand on her breast, her right hand gripping the sheet, a red pillow behind her.";
        ScriptedChat Chat() => new((ask, _) => ask.User.Contains("not_in_picture", StringComparison.Ordinal)
            ? ScriptedChat.Ok($$"""{"not_in_picture": [], "left_out": ["{{Grip}}", "kneeling on the bed"]}""")
            : ask.User.Contains("Translate", StringComparison.Ordinal) ? ScriptedChat.Ok("""{"korean": "시트를 쥔 여자"}""")
            : ScriptedChat.Ok($$"""{"line": "{{Added}}"}"""));
        var off = Chat();
        var shown = await new SentenceReading(off).CheckLinesAsync([Note("a")], [new SceneLine(true, Line, "")], false, Jpeg, null, CancellationToken.None);
        Assert.Equal([Grip], shown[0]!.LeftOut);   // 글에 있는 것은 버렸다
        Assert.Null(shown[0]!.Added);
        Assert.Null(shown[0]!.Final);
        Assert.Single(off.Asks);

        var on = Chat();
        var reader = new SentenceReading(on) { Mend = IssueKinds.All | IssueKinds.Unseen | IssueKinds.LeftOut };
        var result = await reader.CheckLinesAsync([Note("a")], [new SceneLine(true, Line, "")], false, Jpeg, null, CancellationToken.None);
        Assert.Equal(LineFinish.En(Added), result[0]!.Added?.En);
        Assert.Equal("시트를 쥔 여자", result[0]!.Added?.Ko);
        Assert.Null(result[0]!.Fixed);
        Assert.Same(result[0]!.Added, result[0]!.Final);
        var add = on.Asks.Single(a => a.User.Contains("Left out of the text", StringComparison.Ordinal));
        Assert.Equal(new byte[] { 1, 2 }, add.Jpeg);
        Assert.Contains($"- \"{Grip}\"", add.User);
        Assert.Contains("The picture itself is attached", add.User);
    }

    [Fact]
    public async Task AddLeftOut_RejectsSameShorterOrNothingAdded()
    {
        foreach (var reply in new[] { Line, "She kneels on the bed.", "She kneels on the bed, his hand on her breast, a red pillow and a blue blanket behind her." })
        {
            var chat = new ScriptedChat(ScriptedChat.Ok($$"""{"line": "{{reply}}"}"""));
            Assert.Null(await new SentenceReading(chat).AddLeftOutTextAsync(Note("a"), Line, [Grip], false, new byte[] { 1 }, CancellationToken.None));
            Assert.Equal(2, chat.Asks.Count);   // 0.3 → 0.6
        }
        var none = new ScriptedChat(ScriptedChat.Ok("""{"line": "x"}"""));
        Assert.Null(await new SentenceReading(none).AddLeftOutTextAsync(Note("a"), Line, ["kneeling on the bed"], false, null, CancellationToken.None));
        Assert.Empty(none.Asks);   // 이미 다 있다 — 묻지 않는다
    }

    [Fact]
    public async Task AddLeftOut_KeepsAManOutOfAPictureWithoutOne()
    {
        const string Alone = "She kneels on the bed with her hands on her thighs, a red pillow behind her.";
        const string Fine = "She kneels on the bed with her hands on her thighs, gripping the sheet, a red pillow behind her.";
        var chat = new ScriptedChat((_, i) => ScriptedChat.Ok(i == 0
            ? """{"line": "She kneels on the bed with her hands on her thighs, a man gripping the sheet beside her, a red pillow behind her."}"""
            : $$"""{"line": "{{Fine}}"}"""));
        var reader = new SentenceReading(chat) { CastOf = _ => PictureCast.Of(TagJudgeTests.Image("p", ("1girl", .95f), ("solo", .9f))) };
        Assert.Equal(LineFinish.En(Fine), await reader.AddLeftOutTextAsync(Note("a"), Alone, ["gripping the sheet"], false, null, CancellationToken.None));
        Assert.Equal(2, chat.Asks.Count);
    }

    /// <summary>컨셉 핵심(설계 2026-12-30 AN)은 글에 빠진 것의 맨 앞 종류 — 문장 분석이 고른 핵심을 싣는다.</summary>
    [Fact]
    public async Task Check_AsksFirstHowTheConceptCoreShows()
    {
        Assert.Contains("that the text does not say: how the theme of this picture set (sweat, after sex) shows, what each person is doing",
            PictureCheck.Prompt(Line, core: "sweat, after sex"));
        Assert.Equal(PictureCheck.Prompt(Line), PictureCheck.Prompt(Line, core: ""));
        var chat = new ScriptedChat(ScriptedChat.Ok("""{"not_in_picture": [], "left_out": []}"""));
        var reader = new SentenceReading(chat) { Concept = ConceptWords.None with { Core = "sweat" } };
        await reader.CheckLineAsync(Note("a"), Line, new byte[] { 1 }, CancellationToken.None);
        Assert.Contains("(sweat) shows", chat.Asks[0].User);
        var joy = new ScriptedChat(ScriptedChat.Ok("A woman lies on a bed."));
        await new SentenceReading(joy) { Concept = reader.Concept }.DescribeAsync([1], CancellationToken.None);
        Assert.Contains("This set of pictures is about: sweat.", joy.Asks[0].User);
    }

    private sealed class SyncReport(List<int> into) : IProgress<int>
    {
        public void Report(int value) => into.Add(value);
    }
}
