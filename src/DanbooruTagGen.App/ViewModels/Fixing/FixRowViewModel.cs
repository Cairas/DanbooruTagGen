using System.Windows.Input;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using DanbooruTagGen.App.Services;
using DanbooruTagGen.Core.Fixing;

namespace DanbooruTagGen.App.ViewModels.Fixing;

/// <summary>고치기 도구의 한 줄(설계 2026-12-22): 손으로 고치기, [다시 받기], 말로 고치기, ↶. 고친 판은 <see cref="History"/>에 쌓인다.
/// 요청은 줄마다 하나 — 새로 누르거나 <see cref="Stop"/>하면 하던 요청은 멈추고 그 답은 버린다(늦게 와도 줄을 바꾸지 않는다).</summary>
public sealed partial class FixRowViewModel : ObservableObject
{
    /// <summary>손으로 고쳐 뜻을 아직 받지 않은 문장의 뜻 자리.</summary>
    public const string EditedKo = "(고친 문장)";

    public const string DefaultInstructionHint = "예: 카메라를 보게 / 더 노골적으로 / 배경을 숲으로";

    private readonly IFixHost _host;
    private CancellationTokenSource? _cts;
    private int _request;
    private bool _showing;

    public FixRowViewModel(FixVersion first, IFixHost host, FixInstructionsStore instructions, object? key = null)
    {
        (_host, Instructions, Key) = (host, instructions, key);
        History = new FixHistory(first);
        Show(first);
    }

    public FixHistory History { get; }

    /// <summary>부르는 쪽이 줄을 알아보는 값(카드 · 그림 · 결과 줄).</summary>
    public object? Key { get; }

    public FixInstructionsStore Instructions { get; }

    /// <summary>지금 판(넣을 것). 손으로 고치는 중이면 친 글자까지 들어 있다.</summary>
    public FixVersion Current => History.Current;

    public bool IsChanged => History.IsChanged;

    [ObservableProperty] private string _en = "";
    [ObservableProperty] private string _ko = "";
    /// <summary>뜻이 지금 문장과 맞지 않는다(손으로 고쳤거나 뜻 없이 받았다) — [뜻 받기]를 보인다.</summary>
    [ObservableProperty, NotifyCanExecuteChangedFor(nameof(KoreanCommand))] private bool _koStale;
    [ObservableProperty, NotifyCanExecuteChangedFor(nameof(RefineCommand))] private string _instruction = "";
    [ObservableProperty] private string _message = "";
    [ObservableProperty, NotifyCanExecuteChangedFor(nameof(RetryCommand), nameof(RefineCommand), nameof(UndoCommand), nameof(KoreanCommand))]
    private bool _isBusy;

    public string RetryText { get; init; } = "다시 받기";
    public string RefineText { get; init; } = "고치기";
    public string RetryTip { get; init; } = "같은 질문을 다시 해 새 문장을 받습니다(앞 문장은 ↶로).";
    public bool ShowKo { get; init; } = true;
    /// <summary>지시 칸이 비었을 때 보이는 보기.</summary>
    public string InstructionHint { get; init; } = DefaultInstructionHint;
    /// <summary>쓴 지시를 ▾의 최근 말에 남긴다. 그 그림에만 맞는 메모(다시 읽기)면 끈다 — ▾도 숨긴다.</summary>
    public bool RemembersInstructions { get; init; } = true;
    public string? ExtraText { get; init; }
    public ICommand? ExtraCommand { get; init; }
    public bool HasExtra => ExtraText is not null && ExtraCommand is not null;

    public bool CanRetry => _host.CanRetry(this);
    public bool CanRefine => _host.CanRefine(this);

    /// <summary>판이 바뀌었다(받기 · 고치기 · 손 고침 · ↶).</summary>
    public event Action<FixRowViewModel>? VersionChanged;

    partial void OnEnChanged(string value)
    {
        if (_showing) return;
        History.SetHand(value);
        ShowMeaning(History.Current);
        UndoCommand.NotifyCanExecuteChanged();
        VersionChanged?.Invoke(this);
    }

    [RelayCommand(CanExecute = nameof(CanRetryNow))]
    private Task Retry() => RunAsync(ct => _host.RetryAsync(this, ct), FixSource.Retry, "다시 받는 중…");

    private bool CanRetryNow() => !IsBusy && CanRetry;

    [RelayCommand(CanExecute = nameof(CanRefineNow))]
    private async Task Refine()
    {
        var instruction = Instruction.Trim();
        if (instruction.Length == 0) return;
        var before = Current;
        await RunAsync(ct => _host.RefineAsync(this, instruction, ct), FixSource.Refine, "고치는 중…");
        // 고쳤을 때만 최근 말에 — 못 고친 말은 지시 칸에 그대로 있어 바꿔서 다시 누르면 된다
        if (RemembersInstructions && !ReferenceEquals(Current, before) && Current.Source == FixSource.Refine) Instructions.Used(instruction);
    }

