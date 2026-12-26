using System.Net.Http;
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

    private sealed class SyncReport(List<int> into) : IProgress<int>
    {
        public void Report(int value) => into.Add(value);
    }
}
