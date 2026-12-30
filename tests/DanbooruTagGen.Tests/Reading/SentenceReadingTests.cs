using DanbooruTagGen.Core.Workbench.Reading;

namespace DanbooruTagGen.Tests.Reading;

/// <summary>정해 둔 답을 차례로 돌려주고, 받은 질문을 남기는 가짜 모델.</summary>
internal sealed class ScriptedChat : ILlmChat
{
    private readonly Func<ChatAsk, int, ChatReply> _answer;
    public List<ChatAsk> Asks { get; } = new();

    public ScriptedChat(Func<ChatAsk, int, ChatReply> answer) => _answer = answer;

    public ScriptedChat(params ChatReply[] replies) : this((_, i) => replies[Math.Min(i, replies.Length - 1)]) { }

    public Task<ChatReply> AskAsync(ChatAsk ask, CancellationToken ct)
    {
        Asks.Add(ask);
        return Task.FromResult(_answer(ask, Asks.Count - 1));
    }

    public static ChatReply Ok(string json) => new(json, "stop");
}

public class SentenceReadingTests
{
    private static string PageJson(string scene, string sceneKo = "장면") =>
        $$"""{"text":["대사"],"page_type":"sex scene","scene":"{{scene}}","scene_ko":"{{sceneKo}}","story_ko":"줄거리"}""";

    private static PageNote Note(string name, string scene, params string[] text) =>
        new("id-" + name, name, new ImageReading { Scene = scene, Text = text.ToList() });

    [Fact]
    public async Task ReadPage_LengthThenOk_Retries()
    {
        var chat = new ScriptedChat(new ChatReply(PageJson("cut"), "length"), ScriptedChat.Ok(PageJson("A woman kneels.")));
        var jpeg = new byte[] { 1, 2, 3 };
        var r = await new SentenceReading(chat).ReadPageAsync(jpeg, null, CancellationToken.None);
        Assert.Equal("A woman kneels.", r?.Scene);
        Assert.Equal(2, chat.Asks.Count);
        Assert.Equal(0.3, chat.Asks[0].Temperature);
        Assert.Equal(0.6, chat.Asks[1].Temperature);
        Assert.Same(jpeg, chat.Asks[1].Jpeg);
        Assert.Equal(ReadingPrompts.System, chat.Asks[0].System);
        Assert.Equal(1400, chat.Asks[0].MaxTokens);
        Assert.False(r!.AdultFixed);
    }

    [Fact]
    public async Task ReadPage_OkFirst_AsksOnce()
    {
        var chat = new ScriptedChat(ScriptedChat.Ok(PageJson("A woman kneels.")));
        await new SentenceReading(chat).ReadPageAsync(new byte[] { 1 }, null, CancellationToken.None);
        Assert.Single(chat.Asks);
    }

    [Fact]
    public async Task ReadPage_BannedTwice_RepairsOrDrops()
    {
        var chat = new ScriptedChat(ScriptedChat.Ok(PageJson("a nude girl", "벗은 소녀")));
        var r = await new SentenceReading(chat).ReadPageAsync(new byte[] { 1 }, null, CancellationToken.None);
        Assert.Equal(2, chat.Asks.Count);
        Assert.Equal("a nude woman", r?.Scene);
        Assert.Equal("벗은 여자", r?.SceneKo);
        Assert.True(r!.AdultFixed);

        var young = new ScriptedChat(ScriptedChat.Ok(PageJson("a young woman")));
        var y = await new SentenceReading(young).ReadPageAsync(new byte[] { 1 }, null, CancellationToken.None);
        Assert.Equal("", y?.Scene);
        Assert.True(y!.AdultFixed);
    }

    [Fact]
    public async Task ReadPage_NeverJson_Null()
    {
        var chat = new ScriptedChat(new ChatReply("이 이 이", "length"));
        Assert.Null(await new SentenceReading(chat).ReadPageAsync(new byte[] { 1 }, null, CancellationToken.None));
        Assert.Equal(2, chat.Asks.Count);
    }

    [Fact]
    public async Task Facts_ShortInput_OneAsk()
    {
        var chat = new ScriptedChat(ScriptedChat.Ok("""{"woman":"a nurse","story_ko":"요약"}"""));
        var f = await new SentenceReading(chat).FactsAsync(new[] { Note("1", "s", "hello") }, CancellationToken.None);
        Assert.Equal("요약", f?.StoryKo);
        var ask = Assert.Single(chat.Asks);
        Assert.Null(ask.Jpeg);
        Assert.Equal(0.2, ask.Temperature);
        Assert.Contains("[1] hello", ask.User);
    }

    [Fact]
    public async Task Facts_LongInput_SummarizesChunksFirst()
    {
        var pages = Enumerable.Range(1, 40).Select(i => Note(i.ToString("000"), "s", new string('가', 600))).ToList();
        int chunks = ReadingNotes.ForFacts(pages, out _).Count;
        var chat = new ScriptedChat((ask, i) => ask.User.Contains("\"summary\"", StringComparison.Ordinal)
            ? ScriptedChat.Ok($$"""{"summary":"part {{i}} happens"}""")
            : ScriptedChat.Ok("""{"woman":"a nurse","story_ko":"요약"}"""));
        var f = await new SentenceReading(chat).FactsAsync(pages, CancellationToken.None);
        Assert.NotNull(f);
        Assert.Equal(chunks + 1, chat.Asks.Count);
        Assert.All(chat.Asks.Take(chunks), a => Assert.Equal(600, a.MaxTokens));
        Assert.Contains("part 0 happens", chat.Asks[^1].User);
        Assert.Contains($"part {chunks - 1} happens", chat.Asks[^1].User);
        Assert.Equal(1500, chat.Asks[^1].MaxTokens);
    }

    // 덩어리 요약은 문맥이 허락하는 만큼 한꺼번에 묻되, 순서대로 잇는다
    [Fact]
    public async Task Facts_ChunkSummaries_RunTogetherInOrder()
    {
        var pages = Enumerable.Range(1, 40).Select(i => Note(i.ToString("000"), "s", new string('a', 600))).ToList();
        Assert.Equal(2, ReadingNotes.ForFacts(pages, out _).Count);
        var chat = new AsyncChat(async (ask, ct) =>
        {
            if (!ask.User.Contains("\"summary\"", StringComparison.Ordinal)) return ScriptedChat.Ok("""{"woman":"a nurse","story_ko":"요약"}""");
            bool first = ask.User.Contains("[001]", StringComparison.Ordinal);
            await Task.Delay(first ? 150 : 10, ct);
            return ScriptedChat.Ok(first ? """{"summary":"opening events"}""" : """{"summary":"closing events"}""");
        });
        Assert.NotNull(await new SentenceReading(chat).FactsAsync(pages, CancellationToken.None));
        Assert.Equal(2, chat.MaxInFlight);
        var last = chat.Asks[^1].User;
        Assert.True(last.IndexOf("opening events", StringComparison.Ordinal) < last.IndexOf("closing events", StringComparison.Ordinal));
    }

    // 장면 문장은 쪽마다 따로라 한꺼번에 묻는다. 결과는 쪽 순서 그대로, 끝난 수를 알린다.
    [Fact]
    public async Task Lines_RunTogetherInPageOrder()
    {
        var pages = new[] { Note("1", "first scene", "a"), Note("2", "second scene", "b"), Note("3", "third scene", "c") };
        var chat = new AsyncChat(async (ask, ct) =>
        {
            var which = ask.User.Contains("first scene") ? "one" : ask.User.Contains("second scene") ? "two" : "three";
            await Task.Delay(which == "one" ? 150 : 10, ct);
            return ScriptedChat.Ok($$"""{"nude_or_sex":true,"line":"a woman kneels in scene {{which}}","line_ko":"장면"}""");
        });
        var done = new List<int>();
        var lines = await new SentenceReading(chat).LinesAsync("premise", pages, new SyncProgress(done.Add), CancellationToken.None);

        Assert.Equal(3, chat.MaxInFlight);
        Assert.Equal(new[] { "one", "two", "three" }.Select(w => $"a woman kneels in scene {w}"), lines.Select(l => l?.En));
        Assert.Equal(new[] { 1, 2, 3 }, done.Order());
    }

    // 한 건이 서버 오류 · 제한 시간이어도 나머지는 받는다(전에는 하나가 실패하면 받은 것까지 버렸다)
    [Fact]
    public async Task Lines_OneRequestFails_OthersStillAnswered()
    {
        var pages = new[] { Note("1", "first scene"), Note("2", "second scene"), Note("3", "third scene") };
        var chat = new AsyncChat((ask, _) => ask.User.Contains("second scene")
            ? throw new HttpRequestException("server error")
            : Task.FromResult(ScriptedChat.Ok("""{"nude_or_sex":true,"line":"A woman kneels on the bed by the window","line_ko":"장면"}""")));
        var into = new LineAnswers(pages.Length);
        var done = new List<int>();
        await new SentenceReading(chat).LinesAsync("premise", pages, into, new SyncProgress(done.Add), CancellationToken.None);

        Assert.NotNull(into.Lines[0]);
        Assert.Null(into.Lines[1]);
        Assert.NotNull(into.Lines[2]);
        Assert.Equal(1, into.Errors);
        Assert.IsType<HttpRequestException>(into.LastError);
        Assert.False(into.GaveUp);
        Assert.Equal(0, into.Unasked);
        Assert.Equal(new[] { 1, 2, 3 }, done.Order());
    }

    // 서버가 멎으면 모든 요청이 오류다 — 연달아 몇 번이면 나머지는 묻지 않는다
    [Fact]
    public async Task PictureLines_ErrorsInARow_StopAsking()
    {
        var pages = Enumerable.Range(0, 30).Select(i => Note($"{i}", $"scene {i}")).ToList();
        var chat = new AsyncChat(async (_, ct) => { await Task.Delay(5, ct); throw new HttpRequestException("refused"); });
        var into = new LineAnswers(pages.Count);
        await new SentenceReading(chat).PictureLinesAsync(pages, into, null, CancellationToken.None);

        Assert.True(into.GaveUp);
        Assert.True(chat.Asks.Count < 10, $"{chat.Asks.Count}번 물음");
        Assert.Equal(pages.Count - chat.Asks.Count, into.Unasked);
        Assert.All(into.Lines, Assert.Null);
    }

