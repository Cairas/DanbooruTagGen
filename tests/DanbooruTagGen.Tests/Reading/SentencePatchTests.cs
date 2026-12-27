using DanbooruTagGen.Core.Workbench;
using DanbooruTagGen.Core.Workbench.Reading;

namespace DanbooruTagGen.Tests.Reading;

/// <summary>[문제 고치기]를 문장마다(설계 2026-12-27 P): 사용자가 본 "문제를 줄인 답을 받지 못했습니다 — 원래 문장을 둡니다"가 거듭됐다.
/// 글 전체를 다시 쓰게 하면 고칠 곳은 하나인데 다른 문장에 새 문제가 끼거나 글이 줄어 답을 버렸다 — 문제 있는 문장만 다시 쓰게 하고 나머지는 글자 그대로 둔다.
/// 끝내 못 고친 곳은 앱이 그 마디(또는 그 문장)를 빼고 알린다. 손 개수는 손을 말하는 문장들을 함께, 너무 김은 긴 문장만 줄이게 한다.</summary>
public class SentencePatchTests
{
    private const string First = "She kneels on the bed by the window, her knees apart.";
    private const string Hidden = "Her face is not visible above the frame.";
    private const string Last = "She grips the sheets with both hands and arches her back";   // 줄은 끝의 마침표를 떼어 둔다(LineFinish)
    private static readonly string Three = $"{First} {Hidden} {Last}";

    private static AnalyzedImage Alone() => TagJudgeTests.Image("p", ("1girl", .95f), ("solo", .9f));

    private static AnalyzedImage WithMan() => TagJudgeTests.Image("p", ("1girl", .95f), ("1boy", .9f), ("hetero", .9f));

    private static PageNote Note() => new("p", "p", new ImageReading { Scene = "a woman kneels on a bed by a window" });

    private static ChatReply Korean => ScriptedChat.Ok("""{"korean": "뜻"}""");

    private static bool IsKorean(ChatAsk ask) => ask.User.Contains("Translate", StringComparison.Ordinal);

    private static ChatReply Sentences(params (int N, string Text)[] fixes) =>
        ScriptedChat.Ok("{\"sentences\": {" + string.Join(", ", fixes.Select(f => $"\"{f.N}\": \"{f.Text}\"")) + "}}");

    private static List<ChatAsk> Fixes(ScriptedChat chat) => chat.Asks.Where(a => !IsKorean(a)).ToList();

    private static Task<ProblemFix?> Fix(ScriptedChat chat, string en, AnalyzedImage? image = null, Elsewhere elsewhere = Elsewhere.None) =>
        new SentenceReading(chat) { CastOf = _ => PictureCast.Of(image ?? Alone()), Elsewhere = elsewhere }
            .FixProblemsAsync(Note(), en, LineProblems.Of(en, image ?? Alone(), null), image ?? Alone(), story: false, null, CancellationToken.None);

    [Fact]
    public async Task OnlyTheSentenceWithTheProblem_IsAsked_AndTheOthersStayAsTheyAre()
    {
        const string looking = "Her head hangs low toward the pillow, her mouth open.";
        var chat = new ScriptedChat((ask, _) => IsKorean(ask) ? Korean : Sentences((2, looking)));
        var got = await Fix(chat, Three);
        Assert.Equal($"{First} {looking} {Last}", got?.Line?.En);
        Assert.Equal("뜻", got!.Line!.Ko);
        Assert.False(got.Left.Any);
        Assert.Equal((1, FixMiss.None, 0), (got.Asks, got.Miss, got.Cut));
        var ask = Assert.Single(Fixes(chat));
        Assert.Contains($"1. {First}\n2. {Hidden}\n3. {Last}", ask.User);
        Assert.Contains("Sentence 2:\n- It says what is absent or missing: \"not\".", ask.User);
        Assert.DoesNotContain("Sentence 1:", ask.User);
        Assert.DoesNotContain("Sentence 3:", ask.User);
        Assert.Contains("{\"sentences\": {\"2\": \"the new sentence 2\"}}", ask.User);
    }

