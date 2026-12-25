using DanbooruTagGen.Core.Workbench;
using DanbooruTagGen.Core.Workbench.Reading;

namespace DanbooruTagGen.Tests.Reading;

/// <summary>[문제 고치기](설계 2026-12-26 F): 줄의 지금 문제를 모두 짚어 그 곳만 고치게 하고, 문제가 줄어든 답만 받는다.
/// [다시 받기] 뒤에는 처음 분석처럼 고른 종류만 자동으로 고친다(<see cref="SentenceReading.MendAsync"/>).</summary>
public class LineProblemsTests
{
    // 추측 말 1 · 몸속 보기 1 · 남자(태거에 없음) · 손 4개(한 사람) · 그림에 없는 곳 1 — 37낱말
    private const string Messy =
        "She seems shy on the bed by the window while his hand grips her hip and an x-ray shows his cock, both hands spread her pussy and her hand rubs her clit, a red pillow behind her.";

    private const string Clean =
        "She lies on her back on the bed by the window, both hands spreading her pussy wide while she presses her fingers on her clit and arches her back.";

    private static readonly byte[] Picture = [1, 2];

    private static AnalyzedImage Alone() => TagJudgeTests.Image("p", ("1girl", .95f), ("solo", .9f));

    private static PageNote Note() => new("p", "p", new ImageReading { Scene = "a woman lies on a bed by a window" });

    private static LineProblems MessyProblems() => LineProblems.Of(Messy, Alone(), ["a red pillow", "a lamp"]);

    [Fact]
    public void Of_CountsEveryKind()
    {
        var p = MessyProblems();
        Assert.Equal(["seems"], p.Issues.Vague);
        Assert.Equal(["x-ray"], p.Issues.Inside);
        Assert.Equal(["a red pillow"], p.Unseen);   // "a lamp"은 글에 없다
        Assert.True(p.Man);
        Assert.Equal((4, 1, 2), (p.Hands, p.Persons, p.HandsOver));
        Assert.False(p.TooLong);
        Assert.Equal(6, p.Count);
        Assert.Equal(["추측 · 추상 말", "몸속 보기", "그림에 없는 것", "남자", "손 개수"], p.Names);
    }

    [Fact]
    public void Of_WithoutPictureFacts_JudgesOnlyTheWords()
    {
        foreach (var image in new[] { null, TagJudgeTests.Image("a") })
        {
            var p = LineProblems.Of(Messy, image, null);
            Assert.False(p.Man);              // 태거 점수가 없으면 남자를 판단하지 않는다
            Assert.Null(p.Persons);
            Assert.Equal(0, p.HandsOver);     // 사람 수를 모르면 손을 세지 않는다
            Assert.Empty(p.Unseen);
            Assert.Equal(2, p.Count);
        }
        var none = LineProblems.Of("She sits on the bed by the window and smiles.", Alone(), null);
        Assert.False(none.Any);
        Assert.Empty(none.Names);
    }

    [Fact]
    public void Of_TooLong_IsOne()
    {
        var p = LineProblems.Of(string.Join(' ', Enumerable.Repeat("word", PictureLineCheck.MostWords + 1)), null, null);
        Assert.True(p.TooLong);
        Assert.Equal(1, p.Count);
        Assert.Equal(["너무 김"], p.Names);
    }

    [Fact]
    public void NoWorseThan_RefusesANewKind()
    {
        var before = LineProblems.Of("She kneels on the bed, an x-ray shows her womb.", Alone(), null);
        Assert.False(LineProblems.Of("She kneels on the bed, she seems to smile.", Alone(), null).NoWorseThan(before));
        Assert.False(LineProblems.Of("She kneels on the bed as his hand holds her.", Alone(), null).NoWorseThan(before));
        Assert.True(LineProblems.Of("She kneels on the bed and smiles.", Alone(), null).NoWorseThan(before));
        Assert.True(LineProblems.Of("She kneels on the bed, an x-ray view.", Alone(), null).NoWorseThan(before));
    }

