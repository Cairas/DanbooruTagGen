using DanbooruTagGen.Core.Models;
using DanbooruTagGen.Core.Workbench;
using DanbooruTagGen.Core.Workbench.Reading;
using DanbooruTagGen.Tests.Reading;

namespace DanbooruTagGen.Tests;

public class CoherenceCheckTests
{
    private const string Premise = "An adult woman offered herself as the bride of a giant dragon";
    private const string Altar = "The woman lies on her back on the stone altar";
    private const string Cave = "The woman kneels in a dark cave";
    private const string Behind = "The woman bends forward as the dragon takes her from behind";

    private static Recipe Build()
    {
        var recipe = new Recipe { Name = "시험" };
        var fixedSlot = new FixedSlot { Label = "고정" };
        fixedSlot.Tags.Add($"({Premise}:1.3)");
        fixedSlot.Tags.Add("1woman");
        fixedSlot.Tags.Add("masterpiece");
        recipe.Slots.Add(fixedSlot);

        var bundle = new AlternativeSlot { Label = "장면" };
        var altar = new AlternativeGroup { Label = "제단", Weight = 1 };
        altar.Tags.Add($"({Altar}:1.7)");
        altar.Tags.Add("lying");
        var cave = new AlternativeGroup { Label = "동굴", Weight = 1 };
        cave.Tags.Add($"({Cave}:1.7)");
        bundle.Groups.Add(altar);
        bundle.Groups.Add(cave);
        recipe.Slots.Add(bundle);

        var axis = new RandomPoolSlot { Label = "체위", MinCount = 1, MaxCount = 1, ChancePercent = 100 };
        axis.Tags.Add($"({Behind}:1.3)");
        axis.Tags.Add("2::doggystyle");
        recipe.Slots.Add(axis);
        return recipe;
    }

    private static IReadOnlyList<SampledLine> Sample(int max = CoherenceCheck.MaxLines) =>
        CoherenceCheck.Sample(Build(), new Dictionary<string, Pool>(), new GenerationOptions { Seed = 7 }, null, null, max);

    // 조각은 출처를 이름으로 갖고, 글에는 가중치 문법이 없다. 고정 칸은 문장만(태그는 모순 규칙이 본다).
    [Fact]
    public void Sample_PartsNameTheirSourcesWithoutWeights()
    {
        var lines = Sample();
        Assert.NotEmpty(lines);
        var parts = lines.SelectMany(l => l.Parts).ToList();
        Assert.Contains(parts, p => p.Where == "고정" && p.Text == Premise);
        Assert.Contains(parts, p => p.Where == "장면 › 제단" && p.Text == $"{Altar}; lying");
        Assert.Contains(parts, p => p.Where == "체위 축" && p.Text == Behind);
        Assert.Contains(parts, p => p.Where == "체위 축" && p.Text == "doggystyle");
        Assert.DoesNotContain(parts, p => p.Text.Contains("1woman") || p.Text.Contains("masterpiece") || p.Text.Contains(':'));
    }

    // 조각은 레시피 안 자리(슬롯 · 카드)도 갖는다 — 결과에서 그 카드나 축 줄로 갈 수 있게
    [Fact]
    public void Sample_PartsKnowTheirSlotAndCard()
    {
        var parts = Sample().SelectMany(l => l.Parts).Distinct().ToList();
        Assert.Contains(parts, p => p.Where == "고정" && p.Slot == 0 && p.Card == -1);
        Assert.Contains(parts, p => p.Where == "장면 › 제단" && p.Slot == 1 && p.Card == 0);
        Assert.Contains(parts, p => p.Where == "장면 › 동굴" && p.Slot == 1 && p.Card == 1);
        Assert.Contains(parts, p => p.Where == "체위 축" && p.Slot == 2 && p.Card == -1);
    }

    // 2장 × 2후보 = 4조합. 다 보면 4줄이 모두 다르고, 두 줄만 고르면 카드도 축 후보도 겹치지 않는 둘(안 본 짝이 가장 많은 줄부터).
    [Fact]
    public void Sample_PrefersLinesWithUnseenPairs()
    {
        var all = Sample();
        Assert.Equal(4, all.Count);
        Assert.Equal(4, all.Select(Key).Distinct().Count());

        var two = Sample(max: 2);
        Assert.Equal(2, two.Count);
        Assert.Empty(two[0].Parts.Where(p => p.Where != "고정").Select(p => p.Text)
            .Intersect(two[1].Parts.Where(p => p.Where != "고정").Select(p => p.Text)));
    }