    /// <summary>두 문장을 함께 물어 하나만 고쳐 오면 그것은 받고, 다음 물음은 남은 문장만.</summary>
    [Fact]
    public async Task EachSentenceIsJudgedAlone_AndTheNextAskHasOnlyWhatIsLeft()
    {
        const string shy = "She seems shy on the bed.";
        const string shyFixed = "She lies on her side on the bed.";
        const string face = "Her face is not visible, a pillow under her head";
        const string faceFixed = "Her face is pressed into the pillow under her head";
        const string middle = "Her legs are spread wide on the sheets.";
        var en = $"{shy} {middle} {face}";
        var chat = new ScriptedChat((ask, i) => IsKorean(ask) ? Korean
            : ask.User.Contains("Sentence 1:", StringComparison.Ordinal) ? Sentences((1, shyFixed), (3, "Her face is not visible either, a pillow under her head."))
            : Sentences((3, faceFixed)));
        var got = await Fix(chat, en);
        Assert.Equal($"{shyFixed} {middle} {faceFixed}", got?.Line?.En);
        Assert.False(got!.Left.Any);
        var fixes = Fixes(chat);
        Assert.Equal(2, fixes.Count);
        Assert.Contains("Sentence 3:", fixes[1].User);
        Assert.DoesNotContain("Sentence 1:", fixes[1].User);
        Assert.Contains($"1. {shyFixed}", fixes[1].User);   // 고친 문장으로 보인다
        Assert.Equal([0.3, 0.6], fixes.Select(a => a.Temperature));   // 3번 문장은 한 번 못 받아 다음 온도
    }

    /// <summary>세 번 다 새 문제를 만들어 오면, 앱이 그 문장의 문제 마디를 빼고(주절이면 문장째) 알린다 — 글이 하한보다 짧아지면 그것도.</summary>
    [Fact]
    public async Task AStuckSentence_IsCutByTheApp_AndSaid()
    {
        var chat = new ScriptedChat((ask, _) => IsKorean(ask) ? Korean : Sentences((2, "Her face seems hidden above the frame.")));
        var got = await Fix(chat, Three);
        Assert.Equal($"{First} {Last}", got?.Line?.En);
        Assert.False(got!.Left.Any);
        Assert.Equal((3, 1), (got.Asks, got.Cut));
        Assert.Equal([0.3, 0.6, 0.9], Fixes(chat).Select(a => a.Temperature));
        Assert.Equal((30, 22), got.Shrunk);

        // 문제가 딸린 마디에 있으면 그 마디만
        const string clause = "He holds her waist from behind, his face not visible above the frame.";
        var en = $"{First} {clause} {Last}";
        var stuck = new ScriptedChat((ask, _) => IsKorean(ask) ? Korean : Sentences((2, "He seems to hold her waist, his face hidden above the frame.")));
        var cut = await Fix(stuck, en, WithMan());
        Assert.Equal($"{First} He holds her waist from behind. {Last}", cut?.Line?.En);
        Assert.Equal(1, cut!.Cut);
    }

    /// <summary>빼면 너무 짧아지는 글(하한의 <see cref="SentenceReading.ShrunkShare"/> 밑)은 빼지 않는다 — 원래 문장 그대로, 까닭을 알린다.</summary>
    [Fact]
    public async Task NoCut_WhenTheTextWouldBeTooShort()
    {
        const string en = "Her face is not visible. She kneels.";
        var chat = new ScriptedChat((ask, _) => IsKorean(ask) ? Korean : Sentences((1, "Her face seems hidden.")));
        var got = await Fix(chat, en);
        Assert.Null(got?.Line);
        Assert.Equal((3, FixMiss.NotFewer, 0), (got!.Asks, got.Miss, got.Cut));
    }

