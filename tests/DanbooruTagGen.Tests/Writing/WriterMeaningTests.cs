using System.Text.Json;
using DanbooruTagGen.Core.Meaning;
using DanbooruTagGen.Core.Workbench.Reading;
using DanbooruTagGen.Core.Workbench.Writing;
using DanbooruTagGen.Tests.Reading;

namespace DanbooruTagGen.Tests.Writing;

/// <summary>글마다 정해 둔 벡터를 주는 가짜 뜻 비교. 정하지 않은 글은 저마다 다른 축(서로 0).</summary>
internal sealed class FakeMeaning : IMeaning
{
    private const int Dims = 64;
    private readonly Dictionary<string, float[]> _vectors = new(StringComparer.Ordinal);
    private int _next = 2;
    public bool Unavailable { get; init; }
    public List<MeaningKind> Kinds { get; } = new();

    /// <summary><paramref name="text"/>를 축 0에 둔다.</summary>
    public FakeMeaning Base(string text) { _vectors[text] = Axis(0, 1, 0); return this; }

    /// <summary><paramref name="text"/>를 축 0과 코사인 <paramref name="score"/>인 곳에 둔다.</summary>
    public FakeMeaning Near(string text, double score) { _vectors[text] = Axis(0, score, 1); return this; }

    public Task<IReadOnlyList<float[]>?> EmbedAsync(IReadOnlyList<string> texts, MeaningKind kind, CancellationToken ct)
    {
        Kinds.Add(kind);
        if (Unavailable) return Task.FromResult<IReadOnlyList<float[]>?>(null);
        var result = texts.Select(t => _vectors.TryGetValue(t, out var v) ? v : _vectors[t] = Axis(_next++, 1, 0)).ToList();
        return Task.FromResult<IReadOnlyList<float[]>?>(result);
    }

    private static float[] Axis(int main, double score, int side)
    {
        var v = new float[Dims];
        v[main] = (float)score;
        if (side > 0) v[side] = (float)Math.Sqrt(1 - score * score);
        return v;
    }
}

public class WriterMeaningTests
{
    private const string Kneel = "A woman kneels on a bed and smiles at the camera";
    private const string KneelAgain = "On the mattress she rests on both knees grinning toward the lens";
    private const string Horse = "A woman rides a horse along a sunny beach";
    private const string Letter = "A woman reads a letter beside a fireplace";

    private static Task<IReadOnlyList<WriterClose?>?> Close(FakeMeaning meaning, string[] candidates, string[]? existing = null, string[]? shown = null) =>
        WriterMeaning.CloseAsync(meaning, candidates, existing ?? Array.Empty<string>(), shown ?? Array.Empty<string>(), CancellationToken.None);

    [Fact]
    public async Task Marks_candidate_close_in_meaning_to_existing()
    {
        var meaning = new FakeMeaning().Base(Kneel).Near(KneelAgain, 0.93);
        var close = await Close(meaning, new[] { KneelAgain, Horse }, existing: new[] { Kneel });

        Assert.NotNull(close);
        Assert.Equal(Kneel, close![0]!.Sentence);
        Assert.Equal(0.93, close[0]!.Score, 3);
        Assert.True(close[0]!.Existing);
        Assert.Null(close[1]);
        Assert.All(meaning.Kinds, k => Assert.Equal(MeaningKind.Compare, k));
    }

    [Fact]
    public async Task Marks_second_of_two_close_candidates()
    {
        var meaning = new FakeMeaning().Base(Kneel).Near(KneelAgain, 0.9);
        var close = await Close(meaning, new[] { Kneel, Horse, KneelAgain });

        Assert.Null(close![0]);
        Assert.Null(close[1]);
        Assert.Equal(Kneel, close[2]!.Sentence);
        Assert.False(close[2]!.Existing);
    }

    [Fact]
    public async Task Shown_candidates_count_as_other_candidates()
    {
        var meaning = new FakeMeaning().Base(Kneel).Near(KneelAgain, 0.9);
        var close = await Close(meaning, new[] { KneelAgain }, shown: new[] { Kneel });

        Assert.Equal(Kneel, close![0]!.Sentence);
        Assert.False(close[0]!.Existing);
    }

    [Fact]
    public async Task Below_threshold_is_not_marked()
    {
        // 보정: 같은 요청의 다른 장면은 0.70~0.80
        var meaning = new FakeMeaning().Base(Kneel).Near(KneelAgain, 0.80);
        var close = await Close(meaning, new[] { KneelAgain }, existing: new[] { Kneel });

        Assert.Null(close![0]);
    }

