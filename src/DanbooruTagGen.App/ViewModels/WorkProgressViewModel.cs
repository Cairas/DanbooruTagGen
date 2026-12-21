using System.Collections.ObjectModel;
using System.Diagnostics;
using System.Windows.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using DanbooruTagGen.App.Services;
using DanbooruTagGen.Core.Workbench;

namespace DanbooruTagGen.App.ViewModels;

/// <summary>진행을 보일 수 있는 일. 이름은 설정에 저장되므로 바꾸지 않는다. 새 일을 더하면 <see cref="WorkProgressViewModel.Names"/>에도 한 줄.</summary>
public enum WorkKind { ImageImport, SentenceReading, RecipeOpening }

/// <summary>오래 걸리는 일의 진행 표시(메인 창 아래 한 곳). 일을 하는 쪽은 <see cref="Begin"/>으로 시작해 <see cref="WorkJobViewModel.Phase"/> ·
/// <see cref="WorkJobViewModel.Report"/>로 알리고 Dispose로 끝낸다. 보일지는 여기서 정한다: 짧은 일은 숨기고(<see cref="WorkEstimate"/>), 종류마다 끌 수 있다.
/// 움직이는 그림을 쓰지 않고 0.5초마다 글자와 막대 길이만 바꾸므로, 켜 두어도 일이 느려지지 않는다.</summary>
public sealed class WorkProgressViewModel
{
    public static readonly IReadOnlyDictionary<WorkKind, string> Names = new Dictionary<WorkKind, string>
    {
        [WorkKind.ImageImport] = "이미지 분석",
        [WorkKind.SentenceReading] = "문장 분석",
        [WorkKind.RecipeOpening] = "레시피 열기",
    };

    private static readonly TimeSpan RefreshEvery = TimeSpan.FromMilliseconds(500);

    private readonly List<WorkJobViewModel> _running = new();
    private readonly DispatcherTimer _timer = new() { Interval = RefreshEvery };

    public WorkProgressViewModel(Settings settings, Action saveSettings)
    {
        Choices = Names.Select(n => new WorkKindChoice(n.Key, n.Value, settings, () => { saveSettings(); Refresh(); })).ToList();
        _timer.Tick += (_, _) => Refresh();
    }

    /// <summary>[도구 ▾ → 진행 표시]의 켜고 끄는 항목.</summary>
    public IReadOnlyList<WorkKindChoice> Choices { get; }

    /// <summary>지금 화면에 보이는 일.</summary>
    public ObservableCollection<WorkJobViewModel> Shown { get; } = new();

    public WorkJobViewModel Begin(WorkKind kind, string title, IRelayCommand? stop = null)
    {
        var job = new WorkJobViewModel(this, kind, title, stop);
        _running.Add(job);
        _timer.Start();
        return job;
    }

    internal void End(WorkJobViewModel job)
    {
        _running.Remove(job);
        Shown.Remove(job);
        if (_running.Count == 0) _timer.Stop();
    }

    private void Refresh()
    {
        foreach (var job in _running)
        {
            bool show = job.Refresh() && Choices.First(c => c.Kind == job.Kind).IsOn;
            if (show && !Shown.Contains(job)) Shown.Add(job);
            else if (!show) Shown.Remove(job);
        }
    }
}

/// <summary>한 종류의 진행 표시를 켜고 끈다(바로 저장).</summary>
public sealed class WorkKindChoice(WorkKind kind, string name, Settings settings, Action changed) : ObservableObject
{
    public WorkKind Kind { get; } = kind;
    public string Name { get; } = name;

    public bool IsOn
    {
        get => !settings.HiddenProgress.Contains(Kind.ToString());
        set
        {
            if (value == IsOn) return;
            if (value) settings.HiddenProgress.Remove(Kind.ToString());
            else settings.HiddenProgress.Add(Kind.ToString());
            OnPropertyChanged();
            changed();
        }
    }
}

/// <summary>도는 일 하나. UI 스레드에서만 부른다.</summary>
public sealed partial class WorkJobViewModel : ObservableObject, IDisposable
{
    private readonly WorkProgressViewModel _owner;
    private readonly WorkEstimate _estimate = new();
    private readonly Stopwatch _watch = Stopwatch.StartNew();
    private string _phase;

    internal WorkJobViewModel(WorkProgressViewModel owner, WorkKind kind, string title, IRelayCommand? stop)
    {
        _owner = owner;
        Kind = kind;
        _phase = _title = title;
        StopCommand = stop;
        _estimate.Begin(null, TimeSpan.Zero);
    }

    public WorkKind Kind { get; }
    public IRelayCommand? StopCommand { get; }
    public bool CanStop => StopCommand is not null;

    [ObservableProperty] private string _title;
    /// <summary>"12/300". 셀 수 없는 일이면 빈 글.</summary>
    [ObservableProperty] private string _countText = "";
    /// <summary>"약 1분 20초 남음". 아직 모르면 흐른 시간.</summary>
    [ObservableProperty] private string _timeText = "";
    [ObservableProperty] private double _fraction;
    [ObservableProperty] private bool _isCounted;

    /// <summary>다음 단계로 넘어간다. 셀 수 없는 단계면 <paramref name="total"/>은 null.</summary>
    public void Phase(string title, int? total = null)
    {
        _phase = title;
        _estimate.Begin(total, _watch.Elapsed);
    }

    /// <summary>이 단계에서 지금까지 끝난 수. 자주 불러도 된다(화면은 0.5초마다 바뀐다).</summary>
    public void Report(int done) => _estimate.Report(done, _watch.Elapsed);

    /// <summary>화면에 보일 글을 맞추고, 보여야 하는지 돌려준다.</summary>
    internal bool Refresh()
    {
        var now = _watch.Elapsed;
        if (!_estimate.ShouldShow(now)) return false;
        Title = _phase;
        IsCounted = _estimate.Total is > 0;
        CountText = IsCounted ? $"{_estimate.Done:N0}/{_estimate.Total:N0}" : "";
        Fraction = _estimate.Fraction;
        TimeText = _estimate.Left(now) is { } left && IsCounted ? WorkEstimate.LeftText(left) : $"{(int)now.TotalSeconds}초째";
        return true;
    }

    public void Dispose() => _owner.End(this);
}