    [Fact]
    public async Task TooLong_ShortensOnlyTheLongestSentence()
    {
        var most = SceneLengths.Default.MostWords();
        string Words(int n, string word) => string.Join(' ', Enumerable.Repeat(word, n - 1)) + " end.";
        var longOne = Words(most - 10, "long");
        var en = $"{First} {longOne} {Last}";   // 11 + (most - 10) + 11 = most + 12
        var shorter = Words(most - 30, "kept");
        var chat = new ScriptedChat((ask, _) => IsKorean(ask) ? Korean : Sentences((2, shorter)));
        var got = await Fix(chat, en);
        Assert.Equal($"{First} {shorter} {Last}", got?.Line?.En);
        Assert.False(got!.Left.Any);
        var ask = Assert.Single(Fixes(chat));
        Assert.Contains("Sentence 2:\n- The whole text is too long", ask.User);
        // 넘는 만큼(글 most + 12 → 고른 길이)을 그 문장이 맡는다: (most - 10) - (most + 12 - 고른 길이)
        Assert.Contains($"The whole text is too long ({most + 12} words; it may have at most {most}). Shorten this sentence to about {SceneLengths.Default.Words(story: false) - 22} words", ask.User);
        Assert.DoesNotContain("Sentence 1:", ask.User);
    }

    /// <summary>문제는 풀었어도 그 문장이 절반(<see cref="SentenceReading.PieceShare"/>) 밑으로 줄면 받지 않고, 다음 질문에서 그만큼 길게 쓰라고 한다 —
    /// 글 전체가 하한을 지켜도.</summary>
    [Fact]
    public async Task ASentenceCutToUnderHalf_IsAskedAgainLonger()
    {
        const string more = "A white pillow lies under her chest and a blue blanket is folded at the foot of the bed.";
        var en = $"{First} {Hidden} {more} {Last}";
        const string longer = "Her head hangs low toward the pillow, her mouth open.";
        var chat = new ScriptedChat((ask, _) => IsKorean(ask) ? Korean
            : ask.User.Contains("too short", StringComparison.Ordinal) ? Sentences((2, longer)) : Sentences((2, "Head down.")));
        var got = await Fix(chat, en);
        Assert.Equal($"{First} {longer} {more} {Last}", got?.Line?.En);
        var fixes = Fixes(chat);
        Assert.Equal(2, fixes.Count);
        Assert.Contains("Sentence 2:\n", fixes[1].User);
        Assert.Contains("Your last rewrite of it was too short (2 words). Write about 8 words", fixes[1].User);
    }

    /// <summary>못 쓰는 낱말이 든 답은 버리고 다음 질문에서 그 낱말을 짚는다. 끝내 못 받으면 결과(알림)에도 남는다.</summary>
    [Fact]
    public async Task BlockedWords_AreNamedInTheNextAsk_AndInTheResult()
    {
        const string en = "Her face is not visible. She kneels.";
        var chat = new ScriptedChat((ask, _) => IsKorean(ask) ? Korean : Sentences((1, "Her face over a school uniform.")));
        var got = await Fix(chat, en);
        Assert.Null(got?.Line);
        Assert.Equal(FixMiss.Blocked, got!.Miss);
        Assert.Contains("school uniform", got.Blocked!);
        var fixes = Fixes(chat);
        Assert.DoesNotContain("could not be used", fixes[0].User);
        Assert.Contains("could not be used because it had these words: \"school uniform\"", fixes[1].User);
    }

    /// <summary>줄이게 할 문장은 넘는 만큼을 맡을 때까지 긴 것부터 여럿(3개까지) — 세 문장이 다 길면 하나로는 모자라 둘을 줄이게 한다.</summary>
    [Fact]
    public async Task TooLong_ShortensAsManyLongSentencesAsItTakes()
    {
        var size = SceneLengths.Default;
        int each = size.MostWords() / 3 + 1;
        int excess = 3 * each - size.Words(story: false);
        int want = each - (int)Math.Ceiling(excess / 2.0);
        string Words(int n, string word) => string.Join(' ', Enumerable.Repeat(word, n - 1)) + " end.";
        var three = Words(each, "three").TrimEnd('.');
        var en = $"{Words(each, "one")} {Words(each, "two")} {three}";
        var chat = new ScriptedChat((ask, _) => IsKorean(ask) ? Korean : Sentences((1, Words(want, "uno")), (2, Words(want, "dos"))));
        var got = await Fix(chat, en);
        Assert.Equal($"{Words(want, "uno")} {Words(want, "dos")} {three}", got?.Line?.En);
        var ask = Assert.Single(Fixes(chat)).User;
        Assert.Contains($"Sentence 1:\n- The whole text is too long ({3 * each} words; it may have at most {size.MostWords()}). Shorten this sentence to about {want} words", ask);
        Assert.Contains($"Sentence 2:\n- The whole text is too long ({3 * each} words; it may have at most {size.MostWords()}). Shorten this sentence to about {want} words", ask);
        Assert.DoesNotContain("Sentence 3:", ask);
    }

