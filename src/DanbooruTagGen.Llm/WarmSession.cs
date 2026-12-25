using DanbooruTagGen.Core.Workbench.Reading;

namespace DanbooruTagGen.Llm;

/// <summary>세션을 잃었다: 요청이 제한 시간을 넘었거나 서버와 연결이 끊겼다(서버가 죽었을 수 있다). 다음 요청 때 다시 켠다.</summary>
public sealed class SessionLostException(string reason, Exception inner) : Exception(reason, inner);

/// <summary>문장 만들기 창이 열려 있는 동안 언어 모델 서버 하나를 켜 둔다(처음만 수십 초, 그 뒤 요청은 몇 초).
/// <paramref name="run"/>은 서버를 켜고 일을 시킨 뒤 끄는 함수(앱의 <c>LlmService.RunAsync</c>) — 여기서 시키는 일은
/// 대화 통로를 내주고 세션이 끝날 때까지 기다리는 것이다. 켜다 실패하면 원래 예외(메모리 부족 등)가 그대로 나간다.
/// 답을 받을 때마다 <paramref name="requestLimit"/>을 다시 재고(요청 여럿을 한 번에 시켜도 된다), 넘거나 연결이 끊기면 세션을 끝내고 <see cref="SessionLostException"/>.
/// 부르는 쪽이 취소한 것은 세션을 끝내지 않는다.</summary>
public sealed class WarmSession(Func<Func<ILlmChat, Task<int>>, CancellationToken, Task<int>> run, TimeSpan requestLimit) : IAsyncDisposable
{
    private readonly SemaphoreSlim _lock = new(1, 1);
    private TaskCompletionSource? _end;
    private CancellationTokenSource? _life;
    private Task<int>? _runTask;
    private ILlmChat? _chat;

    public bool IsRunning => _chat is not null && _runTask is { IsCompleted: false };

    /// <summary>서버가 마지막으로 켜진 때(UTC). 켠 적이 없으면 null. 요청 앞뒤의 시각과 견주어 걸린 시간에서 켜는 시간을 나눈다(설계 2026-12-26 E).</summary>
    public DateTime? ReadyAt { get; private set; }

    public async Task<T> UseAsync<T>(Func<ILlmChat, CancellationToken, Task<T>> work, CancellationToken ct)
    {
        await _lock.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            var chat = await EnsureStartedAsync(ct).ConfigureAwait(false);
            using var limit = CancellationTokenSource.CreateLinkedTokenSource(ct);
            limit.CancelAfter(requestLimit);
            try
            {
                return await work(new Answering(chat, () => limit.CancelAfter(requestLimit)), limit.Token).ConfigureAwait(false);
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested)
            {
                throw;   // 사용자가 멈췄다 — 서버는 그대로 둔다
            }
            catch (OperationCanceledException ex)
            {
                await EndAsync().ConfigureAwait(false);
                throw new SessionLostException($"언어 모델이 {requestLimit.TotalSeconds:0}초 안에 답하지 않았습니다", ex);
            }
            catch (Exception ex) when (ex is HttpRequestException or IOException)
            {
                await EndAsync().ConfigureAwait(false);
                throw new SessionLostException("언어 모델 서버와 연결이 끊겼습니다", ex);
            }
        }
        finally { _lock.Release(); }
    }

    private sealed class Answering(ILlmChat chat, Action answered) : ILlmChat
    {
        public async Task<ChatReply> AskAsync(ChatAsk ask, CancellationToken ct)
        {
            var reply = await chat.AskAsync(ask, ct).ConfigureAwait(false);
            answered();
            return reply;
        }
    }

    private async Task<ILlmChat> EnsureStartedAsync(CancellationToken ct)
    {
        if (IsRunning) return _chat!;
        await EndAsync().ConfigureAwait(false);   // 죽은 세션 정리

        var ready = new TaskCompletionSource<ILlmChat>(TaskCreationOptions.RunContinuationsAsynchronously);
        var end = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        _end = end;
        _life = new CancellationTokenSource();
        _runTask = run(async chat =>
        {
            ready.TrySetResult(chat);
            await end.Task.ConfigureAwait(false);
            return 0;
        }, _life.Token);

        try
        {
            var first = await Task.WhenAny(ready.Task, _runTask).WaitAsync(ct).ConfigureAwait(false);
            if (first == ready.Task)
            {
                _chat = await ready.Task.ConfigureAwait(false);
                ReadyAt = DateTime.UtcNow;
                return _chat;
            }
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            await EndAsync().ConfigureAwait(false);   // 켜는 중에 멈춤 — 켜던 서버를 내린다
            throw;
        }

        // 일을 내주기 전에 끝났다 = 켜지 못했다. 원래 예외를 그대로 낸다.
        var failed = _runTask!;
        Forget();
        await failed.ConfigureAwait(false);
        throw new InvalidOperationException("언어 모델 세션이 시작되지 않았습니다.");
    }

    /// <summary>세션을 끝내고 서버가 내려갈 때까지 기다린다. 끝내는 중의 예외는 삼킨다(이미 다른 길로 알렸다).</summary>
    private async Task EndAsync()
    {
        var runTask = _runTask;
        _end?.TrySetResult();
        _life?.Cancel();
        if (runTask is not null)
        {
            try { await runTask.ConfigureAwait(false); }
            catch (Exception) { /* 서버 정리 중 오류 — 세션은 이미 끝난 것으로 본다 */ }
        }
        Forget();
    }

    private void Forget()
    {
        _life?.Dispose();
        _life = null;
        _end = null;
        _runTask = null;
        _chat = null;
    }

    public async ValueTask DisposeAsync()
    {
        await EndAsync().ConfigureAwait(false);
        _lock.Dispose();
    }
}
