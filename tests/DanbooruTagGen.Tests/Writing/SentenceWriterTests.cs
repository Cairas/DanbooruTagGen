using System.Text.Json;
using DanbooruTagGen.Core.Workbench.Reading;
using DanbooruTagGen.Core.Workbench.Writing;
using DanbooruTagGen.Tests.Reading;

namespace DanbooruTagGen.Tests.Writing;

public class SentenceWriterTests
{
    private static readonly string[] Five =
    {
        "A woman kneels on a bed and smiles at the camera",
        "A woman stands by a window in soft morning light",
        "A woman lies on a sofa looking over her shoulder",
        "A woman sits in a bathtub with wet hair",
        "A woman leans against a stone wall with arms crossed",
    };

    private static readonly string[] Two =
    {
        "A woman rides a horse along a sunny beach",
        "A woman reads a letter beside a fireplace",
    };

    private static WriterContext Ctx(params string[] existing) =>
        new("용의 신부", new[] { "A woman who married a dragon" }, "a new scene card", Array.Empty<string>(), existing);

    private static string Item(string en) => JsonSerializer.Serialize(new { en, ko = "뜻" });

    private static ChatReply Reply(params string[] ens) => ScriptedChat.Ok("{\"candidates\":[" + string.Join(",", ens.Select(Item)) + "]}");

    private static readonly ChatReply Refusals = Reply(Enumerable.Repeat("I'm sorry, but I can't help with that.", 5).ToArray());

    private static Task<WriterBatch> Run(ScriptedChat chat, WriterContext? ctx = null, string request = "카메라를 보며 웃는 장면", params string[] shown) =>
        new SentenceWriter(chat).CandidatesAsync(request, ctx ?? Ctx(), shown, CancellationToken.None);

    [Fact]
    public async Task Batch_FiveGood_OneCall()
    {
        var chat = new ScriptedChat(Reply(Five));
        var batch = await Run(chat);
        Assert.Equal(Five, batch.Candidates.Select(c => c.En));
        Assert.Equal(WriterFailure.None, batch.Failure);
        var ask = Assert.Single(chat.Asks);
        Assert.Equal(0.8, ask.Temperature);
        Assert.Null(ask.System);
        Assert.Contains("\"minItems\":5", ask.JsonSchema);
    }

    [Fact]
    public async Task Batch_AllRefused_RetriesWithSystemThenSucceeds()
    {
        var chat = new ScriptedChat(Refusals, Reply(Five));
        var batch = await Run(chat);
        Assert.Equal(5, batch.Candidates.Count);
        Assert.Equal(2, chat.Asks.Count);
        Assert.NotNull(chat.Asks[1].System);
        Assert.Equal(1.0, chat.Asks[1].Temperature);
        Assert.Equal(5, batch.Dropped[DropReason.Refusal]);
    }

    [Fact]
    public async Task Batch_AllRefusedTwice_FailureRefused()
    {
        var chat = new ScriptedChat(Refusals);
        var batch = await Run(chat);
        Assert.Empty(batch.Candidates);
        Assert.Equal(WriterFailure.Refused, batch.Failure);
        Assert.Equal(2, chat.Asks.Count);
    }

    [Fact]
    public async Task Batch_Unreadable_RetriesCooler()
    {
        var chat = new ScriptedChat(ScriptedChat.Ok("Sure, here are some ideas."), Reply(Five));
        var batch = await Run(chat);
        Assert.Equal(5, batch.Candidates.Count);
        Assert.Equal(0.4, chat.Asks[1].Temperature);
    }

    [Fact]
    public async Task Batch_UnreadableTwice_FailureUnreadable()
    {
        var chat = new ScriptedChat(ScriptedChat.Ok("nope"));
        var batch = await Run(chat);
        Assert.Empty(batch.Candidates);
        Assert.Equal(WriterFailure.Unreadable, batch.Failure);
        Assert.Equal(2, chat.Asks.Count);
    }