    // 뽑힌 순서가 겹치는 줄부터여도, 둘만 고르면 겹치지 않는 둘
    [Fact]
    public void Choose_TakesUnseenPairsFirst()
    {
        var drawn = new[] { Line("제단", Behind), Line("제단", "doggystyle"), Line("동굴", Behind), Line("동굴", "doggystyle") };
        var two = CoherenceCheck.Choose(drawn, 2);
        Assert.Equal(new[] { drawn[0], drawn[3] }, two);
        Assert.Equal(4, CoherenceCheck.Choose(drawn, 10).Count);
    }

    // 이미 본 짝만 가진 줄(축이 안 나온 줄)은 고르지 않는다
    [Fact]
    public void Choose_SkipsLinesWithNothingNew()
    {
        var bare = new SampledLine(new[] { new LinePart("고정", Premise), new LinePart("장면 › 제단", Altar) });
        var full = Line("제단", Behind);
        Assert.Equal(new[] { full }, CoherenceCheck.Choose(new[] { full, bare }, 10));
    }

    private static string Key(SampledLine line) => string.Join(" | ", line.Parts.Select(p => p.Where + "=" + p.Text));

    private static SampledLine Line(string card, string axis) =>
        new(new[] { new LinePart("고정", Premise), new LinePart("장면 › " + card, card == "제단" ? Altar : Cave), new LinePart("체위 축", axis) });

    [Fact]
    public void Prompt_ShowsFixedPartsOnceAndLettersPerLine()
    {
        var prompt = CoherenceCheck.Prompt(new[] { Line("제단", Behind), Line("동굴", Behind) });
        Assert.Equal(1, Count(prompt, Premise));
        Assert.Contains("[P1] " + Premise, prompt);
        Assert.Contains("Prompt 1:", prompt);
        Assert.Contains("Prompt 2:", prompt);
        Assert.Contains("[A] " + Altar, prompt);
        Assert.Contains("[B] " + Behind, prompt);
    }

    private static int Count(string text, string part) => (text.Length - text.Replace(part, "").Length) / part.Length;

    /// <summary>첫 질문(묶음)은 정해 둔 답을 차례로, 두 번째 확인(짝 하나)은 <paramref name="verify"/>로 답하는 가짜 모델.</summary>
    private static ScriptedChat Chat(string verify, params string[] batches)
    {
        int b = 0;
        return new ScriptedChat((ask, _) => ask.JsonSchema == CoherenceCheck.VerifySchema
            ? ScriptedChat.Ok(verify)
            : ScriptedChat.Ok(batches[Math.Min(b++, batches.Length - 1)]));
    }

    private const string Impossible = """{"both_possible":false,"why":"누운 자세와 엎드린 자세가 함께 나옵니다"}""";

    [Fact]
    public async Task Check_MapsLettersBackToSources()
    {
        var chat = Chat(Impossible, """{"problems":[{"prompt":1,"a":"A","b":"B","why":"자세 둘"}]}""");
        var result = await CoherenceCheck.CheckAsync(chat, new[] { Line("제단", Behind), Line("동굴", Behind) }, null, CancellationToken.None);

        var clash = Assert.Single(result.Clashes);
        Assert.Equal("장면 › 제단", clash.A.Where);
        Assert.Equal("체위 축", clash.B.Where);
        Assert.Equal(Behind, clash.B.Text);
        Assert.Equal("누운 자세와 엎드린 자세가 함께 나옵니다", clash.Why);
        Assert.Equal(1, clash.Lines);
        Assert.Equal(2, result.Checked);
        Assert.Equal(0, result.Unread);
    }

    // 묶음은 한꺼번에 묻지만(서버의 처리 칸), 결과는 줄 순서대로 모은다 — 늦게 끝난 묶음의 짝이 뒤로 밀리지 않는다
    [Fact]
    public async Task Check_AsksBatchesTogetherAndKeepsLineOrder()
    {
        var chat = new AsyncChat(async (ask, ct) =>
        {
            if (ask.JsonSchema == CoherenceCheck.VerifySchema) return ScriptedChat.Ok(Impossible);
            await Task.Delay(ask.User.Contains(Altar) ? 150 : 20, ct);   // 첫 묶음이 가장 늦게 끝난다
            return ScriptedChat.Ok("""{"problems":[{"prompt":1,"a":"A","b":"B","why":"자세 둘"}]}""");
        });
        var lines = Enumerable.Repeat(Line("제단", Behind), CoherenceCheck.BatchSize)
            .Concat(Enumerable.Repeat(Line("동굴", Behind), CoherenceCheck.BatchSize))
            .Concat(Enumerable.Repeat(Line("동굴", "doggystyle"), CoherenceCheck.BatchSize)).ToList();
        var result = await CoherenceCheck.CheckAsync(chat, lines, null, CancellationToken.None);

        Assert.Equal(3, chat.MaxInFlight);
        Assert.Equal(new[] { "장면 › 제단", "장면 › 동굴", "장면 › 동굴" }, result.Clashes.Select(c => c.A.Where));
        Assert.Equal(new[] { Behind, Behind, "doggystyle" }, result.Clashes.Select(c => c.B.Text));
        Assert.Equal(3 * CoherenceCheck.BatchSize, result.Checked);
    }