    /// <summary>짧은 문장이 많아 긴 문장 몇 개로는 너무 김을 못 풀면 글 전체를 한 번에 줄이게 한다(번호 없이 글로) — 받으면 다시 문장마다.</summary>
    [Fact]
    public async Task TooLong_ManyShortSentences_AreShortenedAsAWhole()
    {
        var size = SceneLengths.Default;
        var en = string.Join(' ', Enumerable.Range(0, size.MostWords() / 6 + 3).Select(k => $"She sees thing {k} by it.")).TrimEnd('.');
        var shorter = string.Join(' ', Enumerable.Repeat("kept", size.Words(story: false) - 1)) + " end";
        var chat = new ScriptedChat((ask, _) => IsKorean(ask) ? Korean : ScriptedChat.Ok($$"""{"line": "{{shorter}}."}"""));
        var got = await Fix(chat, en);
        Assert.Equal(shorter, got?.Line?.En);
        Assert.False(got!.Left.Any);
        var ask = Assert.Single(Fixes(chat)).User;
        Assert.DoesNotContain("Sentence 1:", ask);
        Assert.Contains(en, ask);
    }

    [Fact]
    public async Task ExtraHands_AreFixedInTheHandSentencesTogether()
    {
        const string knees = "Her hands rest on her knees.";
        const string middle = "She kneels on the bed by the window.";
        const string mouth = "Her hand covers her mouth";
        var en = $"{knees} {middle} {mouth}";
        var chat = new ScriptedChat((ask, _) => IsKorean(ask) ? Korean : Sentences((1, "Her left hand rests on her knee."), (3, "Her right hand covers her mouth.")));
        var got = await Fix(chat, en);
        Assert.Equal($"Her left hand rests on her knee. {middle} Her right hand covers her mouth", got?.Line?.En);
        Assert.False(got!.Left.Any);
        var ask = Assert.Single(Fixes(chat));
        Assert.Contains("Sentences 1 and 3 together:\n- Together they give the one person in the picture 3 hands", ask.User);
    }

    /// <summary>태거에 없는 남자는 글 전체에 걸쳐 있어 [남자 빼고 고치기]처럼 글째 빼고, 남은 문제는 문장마다.</summary>
    [Fact]
    public async Task TheMan_IsDroppedFromTheWholeText_ThenTheRestBySentence()
    {
        const string en = "She kneels on the bed by the window. His hand grips her hip from behind. Her face is not visible above the frame";
        const string dropped = "She kneels on the bed by the window. Her own hand grips her hip from behind. Her face is not visible above the frame";
        const string done = "Her face is turned toward the wall";
        var chat = new ScriptedChat((ask, _) => IsKorean(ask) ? Korean
            : ask.User.Contains("There is no man in this picture", StringComparison.Ordinal) ? ScriptedChat.Ok($$"""{"line": "{{dropped}}"}""")
            : Sentences((3, done)));
        var got = await Fix(chat, en);
        Assert.Equal($"She kneels on the bed by the window. Her own hand grips her hip from behind. {done}", got?.Line?.En);
        Assert.False(got!.Left.Any);
        Assert.Equal(2, got.Asks);
        Assert.Contains("Sentence 3:", Fixes(chat)[1].User);
    }

