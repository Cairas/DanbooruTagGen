using DanbooruTagGen.Core.Workbench.Reading;
using DanbooruTagGen.Llm;

namespace DanbooruTagGen.Tests.Llm;

public class WarmSessionTests
{
    private sealed class Chat : ILlmChat
    {
        public Task<ChatReply> AskAsync(ChatAsk ask, CancellationToken ct) => Task.FromResult(new ChatReply("{}", "stop"));
    }

    /// <summary>LlmService.RunAsync 흉내: 켜질 때마다 Runs, 일이 끝나(서버를 끄면) Ended.</summary>
    private sealed class Runner
    {
        public int Runs, Ended;
        public Exception? StartError;

        public async Task<int> Run(Func<ILlmChat, Task<int>> work, CancellationToken ct)
        {
            Runs++;
            await Task.Yield();
            if (StartError is not null) throw StartError;
            var result = await work(new Chat());
            Ended++;
            return result;
        }
    }

    private static WarmSession Session(Runner runner, int limitMs = 5000) => new(runner.Run, TimeSpan.FromMilliseconds(limitMs));

    /// <summary>설계 E: 켜진 때를 남긴다(걸린 시간에서 모델 켜기를 나눠 보이게). 켜기 전에는 null, 다시 켜면 새 때.</summary>
    [Fact]
    public async Task ReadyAt_IsWhenTheServerCameUp()
    {
        var runner = new Runner();
        await using var session = Session(runner);
        Assert.Null(session.ReadyAt);
        var before = DateTime.UtcNow;
        await session.UseAsync((_, _) => Task.FromResult(1), CancellationToken.None);
        var first = Assert.NotNull(session.ReadyAt);
        Assert.InRange(first, before, DateTime.UtcNow);
        await session.UseAsync((_, _) => Task.FromResult(2), CancellationToken.None);
        Assert.Equal(first, session.ReadyAt);   // 켜 둔 채로는 그대로
    }

    [Fact]
    public async Task Use_TwoRequests_OneRun()
    {
        var runner = new Runner();
        await using var session = Session(runner);
        Assert.Equal(1, await session.UseAsync((_, _) => Task.FromResult(1), CancellationToken.None));
        Assert.Equal(2, await session.UseAsync((_, _) => Task.FromResult(2), CancellationToken.None));
        Assert.Equal(1, runner.Runs);
        Assert.True(session.IsRunning);
    }

    // 요청 여럿을 한 번에 시켜도, 답이 오고 있으면 시간을 다시 잰다
    [Fact]
    public async Task Limit_IsMeasuredAgain_AtEveryAnswer()
    {
        await using var session = Session(new Runner(), 400);
        int done = await session.UseAsync(async (chat, ct) =>
        {
            int n = 0;
            for (; n < 5; n++)
            {
                await Task.Delay(150, ct);
                await chat.AskAsync(new ChatAsk(null, "q", null, 0, 1), ct);
            }
            return n;
        }, CancellationToken.None);
        Assert.Equal(5, done);
        await Assert.ThrowsAsync<SessionLostException>(() => session.UseAsync(async (_, ct) => { await Task.Delay(5000, ct); return 1; }, CancellationToken.None));
    }

    [Fact]
    public async Task Use_StartFailure_RethrowsOriginal()
    {
        var runner = new Runner { StartError = new InvalidDataException("vram") };
        await using var session = Session(runner);
        await Assert.ThrowsAsync<InvalidDataException>(() => session.UseAsync((_, _) => Task.FromResult(1), CancellationToken.None));
        Assert.False(session.IsRunning);
    }

    [Fact]
    public async Task Use_AfterLoss_StartsNewRun()
    {
        var runner = new Runner();
        await using var session = Session(runner);
        await Assert.ThrowsAsync<SessionLostException>(() =>
            session.UseAsync<int>((_, _) => throw new HttpRequestException("connection refused"), CancellationToken.None));
        Assert.False(session.IsRunning);
        Assert.Equal(1, runner.Ended);
        Assert.Equal(7, await session.UseAsync((_, _) => Task.FromResult(7), CancellationToken.None));
        Assert.Equal(2, runner.Runs);
    }

    [Fact]
    public async Task Use_Timeout_LosesSession()
    {
        var runner = new Runner();
        await using var session = Session(runner, limitMs: 50);
        await Assert.ThrowsAsync<SessionLostException>(() =>
            session.UseAsync(async (_, token) => { await Task.Delay(2000, token); return 1; }, CancellationToken.None));
        Assert.False(session.IsRunning);
    }

    [Fact]
    public async Task Dispose_EndsRun()
    {
        var runner = new Runner();
        var session = Session(runner);
        await session.UseAsync((_, _) => Task.FromResult(1), CancellationToken.None);
        await session.DisposeAsync();
        Assert.Equal(1, runner.Ended);
        Assert.False(session.IsRunning);
    }

    [Fact]
    public async Task Use_CallerCancel_DoesNotLoseSession()
    {
        var runner = new Runner();
        await using var session = Session(runner);
        using var cts = new CancellationTokenSource();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            session.UseAsync<int>((_, token) => { cts.Cancel(); token.ThrowIfCancellationRequested(); return Task.FromResult(1); }, cts.Token));
        Assert.True(session.IsRunning);
    }
}