    private bool CanRefineNow() => !IsBusy && CanRefine && Instruction.Trim().Length > 0;

    [RelayCommand(CanExecute = nameof(CanUndoNow))]
    private void Undo()
    {
        Show(History.Undo());
        Message = "";
        VersionChanged?.Invoke(this);
    }

    private bool CanUndoNow() => !IsBusy && History.CanUndo;

    [RelayCommand(CanExecute = nameof(CanKoreanNow))]
    private async Task Korean()
    {
        var en = Current.En;
        await RunAsync(async ct =>
        {
            var reply = await _host.KoreanAsync(this, ct);
            return reply with { En = null, Message = reply.Ko.Length > 0 ? null : reply.Message ?? "뜻을 받지 못했습니다." };
        }, FixSource.Hand, "뜻 받는 중…", reply =>
        {
            if (reply.Ko.Length == 0 || Current.En != en) return false;   // 그사이 손으로 더 고쳤으면 버린다
            History.SetKo(reply.Ko);
            ShowMeaning(History.Current);
            Message = "";
            return true;
        });
    }

    private bool CanKoreanNow() => !IsBusy && KoStale;

    /// <summary>하던 요청을 멈춘다. 그 답은 오더라도 버린다.</summary>
    public void Stop()
    {
        _request++;
        _cts?.Cancel();
        _cts = null;
        if (IsBusy) Message = "멈췄습니다 — 지금 문장을 둡니다.";
        IsBusy = false;
    }

    /// <summary>호스트의 사정(그림을 읽었는지 등)이 바뀌었다 — 버튼을 다시 맞춘다.</summary>
    public void Refresh()
    {
        OnPropertyChanged(nameof(CanRetry));
        OnPropertyChanged(nameof(CanRefine));
        RetryCommand.NotifyCanExecuteChanged();
        RefineCommand.NotifyCanExecuteChanged();
    }

    /// <summary>바깥에서 만든 판(다시 읽은 그림으로 만든 문장 등)을 쌓는다. 같은 문장이면 false.</summary>
    public bool Offer(FixVersion version)
    {
        if (!History.Push(version)) return false;
        Show(version);
        UndoCommand.NotifyCanExecuteChanged();
        VersionChanged?.Invoke(this);
        return true;
    }

    private async Task RunAsync(Func<CancellationToken, Task<FixReply>> ask, FixSource source, string busyText, Func<FixReply, bool>? apply = null)
    {
        Stop();
        var cts = new CancellationTokenSource();
        _cts = cts;
        int id = ++_request;
        IsBusy = true;
        Message = busyText;
        try
        {
            var reply = await ask(cts.Token);
            if (id != _request) return;   // 멈췄거나 새 요청이 왔다 — 이 답은 버린다
            IsBusy = false;
            if (apply is not null)
            {
                if (!apply(reply)) Message = reply.Message ?? "";
                return;
            }
            Take(reply, source);
        }
        catch (OperationCanceledException) when (id != _request || cts.IsCancellationRequested)
        {
            // 멈췄다 — Stop이 알렸다
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            AppLog.Exception("고치기 요청 실패", ex);
            if (id == _request) Message = "요청이 실패했습니다 — " + ex.Message;
        }
        finally
        {
            if (id == _request)
            {
                IsBusy = false;
                _cts = null;
            }
            cts.Dispose();
        }
    }

    private void Take(FixReply reply, FixSource source)
    {
        if (reply.En?.Trim() is not { Length: > 0 } en)
        {
            Message = reply.Message ?? "쓸 문장을 받지 못했습니다 — 원래 문장을 둡니다.";
            return;
        }
        if (!Offer(new FixVersion(en, reply.Ko, source, reply.Payload)))
        {
            Message = "같은 문장이 나왔습니다 — 한 번 더 해 보세요.";
            return;
        }
        Message = reply.Message ?? (source == FixSource.Retry ? "새로 받았습니다. 앞 문장은 ↶로 돌아갑니다." : "고쳤습니다. 앞 문장은 ↶로 돌아갑니다.");
    }

    private void Show(FixVersion version)
    {
        _showing = true;
        try { En = version.En; }
        finally { _showing = false; }
        ShowMeaning(version);
        UndoCommand.NotifyCanExecuteChanged();
    }

    private void ShowMeaning(FixVersion version)
    {
        bool hand = version.Source == FixSource.Hand && version.Ko.Length == 0;
        Ko = version.Ko.Length > 0 ? version.Ko : hand ? EditedKo : "";
        KoStale = version.Ko.Length == 0 && version.En.Trim().Length > 0;
    }
}
