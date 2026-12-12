using DanbooruTagGen.Core.Workbench.Writing;

namespace DanbooruTagGen.Tests.Writing;

public class WriterBulkTests
{
    private static WriterBatch Batch(int from, int count, WriterFailure failure = WriterFailure.None, int similar = 0) =>
        new(Enumerable.Range(from, count).Select(i => new WriterCandidate($"line number{i}", "뜻")).ToList(),
            similar > 0 ? new Dictionary<DropReason, int> { [DropReason.Similar] = similar } : new Dictionary<DropReason, int>(), failure, "understood");

    private static Task<WriterBulkResult> Run(int total, Func<int, IReadOnlyList<string>, WriterBulkReply> ask, List<WriterBatch>? seen = null,
        IReadOnlyList<string>? shown = null, CancellationToken ct = default) =>
        WriterBulk.RunAsync(total, shown ?? Array.Empty<string>(), (want, sofar, _, _) => Task.FromResult(ask(want, sofar)),
            b => seen?.Add(b), all => Array.Empty<WriterRepeat>(), ct);

    [Fact]
    public async Task SmallCount_IsOneCall()
    {
        var wants = new List<int>();
        var result = await Run(8, (want, _) => { wants.Add(want); return new(Batch(0, 6), null); });
        Assert.Equal([8], wants);   // 모자라도 더 부르지 않는다(전과 같다)
        Assert.Equal(WriterBulkStop.Done, result.Stop);
        Assert.Equal(6, result.Batch.Candidates.Count);
    }

    [Fact]
    public async Task LargeCount_AsksInTensUntilReached()
    {
        var wants = new List<int>();
        var seen = new List<WriterBatch>();
        int next = 0;
        var result = await Run(25, (want, _) => { wants.Add(want); next += want; return new(Batch(next - want, want), null); }, seen);
        Assert.Equal([10, 10, 5], wants);
        Assert.Equal(3, seen.Count);
        Assert.Equal(25, result.Batch.Candidates.Count);
        Assert.Equal(WriterBulkStop.Done, result.Stop);
    }

    [Fact]
    public async Task ShortBatches_AreToppedUpByLaterCalls()
    {
        int next = 0;
        var result = await Run(20, (want, _) => { int n = Math.Min(want, 7); next += n; return new(Batch(next - n, n, similar: 1), null); });
        Assert.Equal(20, result.Batch.Candidates.Count);
        Assert.Equal(3, result.Batch.Dropped[DropReason.Similar]);   // 뺀 개수는 모두 더한다
    }

    [Fact]
    public async Task LaterCalls_SeeWhatCameBefore()
    {
        var sofar = new List<int>();
        int next = 0;
        await Run(20, (want, shown) => { sofar.Add(shown.Count); next += want; return new(Batch(next - want, want), null); }, shown: ["already here"]);
        Assert.Equal([1, 11], sofar);
    }

    // 실측: 앞 묶음을 모르면 표정 100개가 같은 두 낱말의 되풀이였다
    [Fact]
    public async Task LaterCalls_AreToldOverusedWords()
    {
        var told = new List<IReadOnlyList<string>>();
        int n = 0;
        await WriterBulk.RunAsync(20, ["rapture rapture"], (want, _, overused, _) =>
        {
            told.Add(overused);
            return Task.FromResult(new WriterBulkReply(new WriterBatch(Enumerable.Range(0, want)
                .Select(i => new WriterCandidate(i < 3 ? $"velvet glow {(char)('a' + n++)}" : $"other{(char)('a' + n++)}thing", "")).ToList(), new Dictionary<DropReason, int>(), WriterFailure.None), null));
        }, _ => { }, _ => [], default);
        Assert.Empty(told[0]);
        Assert.Equal(["velvet", "glow"], told[1]);
    }

