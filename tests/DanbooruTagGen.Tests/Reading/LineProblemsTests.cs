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
        var p = LineProblems.Of(string.Join(' ', Enumerable.Repeat("word", SceneLengths.Default.MostWords() + 1)), null, null);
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
        var ask = ReadingPrompts.Fix("a woman lies on a bed", Messy, MessyProblems(), SceneLength.Short, story: true, cast, seen: true);
        Assert.Contains("- It guesses or uses vague, abstract or euphemistic words: \"seems\".", ask);
        Assert.Contains("- It describes the inside of a body (an x-ray, cross-section or cutaway view): \"x-ray\".", ask);
        Assert.Contains("- It describes things the picture does not show: \"a red pillow\".", ask);
        Assert.Contains("- There is no man in this picture, but it describes one.", ask);
        Assert.Contains("- It gives the one person in the picture 4 hands; a person has at most two.", ask);
        Assert.Contains("The picture itself is attached", ask);
        Assert.DoesNotContain("too long", ask);

        var words = LineProblems.Of(Messy, null, null);
        Assert.Equal(ReadingPrompts.Fix("scene", Messy, words.Issues, SceneLength.Short, true, cast), ReadingPrompts.Fix("scene", Messy, words, SceneLength.Short, true, cast));
        var two = LineProblems.Of("His hands hold her hips while her hands grip the sheets and her hand pulls his hair.",
            TagJudgeTests.Image("b", ("1girl", .95f), ("1boy", .9f)), null);
        Assert.False(two.Man);   // 태거도 남자를 봤다
        Assert.Contains("- It gives the 2 people in the picture 5 hands; a person has at most two.", ReadingPrompts.Fix("scene", "x", two, SceneLength.Short, true));
        Assert.Contains("- It is too long", ReadingPrompts.Fix("s", "x", LineProblems.Of(string.Join(' ', Enumerable.Repeat("word", 150)), null, null), SceneLength.Short, true));   // 자세히의 너무 김(140 넘음)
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
        Assert.Equal(3, asks.Count);
        int cost = SentenceReading.FixProblemsCost(Note(), Messy, MessyProblems(), story: false, PictureCast.Of(Alone()));
        Assert.All(asks, a => Assert.True(cost >= ChatParallel.Cost(a), $"{cost} < {ChatParallel.Cost(a)}"));
        Assert.True(ChatParallel.Degree(cost) >= 2, $"{cost}");
        // 못 쓰는 낱말을 짚은 질문이 잘려 늘려 묻는 때까지(설계 2026-12-27)
        var blocked = new ScriptedChat((ask, i) => ask.User.Contains("Translate", StringComparison.Ordinal) ? ScriptedChat.Ok("""{"korean": "뜻"}""")
            : i == 0 ? ScriptedChat.Ok($$"""{"line": "{{Blocked}}"}""") : new ChatReply("{", "length"));
        await new SentenceReading(blocked).FixProblemsAsync(Note(), Messy, MessyProblems(), Alone(), false, null, CancellationToken.None);
        Assert.Contains(blocked.Asks, a => a.MaxTokens > blocked.Asks[0].MaxTokens && a.User.Contains("could not be used", StringComparison.Ordinal));
        Assert.All(blocked.Asks, a => Assert.True(cost >= ChatParallel.Cost(a), $"{cost} < {ChatParallel.Cost(a)}"));
        var longer = new PageNote("p", "p", new ImageReading { Scene = string.Concat(Enumerable.Repeat("a woman lies on a bed by a window, ", 40)) });
        Assert.True(SentenceReading.FixProblemsCost(longer, Messy, MessyProblems(), false, PictureCast.Of(Alone())) > cost);
    }

    [Fact]
    public async Task FixProblems_TakesTheAnswerThatFixesAll_WithThePicture()
    {
        var chat = new ScriptedChat((ask, _) => ask.User.Contains("Translate", StringComparison.Ordinal)
            ? ScriptedChat.Ok("""{"korean": "침대에 누운 여자"}""") : ScriptedChat.Ok($$"""{"line": "{{Clean}}"}"""));
        var fixedLine = await new SentenceReading(chat).FixProblemsAsync(Note(), Messy, MessyProblems(), Alone(), story: false, Picture, CancellationToken.None);
        Assert.NotNull(fixedLine?.Line);
        Assert.Equal(LineFinish.En(Clean), fixedLine.Line.En);
        Assert.Equal("침대에 누운 여자", fixedLine.Line.Ko);
        Assert.False(fixedLine.Left.Any);
        Assert.Equal((1, FixMiss.None), (fixedLine.Asks, fixedLine.Miss));
        // 태거에 없는 남자는 글 전체에 걸쳐 있어 먼저 글째 뺀다(설계 2026-12-27 P) — 그 답이 다른 문제까지 다 고쳤으면 더 묻지 않는다
        var fix = Assert.Single(chat.Asks, a => !a.User.Contains("Translate", StringComparison.Ordinal));
        Assert.Contains("There is no man in this picture", fix.User);
        Assert.Equal(Picture, fix.Jpeg);
        Assert.Equal(0.3, fix.Temperature);
    }

    /// <summary>받을 답이 없으면 원래 문장 그대로 — 남자 빼기(0.3 → 0.6) 뒤 문장 고치기를 0.3 → 0.6 → 0.9로 세 번 묻고, 못 받은 까닭을 돌려준다(알림에 밝힌다, 설계 2026-12-27).
    /// 한 문장뿐인 글이라 앱이 뺄 마디도 없다(주절에 문제가 있다 — 문장째 빼면 글이 빈다).</summary>
    [Fact]
    public async Task FixProblems_RefusesTheSameShorterOrWorse_AndSaysWhy()
    {
        // 몸속 보기 · 그림에 없는 곳은 뺐지만 추측 말이 늘었다 — 합은 줄어도 받지 않는다
        const string worse = "She seems shy on the bed by the window while his hand grips her hip and maybe his cock pushes in, both hands spread her pussy and her hand rubs her clit.";
        foreach (var (reply, why) in new[] { (Messy, FixMiss.Same), ("She lies on the bed by the window.", FixMiss.Short), (worse, FixMiss.NotFewer), (Blocked, FixMiss.Blocked) })
        {
            var chat = new ScriptedChat(ScriptedChat.Ok($$"""{"line": "{{reply}}"}"""));
            var got = await new SentenceReading(chat).FixProblemsAsync(Note(), Messy, MessyProblems(), Alone(), false, null, CancellationToken.None);
            Assert.NotNull(got);
            Assert.Null(got.Line);
            Assert.Equal((5, why), (got.Asks, got.Miss));
            Assert.Equal(MessyProblems().Count, got.Left.Count);
            Assert.Equal(new[] { 0.3, 0.6, 0.3, 0.6, 0.9 }, chat.Asks.Select(a => a.Temperature));
            Assert.All(chat.Asks, a => Assert.Null(a.Jpeg));
        }
        var unreadable = new ScriptedChat(new ChatReply("{", "length"));
        Assert.Equal(FixMiss.Unreadable, (await new SentenceReading(unreadable).FixProblemsAsync(Note(), Messy, MessyProblems(), Alone(), false, null, CancellationToken.None))?.Miss);
        var none = new ScriptedChat(ScriptedChat.Ok("{}"));
        Assert.Null(await new SentenceReading(none).FixProblemsAsync(Note(), Clean, LineProblems.Of(Clean, Alone(), null), Alone(), false, null, CancellationToken.None));
        Assert.Empty(none.Asks);   // 고칠 것이 없으면 묻지 않는다
    }

    /// <summary>일부만 고친 답이 오면 그 글로 이어 고친다(한 번 누름 안에서) — 더 줄인 답이 세 번 연달아 없으면 그때까지 고친 것.
    /// 끝내 못 고친 그림에 없는 곳은 앱이 그 마디를 뺀다(설계 2026-12-27 P).</summary>
    [Fact]
    public async Task FixProblems_KeepsTheBetter_AndSaysWhatIsLeft()
    {
        const string one = "She seems shy on the bed by the window while his hand grips her hip and his cock pushes into her, both hands spread her pussy and her hand rubs her clit, a red pillow behind her.";
        const string two = "She lies shyly on the bed by the window while his hand grips her hip and his cock pushes into her, both hands spread her pussy and her hand rubs her clit, a red pillow behind her.";
        var chat = new ScriptedChat((ask, _) => ask.User.Contains("Translate", StringComparison.Ordinal) ? ScriptedChat.Ok("""{"korean": "뜻"}""")
            : ScriptedChat.Ok($$"""{"line": "{{(ask.Temperature < 0.5 ? one : two)}}"}"""));
        var fixedLine = await new SentenceReading(chat).FixProblemsAsync(Note(), Messy, MessyProblems(), Alone(), false, null, CancellationToken.None);
        Assert.Equal(LineFinish.En(two.Replace(", a red pillow behind her", "")), fixedLine?.Line?.En);
        Assert.Equal(["남자", "손 개수"], fixedLine!.Left.Names);
        Assert.Equal(2 + SentenceReading.ProblemAsks, fixedLine.Asks);   // 남자 빼기 두 번(둘 다 남자가 남음) + 문장 고치기
        Assert.Equal(1, fixedLine.Cut);
        Assert.NotEqual(FixMiss.None, fixedLine.Miss);
    }

    // 일부만 고친 답 — 추측 말 · 몸속 보기만 뺐다(그림에 없는 곳 · 남자 · 손은 남음)
    private const string Part =
        "She lies shyly on the bed by the window while his hand grips her hip and his cock pushes into her, both hands spread her pussy and her hand rubs her clit, a red pillow behind her.";

    /// <summary>사용자가 본 "[문제 고치기]를 여러 번 눌러야 했다"(2026-12-27): 한 번에 일부만 고쳐지면 거기서 끝났다. 이제 고친 글과 남은 문제로 이어 묻는다 —
    /// 나아지면 다시 처음 온도(0.3)부터.</summary>
    [Fact]
    public async Task FixProblems_PartlyFixed_KeepsFixingInOnePress()
    {
        var chat = new ScriptedChat((ask, _) => ask.User.Contains("Translate", StringComparison.Ordinal) ? ScriptedChat.Ok("""{"korean": "뜻"}""")
            : ScriptedChat.Ok($$"""{"line": "{{(ask.User.Contains("text: " + Messy, StringComparison.Ordinal) ? Part : Clean)}}"}"""));
        var got = await new SentenceReading(chat).FixProblemsAsync(Note(), Messy, MessyProblems(), Alone(), false, null, CancellationToken.None);
        Assert.Equal(LineFinish.En(Clean), got?.Line?.En);
        Assert.Equal("뜻", got!.Line!.Ko);
        Assert.False(got.Left.Any);
        Assert.Equal((4, FixMiss.None), (got.Asks, got.Miss));   // 남자 빼기 두 번(Part에도 남자가 있다) + 문장 고치기 두 번
        var fixes = chat.Asks.Where(a => a.User.Contains("Problems:", StringComparison.Ordinal)).ToList();
        Assert.Equal(2, fixes.Count);
        Assert.Contains("text: " + LineFinish.En(Part), fixes[1].User);   // 둘째는 고친 글로
        Assert.DoesNotContain("seems", fixes[1].User.Split("Problems:")[1]);   // 고친 문제는 다시 짚지 않는다
        Assert.Equal(new[] { 0.3, 0.3 }, fixes.Select(a => a.Temperature));
        Assert.Single(chat.Asks, a => a.User.Contains("Translate", StringComparison.Ordinal));   // 뜻은 끝에 한 번
    }

    // 못 쓰는 낱말(school uniform)이 든 답 — 통째로 버린다
    private const string Blocked =
        "She lies on her back on the bed by the window in a school uniform, both hands spreading her pussy wide while she presses her fingers on her clit and arches her back.";

    /// <summary>사용자가 본 "문장을 받지 못했습니다"(2026-12-27): 못 쓰는 낱말이 든 답을 버리고도 다음 질문에 그 낱말을 짚지 않아 거듭 버려졌다.
    /// 버린 뒤의 질문에만 그 낱말을 짚는다(미리 늘어놓으면 따라 쓴다).</summary>
    [Fact]
    public async Task FixProblems_BlockedWord_IsNamedOnTheNextAsk()
    {
        var chat = new ScriptedChat((ask, _) => ask.User.Contains("Translate", StringComparison.Ordinal) ? ScriptedChat.Ok("""{"korean": "뜻"}""")
            : ScriptedChat.Ok($$"""{"line": "{{(ask.User.Contains("could not be used", StringComparison.Ordinal) ? Clean : Blocked)}}"}"""));
        var got = await new SentenceReading(chat).FixProblemsAsync(Note(), Messy, MessyProblems(), Alone(), false, null, CancellationToken.None);
        Assert.Equal(LineFinish.En(Clean), got?.Line?.En);
        var fixes = chat.Asks.Where(a => !a.User.Contains("Translate", StringComparison.Ordinal)).ToList();
        Assert.Equal(2, fixes.Count);
        Assert.DoesNotContain("could not be used", fixes[0].User);
        Assert.Contains("these words: \"school uniform\".", fixes[1].User);
        // 남자 빼기에서 버린 낱말은 문장 고치기의 첫 질문부터 짚는다
        var later = new ScriptedChat((ask, _) => ask.User.Contains("Translate", StringComparison.Ordinal) ? ScriptedChat.Ok("""{"korean": "뜻"}""")
            : ask.User.Contains("There is no man", StringComparison.Ordinal) ? ScriptedChat.Ok($$"""{"line": "{{Blocked}}"}""") : ScriptedChat.Ok($$"""{"line": "{{Clean}}"}"""));
        await new SentenceReading(later).FixProblemsAsync(Note(), Messy, MessyProblems(), Alone(), false, null, CancellationToken.None);
        Assert.Contains("these words: \"school uniform\".", Assert.Single(later.Asks, a => a.User.Contains("Problems:", StringComparison.Ordinal)).User);

        var stuck = new ScriptedChat(ScriptedChat.Ok($$"""{"line": "{{Blocked}}"}"""));
        var none = await new SentenceReading(stuck).FixProblemsAsync(Note(), Messy, MessyProblems(), Alone(), false, null, CancellationToken.None);
        Assert.Equal(["school uniform"], none?.Blocked);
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

    // 옷이 빼기면 남은 옷 이름은 "옷" 문제 — 늘면 고친 답을 받지 않는다(설계 2026-12-28 R).
    [Fact]
    public void Problems_NamesClothing()
    {
        var clothing = new CharacterOwned(Clothing: true, BreastSize: false);
        var p = LineProblems.Of("She holds the hem of her school uniform by the window", null, null, owned: clothing);
        Assert.Equal(["옷"], p.Names);
        Assert.Equal(1, p.Count);
        Assert.Empty(LineProblems.Of("She holds the hem of her school uniform by the window", null, null).Names);
        var before = LineProblems.Of("She smiles by the window", null, null, owned: clothing);
        Assert.False(p.NoWorseThan(before));
        Assert.True(before.NoWorseThan(p));
    }

    [Fact]
    public void ProblemLines_AsksToTakeOutClothing()
    {
        var lines = ReadingPrompts.ProblemLines(LineIssues.Of("She holds the hem of her school uniform", new CharacterOwned(Clothing: true, BreastSize: false)), null);
        var line = Assert.Single(lines);
        Assert.Contains("\"school uniform\"", line);
        Assert.Contains("keep how undressed she is", line);
    }
}