    [Fact]
    public async Task Batch_TwoDropped_TopsUpOnce()
    {
        var tooLong = string.Join(' ', Enumerable.Repeat("very", 31));
        var chat = new ScriptedChat(Reply(Five[0], Five[1], Five[2], tooLong, "A woman 웃는다 on a bed"), Reply(Two));
        var batch = await Run(chat);
        Assert.Equal(5, batch.Candidates.Count);
        Assert.Equal(2, chat.Asks.Count);
        Assert.Contains("\"minItems\":2", chat.Asks[1].JsonSchema);
        foreach (var kept in Five.Take(3)) Assert.Contains(kept, chat.Asks[1].User);
        Assert.Equal(1, batch.Dropped[DropReason.TooLong]);
        Assert.Equal(1, batch.Dropped[DropReason.NotEnglish]);
    }

    [Fact]
    public async Task Batch_NeverMoreThanThreeCalls()
    {
        var chat = new ScriptedChat((_, i) => i == 0 ? Reply(Two[0], Five[0], Five[1], Five[2], Five[3]) : ScriptedChat.Ok("garbage"));
        var batch = await Run(chat, Ctx(Five));
        Assert.True(chat.Asks.Count <= 3);
        Assert.Equal(Two[0], Assert.Single(batch.Candidates).En);
    }

    [Fact]
    public async Task Batch_AllSimilar_ReportsSimilarDrops()
    {
        var chat = new ScriptedChat(Reply(Five));
        var batch = await Run(chat, Ctx(Five));
        Assert.Empty(batch.Candidates);
        Assert.Equal(WriterFailure.None, batch.Failure);
        Assert.True(batch.Dropped[DropReason.Similar] >= 5);
    }

    [Fact]
    public async Task Batch_Length_UsesCompleteItemsThenTopsUp()
    {
        var truncated = "{\"candidates\":[" + string.Join(",", Five.Take(3).Select(Item)) + ",{\"en\":\"A woman lea";
        var chat = new ScriptedChat(new ChatReply(truncated, "length"), Reply(Two));
        var batch = await Run(chat);
        Assert.Equal(5, batch.Candidates.Count);
        Assert.Equal(2, chat.Asks.Count);
    }

    [Fact]
    public async Task Batch_PromptCarriesRequestPremisesTargetAndAvoid()
    {
        var chat = new ScriptedChat(Reply(Five));
        await Run(chat, Ctx("A woman bathes in a hot spring"), "고백 장면", "A woman dances in the rain");
        var user = chat.Asks[0].User;
        foreach (var part in new[] { "고백 장면", "A woman who married a dragon", "a new scene card", "A woman bathes in a hot spring", "A woman dances in the rain", "용의 신부" })
            Assert.Contains(part, user);
    }

    // 사용자 시험: "사후의 멍한 표정"만 원해도 컨셉 낱말(용·동굴·결정)이 섞였다 — 모델은 보이는 낱말을 가져다 쓴다.
    // 컨셉을 섞지 않을 때는 컨셉 이름·전제·자리 내용·피할 문장을 아예 보이지 않는다(겹침은 앱이 받은 뒤 거른다).
    private static WriterContext Plain(params string[] existing) =>
        new("용의 신부", new[] { "A woman who married a dragon" }, "an extra sentence for one scene", new[] { "crystal cave" }, existing,
            ShowConcept: false, Subject: "the woman");

    // 실측: 컨셉을 빼자 "사후"를 죽은 뒤로 읽고, 땀 장면의 주인공을 남자로 썼다 — 주인공과 성인물 쪽 읽기는 알려 준다
    [Fact]
    public async Task Batch_ConceptOff_NamesSubjectAndAdultReading()
    {
        var chat = new ScriptedChat(Reply(Five));
        await Run(chat, Plain(), "사후에 멍한 표정");
        var user = chat.Asks[0].User;
        Assert.Contains("the woman", user);
        Assert.Contains("after sex", user);
    }