    [Fact]
    public async Task Leaves_all_unmarked_when_meaning_unavailable()
    {
        var close = await Close(new FakeMeaning { Unavailable = true }, new[] { Kneel }, existing: new[] { Horse });
        Assert.Null(close);
    }

    // ── SentenceWriter ──

    private static WriterContext Ctx(params string[] existing) =>
        new("용의 신부", new[] { "A woman who married a dragon" }, "a new scene card", Array.Empty<string>(), existing);

    private static string Item(string en) => JsonSerializer.Serialize(new { en, ko = "뜻" });

    private static ChatReply Reply(params string[] ens) => ScriptedChat.Ok("{\"candidates\":[" + string.Join(",", ens.Select(Item)) + "]}");

    [Fact]
    public async Task Writer_marks_close_candidates_without_dropping()
    {
        var meaning = new FakeMeaning().Base(Kneel).Near(KneelAgain, 0.93);
        var chat = new ScriptedChat(Reply(KneelAgain, Horse, Letter));
        var log = new List<string>();

        var batch = await new SentenceWriter(chat, log.Add, meaning).CandidatesAsync("무릎 꿇고 웃는 장면", Ctx(Kneel), Array.Empty<string>(),
            CancellationToken.None, count: 3);

        Assert.Equal(new[] { KneelAgain, Horse, Letter }, batch.Candidates.Select(c => c.En));
        Assert.Empty(batch.Dropped);
        Assert.Equal(Kneel, batch.Candidates[0].Close?.Sentence);
        Assert.Null(batch.Candidates[1].Close);
        Assert.Contains(log, l => l.StartsWith("close 0.93", StringComparison.Ordinal) && l.Contains(KneelAgain));
    }

    [Fact]
    public async Task Writer_without_meaning_behaves_as_before()
    {
        var chat = new ScriptedChat(Reply(KneelAgain, Horse, Letter));
        var batch = await new SentenceWriter(chat).CandidatesAsync("무릎 꿇고 웃는 장면", Ctx(Kneel), Array.Empty<string>(),
            CancellationToken.None, count: 3);

        Assert.Equal(3, batch.Candidates.Count);
        Assert.All(batch.Candidates, c => Assert.Null(c.Close));
    }

    [Fact]
    public async Task Writer_with_unavailable_meaning_keeps_candidates_unmarked()
    {
        var chat = new ScriptedChat(Reply(KneelAgain, Horse, Letter));
        var batch = await new SentenceWriter(chat, null, new FakeMeaning { Unavailable = true }).CandidatesAsync("무릎 꿇고 웃는 장면",
            Ctx(Kneel), Array.Empty<string>(), CancellationToken.None, count: 3);

        Assert.Equal(3, batch.Candidates.Count);
        Assert.All(batch.Candidates, c => Assert.Null(c.Close));
    }

    [Fact]
    public async Task Spread_marks_close_candidates()
    {
        var meaning = new FakeMeaning().Base(Kneel).Near(KneelAgain, 0.95);
        var reply = ScriptedChat.Ok("{\"understood\":\"x\"" +
            string.Concat(WriterDirections.Moment.Zip(new[] { KneelAgain, Horse }, (d, en) => $",\"{d.Key}\":{Item(en)}")) + "}");

        var batch = await new SentenceWriter(new ScriptedChat(reply), null, meaning).SpreadAsync("무릎 꿇은 장면", Ctx(Kneel),
            Array.Empty<string>(), WriterDirections.Moment, CancellationToken.None);

        Assert.Equal(Kneel, batch.Candidates.Single(c => c.En == KneelAgain).Close?.Sentence);
        Assert.Null(batch.Candidates.Single(c => c.En == Horse).Close);
    }

    [Fact]
    public async Task Refine_marks_changed_candidate()
    {
        var meaning = new FakeMeaning().Base(Kneel).Near(KneelAgain, 0.95);
        var chat = new ScriptedChat(ScriptedChat.Ok(Item(KneelAgain)));
        var original = new WriterCandidate(Horse, "말");

        var result = await new SentenceWriter(chat, null, meaning).RefineAsync(original, "무릎 꿇게", "장면", Ctx(Kneel), CancellationToken.None);

        Assert.Equal(RefineOutcome.Changed, result.Outcome);
        Assert.Equal(Kneel, result.Candidate?.Close?.Sentence);
    }
}