    [Fact]
    public void FixPrompt_NamesEveryProblem_AndOnlyWordsStayAsBefore()
    {
        var cast = PictureCast.Of(Alone());
        var ask = ReadingPrompts.Fix("a woman lies on a bed", Messy, MessyProblems(), 50, cast, seen: true);
        Assert.Contains("- It guesses or uses vague, abstract or euphemistic words: \"seems\".", ask);
        Assert.Contains("- It describes the inside of a body (an x-ray, cross-section or cutaway view): \"x-ray\".", ask);
        Assert.Contains("- It describes things the picture does not show: \"a red pillow\".", ask);
        Assert.Contains("- There is no man in this picture, but it describes one.", ask);
        Assert.Contains("- It gives the one person in the picture 4 hands; a person has at most two.", ask);
        Assert.Contains("The picture itself is attached", ask);
        Assert.DoesNotContain("too long", ask);

        var words = LineProblems.Of(Messy, null, null);
        Assert.Equal(ReadingPrompts.Fix("scene", Messy, words.Issues, 50, cast), ReadingPrompts.Fix("scene", Messy, words, 50, cast));
        var two = LineProblems.Of("His hands hold her hips while her hands grip the sheets and her hand pulls his hair.",
            TagJudgeTests.Image("b", ("1girl", .95f), ("1boy", .9f)), null);
        Assert.False(two.Man);   // 태거도 남자를 봤다
        Assert.Contains("- It gives the 2 people in the picture 5 hands; a person has at most two.", ReadingPrompts.Fix("scene", "x", two, 50));
        Assert.Contains("- It is too long", ReadingPrompts.Fix("s", "x", LineProblems.Of(string.Join(' ', Enumerable.Repeat("word", 90)), null, null), 50));
    }

    /// <summary>여러 줄을 함께 보낼 때(설계 2026-12-26 G): 어림 크기가 그림 없이 묻는 실제 질문(답이 잘려 늘려 묻는 때까지)을 덮고,
    /// 보통 장면이면 여러 줄을 함께 보낸다.</summary>
    [Fact]
    public async Task FixProblemsCost_CoversTheRealAsk_AndLetsSeveralGoTogether()
    {
        var chat = new ScriptedChat((ask, _) => ask.User.Contains("Translate", StringComparison.Ordinal)
            ? ScriptedChat.Ok("""{"korean": "뜻"}""") : new ChatReply("{", "length"));
        await new SentenceReading(chat) { CastOf = _ => PictureCast.Of(Alone()) }.FixProblemsAsync(Note(), Messy, MessyProblems(), Alone(), false, null, CancellationToken.None);
        var asks = chat.Asks.Where(a => a.User.Contains("Problems:", StringComparison.Ordinal)).ToList();
        Assert.Equal(2, asks.Count);
        int cost = SentenceReading.FixProblemsCost(Note(), Messy, MessyProblems(), story: false, PictureCast.Of(Alone()));
        Assert.All(asks, a => Assert.True(cost >= ChatParallel.Cost(a), $"{cost} < {ChatParallel.Cost(a)}"));
        Assert.True(ChatParallel.Degree(cost) >= 2, $"{cost}");
        var longer = new PageNote("p", "p", new ImageReading { Scene = string.Concat(Enumerable.Repeat("a woman lies on a bed by a window, ", 40)) });
        Assert.True(SentenceReading.FixProblemsCost(longer, Messy, MessyProblems(), false, PictureCast.Of(Alone())) > cost);
    }

    [Fact]
    public async Task FixProblems_TakesTheAnswerThatFixesAll_WithThePicture()
    {
        var chat = new ScriptedChat((ask, _) => ask.User.Contains("Translate", StringComparison.Ordinal)
            ? ScriptedChat.Ok("""{"korean": "침대에 누운 여자"}""") : ScriptedChat.Ok($$"""{"line": "{{Clean}}"}"""));
        var fixedLine = await new SentenceReading(chat).FixProblemsAsync(Note(), Messy, MessyProblems(), Alone(), story: false, Picture, CancellationToken.None);
        Assert.NotNull(fixedLine);
        Assert.Equal(LineFinish.En(Clean), fixedLine.Line.En);
        Assert.Equal("침대에 누운 여자", fixedLine.Line.Ko);
        Assert.False(fixedLine.Left.Any);
        var fix = Assert.Single(chat.Asks, a => a.User.Contains("Problems:", StringComparison.Ordinal));
        Assert.Equal(Picture, fix.Jpeg);
        Assert.Equal(0.3, fix.Temperature);
    }