    // 같은 짝이 여러 줄에서 걸리면 하나로 모아 줄 수를 센다(순서가 바뀌어도 같은 짝).
    [Fact]
    public async Task Check_SamePairInManyLinesIsOneClash()
    {
        var chat = Chat(Impossible, """{"problems":[{"prompt":1,"a":"A","b":"B","why":"자세 둘"},{"prompt":2,"a":"B","b":"A","why":"자세 둘"}]}""");
        var result = await CoherenceCheck.CheckAsync(chat, new[] { Line("제단", Behind), Line("제단", Behind) }, null, CancellationToken.None);
        Assert.Equal(2, Assert.Single(result.Clashes).Lines);
        Assert.Single(chat.Asks, a => a.JsonSchema == CoherenceCheck.VerifySchema);   // 짝마다 한 번만 다시 본다
    }

    [Fact]
    public async Task Check_FixedLabelsWork()
    {
        var chat = Chat(Impossible, """{"problems":[{"prompt":1,"a":"P1","b":"A","why":"혼자가 아님"}]}""");
        var result = await CoherenceCheck.CheckAsync(chat, new[] { Line("동굴", Behind) }, null, CancellationToken.None);
        Assert.Equal("고정", Assert.Single(result.Clashes).A.Where);
    }

    // 실측: 8B 모델은 부딪힐 것이 없는 구성에서도 짝을 지어냈다("자전거" 같은 없는 내용) — 두 조각만 따로 다시 물어 둘 다 될 수 있으면 버린다
    [Fact]
    public async Task Check_DropsPairsTheSecondLookAllows()
    {
        var chat = Chat("""{"both_possible":true,"why":"장소와 자세는 함께 그릴 수 있습니다"}""", """{"problems":[{"prompt":1,"a":"A","b":"B","why":"자전거"}]}""");
        var result = await CoherenceCheck.CheckAsync(chat, new[] { Line("동굴", Behind) }, null, CancellationToken.None);
        Assert.Empty(result.Clashes);
        var verify = chat.Asks.Single(a => a.JsonSchema == CoherenceCheck.VerifySchema);
        Assert.Contains(Cave, verify.User);
        Assert.Contains(Behind, verify.User);
        Assert.DoesNotContain(Premise, verify.User);   // 그 두 조각만
    }

    // 다시 묻는 답을 읽지 못하면 그 짝은 버리고 못 읽은 수에 센다(틀린 경고보다 빠뜨림이 낫다)
    [Fact]
    public async Task Check_UnreadableSecondLookDropsThePair()
    {
        var chat = Chat("몰라요", """{"problems":[{"prompt":1,"a":"A","b":"B","why":"자세 둘"}]}""");
        var result = await CoherenceCheck.CheckAsync(chat, new[] { Line("제단", Behind) }, null, CancellationToken.None);
        Assert.Empty(result.Clashes);
        Assert.Equal(1, result.Unread);
    }

    [Fact]
    public void Prompt_SaysDifferentAspectsAreFine() =>
        Assert.Contains("a place and a pose", CoherenceCheck.Prompt(new[] { Line("제단", Behind) }));

    // 모르는 글자 · 같은 조각끼리 · 없는 줄 번호는 버린다. 읽지 못한 답은 묶음 수로 센다.
    [Fact]
    public async Task Check_IgnoresBadEntriesAndCountsUnreadReplies()
    {
        var chat = Chat(Impossible,
            """{"problems":[{"prompt":1,"a":"Z","b":"A","why":"x"},{"prompt":1,"a":"A","b":"A","why":"x"},{"prompt":9,"a":"A","b":"B","why":"x"}]}""",
            "모르겠습니다");
        var lines = Enumerable.Range(0, CoherenceCheck.BatchSize + 1).Select(_ => Line("제단", Behind)).ToList();
        var result = await CoherenceCheck.CheckAsync(chat, lines, null, CancellationToken.None);

        Assert.Empty(result.Clashes);
        Assert.Equal(2, chat.Asks.Count);   // 여덟 줄씩
        Assert.Equal(1, result.Unread);
        Assert.Equal(CoherenceCheck.BatchSize, result.Checked);   // 읽은 묶음의 줄만 확인한 셈
    }
}