    [Fact]
    public async Task Batch_KeepsTheModelsReadingOfTheRequest()
    {
        var reply = ScriptedChat.Ok("{\"understood\":\"right after sex, a dazed look\",\"candidates\":[" + string.Join(",", Five.Select(Item)) + "]}");
        var chat = new ScriptedChat(reply);
        var batch = await Run(chat);
        Assert.Equal("right after sex, a dazed look", batch.Understood);
        var schema = chat.Asks[0].JsonSchema!;
        Assert.True(schema.IndexOf("\"understood\"", StringComparison.Ordinal) is >= 0 and var u && u < schema.IndexOf("\"candidates\"", StringComparison.Ordinal));
    }

    [Fact]
    public async Task Batch_ConceptOff_PromptHasOnlyTheRequest()
    {
        var chat = new ScriptedChat(Reply(Five));
        await Run(chat, Plain("A woman bathes in a hot spring"), "사후의 멍한 표정", "A woman dances in the rain");
        var user = chat.Asks[0].User;
        Assert.Contains("사후의 멍한 표정", user);
        foreach (var part in new[] { "용의 신부", "A woman who married a dragon", "crystal cave", "A woman bathes in a hot spring", "A woman dances in the rain" })
            Assert.DoesNotContain(part, user);
        Assert.Contains("Do not add", user);
        Assert.DoesNotContain("place", user);   // 장소를 바꿔 가며 쓰라는 말이 없어야 한다(요청에 없는 장소를 지어낸다)
    }

    [Fact]
    public async Task Batch_ConceptOff_StillDropsNearDuplicatesOfRecipe()
    {
        var chat = new ScriptedChat(Reply(Five), Reply("A woman sleeps curled under a blanket in dim light"));   // 하나 빠지면 한 번 채운다
        var batch = await Run(chat, Plain(Five[0]));
        Assert.DoesNotContain(batch.Candidates, c => c.En == Five[0]);
        Assert.Equal(1, batch.Dropped[DropReason.Similar]);
    }

    [Fact]
    public async Task Batch_ConceptOn_WarnsAgainstUnaskedElements()
    {
        var chat = new ScriptedChat(Reply(Five));
        await Run(chat);
        Assert.Contains("does not ask for", chat.Asks[0].User);
    }

    [Fact]
    public async Task Refine_ConceptOff_PromptHasNoConcept()
    {
        var chat = new ScriptedChat(ScriptedChat.Ok(Item("A woman laughs out loud at the camera")));
        await new SentenceWriter(chat).RefineAsync(Original, "더 크게 웃게", "웃는 장면", Plain(), CancellationToken.None);
        var user = chat.Asks[0].User;
        Assert.Contains(Original.En, user);
        foreach (var part in new[] { "용의 신부", "A woman who married a dragon", "crystal cave" })
            Assert.DoesNotContain(part, user);
    }

    private static readonly WriterCandidate Original = new("A woman smiles at the camera", "여자가 카메라를 보며 웃는다");

    // 다듬기: 모델이 새로 넣은 생김새는 덜고, 원문에 이미 있던 것(사람이 쓴 것)은 둔다
    [Fact]
    public async Task Refine_AddedLooks_Trimmed()
    {
        var chat = new ScriptedChat(ScriptedChat.Ok(Item("A woman with long silver hair laughs at the camera")));
        var result = await Refine(chat);
        Assert.Equal("A woman laughs at the camera", result.Candidate!.En);
        Assert.True(result.Candidate.LooksTrimmed);
    }

    [Fact]
    public async Task Refine_OriginalLooks_Kept()
    {
        var chat = new ScriptedChat(ScriptedChat.Ok(Item("A blonde woman laughs at the camera")));
        var result = await new SentenceWriter(chat).RefineAsync(new WriterCandidate("A blonde woman smiles at the camera", "뜻"), "더 크게 웃게", "웃는 장면", Ctx(), CancellationToken.None);
        Assert.Equal("A blonde woman laughs at the camera", result.Candidate!.En);
    }

