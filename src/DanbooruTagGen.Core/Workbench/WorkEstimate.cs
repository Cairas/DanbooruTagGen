namespace DanbooruTagGen.Core.Workbench;

/// <summary>오래 걸리는 일의 진행을 보일지, 얼마나 남았는지 어림한다. 시각은 일을 시작한 뒤 흐른 시간으로 밖에서 넣는다.
/// 짧은 일에 표시가 번쩍이지 않게: 셀 수 있는 일은 처음 몇 개로 어림해 <see cref="WorthShowing"/> 이상 걸릴 것 같으면 바로,
/// 아직 어림할 수 없는 일은 <see cref="SilentFor"/>를 넘기면 보인다. 한 번 보이면 끝날 때까지 보인다.</summary>
public sealed class WorkEstimate
{
    /// <summary>이보다 짧게 끝날 일은 보이지 않는다(사용자 기준: 5초).</summary>
    public static readonly TimeSpan WorthShowing = TimeSpan.FromSeconds(5);
    /// <summary>얼마나 걸릴지 모르는 일을 말없이 두는 시간.</summary>
    public static readonly TimeSpan SilentFor = TimeSpan.FromSeconds(2);

    /// <summary>이만큼 끝나야 어림한다. 첫 개에는 모델 올리는 시간이 섞인다.</summary>
    private const int FirstItems = 3;
    /// <summary>최근 이만큼의 빠르기로 남은 시간을 셈한다(도중에 느려지거나 빨라지는 것을 따라가게).</summary>
    private const int RecentReports = 20;

    private readonly Queue<(int Done, TimeSpan At)> _recent = new();
    private (int Done, TimeSpan At) _last;
    private bool _shown;

    /// <summary>모두 몇 개인가. 셀 수 없는 일이면 null.</summary>
    public int? Total { get; private set; }
    public int Done { get; private set; }
    public double Fraction => Total is > 0 ? Math.Clamp((double)Done / Total.Value, 0, 1) : 0;

    /// <summary>새 단계로 넘어간다(그림 읽기 → 문장 쓰기). 빠르기는 단계마다 새로 잰다.</summary>
    public void Begin(int? total, TimeSpan now)
    {
        (Total, Done) = (total, 0);
        _recent.Clear();
        _last = (0, now);
    }

    public void Report(int done, TimeSpan now)
    {
        if (done <= Done) return;
        Done = done;
        _last = (done, now);
        _recent.Enqueue(_last);
        if (_recent.Count > RecentReports) _recent.Dequeue();
    }

    public bool ShouldShow(TimeSpan now) =>
        _shown |= Left(now) is { } left ? now + left >= WorthShowing : now >= SilentFor;

    /// <summary>남은 시간. 아직 어림할 수 없으면 null.</summary>
    public TimeSpan? Left(TimeSpan now)
    {
        if (Total is not { } total || Done < Math.Min(FirstItems, total)) return null;
        if (Done >= total) return TimeSpan.Zero;
        var first = _recent.Peek();
        if (_last.Done <= first.Done) return null;
        var each = (_last.At - first.At) / (_last.Done - first.Done);
        var left = each * (total - Done) - (now - _last.At);
        return left > TimeSpan.Zero ? left : TimeSpan.Zero;
    }

    /// <summary>"약 1분 20초 남음". 어림이라 끝자리는 버린다(5초 · 10초 · 1분 단위).</summary>
    public static string LeftText(TimeSpan left)
    {
        double seconds = left.TotalSeconds;
        if (seconds < 5) return "거의 끝남";
        if (seconds < 57.5) return $"약 {(int)Math.Round(seconds / 5) * 5}초 남음";
        if (seconds < 595)
        {
            int tens = (int)Math.Round(seconds / 10) * 10;
            return tens % 60 == 0 ? $"약 {tens / 60}분 남음" : $"약 {tens / 60}분 {tens % 60}초 남음";
        }
        int minutes = (int)Math.Round(seconds / 60);
        if (minutes < 60) return $"약 {minutes}분 남음";
        return minutes % 60 == 0 ? $"약 {minutes / 60}시간 남음" : $"약 {minutes / 60}시간 {minutes % 60}분 남음";
    }
}