    [Fact]
    public async Task FixProblems_RefusesTheSameShorterOrWorse()
    {
        // 몸속 보기 · 그림에 없는 곳은 뺐지만 추측 말이 늘었다 — 합은 줄어도 받지 않는다
        const string worse = "She seems shy on the bed by the window while his hand grips her hip and maybe his cock pushes in, both hands spread her pussy and her hand rubs her clit.";
        foreach (var reply in new[] { Messy, "She lies on the bed by the window.", worse })
        {
            var chat = new ScriptedChat(ScriptedChat.Ok($$"""{"line": "{{reply}}"}"""));
            Assert.Null(await new SentenceReading(chat).FixProblemsAsync(Note(), Messy, MessyProblems(), Alone(), false, null, CancellationToken.None));
            Assert.Equal(2, chat.Asks.Count);   // 0.3 → 0.6
            Assert.All(chat.Asks, a => Assert.Null(a.Jpeg));
        }
        var none = new ScriptedChat(ScriptedChat.Ok("{}"));
        Assert.Null(await new SentenceReading(none).FixProblemsAsync(Note(), Clean, LineProblems.Of(Clean, Alone(), null), Alone(), false, null, CancellationToken.None));
        Assert.Empty(none.Asks);   // 고칠 것이 없으면 묻지 않는다
    }

    [Fact]
    public async Task FixProblems_KeepsTheBetterOfTwo_AndSaysWhatIsLeft()
    {
        const string one = "She seems shy on the bed by the window while his hand grips her hip and his cock pushes into her, both hands spread her pussy and her hand rubs her clit, a red pillow behind her.";
        const string two = "She lies shyly on the bed by the window while his hand grips her hip and his cock pushes into her, both hands spread her pussy and her hand rubs her clit, a red pillow behind her.";
        var chat = new ScriptedChat((ask, _) => ask.User.Contains("Translate", StringComparison.Ordinal) ? ScriptedChat.Ok("""{"korean": "뜻"}""")
            : ScriptedChat.Ok($$"""{"line": "{{(ask.Temperature < 0.5 ? one : two)}}"}"""));
        var fixedLine = await new SentenceReading(chat).FixProblemsAsync(Note(), Messy, MessyProblems(), Alone(), false, null, CancellationToken.None);
        Assert.Equal(LineFinish.En(two), fixedLine?.Line.En);
        Assert.Equal(["그림에 없는 것", "남자", "손 개수"], fixedLine!.Left.Names);
    }

    [Fact]
    public async Task Mend_FixesOnlyTheChosenKinds()
    {
        const string line = "She seems to smile on the bed by the window, her legs spread wide for the camera.";
        const string mended = "She smiles on the bed by the window, her legs spread wide for the camera.";
        var chat = new ScriptedChat((ask, _) => ask.User.Contains("Translate", StringComparison.Ordinal) ? ScriptedChat.Ok("""{"korean": "웃는다"}""")
            : ScriptedChat.Ok($$"""{"line": "{{mended}}"}"""));
        var got = await new SentenceReading(chat) { Mend = IssueKinds.All }.MendAsync(Note(), new SceneLine(true, line, "옛 뜻"), false, CancellationToken.None);
        Assert.Equal((LineFinish.En(mended), "웃는다"), (got?.En, got?.Ko));

        var off = new ScriptedChat(ScriptedChat.Ok($$"""{"line": "{{mended}}"}"""));
        Assert.Null(await new SentenceReading(off) { Mend = IssueKinds.Looks }.MendAsync(Note(), new SceneLine(true, line, ""), false, CancellationToken.None));
        Assert.Null(await new SentenceReading(off).MendAsync(Note(), new SceneLine(true, mended, ""), false, CancellationToken.None));
        Assert.Null(await new SentenceReading(off).MendAsync(Note(), new SceneLine(false, "", ""), false, CancellationToken.None));
        Assert.Empty(off.Asks);
    }
}