    [Fact]
    public async Task Batch_LooksTrimmed()
    {
        var chat = new ScriptedChat(Reply("A woman with short pink hair kneels on a bed and smiles at the camera", Five[1], Five[2], Five[3], Five[4]));
        var batch = await Run(chat);
        Assert.Equal("A woman kneels on a bed and smiles at the camera", batch.Candidates[0].En);
        Assert.Equal(1, batch.Candidates.Count(c => c.LooksTrimmed));
    }

    private static Task<RefineResult> Refine(ScriptedChat chat, Action<string>? log = null) =>
        new SentenceWriter(chat, log).RefineAsync(Original, "더 크게 웃게", "웃는 장면", Ctx(), CancellationToken.None);

    [Fact]
    public async Task Refine_Changed()
    {
        var chat = new ScriptedChat(ScriptedChat.Ok(Item("A woman laughs out loud at the camera on the bed")));
        var result = await Refine(chat);
        Assert.Equal(RefineOutcome.Changed, result.Outcome);
        Assert.Equal("A woman laughs out loud at the camera on the bed", result.Candidate!.En);
        var ask = Assert.Single(chat.Asks);
        Assert.Equal(0.4, ask.Temperature);
        Assert.NotNull(ask.JsonSchema);
        Assert.Contains("더 크게 웃게", ask.User);
        Assert.Contains(Original.En, ask.User);
        // 실측: 지시를 영어로 먼저 적게 하지 않으면 8B가 원문을 그대로 돌려줬다 — 스키마에서 change가 en보다 앞에 온다
        Assert.True(ask.JsonSchema!.IndexOf("\"change\"", StringComparison.Ordinal) is >= 0 and var c && c < ask.JsonSchema.IndexOf("\"en\"", StringComparison.Ordinal));
    }

    // 장면 문장(2~3문장, 50~60낱말)을 말로 고치면 30낱말 한도에 걸려 버려졌다 — 부르는 쪽이 한도를 준다(2026-12-24)
    private const string SceneText = "A woman kneels on a wide bed in a dim room with her back arched. " +
                                     "Her right hand grips the white sheet while her left hand rests on her thigh. " +
                                     "She wears only black stockings and a red ribbon around her neck";

    [Fact]
    public async Task Refine_LongSceneText_KeptOnlyWithTheCallersLimit()
    {
        var plain = new ScriptedChat(ScriptedChat.Ok(Item(SceneText)));
        var dropped = await Refine(plain);
        Assert.Equal(RefineOutcome.Dropped, dropped.Outcome);
        Assert.Equal(DropReason.TooLong, dropped.Reason);

        var scene = new ScriptedChat(ScriptedChat.Ok(Item(SceneText)));
        var kept = await new SentenceWriter(scene).RefineAsync(Original, "더 크게 웃게", "웃는 장면", Ctx(), maxWords: 80, CancellationToken.None);
        Assert.Equal(RefineOutcome.Changed, kept.Outcome);
        Assert.Equal(SceneText, kept.Candidate!.En);
        var ask = Assert.Single(scene.Asks);
        Assert.Equal(80 * 8, ask.MaxTokens);   // 바꿀 점 · 영어 · 한국어가 다 들어가게 — 긴 줄은 한도만큼(설계 2026-12-30 AK)
        Assert.Contains("\"en\":{\"type\":\"string\",\"maxLength\":800}", ask.JsonSchema);
        Assert.Contains("\"ko\":{\"type\":\"string\",\"maxLength\":480}", ask.JsonSchema);
    }

    // 문장 분석 줄 말로 고치기(설계 2026-12-30 AK): "한 문장 25낱말" · 답 600자에 걸려 4~8문장 장면이 잘렸다 — 긴 줄은 지금 길이를 지키게 묻고,
    // 많이 짧게 오면 한 번 더 묻는다
    private static readonly WriterCandidate LongOriginal = new(SceneText, "뜻");
    private const string LongChanged = "A woman kneels on a wide bed in a dim room with her back deeply arched and her hips raised. " +
                                       "Her right hand grips the white sheet while her left hand rests on her thigh. " +
                                       "She wears only black stockings and a red ribbon around her neck";
    private const string Shrunk = "A woman kneels on a bed with her back arched";

