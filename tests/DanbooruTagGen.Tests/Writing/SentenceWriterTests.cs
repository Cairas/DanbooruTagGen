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

    private static readonly WriterCandidate Original = new("A woman smiles at the camera", "여자가 카메라를 보며 웃는다");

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
}
