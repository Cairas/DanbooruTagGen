using System.Windows;
using CommunityToolkit.Mvvm.ComponentModel;
using DanbooruTagGen.App.ViewModels.Fixing;
using DanbooruTagGen.App.Views.Workbench;
using DanbooruTagGen.Core.Workbench.Reading;
using DanbooruTagGen.Llm;

namespace DanbooruTagGen.App.Services;

/// <summary>고치기 도구가 쓰는 모델 하나(설계 2026-12-22): 처음 요청 때 켜고(수십 초) 창이 열려 있는 동안 켜 둔다. GPU에는 서버 하나만 —
/// 그림을 다시 읽어야 하면 그림까지 읽는 차림으로 바꿔 켜고, 그 뒤 글 요청도 그 서버가 받는다. 그림 묘사(JoyCaption)는 다른 모델이라
/// 그 차림으로 바꿔 켜고, 다음 글 요청 때 다시 바꾼다(<see cref="Serves"/>). 요청은 하나씩 차례로.
/// 실패 문구는 <see cref="ModelCalls.RunAsync"/> 그대로. 창을 닫을 때 <see cref="DisposeAsync"/>로 내린다(하던 요청은 먼저 멈춘다).</summary>
public sealed partial class FixSession : ObservableObject, IAsyncDisposable
{
    public const string OffText = "모델: 꺼짐 — 처음 요청 때 켭니다(수십 초)";
    public const string StartingText = "모델: 켜는 중… (처음엔 수십 초)";
    public const string OnText = "모델: 켜짐 — 창을 닫으면 내려갑니다";

    private readonly LlmService _llm;
    private readonly Func<Window?> _owner;
    private readonly string _purpose;
    private readonly SemaphoreSlim _gate = new(1, 1);
    private readonly IProgress<string> _status;
    private WarmSession? _session;
    private LlmPhase _phase;
    private string _model = "";
    private bool _disposed;

    /// <param name="owner">메모리 부족 · 복구 창의 주인 — 부를 때의 창.</param>
    public FixSession(LlmService llm, Func<Window?> owner, string purpose)
    {
        (_llm, _owner, _purpose) = (llm, owner, purpose);
        _status = new Progress<string>(s => { if (_session?.IsRunning != true) StatusText = $"모델: {s}…"; });
    }

    [ObservableProperty] private string _statusText = OffText;

    /// <summary>화면 점검이 모델 대신 끼우는 것: 차림마다 가짜 모델(서버를 켜지 않는다).</summary>
    internal Func<LlmPhase, ILlmChat>? ChatOverride { get; set; }

    public Task<WriterCall<T>> TextAsync<T>(Func<ILlmChat, CancellationToken, Task<T>> work, CancellationToken ct) where T : class =>
        RunAsync(LlmPhase.Text, work, ct);

    public Task<WriterCall<T>> PagesAsync<T>(Func<ILlmChat, CancellationToken, Task<T>> work, CancellationToken ct) where T : class =>
        RunAsync(LlmPhase.Pages, work, ct);

    /// <summary>그림 묘사 모델(JoyCaption)에게.</summary>
    public Task<WriterCall<T>> CaptionAsync<T>(Func<ILlmChat, CancellationToken, Task<T>> work, CancellationToken ct) where T : class =>
        RunAsync(LlmPhase.Caption, work, ct);

    /// <summary>여러 요청을 세션 한 번 사용 안에서 동시에 보낸다(많아야 <paramref name="degree"/>개 — <see cref="ChatParallel.MapAsync"/>, 설계 2026-12-25 B).
    /// 답마다 <paramref name="onEach"/>(번호, 답)를 부른다 — 화면 스레드가 아닐 수 있다. 모델을 못 쓰면 그 한국어 한 줄, 다 보냈으면 null.
    /// 멈추면 취소 예외가 그대로 나간다.</summary>
    public async Task<string?> ManyAsync(IReadOnlyList<Func<ILlmChat, CancellationToken, Task<FixReply>>> runs, int degree,
        Action<int, FixReply> onEach, CancellationToken ct)
    {
        if (runs.Count == 0) return null;
        var call = await TextAsync<object>(async (chat, token) =>
        {
            await ChatParallel.MapAsync(runs, degree, async (run, i, t) =>
            {
                var reply = await run(chat, t).ConfigureAwait(false);
                onEach(i, reply);
                return 0;
            }, token).ConfigureAwait(false);
            return Sent;
        }, ct);
        return call.Value is null ? call.Error ?? "모델을 쓰지 못했습니다." : null;
    }

    private static readonly object Sent = new();

    /// <summary>켜 둔 모델이 마지막으로 켜진 때(UTC) — 걸린 시간에서 켜는 시간을 나눈다(<see cref="WriterReport.Warm"/>). 켠 적이 없으면 null.</summary>
    public DateTime? ReadyAt => _session?.ReadyAt;

    /// <summary>이 요청(<paramref name="want"/>)을 지금 켜 둔 모델이 바로 받는가 — 아니면 켜거나 바꾸는 시간이 든다(걸린 시간 문구에 밝힌다).
    /// 화면 점검의 가짜 모델은 늘 켜져 있다.</summary>
    public bool IsReadyFor(LlmPhase want) =>
        ChatOverride is not null || _session is { IsRunning: true } && Serves(_phase, want) && _model == LlmService.SpecFor(want, _llm.Writer).Id;

    /// <summary>켜 둔 차림(<paramref name="have"/>)이 이 요청(<paramref name="want"/>)을 받는가: 글 요청은 글 · 그림 읽기 차림이(같은 모델),
    /// 그림 읽기는 그림 읽기 차림만, 그림 묘사는 묘사 차림만(다른 모델).</summary>
    internal static bool Serves(LlmPhase have, LlmPhase want) => want == LlmPhase.Text ? have is LlmPhase.Text or LlmPhase.Pages : have == want;

    private async Task<WriterCall<T>> RunAsync<T>(LlmPhase phase, Func<ILlmChat, CancellationToken, Task<T>> work, CancellationToken ct) where T : class
    {
        await _gate.WaitAsync(ct);
        try
        {
            ObjectDisposedException.ThrowIf(_disposed, this);
            if (ChatOverride is { } fake) return new WriterCall<T>(await work(fake(phase), ct), null);
            var model = LlmService.SpecFor(phase, _llm.Writer).Id;
            if (_session is null || !Serves(_phase, phase) || _model != model)
            {
                if (_session is not null)
                {
                    StatusText = phase switch
                    {
                        LlmPhase.Pages => "모델: 그림 읽는 차림으로 바꾸는 중…",
                        LlmPhase.Caption => "모델: 그림 묘사 모델로 바꾸는 중…",
                        _ => "모델: 글 쓰는 모델로 바꾸는 중…",
                    };
                    await _session.DisposeAsync();
                }
                _session = ModelCalls.NewSession(_llm, _status, phase);
                (_phase, _model) = (phase, model);
            }
            if (!_session.IsRunning) StatusText = StartingText;
            return await new ModelCalls(_llm, _session, _owner, _purpose, _phase).RunAsync(work, ct);
        }
        finally
        {
            StatusText = _session?.IsRunning == true ? OnText : OffText;
            _gate.Release();
        }
    }

    public async ValueTask DisposeAsync()
    {
        _disposed = true;
        await _gate.WaitAsync();
        try
        {
            if (_session is not null) await _session.DisposeAsync();
            _session = null;
            StatusText = OffText;
        }
        finally { _gate.Release(); }
    }
}