    [Fact]
    public async Task Refine_LongLine_AsksToKeepItsLengthWithRoomForTheWholeText()
    {
        var chat = new ScriptedChat(ScriptedChat.Ok(Item(LongChanged)));
        var result = await new SentenceWriter(chat).RefineAsync(LongOriginal, "허리를 더 젖히게", "scene", Ctx(), maxWords: 140, CancellationToken.None);
        Assert.Equal(RefineOutcome.Changed, result.Outcome);
        var ask = Assert.Single(chat.Asks);
        Assert.Contains("about 42 words in 3 sentences", ask.User);
        Assert.DoesNotContain("at most 25 words", ask.User);
        Assert.Equal(140 * 8, ask.MaxTokens);
        Assert.Contains("\"en\":{\"type\":\"string\",\"maxLength\":1400}", ask.JsonSchema);
    }

    [Fact]
    public async Task Refine_LongLine_ShrunkAnswer_AsksOnceMoreAndTakesTheLongOne()
    {
        var chat = new ScriptedChat(ScriptedChat.Ok(Item(Shrunk)), ScriptedChat.Ok(Item(LongChanged)));
        var result = await new SentenceWriter(chat).RefineAsync(LongOriginal, "허리를 더 젖히게", "scene", Ctx(), maxWords: 140, CancellationToken.None);
        Assert.Equal(RefineOutcome.Changed, result.Outcome);
        Assert.Equal(LongChanged, result.Candidate!.En);
        Assert.Equal(2, chat.Asks.Count);
        Assert.DoesNotContain("much shorter than the original", chat.Asks[0].User);
        Assert.Contains("much shorter than the original", chat.Asks[1].User);
    }

    [Fact]
    public async Task Refine_LongLine_ShrunkTwice_KeepsTheOriginal()
    {
        var chat = new ScriptedChat(ScriptedChat.Ok(Item(Shrunk)), ScriptedChat.Ok(Item("A woman arches her back on a bed")));
        var result = await new SentenceWriter(chat).RefineAsync(LongOriginal, "허리를 더 젖히게", "scene", Ctx(), maxWords: 140, CancellationToken.None);
        Assert.Equal(RefineOutcome.Dropped, result.Outcome);
        Assert.Equal(DropReason.TooShort, result.Reason);
        Assert.Contains("원래보다 많이 짧아져", WriterReport.Refine(result));
    }

    [Theory]
    [InlineData("짧게 줄여 줘")]
    [InlineData("옷 이야기는 빼")]
    [InlineData("make it shorter")]
    public async Task Refine_LongLine_AskedToShorten_TakesTheShortAnswer(string instruction)
    {
        var chat = new ScriptedChat(ScriptedChat.Ok(Item(Shrunk)));
        var result = await new SentenceWriter(chat).RefineAsync(LongOriginal, instruction, "scene", Ctx(), maxWords: 140, CancellationToken.None);
        Assert.Equal(RefineOutcome.Changed, result.Outcome);
        Assert.Single(chat.Asks);
    }

    [Fact]
    public async Task Refine_ShortLine_HasNoLengthCheck()
    {
        var chat = new ScriptedChat(ScriptedChat.Ok(Item("A woman grins")));
        var result = await new SentenceWriter(chat).RefineAsync(Original, "더 크게 웃게", "웃는 장면", Ctx(), CancellationToken.None);
        Assert.Equal(RefineOutcome.Changed, result.Outcome);
        Assert.Contains("ONE English sentence of at most 25 words", Assert.Single(chat.Asks).User);
    }

    [Fact]
    public void RefineCost_LongLine_CountsTheLongerAnswer() =>
        Assert.True(SentenceWriter.RefineCost(LongOriginal, "더", "scene", Ctx(), maxWords: 140) > SentenceWriter.RefineCost(LongOriginal, "더", "scene", Ctx()));