    // 사용자가 멈추면 오류로 세지 않고 멈춘다 — 그때까지 받은 것은 남는다
    [Fact]
    public async Task Lines_Cancelled_ThrowsAndKeepsFinished()
    {
        var pages = new[] { Note("1", "first scene"), Note("2", "second scene") };
        using var cts = new CancellationTokenSource();
        var chat = new AsyncChat(async (ask, ct) =>
        {
            if (ask.User.Contains("second scene")) { cts.Cancel(); await Task.Delay(Timeout.Infinite, ct); }
            return ScriptedChat.Ok("""{"nude_or_sex":true,"line":"A woman kneels on the bed by the window","line_ko":"장면"}""");
        });
        var into = new LineAnswers(pages.Length);
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => new SentenceReading(chat).LinesAsync("premise", pages, into, null, cts.Token));
        Assert.Equal(0, into.Errors);
        Assert.NotNull(into.Lines[0]);
    }

    // 길어서 잘린 답은 같은 길이로 다시 물으면 또 잘린다 — 두 번째는 두 배로. 못 읽은 답은 끝난 이유와 길이만 기록
    [Fact]
    public async Task PictureLine_Truncated_AsksAgainWithMoreRoom_AndLogs()
    {
        var chat = new ScriptedChat(new ChatReply("""{"line":"A woman reads a book by the""", "length"),
            ScriptedChat.Ok("""{"line":"A woman reads a book by the window","line_ko":"읽는다"}"""));
        var log = new List<string>();
        var line = Assert.Single(await new SentenceReading(chat) { Log = log.Add }.PictureLinesAsync(new[] { Note("1", "scene") }, null, CancellationToken.None));
        Assert.Equal("A woman reads a book by the window", line?.En);
        Assert.Equal(chat.Asks[0].MaxTokens * 2, chat.Asks[1].MaxTokens);
        var entry = Assert.Single(log);
        Assert.Contains("length", entry);
        Assert.DoesNotContain("woman", entry);   // 문장 내용은 남기지 않는다
    }

    private sealed class SyncProgress(Action<int> report) : IProgress<int>
    {
        private readonly object _gate = new();
        public void Report(int value) { lock (_gate) report(value); }
    }

    // ── 서로 다른 그림: 그림마다 한 문장 ──

    [Fact]
    public async Task PictureLines_OnePerPicture_NoStoryOrPremise()
    {
        var pages = new[] { Note("1", "first scene", "a"), Note("2", "second scene"), Note("3", "third scene") };
        var chat = new AsyncChat(async (ask, ct) =>
        {
            var which = ask.User.Contains("first scene") ? "one" : ask.User.Contains("second scene") ? "two" : "three";
            await Task.Delay(which == "one" ? 150 : 10, ct);
            return ScriptedChat.Ok($$"""{"line":"A woman (stands) in scene {{which}}.","line_ko":"장면"}""");
        });
        var done = new List<int>();
        var lines = await new SentenceReading(chat).PictureLinesAsync(pages, new SyncProgress(done.Add), CancellationToken.None);

        Assert.Equal(new[] { "one", "two", "three" }.Select(w => new SceneLine(true, $"A woman stands in scene {w}", "장면")), lines);
        Assert.Equal(3, chat.Asks.Count);   // 줄거리도 전제도 묻지 않는다
        Assert.All(chat.Asks, a => Assert.DoesNotContain("story", a.User, StringComparison.OrdinalIgnoreCase));
        Assert.All(chat.Asks, a => Assert.DoesNotContain("nude_or_sex", a.User));   // 노출 여부로 거르지 않는다
        Assert.Equal(new[] { 1, 2, 3 }, done.Order());
    }

    [Fact]
    public async Task PictureLine_BannedOrEmpty_AsksAgain()
    {
        var chat = new ScriptedChat(ScriptedChat.Ok("""{"line":"","line_ko":""}"""), ScriptedChat.Ok("""{"line":"A woman reads","line_ko":"읽는다"}"""));
        var line = Assert.Single(await new SentenceReading(chat).PictureLinesAsync(new[] { Note("1", "scene") }, null, CancellationToken.None));
        Assert.Equal(new SceneLine(true, "A woman reads", "읽는다"), line);
        Assert.Equal(new[] { 0.3, 0.6 }, chat.Asks.Select(a => a.Temperature));

        var banned = new ScriptedChat(ScriptedChat.Ok("""{"line":"A young woman reads","line_ko":"읽는다"}"""));
        var blank = Assert.Single(await new SentenceReading(banned).PictureLinesAsync(new[] { Note("1", "scene") }, null, CancellationToken.None));
        Assert.Equal(new SceneLine(true, "", ""), blank);
        Assert.Equal(new[] { "young" }, blank!.Blocked);   // 왜 비었는지 — 확인 창 알림에 보인다
        Assert.Empty(line!.Blocked);
        Assert.Equal(2, banned.Asks.Count);
        Assert.DoesNotContain("could not be used", banned.Asks[0].User);   // 미리 늘어놓지 않는다
        Assert.Contains("these words: \"young\".", banned.Asks[1].User);   // 버린 뒤에 그 낱말을 짚는다(설계 2026-12-27)
    }

    /// <summary>뜻만 못 쓰는 낱말이라 한 번 더 물었는데 둘째 답의 영어가 못 쓰는 것이면 첫 답을 둔다 — 쓸 수 있던 답을 버리고 빈 문장이 되던 것(2026-12-27).</summary>
    [Fact]
    public async Task Line_KeepsTheUsableAnswer_OverABlockedRetry()
    {
        var chat = new ScriptedChat(
            ScriptedChat.Ok("""{"nude_or_sex":true,"line":"a woman kneels on the bed","line_ko":"교복 입은 여자"}"""),
            ScriptedChat.Ok("""{"nude_or_sex":true,"line":"a young woman kneels","line_ko":"여자"}"""));
        Assert.Equal(new SceneLine(true, "a woman kneels on the bed", ""), await new SentenceReading(chat).LineAsync("p", Note("1", "s"), CancellationToken.None));
        Assert.Equal(2, chat.Asks.Count);

        var picture = new ScriptedChat(
            ScriptedChat.Ok("""{"line":"A woman reads a letter","line_ko":"교복 입은 여자"}"""),
            ScriptedChat.Ok("""{"line":"A young woman reads","line_ko":"여자"}"""));
        Assert.Equal(new SceneLine(true, "A woman reads a letter", ""),
            Assert.Single(await new SentenceReading(picture).PictureLinesAsync(new[] { Note("1", "scene") }, null, CancellationToken.None)));
    }

    // 읽은 설명이 비면(못 쓰는 낱말뿐이라 버림) 물어도 지어낼 뿐이다
    [Fact]
    public async Task PictureLine_NoDescription_NotAsked()
    {
        var chat = new ScriptedChat(ScriptedChat.Ok("""{"line":"A woman reads","line_ko":"읽는다"}"""));
        Assert.Equal(new SceneLine(true, "", ""), Assert.Single(await new SentenceReading(chat).PictureLinesAsync(new[] { Note("1", " ") }, null, CancellationToken.None)));
        Assert.Empty(chat.Asks);
    }

    // ── 문장 쓸 때 그림도 보기(설계 2026-12-24): 줄 요청에 그 그림을 싣고, 묘사와 다르면 그림을 따르라고 한다.
    // 그림을 싣는 단계는 문맥이 작아(처리 칸 하나) 하나씩 묻는다 ──

    private static readonly string[] SeenNote = ["The picture itself is attached", "follow the picture"];

    [Fact]
    public async Task Lines_WithPicture_AttachItAndAskOneAtATime()
    {
        var pages = new[] { Note("1", "first scene", "a"), Note("2", "second scene", "b"), Note("3", "third scene", "c") };
        var jpegs = pages.ToDictionary(p => p.ImageId, p => new byte[] { (byte)p.Name[0] });
        var chat = new AsyncChat(async (_, ct) =>
        {
            await Task.Delay(20, ct);
            return ScriptedChat.Ok("""{"nude_or_sex":true,"line":"A woman kneels on the bed by the window","line_ko":"장면"}""");
        });
        var lines = await new SentenceReading(chat).LinesAsync("premise", pages, null, CancellationToken.None,
            (page, _) => Task.FromResult<byte[]?>(jpegs[page.ImageId]));

        Assert.Equal(1, chat.MaxInFlight);
        Assert.All(lines, l => Assert.Equal("A woman kneels on the bed by the window", l?.En));
        Assert.Equal(3, chat.Asks.Count);
        foreach (var ask in chat.Asks)
        {
            var page = pages.Single(p => ask.User.Contains(p.Reading.Scene, StringComparison.Ordinal));
            Assert.Same(jpegs[page.ImageId], ask.Jpeg);
            Assert.All(SeenNote, s => Assert.Contains(s, ask.User));
            Assert.Contains("Mention only people, objects and actions that the picture shows", ask.User);
        }
    }

    // 설명이 빈 그림은 전처럼 묻지 않는다 — 그림도 꺼내지 않는다
    [Fact]
    public async Task PictureLines_WithPicture_AttachItAndAskOneAtATime()
    {
        var pages = new[] { Note("1", "first scene"), Note("2", "second scene"), Note("3", "third scene"), Note("4", " ") };
        var jpeg = new byte[] { 9 };
        var fetched = new List<string>();
        var chat = new AsyncChat(async (_, ct) =>
        {
            await Task.Delay(20, ct);
            return ScriptedChat.Ok("""{"line":"A woman reads a book by the window","line_ko":"읽는다"}""");
        });
        var lines = await new SentenceReading(chat).PictureLinesAsync(pages, null, CancellationToken.None,
            (page, _) => { lock (fetched) fetched.Add(page.ImageId); return Task.FromResult<byte[]?>(jpeg); });

        Assert.Equal(1, chat.MaxInFlight);
        Assert.Equal(new[] { "id-1", "id-2", "id-3" }, fetched.Order());
        Assert.Equal(3, chat.Asks.Count);
        Assert.All(chat.Asks, a => Assert.Same(jpeg, a.Jpeg));
        Assert.All(chat.Asks, a => Assert.All(SeenNote, s => Assert.Contains(s, a.User)));
        Assert.All(chat.Asks, a => Assert.Contains("Mention only people, objects and actions that the picture shows", a.User));
        Assert.Equal(new SceneLine(true, "", ""), lines[3]);
    }

    // 원본이 없어 그림을 못 실은 줄은 묘사만으로 — 그림 안내도 넣지 않는다
    [Fact]
    public async Task PictureLines_PictureMissing_WrittenFromTheDescriptionAlone()
    {
        var pages = new[] { Note("1", "first scene"), Note("2", "second scene") };
        var chat = new AsyncChat((_, _) => Task.FromResult(ScriptedChat.Ok("""{"line":"A woman reads a book by the window","line_ko":"읽는다"}""")));
        await new SentenceReading(chat).PictureLinesAsync(pages, null, CancellationToken.None,
            (page, _) => Task.FromResult(page.ImageId == "id-1" ? null : new byte[] { 1 }));

        var first = chat.Asks.Single(a => a.User.Contains("first scene", StringComparison.Ordinal));
        var second = chat.Asks.Single(a => a.User.Contains("second scene", StringComparison.Ordinal));
        Assert.Null(first.Jpeg);
        Assert.All(SeenNote, s => Assert.DoesNotContain(s, first.User));
        Assert.Contains("Mention only people, objects and actions that the picture description shows", first.User);
        Assert.NotNull(second.Jpeg);
        Assert.All(SeenNote, s => Assert.Contains(s, second.User));
    }

    // 그림을 보지 않으면(기본) 질문은 그대로 — 그림도 안내도 없이 한꺼번에
    [Fact]
    public async Task Lines_WithoutPicture_NoJpegNoNote()
    {
        var pages = new[] { Note("1", "first scene"), Note("2", "second scene") };
        var chat = new AsyncChat(async (_, ct) =>
        {
            await Task.Delay(20, ct);
            return ScriptedChat.Ok("""{"nude_or_sex":true,"line":"A woman kneels on the bed by the window","line_ko":"장면"}""");
        });
        await new SentenceReading(chat).LinesAsync("premise", pages, null, CancellationToken.None);

        Assert.Equal(2, chat.MaxInFlight);
        Assert.All(chat.Asks, a => Assert.Null(a.Jpeg));
        Assert.All(chat.Asks, a => Assert.All(SeenNote, s => Assert.DoesNotContain(s, a.User)));
    }

    [Fact]
    public async Task Facts_BadThenOk_RetriesOnce()
    {
        var chat = new ScriptedChat(new ChatReply("{\"woman\": [\"a\", \"a\", \"a", "length"), ScriptedChat.Ok("""{"woman":"a nurse"}"""));
        var f = await new SentenceReading(chat).FactsAsync(new[] { Note("1", "s", "hello") }, CancellationToken.None);
        Assert.Equal("a nurse", f?.Values["woman"]);
        Assert.Equal(2, chat.Asks.Count);
    }

    [Fact]
    public async Task Facts_EnglishStory_AsksForKorean()
    {
        var chat = new ScriptedChat((_, i) => i == 0
            ? ScriptedChat.Ok("""{"woman":"a nurse","story_ko":"A nurse moves away."}""")
            : ScriptedChat.Ok("""{"korean":"간호사가 떠난다."}"""));
        var f = await new SentenceReading(chat).FactsAsync(new[] { Note("1", "s", "hello") }, CancellationToken.None);
        Assert.Equal("간호사가 떠난다.", f?.StoryKo);
        Assert.Equal(2, chat.Asks.Count);
        Assert.Contains("A nurse moves away.", chat.Asks[1].User);
    }

    [Fact]
    public async Task Facts_TranslationNotKorean_KeepsEnglish()
    {
        var chat = new ScriptedChat((_, i) => i == 0
            ? ScriptedChat.Ok("""{"story_ko":"A nurse moves away."}""")
            : ScriptedChat.Ok("""{"korean":"Still English."}"""));
        var f = await new SentenceReading(chat).FactsAsync(new[] { Note("1", "s", "hello") }, CancellationToken.None);
        Assert.Equal("A nurse moves away.", f?.StoryKo);
    }

    [Fact]
    public async Task Facts_NothingToRead_NullWithoutAsking()
    {
        var chat = new ScriptedChat(ScriptedChat.Ok("{}"));
        Assert.Null(await new SentenceReading(chat).FactsAsync(new[] { Note("1", "") }, CancellationToken.None));
        Assert.Empty(chat.Asks);
    }

    [Fact]
    public async Task Premises_DedupesAndDropsBanned()
    {
        var chat = new ScriptedChat(
            ScriptedChat.Ok("""{"premise_en":"A wife films (herself).","premise_ko":"아내"}"""),
            ScriptedChat.Ok("""{"premise_en":"a wife films herself","premise_ko":"아내"}"""),
            ScriptedChat.Ok("""{"premise_en":"A 31-year-old wife films herself","premise_ko":"아내"}"""));
        var facts = new StoryFacts(new Dictionary<string, string> { ["woman"] = "a wife" }, "", "{\"woman\":\"a wife\"}");
        var list = await new SentenceReading(chat).PremisesAsync(facts, CancellationToken.None);
        var only = Assert.Single(list);
        Assert.Equal("A wife films herself", only.En);
        Assert.Equal(new[] { 0.3, 0.6, 0.9 }, chat.Asks.Select(a => a.Temperature));
        Assert.All(chat.Asks, a => Assert.Contains("a wife", a.User));
    }

    [Fact]
    public async Task Premises_GirlRepaired()
    {
        var chat = new ScriptedChat(ScriptedChat.Ok("""{"premise_en":"A girl films herself","premise_ko":"소녀가 찍는다"}"""));
        var list = await new SentenceReading(chat).PremisesAsync(new StoryFacts(new Dictionary<string, string>(), "", "{}"), CancellationToken.None);
        var only = Assert.Single(list);
        Assert.Equal(new PremiseCandidate("A woman films herself", "여자가 찍는다"), only);
    }

    [Fact]
    public async Task Line_NotNude_EmptyEn()
    {
        var chat = new ScriptedChat(ScriptedChat.Ok("""{"nude_or_sex":false,"line":"she talks","line_ko":"말한다"}"""));
        var l = await new SentenceReading(chat).LineAsync("premise", Note("1", "scene", "hi"), CancellationToken.None);
        Assert.Equal(new SceneLine(false, "", ""), l);
        var ask = Assert.Single(chat.Asks);
        Assert.Contains("premise", ask.User);
        Assert.Contains("scene", ask.User);
        Assert.Equal(760, ask.MaxTokens);   // 자세히(110낱말 + 뜻) — 길이마다는 SceneLengthTests
    }

    [Fact]
    public async Task Line_Nude_CleanedAndGuarded()
    {
        var ok = new ScriptedChat(ScriptedChat.Ok("""{"nude_or_sex":true,"line":"(she kneels: smiling).","line_ko":"무릎"}"""));
        Assert.Equal(new SceneLine(true, "she kneels smiling", "무릎"),
            await new SentenceReading(ok).LineAsync("p", Note("1", "s"), CancellationToken.None));

        var girl = new ScriptedChat(ScriptedChat.Ok("""{"nude_or_sex":true,"line":"a girl kneels","line_ko":"소녀"}"""));
        Assert.Equal(new SceneLine(true, "a woman kneels", "여자"),
            await new SentenceReading(girl).LineAsync("p", Note("1", "s"), CancellationToken.None));
        Assert.Equal(new[] { 0.3, 0.6 }, girl.Asks.Select(a => a.Temperature));

        var young = new ScriptedChat(ScriptedChat.Ok("""{"nude_or_sex":true,"line":"a young woman kneels","line_ko":"여자"}"""));
        var blank = await new SentenceReading(young).LineAsync("p", Note("1", "s"), CancellationToken.None);
        Assert.Equal(new SceneLine(true, "", ""), blank);
        Assert.Equal(new[] { "young" }, blank!.Blocked);

        // 빈 답(낱말 탓이 아님)은 까닭 낱말이 없다
        var empty = new ScriptedChat(ScriptedChat.Ok("""{"nude_or_sex":true,"line":"","line_ko":""}"""));
        Assert.Empty((await new SentenceReading(empty).LineAsync("p", Note("1", "s"), CancellationToken.None))!.Blocked);
    }

    /// <summary>빈 줄의 까닭 낱말(<see cref="SceneLine.Blocked"/>)은 알림용 — 같은 줄인지 볼 때 보지 않고, 지난 결과로 저장하지 않는다.</summary>
    [Fact]
    public void SceneLine_Blocked_IsNeitherComparedNorSaved()
    {
        var blocked = new SceneLine(true, "", "") { Blocked = ["young"] };
        Assert.Equal(new SceneLine(true, "", ""), blocked);
        Assert.Equal(new SceneLine(true, "", "").GetHashCode(), blocked.GetHashCode());
        Assert.NotEqual(new SceneLine(true, "a", ""), new SceneLine(true, "b", ""));
        var json = System.Text.Json.JsonSerializer.Serialize(blocked, DanbooruTagGen.Core.Persistence.JsonStore.Options);
        Assert.DoesNotContain("young", json);
        Assert.Equal(blocked, System.Text.Json.JsonSerializer.Deserialize<SceneLine>(json, DanbooruTagGen.Core.Persistence.JsonStore.Options));
    }

    /// <summary>사용자 결정(2026-12-22): 여자의 생김새는 넣기 전에 지우고, 묻는 글의 그림 설명에서도 뺀다. 표정 칸이 있으면 표정을 묻지 않는다.</summary>
    [Fact]
    public async Task PictureLine_LooksStripped_ExpressionLeftToItsColumn()
    {
        var chat = new ScriptedChat(ScriptedChat.Ok("""{"line":"A blonde woman with blue eyes reads a book","line_ko":"금발의 여자가 책을 읽는다"}"""));
        var reader = new SentenceReading(chat) { Elsewhere = Elsewhere.Expression };
        var line = Assert.Single(await reader.PictureLinesAsync(new[] { Note("1", "A woman with long pink hair reads by a window") }, null, CancellationToken.None));
        Assert.Equal(new SceneLine(true, "A woman reads a book", "여자가 책을 읽는다"), line);
        var ask = Assert.Single(chat.Asks);
        Assert.Contains("A woman reads by a window", ask.User);
        Assert.DoesNotContain("pink", ask.User);
        Assert.Contains("chosen separately.", ask.User);
        Assert.DoesNotContain("her expression", ask.User);
    }

    [Fact]
    public async Task Line_LooksStripped_ExpressionAskedOnlyWithoutItsColumn()
    {
        var chat = new ScriptedChat(ScriptedChat.Ok("""{"nude_or_sex":true,"line":"a tanned woman kneels","line_ko":"까무잡잡한 여자가 무릎을 꿇는다"}"""));
        Assert.Equal(new SceneLine(true, "a woman kneels", "여자가 무릎을 꿇는다"), await new SentenceReading(chat).LineAsync("p", Note("1", "s"), CancellationToken.None));
        Assert.Contains("her expression,", Assert.Single(chat.Asks).User);

        var other = new ScriptedChat(ScriptedChat.Ok("""{"nude_or_sex":true,"line":"a woman kneels","line_ko":"여자"}"""));
        await new SentenceReading(other) { Elsewhere = Elsewhere.Expression }.LineAsync("p", Note("1", "s"), CancellationToken.None);
        Assert.DoesNotContain("her expression", Assert.Single(other.Asks).User);
    }

    [Fact]
    public async Task Premises_LooksStripped()
    {
        var chat = new ScriptedChat(ScriptedChat.Ok("""{"premise_en":"A wife with long black hair films herself for her husband","premise_ko":"긴 검은 머리의 아내가 남편을 위해 자신을 찍는다"}"""));
        var only = Assert.Single(await new SentenceReading(chat).PremisesAsync(new StoryFacts(new Dictionary<string, string>(), "", "{}"), CancellationToken.None));
        Assert.Equal(new PremiseCandidate("A wife films herself for her husband", "아내가 남편을 위해 자신을 찍는다"), only);
    }

    [Fact]
    public async Task Line_RetryCleansUp_UsesSecond()
    {
        var chat = new ScriptedChat(
            ScriptedChat.Ok("""{"nude_or_sex":true,"line":"a young woman kneels","line_ko":"여자"}"""),
            ScriptedChat.Ok("""{"nude_or_sex":true,"line":"a woman kneels","line_ko":"여자"}"""));
        Assert.Equal(new SceneLine(true, "a woman kneels", "여자"), await new SentenceReading(chat).LineAsync("p", Note("1", "s"), CancellationToken.None));
    }
    // ── 고치기 도구: 다시 받기 · 메모 · 뜻 받기 ──

    [Fact]
    public async Task RetryPictureLine_SameAsBefore_AsksHotterOnce()
    {
        var chat = new ScriptedChat(
            ScriptedChat.Ok("""{"line":"a woman reads a book","line_ko":"읽는다"}"""),
            ScriptedChat.Ok("""{"line":"A woman reads a letter by the window","line_ko":"창가에서 편지를 읽는다"}"""));
        var line = await new SentenceReading(chat).RetryPictureLineAsync(Note("1", "A woman reads"), "A woman reads a book", CancellationToken.None);
        Assert.Equal(new SceneLine(true, "A woman reads a letter by the window", "창가에서 편지를 읽는다"), line);
        Assert.Equal(new[] { 0.8, 1.0 }, chat.Asks.Select(a => a.Temperature));
        Assert.All(chat.Asks, a => Assert.DoesNotContain("reads a book", a.User));   // 앞 문장은 묻지 않는다 — 따라 쓴다

        var differs = new ScriptedChat(ScriptedChat.Ok("""{"line":"A woman sleeps on a sofa","line_ko":"잔다"}"""));
        await new SentenceReading(differs).RetryPictureLineAsync(Note("1", "A woman sleeps"), "A woman reads a book", CancellationToken.None);
        Assert.Single(differs.Asks);
    }

    private const string FullBefore = "A woman kneels on the kitchen floor with a tray in her hands while a man stands behind her";

    /// <summary>[다시 받기]가 문장을 짧게 돌려주던 것: 처음 받기는 잘 고른 답(0.3)인데 다시 받기는 더 뜨겁게(0.8) 묻고 앞 문장과 다르기만 하면 받았다.
    /// 질문은 길이의 위만 정해(최대 70낱말) 뜨거운 답이 짧게 끝나도 그대로 들어갔다. 앞 문장보다 많이 짧으면 한 번 더 묻는다.</summary>
    [Fact]
    public async Task RetryPictureLine_ShorterThanBefore_AsksAgain_TakesTheFull()
    {
        const string full = "A woman kneels on the tiled kitchen floor holding a tray as a man leans over her shoulder";
        var chat = new ScriptedChat(
            ScriptedChat.Ok("""{"line":"A woman kneels","line_ko":"무릎을 꿇는다"}"""),
            ScriptedChat.Ok($$"""{"line":"{{full}}","line_ko":"부엌 바닥"}"""));
        var line = await new SentenceReading(chat).RetryPictureLineAsync(Note("1", "A woman kneels"), FullBefore, CancellationToken.None);
        Assert.Equal(full, line?.En);
        Assert.Equal(new[] { 0.8, 1.0 }, chat.Asks.Select(a => a.Temperature));

        var story = new ScriptedChat(
            ScriptedChat.Ok("""{"nude_or_sex":true,"line":"a woman kneels","line_ko":"여자"}"""),
            ScriptedChat.Ok($$"""{"nude_or_sex":true,"line":"{{full}}","line_ko":"여자"}"""));
        Assert.Equal(full, (await new SentenceReading(story).RetryLineAsync("p", Note("1", "s"), FullBefore, CancellationToken.None))?.En);
    }

    /// <summary>두 번 다 짧으면 더 긴 쪽(앞 문장과 다른 것 중에서).</summary>
    [Fact]
    public async Task RetryPictureLine_BothShort_TakesTheFuller()
    {
        var chat = new ScriptedChat(
            ScriptedChat.Ok("""{"line":"A woman kneels by a man","line_ko":"남자 곁"}"""),
            ScriptedChat.Ok("""{"line":"A woman kneels","line_ko":"무릎"}"""));
        Assert.Equal("A woman kneels by a man", (await new SentenceReading(chat).RetryPictureLineAsync(Note("1", "s"), FullBefore, CancellationToken.None))?.En);

        var later = new ScriptedChat(
            ScriptedChat.Ok("""{"line":"A woman kneels","line_ko":"무릎"}"""),
            ScriptedChat.Ok("""{"line":"A woman kneels by a man","line_ko":"남자 곁"}"""));
        Assert.Equal("A woman kneels by a man", (await new SentenceReading(later).RetryPictureLineAsync(Note("1", "s"), FullBefore, CancellationToken.None))?.En);
    }

    /// <summary>JoyCaption만의 [다시 받기]도 같은 규칙: 앞 문장과 같거나 많이 짧으면 한 번 더, 둘 다면 더 긴 쪽.</summary>
    [Fact]
    public async Task CaptionLine_Again_ShorterOrSame_AsksAgain()
    {
        const string full = "The woman kneels on the tiled kitchen floor holding a tray as a man leans over her shoulder.";
        var chat = new ScriptedChat(new ChatReply("The woman kneels.", "stop"), new ChatReply(full, "stop"));
        Assert.Equal(full.TrimEnd('.'), (await new SentenceReading(chat).CaptionLineAsync(new byte[] { 1 }, again: true, CancellationToken.None, FullBefore))?.En);
        Assert.Equal(new[] { 0.8, 1.0 }, chat.Asks.Select(a => a.Temperature));

        var same = new ScriptedChat(new ChatReply(FullBefore, "stop"), new ChatReply("The woman kneels by a man.", "stop"));
        Assert.Equal("The woman kneels by a man", (await new SentenceReading(same).CaptionLineAsync(new byte[] { 1 }, again: true, CancellationToken.None, FullBefore))?.En);
    }

    /// <summary>여러 줄 [다시 받기]를 함께 보낼 때의 크기 어림(설계 2026-12-26 H): 잘려 늘려 묻는 다시 받기 · 받은 줄의 자동 다듬기 · 뜻까지 덮고,
    /// 보통 장면이면 여러 줄을 함께 보낸다. 설명이 길면 커진다.</summary>
    [Fact]
    public async Task RetryCost_CoversTheRealAsks_AndLetsSeveralGoTogether()
    {
        var note = Note("1", "A woman kneels on the kitchen floor by the window, a man stands behind her", "대사");
        SentenceReading Reader(ILlmChat chat) => new(chat) { TagsOf = _ => "kneeling, kitchen, apron", Elsewhere = Elsewhere.Pose };
        foreach (bool story in new[] { false, true })
        {
            var cut = new ScriptedChat(new ChatReply("{", "length"));
            var reader = Reader(cut);
            if (story) await reader.RetryLineAsync("A wife cooks for her husband", note, FullBefore, CancellationToken.None);
            else await reader.RetryPictureLineAsync(note, FullBefore, CancellationToken.None);
            const string vague = "She seems shy and maybe nervous as she kneels on the kitchen floor with a tray while a man stands behind her";
            await reader.MendAsync(note, new SceneLine(true, vague, "뜻"), story, CancellationToken.None);
            Assert.Equal(4, cut.Asks.Count);   // 다시 받기 2번(늘려서) · 다듬기 2번
            Assert.True(cut.Asks[1].MaxTokens > cut.Asks[0].MaxTokens);
            int cost = Reader(cut).RetryCost(note, story, "A wife cooks for her husband", vague);
            Assert.All(cut.Asks, a => Assert.True(cost >= ChatParallel.Cost(a), $"{cost} < {ChatParallel.Cost(a)}"));
            Assert.True(ChatParallel.Degree(cost) >= 2, $"{cost}");
            var longer = new PageNote("p", "p", new ImageReading { Scene = string.Concat(Enumerable.Repeat("a woman lies on a bed by a window, ", 40)) });
            Assert.True(Reader(cut).RetryCost(longer, story, "p", vague) > cost);
        }
        // 못 쓰는 낱말을 짚어 다시 묻는 질문까지 덮는다(설계 2026-12-27)
        foreach (bool story in new[] { false, true })
        {
            var blocked = new ScriptedChat(ScriptedChat.Ok(BlockedRetry), new ChatReply("{", "length"), ScriptedChat.Ok(BlockedRetry));   // 짚은 질문이 잘려 늘려 묻는 때까지
            if (story) await Reader(blocked).RetryLineAsync("A wife cooks for her husband", note, FullBefore, CancellationToken.None);
            else await Reader(blocked).RetryPictureLineAsync(note, FullBefore, CancellationToken.None);
            Assert.Equal(3, blocked.Asks.Count);
            int cost = Reader(blocked).RetryCost(note, story, "A wife cooks for her husband", FullBefore);
            Assert.All(blocked.Asks, a => Assert.True(cost >= ChatParallel.Cost(a), $"{cost} < {ChatParallel.Cost(a)}"));
        }
        var korean = new ScriptedChat(ScriptedChat.Ok("""{"korean": "뜻"}"""));
        await new SentenceReading(korean).KoreanAsync(FullBefore, CancellationToken.None);
        Assert.Equal(ChatParallel.Cost(Assert.Single(korean.Asks)), SentenceReading.KoreanCost(FullBefore));
    }

    [Fact]
    public async Task RetryPictureLine_Unreadable_Null()
    {
        var chat = new ScriptedChat(new ChatReply("이 이 이", "length"));
        Assert.Null(await new SentenceReading(chat).RetryPictureLineAsync(Note("1", "scene"), "old", CancellationToken.None));
        Assert.Equal(2, chat.Asks.Count);
    }

    private const string BlockedRetry = """{"nude_or_sex":true,"line":"A woman in a school uniform reads a letter by the window","line_ko":"편지"}""";
    private const string GoodRetry = """{"nude_or_sex":true,"line":"A woman in a sailor-collar blouse reads a letter by the window","line_ko":"편지"}""";

    /// <summary>사용자가 본 "문장을 받지 못했습니다"(2026-12-27): 다시 받은 답마다 못 쓰는 낱말이 들어 버려졌다. 버린 뒤의 질문에 그 낱말을 짚고,
    /// 두 번 다 버렸으면 한 번 더(0.8) 묻는다. 그래도 못 쓰면 빈 문장(알림은 부르는 쪽이).</summary>
    [Fact]
    public async Task RetryLine_Blocked_NamesTheWord_AndAsksOnceMore()
    {
        const string good = "A woman in a sailor-collar blouse reads a letter by the window";
        var chat = new ScriptedChat(ScriptedChat.Ok(BlockedRetry), ScriptedChat.Ok(BlockedRetry), ScriptedChat.Ok(GoodRetry));
        Assert.Equal(good, (await new SentenceReading(chat).RetryPictureLineAsync(Note("1", "A woman reads"), "A woman reads a book", CancellationToken.None))?.En);
        Assert.Equal(new[] { 0.8, 1.0, 0.8 }, chat.Asks.Select(a => a.Temperature));
        Assert.DoesNotContain("could not be used", chat.Asks[0].User);
        Assert.All(chat.Asks.Skip(1), a => Assert.Contains("these words: \"school uniform\".", a.User));

        var once = new ScriptedChat(ScriptedChat.Ok(BlockedRetry), ScriptedChat.Ok(GoodRetry));
        Assert.Equal(good, (await new SentenceReading(once).RetryLineAsync("p", Note("1", "s"), "A woman reads a book", CancellationToken.None))?.En);
        Assert.Equal(2, once.Asks.Count);

        var stuck = new ScriptedChat(ScriptedChat.Ok(BlockedRetry));
        var blank = await new SentenceReading(stuck).RetryPictureLineAsync(Note("1", "A woman reads"), "A woman reads a book", CancellationToken.None);
        Assert.Equal(new SceneLine(true, "", ""), blank);
        Assert.Equal(new[] { "school uniform" }, blank!.Blocked);   // 알림이 그 낱말을 말한다(사용자, 2026-12-27)
        Assert.Equal(3, stuck.Asks.Count);
        var story = new ScriptedChat(ScriptedChat.Ok(BlockedRetry));
        Assert.Equal(new[] { "school uniform" }, (await new SentenceReading(story).RetryLineAsync("p", Note("1", "s"), "A woman reads a book", CancellationToken.None))!.Blocked);

        // 못 쓰는 답 뒤에 앞 문장과 같은 답이면 같은 문장을 돌려준다(빈 문장보다 알림이 맞다 — "같은 문장이 나왔습니다")
        var same = new ScriptedChat(ScriptedChat.Ok(BlockedRetry), ScriptedChat.Ok("""{"line":"A woman reads a book","line_ko":"책"}"""));
        Assert.Equal("A woman reads a book", (await new SentenceReading(same).RetryPictureLineAsync(Note("1", "A woman reads"), "A woman reads a book", CancellationToken.None))?.En);
    }

    [Fact]
    public async Task Retry_StripsLooks()
    {
        var picture = new ScriptedChat(ScriptedChat.Ok("""{"line":"A blonde woman reads a book","line_ko":"금발의 여자가 책을 읽는다"}"""));
        Assert.Equal(new SceneLine(true, "A woman reads a book", "여자가 책을 읽는다"),
            await new SentenceReading(picture).RetryPictureLineAsync(Note("1", "A woman with pink hair reads"), "old", CancellationToken.None));
        Assert.DoesNotContain("pink", Assert.Single(picture.Asks).User);

        var line = new ScriptedChat(ScriptedChat.Ok("""{"nude_or_sex":true,"line":"a tanned woman kneels","line_ko":"까무잡잡한 여자가 무릎을 꿇는다"}"""));
        Assert.Equal(new SceneLine(true, "a woman kneels", "여자가 무릎을 꿇는다"),
            await new SentenceReading(line).RetryLineAsync("premise", Note("1", "s"), "old", CancellationToken.None));
        var ask = Assert.Single(line.Asks);
        Assert.Contains("premise", ask.User);
        Assert.Equal(0.8, ask.Temperature);
    }

    // 그림을 보고 쓴 분석의 [다시 받기]: 처음과 같이 그 그림을 싣고 그림을 따르라고 한다. 그림이 없으면 전과 같다
    [Fact]
    public async Task Retry_WithPicture_AttachesItAndSaysToFollowIt()
    {
        var jpeg = new byte[] { 7 };
        var picture = new ScriptedChat(ScriptedChat.Ok("""{"line":"A woman reads a letter by the window","line_ko":"편지"}"""));
        await new SentenceReading(picture).RetryPictureLineAsync(Note("1", "A woman reads"), "old", CancellationToken.None, jpeg);
        var ask = Assert.Single(picture.Asks);
        Assert.Same(jpeg, ask.Jpeg);
        Assert.All(SeenNote, s => Assert.Contains(s, ask.User));
        Assert.Contains("Mention only people, objects and actions that the picture shows", ask.User);

        var story = new ScriptedChat(ScriptedChat.Ok("""{"nude_or_sex":true,"line":"A woman kneels on the bed by the window","line_ko":"장면"}"""));
        await new SentenceReading(story).RetryLineAsync("premise", Note("1", "s"), "old", CancellationToken.None, jpeg);
        var storyAsk = Assert.Single(story.Asks);
        Assert.Same(jpeg, storyAsk.Jpeg);
        Assert.All(SeenNote, s => Assert.Contains(s, storyAsk.User));

        var plain = new ScriptedChat(ScriptedChat.Ok("""{"line":"A woman reads a letter by the window","line_ko":"편지"}"""));
        await new SentenceReading(plain).RetryPictureLineAsync(Note("1", "A woman reads"), "old", CancellationToken.None);
        Assert.Null(Assert.Single(plain.Asks).Jpeg);
        Assert.All(SeenNote, s => Assert.DoesNotContain(s, plain.Asks[0].User));
    }

    [Fact]
    public async Task RetryLine_NotNude_AsksAgain_ThenGivesItBack()
    {
        var chat = new ScriptedChat(ScriptedChat.Ok("""{"nude_or_sex":false,"line":"she talks","line_ko":"말한다"}"""));
        Assert.Equal(new SceneLine(false, "", ""), await new SentenceReading(chat).RetryLineAsync("p", Note("1", "s"), "old", CancellationToken.None));
        Assert.Equal(new[] { 0.8, 1.0 }, chat.Asks.Select(a => a.Temperature));
    }

    [Fact]
    public async Task ReadPage_WithNote_PutsNoteInPrompt()
    {
        var chat = new ScriptedChat(ScriptedChat.Ok(PageJson("A woman kneels.")));
        await new SentenceReading(chat).ReadPageAsync(new byte[] { 1 }, null, CancellationToken.None, note: "남자는 둘이다");
        Assert.Contains("A note from the person checking this picture (it may be Korean; trust it over the tags): 남자는 둘이다", Assert.Single(chat.Asks).User);

        var plain = new ScriptedChat(ScriptedChat.Ok(PageJson("A woman kneels.")));
        await new SentenceReading(plain).ReadPageAsync(new byte[] { 1 }, null, CancellationToken.None, note: "  ");
        Assert.DoesNotContain("A note from", Assert.Single(plain.Asks).User);
    }

    [Fact]
    public async Task Korean_NoHangul_Empty()
    {
        var english = new ScriptedChat(ScriptedChat.Ok("""{"korean":"a woman reads"}"""));
        Assert.Equal("", await new SentenceReading(english).KoreanAsync("A woman reads a book", CancellationToken.None));

        var korean = new ScriptedChat(ScriptedChat.Ok("""{"korean":"금발의 여자가 책을 읽는다"}"""));
        Assert.Equal("여자가 책을 읽는다", await new SentenceReading(korean).KoreanAsync("A woman reads a book", CancellationToken.None));
        Assert.Contains("A woman reads a book", Assert.Single(korean.Asks).User);

        var none = new ScriptedChat(ScriptedChat.Ok("""{"korean":"x"}"""));
        Assert.Equal("", await new SentenceReading(none).KoreanAsync("  ", CancellationToken.None));
        Assert.Empty(none.Asks);
    }

    /// <summary>[다시 읽기]: 처음과 같은 온도로 물으면 같은 답이 나온다 — 더 뜨겁게.</summary>
    [Fact]
    public async Task ReadPage_Again_AsksHotter()
    {
        var chat = new ScriptedChat(new ChatReply(PageJson("cut"), "length"), ScriptedChat.Ok(PageJson("A woman kneels.")));
        await new SentenceReading(chat).ReadPageAsync(new byte[] { 1 }, null, CancellationToken.None, again: true);
        Assert.Equal(new[] { 0.7, 0.9 }, chat.Asks.Select(a => a.Temperature));
    }

    // ── 자세히 읽기: 긴 묘사 · 그림 묘사 모델 · 카드 태그 · 다른 칸에서 고르는 것 ──

    [Fact]
    public async Task ReadPage_AsksDetailedScene_NoKorean()
    {
        var chat = new ScriptedChat(ScriptedChat.Ok(PageJson("A woman kneels.")));
        await new SentenceReading(chat).ReadPageAsync(new byte[] { 1 }, null, CancellationToken.None);
        var ask = Assert.Single(chat.Asks).User;
        Assert.DoesNotContain("\"scene_ko\"", ask);
        Assert.Contains("camera angle", ask);
        Assert.Contains("150 to 250 words", ask);   // 자세히 — 짧게는 예전 80~150(SceneLengthTests)

        var textOnly = new ScriptedChat(ScriptedChat.Ok("""{"text":["대사"],"page_type":"sex scene","story_ko":"줄거리"}"""));
        var r = await new SentenceReading(textOnly).ReadPageAsync(new byte[] { 1 }, null, CancellationToken.None, textOnly: true);
        var only = Assert.Single(textOnly.Asks).User;
        Assert.DoesNotContain("\"scene\"", only);
        Assert.Contains("\"story_ko\"", only);
        Assert.Equal("줄거리", r?.StoryKo);
        Assert.Equal("", r?.Scene);
    }

    [Fact]
    public async Task Describe_SendsPlainWithImage_RepairsBanned()
    {
        var jpeg = new byte[] { 1, 2 };
        var chat = new ScriptedChat(new ChatReply("A girl sits on a bench", "stop"));
        var r = await new SentenceReading(chat).DescribeAsync(jpeg, CancellationToken.None);
        Assert.NotNull(r);
        Assert.DoesNotContain("girl", r!.Scene);
        Assert.Equal("A woman sits on a bench", r.Scene);
        Assert.True(r.AdultFixed);
        Assert.Equal(new[] { 0.6, 0.8 }, chat.Asks.Select(a => a.Temperature));   // 금지어면 한 번 더 묻는다
        Assert.All(chat.Asks, a =>
        {
            Assert.True(a.Plain);
            Assert.Same(jpeg, a.Jpeg);
            Assert.Equal(ReadingPrompts.CaptionSystem, a.System);
            Assert.Equal(900, a.MaxTokens);   // 자세히 — 길이마다는 SceneLengthTests
            Assert.Equal(0.9, a.TopP);
        });

        var clean = new ScriptedChat(new ChatReply("The woman sits on a bench.\n\nShe holds a cup.", "stop"));
        Assert.Equal(new CaptionResult("The woman sits on a bench. She holds a cup.", false),
            await new SentenceReading(clean).DescribeAsync(jpeg, CancellationToken.None));
        Assert.Single(clean.Asks);

        // 긴 묘사는 못 고치는 문장만 뺀다 — 낱말 하나로 묘사 전체를 버리지 않는다
        var mixed = new ScriptedChat(new ChatReply("The woman kneels on a bed. A young man stands behind her. A lamp is on.", "stop"));
        Assert.Equal(new CaptionResult("The woman kneels on a bed. A lamp is on.", true),
            await new SentenceReading(mixed).DescribeAsync(jpeg, CancellationToken.None));
    }

    /// <summary>ToriiGate(설계 2026-12-30 AO): 만든 이의 틀 · 시스템 말 · 온도 그대로, 후보 폭은 보내지 않는다. girl/boy만이면 다시 묻지 않고 고친다.</summary>
    [Fact]
    public async Task Describe_Torii_UsesItsOwnFormat_AndSwapsGirlWithoutAskingAgain()
    {
        var jpeg = new byte[] { 1, 2 };
        var chat = new ScriptedChat(new ChatReply("A girl sits on a bench.\n\nShe holds a cup.", "stop"));
        var r = await new SentenceReading(chat) { Describer = ReadMode.ToriiId }.DescribeAsync(jpeg, CancellationToken.None, tags: "bench, cup");
        Assert.Equal(new CaptionResult("A woman sits on a bench. She holds a cup.", true), r);
        var ask = Assert.Single(chat.Asks);
        Assert.Equal(ReadingPrompts.ToriiSystem, ask.System);
        Assert.Equal(ReadingPrompts.ToriiCaption("bench, cup", SceneLengths.Default), ask.User);
        Assert.True(ask.Plain);
        Assert.Same(jpeg, ask.Jpeg);
        Assert.Equal(0.5, ask.Temperature);
        Assert.Null(ask.TopP);
        Assert.Equal(1200, ask.MaxTokens);
        Assert.DoesNotContain("This set of pictures is about", ask.User);   // 컨셉 핵심은 싣지 않는다(틀을 벗어나지 않게)

        var clean = new ScriptedChat(new ChatReply("The woman sits.", "stop"));
        Assert.Equal(new CaptionResult("The woman sits.", false),
            await new SentenceReading(clean) { Describer = ReadMode.ToriiId }.DescribeAsync(jpeg, CancellationToken.None));
    }

    /// <summary>ToriiGate: 고쳐도 남는 낱말이면 그 낱말을 짚어 조금 더 뜨겁게 한 번 더, 끝까지 남으면 그 문장만 뺀다. 한도에서 잘린 답은 마지막 문장 끝까지.</summary>
    [Fact]
    public async Task Describe_Torii_AsksAgainOnBlockedWords_AndCutsAtTheLastSentenceEnd()
    {
        var jpeg = new byte[] { 1 };
        var blocked = new ScriptedChat(new ChatReply("A young woman kneels. A lamp is on.", "stop"));
        Assert.Equal(new CaptionResult("A lamp is on.", true),
            await new SentenceReading(blocked) { Describer = ReadMode.ToriiId }.DescribeAsync(jpeg, CancellationToken.None));
        Assert.Equal(new[] { 0.5, 0.7 }, blocked.Asks.Select(a => a.Temperature));
        Assert.Contains("Do NOT use these words: \"young\"", blocked.Asks[1].User);
        Assert.StartsWith(ReadingPrompts.ToriiCaption(), blocked.Asks[1].User);

        var cut = new ScriptedChat(new ChatReply("The woman kneels on a bed. Her hands rest on the sh", "length"));
        Assert.Equal(new CaptionResult("The woman kneels on a bed.", false),
            await new SentenceReading(cut) { Describer = ReadMode.ToriiId }.DescribeAsync(jpeg, CancellationToken.None));
        Assert.Equal("no end", SentenceReading.WholeSentences("no end"));

        var empty = new ScriptedChat(new ChatReply("", "stop"));
        Assert.Null(await new SentenceReading(empty) { Describer = ReadMode.ToriiId }.DescribeAsync(jpeg, CancellationToken.None));
        Assert.Equal(2, empty.Asks.Count);

        var shortAsk = new ScriptedChat(new ChatReply("The woman sits.", "stop"));
        await new SentenceReading(shortAsk) { Describer = ReadMode.ToriiId, Size = SceneLength.Short }.DescribeAsync(jpeg, CancellationToken.None);
        Assert.Equal(600, shortAsk.Asks.Single().MaxTokens);
        Assert.Equal(ReadingPrompts.ToriiCaption(size: SceneLength.Short), shortAsk.Asks.Single().User);
    }

    [Fact]
    public async Task CaptionLine_PlainWithPicture_WithinTheLength()
    {
        var jpeg = new byte[] { 1, 2 };
        var chat = new ScriptedChat(new ChatReply("The woman kneels by the counter.", "stop"));
        var line = await new SentenceReading(chat).CaptionLineAsync(jpeg, again: false, CancellationToken.None);
        Assert.Equal(new SceneLine(true, "The woman kneels by the counter", ""), line);   // 넣기 전 다듬기는 Qwen 문장과 같다(끝 마침표를 뗀다)
        var ask = Assert.Single(chat.Asks);
        Assert.True(ask.Plain);
        Assert.Same(jpeg, ask.Jpeg);
        Assert.Equal(ReadingPrompts.CaptionSystem, ask.System);
        Assert.Equal(0.6, ask.Temperature);
        Assert.Equal(0.9, ask.TopP);   // JoyCaption 권장값(모델 카드: temperature 0.6, top_p 0.9)
        Assert.Contains("within 120 words", ask.User, StringComparison.Ordinal);   // 자세히 — 짧게는 60낱말 2~3문장(SceneLengthTests)
        Assert.Contains("as 4 to 6 short sentences", ask.User, StringComparison.Ordinal);
        Assert.Contains("the woman", ask.User, StringComparison.Ordinal);
    }

    [Fact]
    public async Task CaptionLine_Banned_RepairsAfterSecondTry()
    {
        var chat = new ScriptedChat(new ChatReply("A young girl sits. The man stands.", "stop"));
        var line = await new SentenceReading(chat).CaptionLineAsync(new byte[] { 1 }, again: false, CancellationToken.None);
        Assert.Equal(2, chat.Asks.Count);
        Assert.Equal("The man stands", line?.En);
        Assert.DoesNotContain("girl", line!.En);
    }

    [Fact]
    public async Task CaptionLine_Again_AsksHotter_EmptyTwiceIsNull()
    {
        var hot = new ScriptedChat(new ChatReply("The man stands.", "stop"));
        await new SentenceReading(hot).CaptionLineAsync(new byte[] { 1 }, again: true, CancellationToken.None);
        Assert.Equal(0.8, hot.Asks[0].Temperature);

        var empty = new ScriptedChat(new ChatReply(" ", "stop"));
        Assert.Null(await new SentenceReading(empty).CaptionLineAsync(new byte[] { 1 }, again: false, CancellationToken.None));
        Assert.Equal(new[] { 0.6, 0.8 }, empty.Asks.Select(a => a.Temperature));
    }

    private const string BlockedCaption = "The woman in a school uniform kneels on the tiled kitchen floor holding a tray while a man stands behind her.";
    private const string GoodCaption = "The woman in a sailor-collar blouse kneels on the tiled kitchen floor holding a tray while a man stands behind her.";

    /// <summary>JoyCaption도 Qwen과 같다(사용자가 본 "문장을 받지 못했습니다", 2026-12-27): 못 쓰는 낱말로 버린 뒤의 질문에 그 낱말을 짚고(JoyCaption이 배운 "Do NOT" 꼴),
    /// [다시 받기]는 두 번 다 버렸으면 한 번 더(0.8). 그래도 못 쓰면 빈 문장과 그 낱말. 처음 받기는 두 번까지.</summary>
    [Fact]
    public async Task CaptionLine_Blocked_NamesTheWord_AndAsksOnceMoreOnRetry()
    {
        var chat = new ScriptedChat(new ChatReply(BlockedCaption, "stop"), new ChatReply(BlockedCaption, "stop"), new ChatReply(GoodCaption, "stop"));
        Assert.Equal(GoodCaption.TrimEnd('.'), (await new SentenceReading(chat).CaptionLineAsync(new byte[] { 1 }, again: true, CancellationToken.None, FullBefore))?.En);
        Assert.Equal(new[] { 0.8, 1.0, 0.8 }, chat.Asks.Select(a => a.Temperature));
        Assert.DoesNotContain("Do NOT use these words", chat.Asks[0].User);
        Assert.All(chat.Asks.Skip(1), a => Assert.Contains("Do NOT use these words: \"school uniform\".", a.User));

        var stuck = new ScriptedChat(new ChatReply(BlockedCaption, "stop"));
        var blank = await new SentenceReading(stuck).CaptionLineAsync(new byte[] { 1 }, again: true, CancellationToken.None, FullBefore);
        Assert.Equal(new SceneLine(true, "", ""), blank);
        Assert.Equal(new[] { "school uniform" }, blank!.Blocked);
        Assert.Equal(3, stuck.Asks.Count);

        var first = new ScriptedChat(new ChatReply(BlockedCaption, "stop"));
        Assert.Equal(new[] { "school uniform" }, (await new SentenceReading(first).CaptionLineAsync(new byte[] { 1 }, again: false, CancellationToken.None))!.Blocked);
        Assert.Equal(2, first.Asks.Count);
        Assert.Contains("Do NOT use these words: \"school uniform\".", first.Asks[1].User);

        // girl만이면 바꿔 쓰면 되니 짚지 않는다(전처럼 한 번 더 묻고 고친다)
        var girl = new ScriptedChat(new ChatReply("A girl sits.", "stop"));
        await new SentenceReading(girl).CaptionLineAsync(new byte[] { 1 }, again: true, CancellationToken.None, FullBefore);
        Assert.Equal(2, girl.Asks.Count);
        Assert.All(girl.Asks, a => Assert.DoesNotContain("Do NOT use these words", a.User));
    }

    /// <summary>긴 묘사 · 그림 읽기도 버린 뒤의 질문에 그 낱말을 짚는다 — 끝까지 남으면 그 문장이 빠져 묘사가 줄었다(2026-12-27).</summary>
    [Fact]
    public async Task Describe_AndReadPage_NameTheBlockedWordOnTheSecondAsk()
    {
        var describe = new ScriptedChat(new ChatReply("A young woman sits on a bench. A lamp is on.", "stop"), new ChatReply("The woman sits on a bench. A lamp is on.", "stop"));
        Assert.Equal(new CaptionResult("The woman sits on a bench. A lamp is on.", false), await new SentenceReading(describe).DescribeAsync(new byte[] { 1 }, CancellationToken.None));
        Assert.DoesNotContain("Do NOT use these words", describe.Asks[0].User);
        Assert.Contains("Do NOT use these words: \"young\".", describe.Asks[1].User);

        var page = new ScriptedChat(ScriptedChat.Ok(PageJson("A woman in a school uniform kneels.")), ScriptedChat.Ok(PageJson("A woman in a sailor blouse kneels.")));
        Assert.Equal("A woman in a sailor blouse kneels.", (await new SentenceReading(page).ReadPageAsync(new byte[] { 1 }, null, CancellationToken.None))?.Scene);
        Assert.DoesNotContain("could not be used", page.Asks[0].User);
        Assert.Contains("these words: \"school uniform\".", page.Asks[1].User);

        // girl만이면 짚지 않는다
        var girl = new ScriptedChat(ScriptedChat.Ok(PageJson("a nude girl", "벗은 소녀")));
        await new SentenceReading(girl).ReadPageAsync(new byte[] { 1 }, null, CancellationToken.None);
        Assert.All(girl.Asks, a => Assert.DoesNotContain("could not be used", a.User));
    }

    [Fact]
    public async Task CaptionLines_LoadFailAndErrors()
    {
        var pages = new[] { Note("a", ""), Note("b", ""), Note("c", "") };
        var chat = new ScriptedChat((ask, i) => i == 0 ? throw new HttpRequestException("down") : new ChatReply("The woman sits.", "stop"));
        var into = new LineAnswers(pages.Length);
        var done = new List<int>();
        await new SentenceReading(chat).CaptionLinesAsync(pages, (page, _) => Task.FromResult(page.ImageId == "id-a" ? null : new byte[] { 1 }),
            into, new SyncReport(done), CancellationToken.None);
        Assert.Null(into.Lines[0]);
        Assert.True(into.Asked[0]);
        Assert.Null(into.Lines[1]);
        Assert.Equal(1, into.Errors);
        Assert.Equal("The woman sits", into.Lines[2]?.En);
        Assert.Equal(new[] { 1, 2, 3 }, done);
    }

    /// <summary>JoyCaption 질문에 그 그림의 태그(설계 2026-12-26 E): 그림마다 제 것, 없으면 태그 줄이 없다. 긴 묘사도 받은 태그를 싣는다.</summary>
    [Fact]
    public async Task CaptionLines_CarryEachPicturesTags()
    {
        var pages = new[] { Note("a", ""), Note("b", "") };
        var chat = new ScriptedChat(new ChatReply("The woman sits.", "stop"));
        var reader = new SentenceReading(chat) { CaptionTagsOf = id => id == "id-a" ? "sitting, spread legs" : "" };
        await reader.CaptionLinesAsync(pages, (_, _) => Task.FromResult<byte[]?>(new byte[] { 1 }), new LineAnswers(2), null, CancellationToken.None);
        Assert.Contains("match what you see): sitting, spread legs.", chat.Asks[0].User);
        Assert.DoesNotContain("Booru tags", chat.Asks[1].User);

        var describe = new ScriptedChat(new ChatReply("The woman sits on a bed.", "stop"));
        await new SentenceReading(describe).DescribeAsync(new byte[] { 1 }, CancellationToken.None, tags: "sitting");
        Assert.Contains("match what you see): sitting.", describe.Asks[0].User);
    }

    private sealed class SyncReport(List<int> into) : IProgress<int>
    {
        public void Report(int value) => into.Add(value);
    }

    [Fact]
    public async Task Describe_Empty_ReturnsNull()
    {
        var chat = new ScriptedChat(new ChatReply("  ", "stop"));
        Assert.Null(await new SentenceReading(chat).DescribeAsync(new byte[] { 1 }, CancellationToken.None));
        Assert.Equal(2, chat.Asks.Count);

        var young = new ScriptedChat(new ChatReply("A young woman sits.", "stop"));
        Assert.Null(await new SentenceReading(young).DescribeAsync(new byte[] { 1 }, CancellationToken.None));
    }

    [Fact]
    public async Task Line_GetsCardTags_AndLongerLimit()
    {
        var chat = new ScriptedChat(ScriptedChat.Ok("""{"nude_or_sex":true,"line":"a woman kneels","line_ko":"여자"}"""));
        await new SentenceReading(chat) { TagsOf = _ => "one woman, kneeling, office" }.LineAsync("p", Note("1", "s"), CancellationToken.None);
        var ask = Assert.Single(chat.Asks);
        Assert.Contains("Already in the prompt as tags: one woman, kneeling, office.", ask.User);
        Assert.Contains("at most 110 words in total", ask.User);   // 자세히 — 길이마다는 SceneLengthTests
        Assert.Equal(760, ask.MaxTokens);

        var picture = new ScriptedChat(ScriptedChat.Ok("""{"line":"A woman reads","line_ko":"읽는다"}"""));
        await new SentenceReading(picture) { TagsOf = id => id == "id-1" ? "office" : "" }
            .PictureLinesAsync(new[] { Note("1", "scene") }, null, CancellationToken.None);
        var p = Assert.Single(picture.Asks);
        Assert.Contains("Already in the prompt as tags: office.", p.User);
        Assert.Contains("at most 120 words in total", p.User);
        Assert.Equal(880, p.MaxTokens);

        var none = new ScriptedChat(ScriptedChat.Ok("""{"line":"A woman reads","line_ko":"읽는다"}"""));
        await new SentenceReading(none) { TagsOf = _ => " " }.RetryPictureLineAsync(Note("1", "scene"), "old", CancellationToken.None);
        Assert.DoesNotContain("Already in the prompt", Assert.Single(none.Asks).User);
    }

    // 영어 우선(사용자 2026-12-24): 짧은 문장, 주된 행동 · 손, 묘사에 없는 사람은 더하지 않기, 없는 것 · 추측은 말하지 않기 — 어느 길이든(설계 2026-12-27 N)
    [Fact]
    public void ScenePrompts_ShortConcreteSentences_AddNoOne()
    {
        foreach (var (size, sentences, plain) in new[] { (SceneLength.Short, "2 or 3", "Use plain, concrete words."), (SceneLength.Detailed, "4 to 6", "Use plain, concrete words, and ") })
        {
            var line = ReadingPrompts.Line("premise", "", "scene", "office", size: size);
            var picture = ReadingPrompts.Picture("scene", "office", size: size);
            foreach (var ask in new[] { line, picture })
            {
                Assert.Contains(sentences + " short English sentences", ask);
                Assert.Contains("each at most 25 words", ask);
                Assert.Contains("what it touches", ask);
                Assert.Contains("Mention only people, objects and actions that the picture description shows", ask);
                Assert.Contains("Do not say what is absent (not, no, without, nothing) and do not guess (seems, appears, maybe, possibly).", ask);
                Assert.Contains(plain, ask);
                Assert.DoesNotContain("does not wear", ask);
                Assert.DoesNotContain("ONE English sentence", ask);
                Assert.Contains("Do not contradict them", ask);
                Assert.DoesNotContain("must agree with them", ask);
                Assert.DoesNotContain("@", ask);   // 채우지 않은 자리가 없다
            }
            Assert.Contains($"at most {size.Words(story: true)} words in total", line);
            Assert.Contains($"at most {size.Words(story: false)} words in total", picture);
            Assert.Contains("the premise and the tags do not add anyone to this picture", line);
            Assert.Contains($"at most {size.Words(story: true)} words", ReadingPrompts.SceneRequest(story: true, size));
            Assert.Contains(sentences + " short sentences", ReadingPrompts.SceneRequest(story: false, size));
        }

        var premise = ReadingPrompts.Premise("{}");
        Assert.DoesNotContain("does not wear", premise);
        Assert.Contains("max 40 words", premise);   // 전제는 그대로 한 문장 40낱말
    }

    [Fact]
    public async Task Line_ViewpointElsewhere_SaysSo()
    {
        const string NoCamera = "Do not describe the camera angle or framing; it is chosen separately.";
        var chat = new ScriptedChat(ScriptedChat.Ok("""{"nude_or_sex":true,"line":"a woman kneels","line_ko":"여자"}"""));
        await new SentenceReading(chat) { Elsewhere = Elsewhere.Viewpoint }.LineAsync("p", Note("1", "s"), CancellationToken.None);
        var ask = Assert.Single(chat.Asks).User;
        Assert.Contains(NoCamera, ask);
        Assert.DoesNotContain("the camera angle and height", ask);
        Assert.DoesNotContain("where she looks", ask);
        Assert.Contains("her expression,", ask);

        var none = new ScriptedChat(ScriptedChat.Ok("""{"nude_or_sex":true,"line":"a woman kneels","line_ko":"여자"}"""));
        await new SentenceReading(none).LineAsync("p", Note("1", "s"), CancellationToken.None);
        var plain = Assert.Single(none.Asks).User;
        Assert.DoesNotContain(NoCamera, plain);
        Assert.Contains("the camera angle and height", plain);
        Assert.Contains("which way her chest and hips face", plain);   // 자세히: 부위별 자세(짧게는 "and her pose")

        var all = new ScriptedChat(ScriptedChat.Ok("""{"line":"A woman reads","line_ko":"읽는다"}"""));
        await new SentenceReading(all) { Elsewhere = Elsewhere.Expression | Elsewhere.Viewpoint | Elsewhere.Pose | Elsewhere.Position }
            .PictureLinesAsync(new[] { Note("1", "scene") }, null, CancellationToken.None);
        var every = Assert.Single(all.Asks).User;
        Assert.Contains(NoCamera, every);
        Assert.Contains("Do not describe her body pose; it is chosen separately.", every);
        Assert.Contains("Do not name the sex position; it is chosen separately.", every);
        Assert.Contains("Do not describe her facial expression; it is chosen separately.", every);
        Assert.DoesNotContain("their pose", every);
        Assert.DoesNotContain("which way she faces", every);
        Assert.DoesNotContain("the composition", every);
        Assert.DoesNotContain("part by part", every);
        Assert.DoesNotContain("how their body is placed", every);
        Assert.DoesNotContain("her expression,", every);
    }

    // ── 자동 다듬기(설계 2026-12-24): 남은 생김새 · 없는 것을 말하는 말 · 추측 말만 고치게 한다 ──

    private const string Flawed = "A woman kneels on the bed and she is not wearing panties while she seems to smile at the camera";
    private const string Mended = "A woman kneels on the bed in only a shirt, her hips bare, and smiles at the camera";

    private static ChatReply MendedReply => ScriptedChat.Ok($$"""{"line":"{{Mended}}"}""");
    private const string MendedKo = "셔츠만 입고 엉덩이를 드러낸 채 침대에 무릎을 꿇고 카메라를 보며 웃는다";
    private static ChatReply MendedKoReply => ScriptedChat.Ok($$"""{"korean":"{{MendedKo}}"}""");
    private const string KoreanMark = "Translate the text below into natural Korean";

    [Fact]
    public async Task FixLine_NothingToFix_DoesNotAsk()
    {
        var chat = new ScriptedChat(MendedReply);
        Assert.Null(await new SentenceReading(chat).FixLineAsync(Note("1", "scene"), "A woman kneels on the bed and smiles at the camera", story: false, CancellationToken.None));
        Assert.Empty(chat.Asks);
    }

    [Fact]
    public async Task FixLine_NamesTheProblemWords_KeepsTheRest()
    {
        var chat = new ScriptedChat(MendedReply);
        var en = await new SentenceReading(chat).FixLineAsync(Note("1", "A woman with long blonde hair kneels on a bed"), Flawed, story: true, CancellationToken.None);

        Assert.Equal(Mended, en);
        var ask = Assert.Single(chat.Asks);
        Assert.Equal(0.3, ask.Temperature);
        Assert.Null(ask.Jpeg);
        Assert.Contains(Flawed, ask.User);
        Assert.Contains("\"not\"", ask.User);
        Assert.Contains("\"seems\"", ask.User);
        Assert.DoesNotContain("blonde", ask.User);   // 묘사의 생김새는 덜고 준다 — 따라 쓰지 않게
        Assert.Contains("keep everything else as it is", ask.User);
        Assert.Contains("Do not add any person, object or action", ask.User);
        Assert.Contains("at most 110 words in total", ask.User);   // 이어지는 작품의 길이 규칙(자세히)
        Assert.Contains("Keep the text about as long as it is now (about 20 words)", ask.User);
        Assert.DoesNotContain("the woman's looks", ask.User);   // 없는 문제는 말하지 않는다
    }

    // 자율 정책 C(설계 2026-12-25): 사용자가 고른 종류만 앱이 고친다 — 나머지는 문제 표시만 남는다
    [Fact]
    public async Task FixLine_OnlyChosenKinds_AreNamed()
    {
        var chat = new ScriptedChat(MendedReply);
        var en = await new SentenceReading(chat) { Mend = IssueKinds.Vague }.FixLineAsync(Note("1", "scene"), Flawed, story: false, CancellationToken.None);
        Assert.Equal(Mended, en);
        var ask = Assert.Single(chat.Asks);
        Assert.Contains("\"seems\"", ask.User);
        Assert.DoesNotContain("\"not\"", ask.User);
    }

    [Fact]
    public async Task FixLine_ChosenKindAbsent_DoesNotAsk()
    {
        var chat = new ScriptedChat(MendedReply);
        Assert.Null(await new SentenceReading(chat) { Mend = IssueKinds.Inside | IssueKinds.Looks }.FixLineAsync(Note("1", "scene"), Flawed, story: false, CancellationToken.None));
        Assert.Empty(chat.Asks);
    }

    [Fact]
    public async Task FixLines_NoKinds_AsksNothing()
    {
        var chat = new ScriptedChat(MendedReply);
        var lines = new SceneLine?[] { new(true, Flawed, "뜻") };
        var mended = await new SentenceReading(chat) { Mend = IssueKinds.None }.FixLinesAsync(new[] { Note("1", "scene") }, lines, story: false, null, CancellationToken.None);
        Assert.Equal(new SceneLine?[] { null }, mended);
        Assert.Empty(chat.Asks);
        Assert.Equal(0, SentenceReading.ToFix(lines, IssueKinds.None));
        Assert.Equal(1, SentenceReading.ToFix(lines, IssueKinds.Absent));
    }

    [Fact]
    public async Task FixLine_LeftoverLooks_AskedToTakeThemOut()
    {
        const string looks = "The woman's long blonde hair spills over the pillow as she kneels on the bed and smiles at the camera";
        const string mended = "Her hair spills over the pillow as she kneels on the bed and smiles at the camera";
        var chat = new ScriptedChat(ScriptedChat.Ok($$"""{"line":"{{mended}}"}"""));
        Assert.Equal(mended, await new SentenceReading(chat).FixLineAsync(Note("1", "scene"), looks, story: false, CancellationToken.None));
        var ask = Assert.Single(chat.Asks).User;
        Assert.Contains("the woman's looks", ask);
        Assert.Contains("\"long blonde hair\"", ask);
        Assert.Contains("at most 120 words in total", ask);
        Assert.DoesNotContain("what is absent", ask);
    }

    // 받지 않는 답: 그대로 · 처음 낱말 수의 85%보다 짧음 · 문제가 줄지 않음 · 못 읽음 — 더 뜨겁게(0.6) 한 번 더
    [Theory]
    [InlineData(Flawed)]
    [InlineData("A woman kneels on the bed")]
    [InlineData("A woman kneels on the bed and she is not wearing panties while she seems to grin at the camera")]
    [InlineData("not json")]
    public async Task FixLine_UnusableAnswer_TriesWarmer(string first)
    {
        var chat = new ScriptedChat(first == "not json" ? ScriptedChat.Ok(first) : ScriptedChat.Ok($$"""{"line":"{{first}}"}"""), MendedReply);
        Assert.Equal(Mended, await new SentenceReading(chat).FixLineAsync(Note("1", "scene"), Flawed, story: false, CancellationToken.None));
        Assert.Equal(new[] { 0.3, 0.6 }, chat.Asks.Select(a => a.Temperature));
    }

    [Fact]
    public async Task FixLine_NoUsableAnswer_Null()
    {
        var chat = new ScriptedChat(ScriptedChat.Ok($$"""{"line":"{{Flawed}}"}"""));
        Assert.Null(await new SentenceReading(chat).FixLineAsync(Note("1", "scene"), Flawed, story: false, CancellationToken.None));
        Assert.Equal(2, chat.Asks.Count);
    }

    [Fact]
    public async Task FixLine_Truncated_AsksAgainWithMoreRoom()
    {
        var chat = new ScriptedChat(new ChatReply("""{"line":"A woman kneels on""", "length"), MendedReply);
        Assert.Equal(Mended, await new SentenceReading(chat).FixLineAsync(Note("1", "scene"), Flawed, story: false, CancellationToken.None));
        Assert.Equal(chat.Asks[0].MaxTokens * 2, chat.Asks[1].MaxTokens);
    }

    // 여러 줄: 이야기 쪽 · 못 받은 줄 · 빈 줄 · 고칠 것 없는 줄은 묻지 않는다. 오류가 난 줄은 비우고 나머지는 받는다
    [Fact]
    public async Task FixLines_OnlyFlaggedLines_AnErrorLeavesThatOneEmpty()
    {
        var pages = Enumerable.Range(1, 6).Select(i => Note($"{i}", $"scene-{i}")).ToList();
        var lines = new SceneLine?[]
        {
            new(true, Flawed, "뜻"),
            new(false, "", ""),
            null,
            new(true, "", ""),
            new(true, "A woman kneels on the bed and smiles at the camera", "뜻"),
            new(true, Flawed, "뜻"),
        };
        var chat = new AsyncChat((ask, _) => ask.User.Contains(KoreanMark) ? Task.FromResult(MendedKoReply)
            : ask.User.Contains("scene-6") ? throw new HttpRequestException("server error")
            : Task.FromResult(MendedReply));
        var done = new List<int>();
        var mended = await new SentenceReading(chat).FixLinesAsync(pages, lines, story: false, new SyncProgress(done.Add), CancellationToken.None);

        Assert.Equal(new SceneLine?[] { new(true, Mended, MendedKo), null, null, null, null, null }, mended);   // 고친 줄은 고친 영어의 뜻을 새로 받는다
        Assert.Equal(3, chat.Asks.Count);
        Assert.Contains(Mended, chat.Asks.Single(a => a.User.Contains(KoreanMark)).User);
        Assert.Equal(new[] { 1, 2 }, done.Order());
        Assert.Equal(2, SentenceReading.ToFix(lines));   // 부르는 쪽이 진행 막대에 쓸 수
    }

    // 뜻을 못 받으면(한글이 아님 · 오류) 고친 영어는 그대로 받고 뜻만 비운다([뜻 받기]) — 고친 것을 버리지 않는다
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task FixLines_NoMeaning_KeepsTheFixWithEmptyMeaning(bool error)
    {
        var chat = new AsyncChat((ask, _) => !ask.User.Contains(KoreanMark) ? Task.FromResult(MendedReply)
            : error ? throw new HttpRequestException("server error")
            : Task.FromResult(ScriptedChat.Ok("""{"korean":"a woman kneels"}""")));
        var mended = await new SentenceReading(chat).FixLinesAsync(new[] { Note("1", "scene") }, new SceneLine?[] { new(true, Flawed, "처음 뜻") }, story: false, null,
            CancellationToken.None);
        Assert.Equal(new SceneLine(true, Mended, ""), Assert.Single(mended));
    }

    // 그림을 붙여 묻는 단계(문맥이 작다)에서는 하나씩
    [Fact]
    public async Task FixLines_OneAtATime_AsksOneByOne()
    {
        var pages = Enumerable.Range(1, 4).Select(i => Note($"{i}", $"scene-{i}")).ToList();
        var lines = pages.Select(_ => (SceneLine?)new SceneLine(true, Flawed, "")).ToList();
        AsyncChat Slow() => new(async (_, ct) => { await Task.Delay(20, ct); return MendedReply; });
        var one = Slow();
        await new SentenceReading(one).FixLinesAsync(pages, lines, story: false, null, CancellationToken.None, oneAtATime: true);
        var together = Slow();
        await new SentenceReading(together).FixLinesAsync(pages, lines, story: false, null, CancellationToken.None);
        Assert.Equal(1, one.MaxInFlight);
        Assert.True(together.MaxInFlight > 1, $"{together.MaxInFlight}");
    }

    // 서버가 멎으면 연달아 몇 번 뒤에는 묻지 않는다 — 고치지 못한 줄은 처음 문장 그대로
    [Fact]
    public async Task FixLines_ErrorsInARow_StopAsking()
    {
        var pages = Enumerable.Range(1, 30).Select(i => Note($"{i}", $"scene-{i}")).ToList();
        var lines = pages.Select(_ => (SceneLine?)new SceneLine(true, Flawed, "")).ToList();
        var chat = new AsyncChat(async (_, ct) => { await Task.Delay(5, ct); throw new HttpRequestException("refused"); });
        var mended = await new SentenceReading(chat).FixLinesAsync(pages, lines, story: false, null, CancellationToken.None);
        Assert.All(mended, Assert.Null);
        Assert.True(chat.Asks.Count < 10, $"{chat.Asks.Count}번 물음");
    }

    // ── 뜻 받기(설계 2026-12-24 JoyCaption 뜻): 답 길이는 글 길이에 맞춘다 — 긴 장면 설명은 400토큰이면 잘렸다 ──
    [Fact]
    public async Task Korean_LongText_GetsRoomForIt()
    {
        var chat = new ScriptedChat(MendedKoReply);
        var reader = new SentenceReading(chat);
        await reader.KoreanAsync(string.Join(' ', Enumerable.Repeat("word", 300)), CancellationToken.None);
        await reader.KoreanAsync("A woman kneels.", CancellationToken.None);
        await reader.KoreanAsync(string.Join(' ', Enumerable.Repeat("word", 2000)), CancellationToken.None);
        Assert.Equal(new[] { 964, SentenceReading.KoreanTokensMin, SentenceReading.KoreanTokensMax }, chat.Asks.Select(a => a.MaxTokens));
    }

    // 여러 글의 뜻: 넣은 순서로, 빈 글은 묻지 않고, 오류 · 한글이 아닌 답은 그것만 빈 뜻
    [Fact]
    public async Task Meanings_InOrder_ErrorOrEnglishLeavesThatOneEmpty()
    {
        var chat = new AsyncChat((ask, _) => ask.User.Contains("text-2") ? throw new HttpRequestException("server error")
            : ask.User.Contains("text-3") ? Task.FromResult(ScriptedChat.Ok("""{"korean":"a woman"}"""))
            : Task.FromResult(ScriptedChat.Ok($$"""{"korean":"뜻 {{(ask.User.Contains("text-1") ? 1 : 4)}}"}""")));
        var done = new List<int>();
        var log = new List<string>();
        var got = await new SentenceReading(chat) { Log = log.Add }.MeaningsAsync(["text-1", "text-2", "  ", "text-3", "text-4"], new SyncProgress(done.Add), CancellationToken.None);
        Assert.Equal(new[] { "뜻 1", "", "", "", "뜻 4" }, got);
        Assert.Equal(4, chat.Asks.Count);
        Assert.Equal(new[] { 1, 2, 3, 4 }, done.Order());
        Assert.Contains(log, l => l.Contains("HttpRequestException", StringComparison.Ordinal));
    }

    [Fact]
    public async Task Meanings_ErrorsInARow_StopAsking()
    {
        var chat = new AsyncChat(async (_, ct) => { await Task.Delay(5, ct); throw new HttpRequestException("refused"); });
        var got = await new SentenceReading(chat).MeaningsAsync(Enumerable.Range(1, 30).Select(i => $"text-{i}").ToList(), null, CancellationToken.None);
        Assert.All(got, ko => Assert.Equal("", ko));
        Assert.True(chat.Asks.Count < 10, $"{chat.Asks.Count}번 물음");
    }

    [Fact]
    public async Task Meanings_Cancelled_Throws()
    {
        using var cts = new CancellationTokenSource();
        var chat = new AsyncChat(async (_, ct) => { cts.Cancel(); await Task.Delay(Timeout.Infinite, ct); return MendedKoReply; });
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => new SentenceReading(chat).MeaningsAsync(["text"], null, cts.Token));
    }

    // 장면 설명: JoyCaption이 쓰고 뜻이 빈 것만(글 모델이 쓴 것 · 이미 뜻이 있는 것 · 빈 설명은 두고), 같은 읽기는 한 번. 영어는 그대로
    [Fact]
    public async Task MeanScenes_OnlyJoyCaptionScenesWithoutMeaning()
    {
        ImageReading Joy(string scene, string ko = "") => new() { Scene = scene, SceneKo = ko, DescribedBy = ReadMode.CaptionId };
        var shared = Joy("scene-shared");
        var pages = new[]
        {
            new PageNote("a", "a", Joy("scene-a")),
            new PageNote("b", "b", new ImageReading { Scene = "scene-b", DescribedBy = "qwen" }),
            new PageNote("c", "c", Joy("scene-c", "있는 뜻")),
            new PageNote("d", "d", Joy("  ")),
            new PageNote("e", "e", shared),
            new PageNote("f", "f", shared),
        };
        var todo = SentenceReading.UnmeantScenes(pages);
        Assert.Equal(new[] { pages[0].Reading, shared }, todo);

        var chat = new AsyncChat((ask, _) => Task.FromResult(ScriptedChat.Ok($$"""{"korean":"뜻 {{(ask.User.Contains("scene-a") ? "a" : "s")}}"}""")));
        Assert.Equal(2, await new SentenceReading(chat).MeanScenesAsync(todo, null, CancellationToken.None));
        Assert.Equal(("scene-a", "뜻 a"), (pages[0].Reading.Scene, pages[0].Reading.SceneKo));
        Assert.Equal("뜻 s", shared.SceneKo);
        Assert.Equal("", pages[1].Reading.SceneKo);
        Assert.Equal("있는 뜻", pages[2].Reading.SceneKo);
    }

    // JoyCaption만으로 받은 줄: 장면 줄 · 영어 있음 · 뜻 빔만 채운다
    [Fact]
    public async Task MeanLines_FillsOnlyLinesWithoutMeaning()
    {
        var into = new LineAnswers(5);
        into.Answer(0, new SceneLine(true, "line-0", ""));
        into.Answer(1, new SceneLine(true, "line-1", "있는 뜻"));
        into.Answer(2, new SceneLine(false, "", ""));
        into.Answer(3, new SceneLine(true, "", ""));
        Assert.Equal(1, SentenceReading.Unmeant(into.Lines));
        var chat = new ScriptedChat(MendedKoReply);
        var done = new List<int>();
        Assert.Equal(1, await new SentenceReading(chat).MeanLinesAsync(into, new SyncProgress(done.Add), CancellationToken.None));
        Assert.Equal(new SceneLine(true, "line-0", MendedKo), into.Lines[0]);
        Assert.Equal(new SceneLine(true, "line-1", "있는 뜻"), into.Lines[1]);
        Assert.Null(into.Lines[4]);
        Assert.Contains("line-0", Assert.Single(chat.Asks).User);
        Assert.Equal(new[] { 1 }, done);
    }

    [Fact]
    public async Task FixLines_Cancelled_Throws()
    {
        using var cts = new CancellationTokenSource();
        var chat = new AsyncChat(async (_, ct) => { cts.Cancel(); await Task.Delay(Timeout.Infinite, ct); return MendedReply; });
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            new SentenceReading(chat).FixLinesAsync(new[] { Note("1", "scene") }, new SceneLine?[] { new(true, Flawed, "") }, story: false, null, cts.Token));
    }

    // 그림대로 보강(설계 2026-12-25): 켜면 Qwen 질문은 모두 한 통로를 지나 그림 먼저 · 후보 폭 0.8 · 20 — 한꺼번에 묻는 덩어리 요약도
    [Fact]
    public async Task Faithful_QwenAsks_PictureFirstAndNarrowCandidates()
    {
        var chat = new ScriptedChat((ask, _) => ScriptedChat.Ok(
            ask.User.Contains("\"summary\"", StringComparison.Ordinal) ? """{"summary":"part happens"}"""
            : ask.User.Contains("nude_or_sex", StringComparison.Ordinal) ? """{"nude_or_sex":true,"line":"A woman kneels by the bed","line_ko":"여자가 무릎을 꿇는다"}"""
            : ask.User.Contains("\"woman\"", StringComparison.Ordinal) ? """{"woman":"a nurse","story_ko":"요약"}"""
            : PageJson("A woman kneels.")));
        var reader = new SentenceReading(chat) { Faithful = true };
        await reader.ReadPageAsync(new byte[] { 1 }, null, CancellationToken.None);
        await reader.LineAsync("premise", Note("1", "s"), CancellationToken.None);
        var pages = Enumerable.Range(1, 40).Select(i => Note(i.ToString("000"), "s", new string('가', 600))).ToList();
        Assert.True(ReadingNotes.ForFacts(pages, out _).Count > 1);
        Assert.NotNull(await reader.FactsAsync(pages, CancellationToken.None));
        Assert.True(chat.Asks.Count >= 5, $"{chat.Asks.Count}");
        Assert.All(chat.Asks, a => Assert.True(a is { TopP: 0.8, TopK: 20, ImageFirst: true }, a.User[..Math.Min(60, a.User.Length)]));
        Assert.Contains("mention only what you can clearly see", chat.Asks[0].User);
    }

    // JoyCaption 질문은 후보 폭 · 그림 순서를 그대로 두고, 긴 묘사에만 문장을 더한다(JoyCaption만 문장은 그대로)
    [Fact]
    public async Task Faithful_JoyCaptionAsks_KeepOrderAndCandidates()
    {
        var chat = new ScriptedChat(ScriptedChat.Ok("The woman kneels on the bed."));
        var reader = new SentenceReading(chat) { Faithful = true };
        Assert.NotNull(await reader.DescribeAsync(new byte[] { 1 }, CancellationToken.None));
        Assert.NotNull(await reader.CaptionLineAsync(new byte[] { 1 }, again: false, CancellationToken.None));
        Assert.Equal(2, chat.Asks.Count);
        // 보강 값(0.8 · 20)은 싣지 않는다 — JoyCaption은 늘 제 권장값(top_p 0.9)으로 묻는다(설계 2026-12-25)
        Assert.All(chat.Asks, a => Assert.True(a is { Plain: true, TopP: SentenceReading.CaptionTopP, TopK: null, ImageFirst: false }));
        Assert.Equal(ReadingPrompts.Caption(faithful: true), chat.Asks[0].User);
        Assert.Equal(ReadingPrompts.CaptionLine(), chat.Asks[1].User);
    }

    // 끄면(처음 값) 질문은 지금과 같다
    [Fact]
    public async Task NotFaithful_AsksAsBefore()
    {
        var chat = new ScriptedChat(ScriptedChat.Ok(PageJson("A woman kneels.")));
        await new SentenceReading(chat).ReadPageAsync(new byte[] { 1 }, null, CancellationToken.None);
        var ask = Assert.Single(chat.Asks);
        Assert.True(ask is { TopP: null, TopK: null, ImageFirst: false });
        Assert.Equal(ReadingPrompts.Page(null), ask.User);
        var joy = new ScriptedChat(ScriptedChat.Ok("The woman kneels on the bed."));
        await new SentenceReading(joy).DescribeAsync(new byte[] { 1 }, CancellationToken.None);
        Assert.Equal(ReadingPrompts.Caption(), Assert.Single(joy.Asks).User);
    }

    /// <summary>설계 D: 장면 문장 · 다듬기 · JoyCaption 질문에 그 그림의 사람(태거)을 싣는다.</summary>
    [Fact]
    public async Task Prompts_CarryWhoIsInThePicture()
    {
        var alone = PictureCast.Of(TagJudgeTests.Image("p", ("1girl", .9f), ("solo", .9f)));
        var chat = new ScriptedChat(ScriptedChat.Ok("""{"line":"She kneels on the bed.","line_ko":"침대에 무릎을 꿇는다"}"""));
        var reader = new SentenceReading(chat) { CastOf = id => id == "id-1" ? alone : PictureCast.Unknown };
        await reader.RetryPictureLineAsync(Note("1", "scene"), "old", CancellationToken.None);
        Assert.Contains("Only one person is in this picture", chat.Asks[0].User);
        await reader.LineAsync("p", Note("2", "scene"), CancellationToken.None);
        Assert.DoesNotContain("Only one person", chat.Asks[^1].User);

        var caption = new ScriptedChat(ScriptedChat.Ok("A woman kneels on a bed."));
        var joy = new SentenceReading(caption);
        await joy.DescribeAsync(new byte[] { 1 }, CancellationToken.None, alone);
        await joy.CaptionLineAsync(new byte[] { 1 }, again: false, CancellationToken.None, cast: alone);
        Assert.All(caption.Asks, a => Assert.Contains("you must refer to them as the woman", a.User));
    }

    private const string WithMan = "A woman kneels on the bed by the window while a man holds her waist from behind and she grips the white sheets";

    private static ScriptedChat DropChat(params string[] lines) => new((ask, i) =>
        ask.User.Contains("Translate the text below into natural Korean", StringComparison.Ordinal) ? ScriptedChat.Ok("""{"korean":"창가 침대에 무릎을 꿇는다"}""")
        : ScriptedChat.Ok($$"""{"line":"{{lines[Math.Min(i, lines.Length - 1)]}}"}"""));

    /// <summary>설계 D: [남자 빼고 고치기]는 그림 설명과 함께 — 남자만 빼고 나머지 말 · 길이는 지킨다. 남자가 남은 답은 받지 않는다.</summary>
    [Fact]
    public async Task DropMan_TakesTheFirstAnswerWithoutTheMan_AndAsksItsMeaning()
    {
        const string clean = "A woman kneels on the bed by the window, arching her back as she grips the white sheets with both hands";
        var chat = DropChat(WithMan, clean);
        var line = await new SentenceReading(chat).DropManAsync(Note("1", "scene-1: a woman on a bed by a window"), WithMan, story: false, CancellationToken.None);
        Assert.Equal(clean, line?.En);
        Assert.Equal("창가 침대에 무릎을 꿇는다", line?.Ko);
        Assert.Equal(3, chat.Asks.Count);
        Assert.Contains("There is no man in this picture", chat.Asks[0].User);
        Assert.Contains("scene-1: a woman on a bed by a window", chat.Asks[0].User);
        Assert.Contains(WithMan, chat.Asks[0].User);
        Assert.Contains("so the text stays about as long", chat.Asks[0].User);
        Assert.Equal(new[] { 0.3, 0.6 }, chat.Asks.Take(2).Select(a => a.Temperature));
        Assert.Null(chat.Asks[0].Jpeg);
    }

    [Fact]
    public async Task DropMan_ManInEveryAnswer_GivesNothing()
    {
        var chat = DropChat(WithMan, "His hands hold her waist as she kneels on the bed by the window and grips the sheets");
        Assert.Null(await new SentenceReading(chat).DropManAsync(Note("1", "s"), WithMan, story: false, CancellationToken.None));
        Assert.DoesNotContain(chat.Asks, a => a.User.Contains("Translate", StringComparison.Ordinal));
    }

    // he만 남긴 답도 남자가 남은 답이다 — 전에는 man · his · him만 보아 "He holds her waist …"를 남자를 뺀 답으로 받았다(2026-12-28 V).
    [Fact]
    public async Task DropMan_OnlyHeLeft_IsStillAMan()
    {
        var chat = DropChat(WithMan, "She kneels on the bed by the window as he holds her waist from behind and she grips the white sheets");
        Assert.Null(await new SentenceReading(chat).DropManAsync(Note("1", "s"), WithMan, story: false, CancellationToken.None));
    }

    /// <summary>둘 다 많이 짧으면(처음의 0.7 미만) 남자 없는 더 긴 쪽 — 부르는 쪽이 짧아졌다고 알린다.</summary>
    [Fact]
    public async Task DropMan_BothShort_TakesTheLonger()
    {
        var chat = DropChat("A woman kneels on the bed", "A woman kneels on the bed by the window");
        var line = await new SentenceReading(chat).DropManAsync(Note("1", "s"), WithMan, story: true, CancellationToken.None);
        Assert.Equal("A woman kneels on the bed by the window", line?.En);
    }

    [Fact]
    public async Task DropMan_WithThePicture_AttachesIt()
    {
        var jpeg = new byte[] { 7 };
        var chat = DropChat("A woman kneels on the bed by the window, arching her back as she grips the white sheets with both hands");
        await new SentenceReading(chat).DropManAsync(Note("1", "s"), WithMan, story: false, CancellationToken.None, jpeg);
        Assert.Same(jpeg, chat.Asks[0].Jpeg);
        Assert.Contains("The picture itself is attached", chat.Asks[0].User);
        Assert.Contains("say woman, never girl", chat.Asks[0].User);
    }
}
