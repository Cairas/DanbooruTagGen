using System.Collections.ObjectModel;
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

    /// <param name="auto">앱이 고친 판(자동 다듬기) — 있으면 그 판으로 시작하고 ↶로 <paramref name="first"/>(<see cref="FixHistory"/>).</param>
    public FixRowViewModel(FixVersion first, IFixHost host, FixInstructionsStore instructions, object? key = null, FixVersion? auto = null)
    {
        (_host, Instructions, Key) = (host, instructions, key);
        History = new FixHistory(first, auto);
        Show(History.Current);
        Choices.CollectionChanged += (_, _) => OnPropertyChanged(nameof(HasChoices));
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

    /// <summary>둘 다 받기(<see cref="RetryModel.Both"/>)로 받은 고를 문장. 지금 문장은 바꾸지 않고, [이걸로](<see cref="PickCommand"/>)를 누른 것이 새 판이 된다.</summary>
    public ObservableCollection<FixChoice> Choices { get; } = new();

    public bool HasChoices => Choices.Count > 0;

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
    private async Task Retry()
    {
        Choices.Clear();
        if (_host is IRetryModelHost { Model: RetryModel.Both } host)
        {
            // JoyCaption 먼저(설계 2026-12-24) — 글 모델이 마지막에 올라와 있어 JoyCaption 문장의 뜻을 모델을 바꿔 끼우지 않고 옮긴다
            if (await AddChoiceAsync(RetryModel.Caption, fresh: true, next: host.NameOf(RetryModel.Writer)) && HasChoices
                && await AddChoiceAsync(RetryModel.Writer, fresh: false, next: null) && HasChoices)
                await MeanChoiceAsync();
            return;
        }
        await RetryFromAsync(ct => _host.RetryAsync(this, ct));
    }

    /// <summary>다시 받기를 바깥에서 받는 답으로 받는다(여러 줄 일의 동시 보내기, 설계 2026-12-26 H): 고를 문장은 비우고, 바쁨 표시 · ↶ · 메시지 · <see cref="Stop"/>은 그대로.
    /// 답을 받았으면 true.</summary>
    internal Task<bool> RetryFromAsync(Func<CancellationToken, Task<FixReply>> ask)
    {
        Choices.Clear();
        return RunAsync(ask, FixSource.Retry, "다시 받는 중…");
    }

    /// <summary>이 모델로 다시 받는 물음(모델을 고르지 않는 쪽이면 그 쪽의 [다시 받기]).</summary>
    internal Func<CancellationToken, Task<FixReply>> RetryAsk(RetryModel model) =>
        _host is IRetryModelHost host ? ct => host.RetryWithAsync(this, model, ct) : ct => _host.RetryAsync(this, ct);

    /// <summary>이 모델로 다시 받을 수 있나(모델을 고르지 않는 쪽이면 <see cref="CanRetry"/>).</summary>
    internal bool CanRetryWith(RetryModel model) => _host is IRetryModelHost host ? host.CanRetryWith(this, model) : CanRetry;

    /// <summary>그 모델 하나로 다시 받아 바로 바꾼다(앞 문장은 ↶로). 모델을 고르지 않는 쪽이면 [다시 받기]와 같다.</summary>
    internal Task RetryWithAsync(RetryModel model) => _host is IRetryModelHost ? RetryFromAsync(RetryAsk(model)) : RetryCommand.ExecuteAsync(null);

    /// <summary>그 모델(글 모델 · JoyCaption)로 받아 고를 문장에 보탠다 — 지금 문장은 그대로. <paramref name="fresh"/>면 앞의 고를 문장을 비운다.
    /// <paramref name="next"/>: 이어서 받을 모델 이름(마지막이면 null). 답을 받았으면 true(멈췄거나 새 요청이 오면 false).
    /// <paramref name="ask"/>: 바깥에서 받는 답(여러 줄 일의 동시 보내기, 설계 2026-12-26 H) — 없으면 그 모델로 묻는다.</summary>
    internal async Task<bool> AddChoiceAsync(RetryModel model, bool fresh, string? next, Func<CancellationToken, Task<FixReply>>? ask = null)
    {
        if (_host is not IRetryModelHost host) return false;
        if (fresh) Choices.Clear();
        var label = host.NameOf(model);
        return await RunAsync(ask ?? (ct => host.RetryWithAsync(this, model, ct)), FixSource.Retry, $"{label}: 받는 중…", reply =>
        {
            var choice = FixChoice.Of(model, label, reply);
            Choices.Add(choice);
            Message = next is not null ? (choice.CanPick ? $"{label}의 문장을 받았습니다" : $"{label}: 받지 못했습니다") + $" — {next} 차례를 기다립니다."
                : Choices.Any(c => c.CanPick) ? "고를 문장입니다 — [이걸로]를 누른 것이 들어갑니다(고르지 않으면 지금 문장 그대로)."
                : "받지 못했습니다 — 지금 문장 그대로입니다.";
            return true;
        });
    }

    /// <summary>둘 다 받기의 JoyCaption 고를 문장에 뜻을 채운다(설계 2026-12-24) — 글 모델 고를 문장이 문장을 받았을 때만(그때 글 모델이 올라와 있어
    /// 모델을 바꿔 끼우지 않는다). 받는 동안 고르거나 닫으면 늦은 뜻은 붙지 않는다. 못 받으면 뜻 없이 두고 알린다. 물어서 답을 받았으면 true.
    /// <paramref name="ask"/>: 바깥에서 받는 그 글(<see cref="MeaningWanted"/>)의 뜻(설계 2026-12-26 H) — 없으면 묻는다.</summary>
    internal async Task<bool> MeanChoiceAsync(Func<CancellationToken, Task<FixReply>>? ask = null)
    {
        if (_host is not IRetryModelHost host || MeaningWanted is not { } en
            || Choices.FirstOrDefault(c => c.Model == RetryModel.Caption) is not { } choice) return false;
        var after = Message;
        return await RunAsync(ask ?? (ct => host.KoreanOfAsync(en, ct)), FixSource.Retry, $"{choice.Label} 문장의 뜻 받는 중…", reply =>
        {
            int at = Choices.IndexOf(choice);
            bool got = reply.Ko.Length > 0 && at >= 0;
            if (got) Choices[at] = choice with { Ko = reply.Ko };
            Message = got ? after : $"{after} {choice.Label} 문장의 뜻은 받지 못했습니다([이걸로] 뒤 [뜻 받기]).";
            return true;
        });
    }

    /// <summary>뜻을 채울 JoyCaption 고를 문장의 글(<see cref="MeanChoiceAsync"/>가 묻는 것) — 글 모델 고를 문장이 문장을 받았고 JoyCaption 것에 뜻이 없을 때만. 없으면 null.</summary>
    internal string? MeaningWanted =>
        Choices.FirstOrDefault(c => c.Model == RetryModel.Writer) is { CanPick: true }
        && Choices.FirstOrDefault(c => c.Model == RetryModel.Caption) is { CanPick: true, Ko.Length: 0, En: { } en } ? en : null;

    /// <summary>[이걸로]: 그 문장을 새 판으로(앞 문장은 ↶로). 아직 받는 중이면 멈춘다 — 늦게 온 답은 붙지 않는다.</summary>
    [RelayCommand]
    private void Pick(FixChoice? choice)
    {
        if (choice?.En is not { Length: > 0 } en) return;
        if (IsBusy) Stop();
        Choices.Clear();
        Message = Offer(new FixVersion(en, choice.Ko, FixSource.Retry)) ? $"{choice.Label}의 문장을 넣었습니다. 앞 문장은 ↶로 돌아갑니다." : "지금 문장과 같습니다 — 그대로 둡니다.";
    }

    /// <summary>고를 문장을 버린다(지금 문장 그대로). 받는 중이면 멈춘다.</summary>
    [RelayCommand]
    private void DropChoices()
    {
        if (IsBusy) Stop();
        Choices.Clear();
        Message = "";
    }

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

    /// <summary>정해진 지시로 말로 고치기([남자 빼고 고치기] 등): 지시 칸은 그대로 두고 최근 말에 남기지 않는다. 앞 문장은 ↶로. 답을 받았으면 true.</summary>
    public Task<bool> RefineWithAsync(string instruction) => RunAsync(ct => _host.RefineAsync(this, instruction, ct), FixSource.Refine, "고치는 중…");

    /// <summary>바깥에서 받는 답을 말로 고치기처럼 받는다([모두에 요청]의 동시 보내기): 바쁨 표시 · ↶ · 메시지 · <see cref="Stop"/>은 그대로. 답을 받았으면 true.</summary>
    internal Task<bool> RefineFromAsync(Func<CancellationToken, Task<FixReply>> ask) => RunAsync(ask, FixSource.Refine, "고치는 중…");

    /// <summary>이 줄의 일을 맡은 쪽(<see cref="IBatchFixHost"/>인지 보려고).</summary>
    internal IFixHost Host => _host;

    [RelayCommand(CanExecute = nameof(CanUndoNow))]
    private void Undo()
    {
        Show(History.Undo());
        Message = "";
        VersionChanged?.Invoke(this);
    }

    private bool CanUndoNow() => !IsBusy && History.CanUndo;

    /// <summary>여러 줄 되돌리기(설계 2026-12-26 I): 그 일이 쌓은 판(<paramref name="before"/> 뒤 <paramref name="after"/>까지)을 한 번에 걷는다.
    /// 바쁘거나 그 뒤로 다시 고쳤으면 그대로 false.</summary>
    internal bool UndoTo(FixMark before, FixMark after)
    {
        if (IsBusy || !History.UndoTo(before, after)) return false;
        Show(History.Current);
        Message = "";
        VersionChanged?.Invoke(this);
        return true;
    }

    [RelayCommand(CanExecute = nameof(CanKoreanNow))]
    private Task Korean() => KoreanFromAsync(ct => _host.KoreanAsync(this, ct));

    /// <summary>[뜻 받기]를 바깥에서 받는 답으로(여러 줄 일의 동시 보내기, 설계 2026-12-26 H). 받는 동안 손으로 더 고쳤으면 그 뜻은 버린다. 물어서 답을 받았으면 true.</summary>
    internal async Task<bool> KoreanFromAsync(Func<CancellationToken, Task<FixReply>> ask)
    {
        var en = Current.En;
        return await RunAsync(async ct =>
        {
            var reply = await ask(ct);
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

    /// <summary>답을 받아 줄에 냈으면 true(멈췄거나 새 요청이 왔거나 실패하면 false).</summary>
    private async Task<bool> RunAsync(Func<CancellationToken, Task<FixReply>> ask, FixSource source, string busyText, Func<FixReply, bool>? apply = null)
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
            if (id != _request) return false;   // 멈췄거나 새 요청이 왔다 — 이 답은 버린다
            IsBusy = false;
            if (apply is not null)
            {
                if (!apply(reply)) Message = reply.Message ?? "";
                return true;
            }
            Take(reply, source);
            return true;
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
        return false;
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
        Message = reply.Message ?? (source == FixSource.Retry ? RetriedMessage : "고쳤습니다. 앞 문장은 ↶로 돌아갑니다.");
    }

    /// <summary>[다시 받기]로 새 문장을 받았을 때의 알림(맡는 쪽이 따로 말하지 않으면).</summary>
    public const string RetriedMessage = "새로 받았습니다. 앞 문장은 ↶로 돌아갑니다.";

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
        bool edited = version.Source is FixSource.Hand or FixSource.Auto && version.Ko.Length == 0;   // 앱이 고친 판이 뜻을 못 받았을 때도
        Ko = version.Ko.Length > 0 ? version.Ko : edited ? EditedKo : "";
        KoStale = version.Ko.Length == 0 && version.En.Trim().Length > 0;
    }
}