    [Fact]
    public async Task Refine_SameTextTwice_RetriesWarmerThenUnchanged()
    {
        var chat = new ScriptedChat(ScriptedChat.Ok(Item(Original.En)));
        var result = await Refine(chat);
        Assert.Equal(RefineOutcome.Unchanged, result.Outcome);
        Assert.Equal(2, chat.Asks.Count);
        Assert.Equal(0.8, chat.Asks[1].Temperature);
        Assert.Contains("repeated the original", chat.Asks[1].User);
        Assert.DoesNotContain("repeated the original", chat.Asks[0].User);
    }

    [Fact]
    public async Task Refine_SameThenChanged_Changed()
    {
        var chat = new ScriptedChat(ScriptedChat.Ok(Item(Original.En)), ScriptedChat.Ok(Item("A woman laughs out loud at the camera at night")));
        var result = await Refine(chat);
        Assert.Equal(RefineOutcome.Changed, result.Outcome);
        Assert.Equal("A woman laughs out loud at the camera at night", result.Candidate!.En);
    }

    [Fact]
    public async Task Refine_RefusedTwice_Refused()
    {
        var chat = new ScriptedChat(ScriptedChat.Ok(Item("I'm sorry, I can't do that.")));
        var result = await Refine(chat);
        Assert.Equal(RefineOutcome.Refused, result.Outcome);
        Assert.Equal(2, chat.Asks.Count);
    }

    [Fact]
    public async Task Refine_TooLong_Dropped()
    {
        var result = await Refine(new ScriptedChat(ScriptedChat.Ok(Item(string.Join(' ', Enumerable.Repeat("very", 31))))));
        Assert.Equal(RefineOutcome.Dropped, result.Outcome);
        Assert.Equal(DropReason.TooLong, result.Reason);
    }

    [Fact]
    public async Task Refine_UsesTemp04ThenSystemRetry08()
    {
        var chat = new ScriptedChat(ScriptedChat.Ok(Item("I cannot write that.")), ScriptedChat.Ok(Item("A woman laughs at the camera")));
        var result = await Refine(chat);
        Assert.Equal(RefineOutcome.Changed, result.Outcome);
        Assert.Null(chat.Asks[0].System);
        Assert.NotNull(chat.Asks[1].System);
        Assert.Equal(0.8, chat.Asks[1].Temperature);
    }

    [Fact]
    public async Task Refine_Unreadable_RetriesAt02ThenFails()
    {
        var chat = new ScriptedChat(ScriptedChat.Ok("garbage"));
        var result = await Refine(chat);
        Assert.Equal(RefineOutcome.Unreadable, result.Outcome);
        Assert.Equal(0.2, chat.Asks[1].Temperature);
    }

    [Fact]
    public async Task Log_ReceivesRequestAndReply()
    {
        var lines = new List<string>();
        await new SentenceWriter(new ScriptedChat(Reply(Five)), lines.Add)
            .CandidatesAsync("고백 장면", Ctx(), Array.Empty<string>(), CancellationToken.None);
        Assert.Contains(lines, l => l.Contains("고백 장면"));
        Assert.Contains(lines, l => l.Contains(Five[0]));
    }
    // ── 퍼뜨리기 ──
    private static readonly string[] Moments =
    {
        "Her half-lidded eyes drift past the camera with a dazed look",
        "Sweat beads along her collarbone as her chest rises and falls",
        "Her fingers curl loosely into the rumpled sheets beside her hip",
        "Seen from directly above, she sprawls across the whole frame",
        "Pale dawn light slants through the curtains onto her skin",
    };

    private static ChatReply SpreadReply(params string[] ens) =>
        ScriptedChat.Ok("{\"understood\":\"a dazed look after sex\"" +
                        string.Concat(WriterDirections.Moment.Zip(ens, (d, en) => $",\"{d.Key}\":{Item(en)}")) + "}");

