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
