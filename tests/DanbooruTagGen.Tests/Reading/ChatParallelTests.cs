using DanbooruTagGen.Core.Workbench.Reading;
using DanbooruTagGen.Llm;

namespace DanbooruTagGen.Tests.Reading;

/// <summary>답을 늦게 줄 수 있는 가짜 모델: 동시에 들어와 있던 요청 수의 최댓값을 센다.</summary>
internal sealed class AsyncChat(Func<ChatAsk, CancellationToken, Task<ChatReply>> answer) : ILlmChat
{
    private readonly object _gate = new();
    private int _inFlight;
    public int MaxInFlight { get; private set; }
    public List<ChatAsk> Asks { get; } = new();

    public async Task<ChatReply> AskAsync(ChatAsk ask, CancellationToken ct)
    {
        lock (_gate)
        {
            Asks.Add(ask);
            MaxInFlight = Math.Max(MaxInFlight, ++_inFlight);
        }
        try { return await answer(ask, ct); }
        finally { lock (_gate) _inFlight--; }
    }
}

public class ChatParallelTests
{
    [Fact]
    public async Task Map_KeepsInputOrder_WhenLaterItemsFinishFirst()
    {
        var items = Enumerable.Range(0, 6).ToList();
        var results = await ChatParallel.MapAsync(items, 4, async (n, _, ct) =>
        {
            await Task.Delay((6 - n) * 15, ct);
            return n * 10;
        }, CancellationToken.None);
        Assert.Equal(items.Select(n => n * 10), results);
    }

    [Fact]
    public async Task Map_RunsAtMostDegreeAtOnce()
    {
        int inFlight = 0, max = 0;
        await ChatParallel.MapAsync(Enumerable.Range(0, 8).ToList(), 3, async (n, _, ct) =>
        {
            var now = Interlocked.Increment(ref inFlight);
            InterlockedMax(ref max, now);
            await Task.Delay(40, ct);
            Interlocked.Decrement(ref inFlight);
            return n;
        }, CancellationToken.None);
        Assert.Equal(3, max);
    }

    // 하나가 실패하면 그 예외가 그대로 나가고, 아직 시작하지 않은 것은 보내지 않는다
    [Fact]
    public async Task Map_FailureStopsTheRest()
    {
        int started = 0;
        await Assert.ThrowsAsync<InvalidOperationException>(() => ChatParallel.MapAsync(Enumerable.Range(0, 5).ToList(), 1, async (n, _, ct) =>
        {
            Interlocked.Increment(ref started);
            await Task.Yield();
            if (n == 0) throw new InvalidOperationException("boom");
            return n;
        }, CancellationToken.None));
        Assert.Equal(1, started);
    }

    [Fact]
    public async Task Map_CancelledByCaller_Throws()
    {
        using var cts = new CancellationTokenSource();
        cts.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            ChatParallel.MapAsync(new[] { 1, 2 }, 2, (n, _, _) => Task.FromResult(n), cts.Token));
    }

    // 큰 요청일수록 덜 동시에 — 동시에 든 질문과 답이 문맥을 넘지 않게
    [Theory]
    [InlineData(2_000, 4)]
    [InlineData(5_000, 2)]
    [InlineData(9_000, 1)]
    [InlineData(40_000, 1)]
    public void Degree_ShrinksForBigRequests(int largest, int expected) => Assert.Equal(expected, ChatParallel.Degree(largest));

    [Fact]
    public void Cost_CountsQuestionAnswerAndTemplate()
    {
        Assert.Equal(100 + 200 + 64, ChatParallel.Cost(new ChatAsk(null, new string('a', 300), null, 0, 200)));
        Assert.Equal(3, ChatParallel.EstimateTokens("가나"));   // 영어가 아닌 글자는 넉넉하게
        Assert.Equal(0, ChatParallel.EstimateTokens(null));
    }

    // 동시 처리 칸과 함께 쓰는 문맥이 서버 설정과 맞는다
    [Fact]
    public void Budget_FitsTheTextServer()
    {
        Assert.True(ChatParallel.ContextBudget < LlmModel.TextContextSize);
        var args = LlamaServer.BuildArguments(new LlamaServerOptions("s.exe", "m.gguf", null, LlmModel.TextContextSize, true, "log"), 5000);
        Assert.Contains($"-np {ChatParallel.MaxParallel} -kvu", args);
    }

    private static void InterlockedMax(ref int target, int value)
    {
        int seen;
        while ((seen = Volatile.Read(ref target)) < value && Interlocked.CompareExchange(ref target, value, seen) != seen) { }
    }
}