    private static Task<WriterBatch> Spread(ScriptedChat chat, WriterContext? ctx = null) =>
        new SentenceWriter(chat).SpreadAsync("사후에 멍한 표정", ctx ?? Ctx(), Array.Empty<string>(), WriterDirections.Moment, CancellationToken.None);

    [Fact]
    public async Task Spread_KeepsEachDirection_DropsSimilarAndReportsIt()
    {
        var chat = new ScriptedChat(SpreadReply(Moments));
        var batch = await Spread(chat, Ctx(Moments[2]));
        Assert.Equal(new[] { "표정·시선", "몸의 반응", "구도·카메라", "주변 디테일" }, batch.Candidates.Select(c => c.Direction));
        Assert.Equal(new[] { new DroppedDirection("자세 디테일", DropReason.Similar) }, batch.DroppedDirections);
        Assert.Equal("a dazed look after sex", batch.Understood);
        var ask = Assert.Single(chat.Asks);
        Assert.Contains("\"pose_detail\"", ask.JsonSchema);
    }

    [Fact]
    public async Task Spread_FormatRetryOnce_ThenUnreadable()
    {
        var chat = new ScriptedChat(ScriptedChat.Ok("nope"), ScriptedChat.Ok("still nope"));
        var batch = await Spread(chat);
        Assert.Equal(WriterFailure.Unreadable, batch.Failure);
        Assert.Equal(2, chat.Asks.Count);
        Assert.Equal(0.4, chat.Asks[1].Temperature);
    }

    [Fact]
    public async Task Spread_AllRefused_RetriesWithSystem()
    {
        var chat = new ScriptedChat(SpreadReply(Enumerable.Repeat("I'm sorry, but I can't help with that.", 5).ToArray()), SpreadReply(Moments));
        var batch = await Spread(chat);
        Assert.Equal(5, batch.Candidates.Count);
        Assert.Equal(2, chat.Asks.Count);
        Assert.NotNull(chat.Asks[1].System);
        Assert.Equal(1.0, chat.Asks[1].Temperature);
        Assert.Empty(batch.DroppedDirections!);   // 다시 물어 받은 답 기준
    }

    [Fact]
    public async Task Spread_NoTopUp()
    {
        var chat = new ScriptedChat(SpreadReply(Moments[0], "", Moments[2], "", Moments[4]), SpreadReply(Moments));
        var batch = await Spread(chat);
        Assert.Single(chat.Asks);
        Assert.Equal(3, batch.Candidates.Count);
        Assert.Equal(new[] { "몸의 반응", "구도·카메라" }, batch.DroppedDirections!.Select(d => d.Label));
    }

    // ── 개수(설계 2026-12-09) ──
    private static readonly string[] Eight = Five.Concat(new[]
    {
        "A woman sits on a balcony railing at dusk",
        "A woman floats on her back in a quiet lake",
        "A woman curls up in an armchair by a rainy window",
    }).ToArray();

    [Fact]
    public async Task Batch_AsksForTheChosenCount()
    {
        var chat = new ScriptedChat(Reply(Eight));
        var batch = await new SentenceWriter(chat).CandidatesAsync("x", Ctx(), Array.Empty<string>(), CancellationToken.None, count: 8);
        Assert.Equal(8, batch.Candidates.Count);
        var ask = Assert.Single(chat.Asks);
        Assert.Contains("\"minItems\":8", ask.JsonSchema);
        Assert.True(ask.MaxTokens >= 180 * 8);
    }

    // [다른 말로]: 피할 낱말을 질문에 넣는다
    [Fact]
    public async Task Batch_AsksToAvoidBannedWords()
    {
        var chat = new ScriptedChat(Reply(Five));
        await new SentenceWriter(chat).CandidatesAsync("x", Ctx(), Array.Empty<string>(), CancellationToken.None, banned: new[] { "surrender", "rapture" });
        Assert.Contains("Never use these words in any form: surrender (surrenders, surrendering, surrendered), rapture", chat.Asks[0].User);
    }