    [Fact]
    public async Task Overused_IsAHintNotAFilter()
    {
        var chat = new Reading.ScriptedChat(Reading.ScriptedChat.Ok("{\"candidates\":[{\"en\":\"velvet light on her face\",\"ko\":\"빛\"}]}"));
        var batch = await new SentenceWriter(chat).CandidatesAsync("x", new WriterContext("", [], "", [], []), [], default, 1, null, ["velvet"]);
        Assert.Contains("used too often already", chat.Asks[0].User);
        Assert.Single(batch.Candidates);
    }

    [Fact]
    public async Task TwoEmptyBatchesInARow_StopAsExhausted()
    {
        int calls = 0;
        var result = await Run(100, (want, _) => { calls++; return new(calls is 1 or 3 ? Batch(calls * 100, 10) : Batch(0, 0, similar: 10), null); });
        Assert.Equal(5, calls);   // 받음 · 없음 · 받음 · 없음 · 없음
        Assert.Equal(WriterBulkStop.Exhausted, result.Stop);
        Assert.Equal(20, result.Batch.Candidates.Count);
    }

    [Fact]
    public async Task TrickleStopsAtTheCallLimit()
    {
        int calls = 0;
        var result = await Run(50, (_, _) => { calls++; return new(Batch(calls, 1), null); });
        Assert.Equal(WriterBulk.MaxCalls(50), calls);
        Assert.Equal(WriterBulkStop.Exhausted, result.Stop);
    }

    [Fact]
    public async Task RefusalOnFirstBatch_StopsAtOnce()
    {
        int calls = 0;
        var result = await Run(50, (_, _) => { calls++; return new(Batch(0, 0, WriterFailure.Refused), null); });
        Assert.Equal(1, calls);
        Assert.Equal(WriterFailure.Refused, result.Batch.Failure);
    }

    [Fact]
    public async Task ErrorKeepsWhatWasReceived()
    {
        int calls = 0;
        var result = await Run(50, (_, _) => ++calls == 1 ? new(Batch(0, 10), null) : new(null, "모델이 꺼졌습니다"));
        Assert.Equal(WriterBulkStop.Failed, result.Stop);
        Assert.Equal("모델이 꺼졌습니다", result.Error);
        Assert.Equal(10, result.Batch.Candidates.Count);
        Assert.Equal(WriterFailure.None, result.Batch.Failure);
    }

    [Fact]
    public async Task Cancel_ReturnsWhatWasReceived()
    {
        using var cts = new CancellationTokenSource();
        int calls = 0;
        var result = await WriterBulk.RunAsync(50, [], (_, _, _, token) =>
        {
            if (++calls == 2) { cts.Cancel(); token.ThrowIfCancellationRequested(); }
            return Task.FromResult(new WriterBulkReply(Batch(0, 10), null));
        }, _ => { }, all => [new WriterRepeat("velvet", false)], cts.Token);
        Assert.Equal(WriterBulkStop.Stopped, result.Stop);
        Assert.Equal(10, result.Batch.Candidates.Count);
        Assert.Single(result.Batch.Repeats);   // 멈춘 뒤에도 [다른 말로]를 쓸 수 있게
        Assert.StartsWith("50개 중 10개까지 받고 멈췄습니다", WriterReport.Bulk(result, 50));
    }

    [Fact]
    public async Task Cancel_BeforeAnything_Throws()
    {
        using var cts = new CancellationTokenSource();
        cts.Cancel();
        await Assert.ThrowsAsync<OperationCanceledException>(() => Run(50, (_, _) => new(Batch(0, 10), null), ct: cts.Token));
    }

    [Fact]
    public void Report_SaysWhyItEndedEarly()
    {
        var batch = Batch(0, 64);
        Assert.StartsWith("100개 중 64개", WriterReport.Bulk(new(batch, WriterBulkStop.Exhausted, null), 100));
        Assert.Contains("모델이 꺼졌습니다", WriterReport.Bulk(new(batch, WriterBulkStop.Failed, "모델이 꺼졌습니다"), 100));
        Assert.Equal(WriterReport.Batch(batch), WriterReport.Bulk(new(batch, WriterBulkStop.Done, null), 64));
    }
}