    /// <summary>켜진 축이 고르는 칸은 고친 문장에도 쓰지 말라고 한다(한 줄에서 부딪힌다).</summary>
    [Fact]
    public async Task TheAxes_AreNamedInTheAsk()
    {
        var chat = new ScriptedChat((ask, _) => IsKorean(ask) ? Korean : Sentences((2, "Her head hangs low toward the pillow, her mouth open.")));
        await Fix(chat, Three, elsewhere: Elsewhere.Viewpoint | Elsewhere.Expression);
        var ask = Fixes(chat)[0].User;
        Assert.Contains("Do not describe her facial expression; it is chosen separately.", ask);
        Assert.Contains("Do not describe the camera angle or framing; it is chosen separately.", ask);
    }

    /// <summary>처음 분석의 자동 다듬기도 문제 있는 문장만 — 못 고치면 빼지 않고 그대로(사람이 누르지 않은 고치기라 앱이 마디를 빼지 않는다).</summary>
    [Fact]
    public async Task Mend_AlsoAsksOnlyTheProblemSentence_AndNeverCuts()
    {
        var chat = new ScriptedChat(Sentences((2, "Her head hangs low toward the pillow, her mouth open.")));
        var mended = await new SentenceReading(chat).FixLineAsync(Note(), Three, story: false, CancellationToken.None);
        Assert.Equal($"{First} Her head hangs low toward the pillow, her mouth open. {Last}", mended);
        Assert.Contains("Sentence 2:", Assert.Single(chat.Asks).User);

        var stuck = new ScriptedChat(Sentences((2, "Her face seems hidden above the frame.")));
        Assert.Null(await new SentenceReading(stuck).FixLineAsync(Note(), Three, story: false, CancellationToken.None));
        Assert.Equal([0.3, 0.6], stuck.Asks.Select(a => a.Temperature));
    }

    [Fact]
    public void Parser_ReadsTheShapesSmallModelsSend()
    {
        int[] asked = [1, 3];
        Assert.Equal(new Dictionary<int, string> { [1] = "a.", [3] = "b." }, ReadingParser.FixSentences("""{"sentences": {"2": "a.", "4": "b."}}""", asked));
        Assert.Equal(new Dictionary<int, string> { [1] = "a." }, ReadingParser.FixSentences("""```json {"2": "a.", "note": "x"} ```""", asked));
        Assert.Equal(new Dictionary<int, string> { [1] = "a." }, ReadingParser.FixSentences("""{"sentences": {"sentence 2": "a."}}""", asked));
        Assert.Equal(new Dictionary<int, string> { [1] = "a.", [3] = "b." }, ReadingParser.FixSentences("""{"sentences": ["a.", "b."]}""", asked));
        Assert.Equal(new Dictionary<int, string> { [3] = "She has 2 hands." },
            ReadingParser.FixSentences("""{"sentences": [{"n": 4, "text": "She has 2 hands."}]}""", asked));
        Assert.Null(ReadingParser.FixSentences("""{"line": "a."}""", asked));
        Assert.Null(ReadingParser.FixSentences("not json", asked));
    }

    /// <summary>여러 줄을 함께 보낼 때의 어림(설계 2026-12-26 G)이 문장마다 묻는 실제 질문(짧은 답 · 못 쓰는 낱말을 짚어 다시 묻는 때까지)을 덮는다.</summary>
    [Fact]
    public async Task Cost_CoversTheSentenceAsks()
    {
        var chat = new ScriptedChat((ask, i) => IsKorean(ask) ? Korean
            : i == 0 ? Sentences((2, "Her face in a school uniform."))
            : Sentences((2, "Her face.")));
        await Fix(chat, Three);
        int cost = SentenceReading.FixProblemsCost(Note(), Three, LineProblems.Of(Three, Alone(), null), story: false, PictureCast.Of(Alone()));
        Assert.True(Fixes(chat).Count >= 2);
        Assert.All(Fixes(chat), a => Assert.True(cost >= ChatParallel.Cost(a), $"{cost} < {ChatParallel.Cost(a)}"));
        Assert.True(ChatParallel.Degree(cost) >= 2, $"{cost}");
    }
}