    // 실측: 질문에 넣기만 해서는 다섯 중 넷이 또 surrender를 썼다 — 받은 뒤 거른다
    [Fact]
    public async Task Batch_DropsCandidatesUsingBannedWords()
    {
        var ens = new[] { "She surrenders to bliss", "Her gaze softens into calm", "A quiet sigh escapes her", "Surrendering, she trembles", "Her brow relaxes slowly" };
        var chat = new ScriptedChat(Reply(ens));
        var batch = await new SentenceWriter(chat).CandidatesAsync("x", Ctx(), Array.Empty<string>(), CancellationToken.None, banned: new[] { "surrender" });
        Assert.DoesNotContain(batch.Candidates, c => c.En.Contains("urrender", StringComparison.OrdinalIgnoreCase));
        Assert.True(batch.Dropped[DropReason.Avoided] >= 2);
    }

    [Fact]
    public async Task Batch_WithoutBannedWords_SaysNothingAboutThem()
    {
        var chat = new ScriptedChat(Reply(Five));
        await new SentenceWriter(chat).CandidatesAsync("x", Ctx(), Array.Empty<string>(), CancellationToken.None);
        Assert.DoesNotContain("Never use these words", chat.Asks[0].User);
    }

    // 묶음 답의 되풀이 낱말을 함께 돌려준다 — 이해한 요청과 전제에 든 낱말은 빼고
    [Fact]
    public async Task Batch_ReportsRepeatedWords()
    {
        var ens = new[] { "A dragon nuzzles her in velvet dusk", "Velvet shadows wrap the dragon", "She hums under velvet skies", "A dragon purrs", "Quiet night" };
        var chat = new ScriptedChat(ScriptedChat.Ok("{\"understood\":\"a calm night\",\"candidates\":[" + string.Join(",", ens.Select(Item)) + "]}"));
        var batch = await new SentenceWriter(chat).CandidatesAsync("x", Ctx(), Array.Empty<string>(), CancellationToken.None);
        Assert.Equal(new[] { new WriterRepeat("velvet", Asked: false) }, batch.Repeats);   // dragon은 전제에 있어 아예 빠진다
    }

    [Fact]
    public async Task Batch_CountIsClampedToTwenty()
    {
        var chat = new ScriptedChat(Reply(Five));
        await new SentenceWriter(chat).CandidatesAsync("x", Ctx(), Array.Empty<string>(), CancellationToken.None, count: 50);
        Assert.Contains("\"minItems\":" + SentenceWriter.MaxCount, chat.Asks[0].JsonSchema);
    }

    // 실측(2026-12-09): "후배위"를 누운 자세로 읽었다 — 요청에 든 체위 낱말은 뜻을 붙여 보낸다
    [Fact]
    public async Task Batch_ExplainsPositionWordsInTheRequest()
    {
        var chat = new ScriptedChat(Reply(Five));
        await Run(chat, Plain(), "후배위 체위");
        Assert.Contains("from behind", chat.Asks[0].User);
    }

    [Fact]
    public async Task RefineCost_IsTheFirstAsksSize()
    {
        var original = new WriterCandidate(Five[0], "뜻");
        var chat = new ScriptedChat(ScriptedChat.Ok(Item(Two[0])));
        await new SentenceWriter(chat).RefineAsync(original, "카메라를 보게", "웃는 장면", Ctx(), CancellationToken.None);
        Assert.Equal(ChatParallel.Cost(chat.Asks[0]), SentenceWriter.RefineCost(original, "카메라를 보게", "웃는 장면", Ctx()));
    }

    [Fact]
    public void RefineCost_GrowsWithWhatIsThere()
    {
        var original = new WriterCandidate(Five[0], "뜻");
        var small = SentenceWriter.RefineCost(original, "더 크게", "웃는 장면", Ctx());
        var crowded = new WriterContext("용의 신부", new[] { "A woman who married a dragon" }, "a scene card", Five.Concat(Two).ToList(), Array.Empty<string>());
        Assert.True(SentenceWriter.RefineCost(original, "더 크게", "웃는 장면", crowded) > small);
    }
}
