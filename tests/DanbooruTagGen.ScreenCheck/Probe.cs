namespace DanbooruTagGen.ScreenCheck;

/// <summary>한 동작을 재고 한도와 맞춰 본다: 화면이 가장 오래 멈춘 시간, 창의 화면 요소 수, 한 목록에 한꺼번에 만들어진 항목 수.</summary>
internal static class Probe
{
    /// <summary>한 번에 이보다 오래 멈추면 실패. 고친 뒤 가장 느린 동작의 2배 남짓 — 바쁜 컴퓨터에서 헛되이 막지 않게.</summary>
    private const int StallLimitMs = 900;
    /// <summary>한 목록에 이보다 많은 항목이 한꺼번에 만들어졌으면 보이는 만큼만 그리지 않는 것이다.</summary>
    private const int ListLimit = 400;
    /// <summary>창 하나의 화면 요소 한도.</summary>
    private const int ElementLimit = 9_000;

    /// <summary>느린(또는 바쁜) 컴퓨터일수록 커지는 배수. 정해진 일을 재서 정한다.</summary>
    private static double _slowness = 1;

    /// <summary>시간을 직접 재는 확인이 한도에 곱할 배수(<see cref="CalibrateAsync"/>).</summary>
    public static double Slowness => _slowness;

    private static readonly List<string> Failures = new();
    public static bool Failed => Failures.Count > 0;

    public static async Task CalibrateAsync()
    {
        const double UsualMs = 130;   // 이 일이 한가한 개발 컴퓨터에서 걸린 시간
        double best = double.MaxValue;
        for (int i = 0; i < 3; i++)
        {
            var panel = new StackPanel();
            for (int k = 0; k < 1500; k++) panel.Children.Add(new Border { Child = new TextBlock { Text = "점검 " + k } });
            var watch = Stopwatch.StartNew();
            panel.Measure(new Size(400, double.PositiveInfinity));
            panel.Arrange(new Rect(panel.DesiredSize));
            best = Math.Min(best, watch.Elapsed.TotalMilliseconds);
            await IdleAsync();
        }
        _slowness = Math.Clamp(best / UsualMs, 1, 4);
        Console.WriteLine($"기준 일 {best:0} ms → 시간 한도 ×{_slowness:0.0}");
    }

    public static void Section(string name) => Console.WriteLine("── " + name);

    public static Task Do(string what, Action act, UIElement? root = null) => Do(what, () => { act(); return Task.CompletedTask; }, root);

    /// <summary><paramref name="act"/>를 하고 화면이 다 그려질 때까지 기다린다. 뒤에서 이어지는 일이 있으면 <paramref name="until"/>이 참이 될 때까지.</summary>
    public static async Task Do(string what, Func<Task> act, UIElement? root = null, Func<bool>? until = null)
    {
        await IdleAsync();
        long worst = 0;
        bool stop = false;
        var dispatcher = Application.Current.Dispatcher;
        // 다른 스레드가 계속 말을 건다 — 답이 가장 늦은 때가 가장 오래 멈춘 때다.
        var ping = Task.Run(async () =>
        {
            while (!Volatile.Read(ref stop))
            {
                var watch = Stopwatch.StartNew();
                await dispatcher.InvokeAsync(() => { }, DispatcherPriority.Input);
                worst = Math.Max(worst, watch.ElapsedMilliseconds);
                await Task.Delay(3);
            }
        });
        var all = Stopwatch.StartNew();
        string? error = null;
        try
        {
            await act();
            if (until is not null)
                while (!until())
                {
                    if (all.Elapsed > TimeSpan.FromSeconds(30)) { error = "30초가 지나도 끝나지 않음"; break; }
                    await Task.Delay(5);
                }
        }
        catch (Exception ex) { error = (ex.InnerException ?? ex).ToString(); }
        await IdleAsync();
        long total = all.ElapsedMilliseconds;
        Volatile.Write(ref stop, true);
        await ping;

        var problems = new List<string>();
        if (error is not null) problems.Add("오류: " + error);
        if (worst > StallLimitMs * _slowness) problems.Add($"{worst} ms 동안 멈춤(한도 {StallLimitMs * _slowness:0})");
        int elements = 0;
        if (root is not null)
        {
            elements = Count(root);
            if (elements > ElementLimit) problems.Add($"화면 요소 {elements:N0}개(한도 {ElementLimit:N0})");
            foreach (var (name, count) in FullLists(root)) problems.Add($"목록 {name}이(가) 항목 {count:N0}개를 한꺼번에 그림(한도 {ListLimit})");
        }
        Console.WriteLine($"{(problems.Count == 0 ? "   " : " ✗ ")}{worst,5} ms  {what}{(total > worst + 100 ? $"  (끝까지 {total} ms)" : "")}{(root is null ? "" : $"  요소 {elements:N0}")}");
        foreach (var p in problems)
        {
            Console.WriteLine("        → " + p);
            Failures.Add($"{what}: {p}");
        }
    }

    /// <summary>화면이 아니라 동작을 본다. 거짓이면 실패.</summary>
    public static void Expect(string what, bool ok, string detail = "")
    {
        Console.WriteLine($"{(ok ? "   " : " ✗ ")}   확인  {what}{(ok || detail.Length == 0 ? "" : " — " + detail)}");
        if (!ok) Failures.Add(what + (detail.Length == 0 ? "" : " — " + detail));
    }

    public static void Summary(TimeSpan took)
    {
        Console.WriteLine();
        if (!Failed) { Console.WriteLine($"화면 점검 통과 ({took.TotalSeconds:0}초)"); return; }
        Console.WriteLine($"화면 점검 실패 {Failures.Count}건 ({took.TotalSeconds:0}초)");
        foreach (var f in Failures) Console.WriteLine(" · " + f);
    }

    public static async Task IdleAsync() => await Application.Current.Dispatcher.InvokeAsync(() => { }, DispatcherPriority.ContextIdle);

    public static int Count(DependencyObject o)
    {
        int n = 1;
        for (int i = 0; i < VisualTreeHelper.GetChildrenCount(o); i++) n += Count(VisualTreeHelper.GetChild(o, i));
        return n;
    }

    public static IEnumerable<T> Find<T>(DependencyObject o) where T : DependencyObject
    {
        for (int i = 0; i < VisualTreeHelper.GetChildrenCount(o); i++)
        {
            var child = VisualTreeHelper.GetChild(o, i);
            if (child is T hit) yield return hit;
            foreach (var deeper in Find<T>(child)) yield return deeper;
        }
    }

    private static IEnumerable<(string Name, int Count)> FullLists(DependencyObject root) =>
        Find<Panel>(root).Where(p => p.IsItemsHost && p.Children.Count > ListLimit)
            .Select(p => (Name(ItemsControl.GetItemsOwner(p)), p.Children.Count));

    private static string Name(ItemsControl? list)
    {
        if (list is null) return "(이름 없음)";
        var path = System.Windows.Data.BindingOperations.GetBinding(list, ItemsControl.ItemsSourceProperty)?.Path?.Path;
        return $"'{(list.Name.Length > 0 ? list.Name : path ?? list.GetType().Name)}'({list.DataContext?.GetType().Name})";
    }

    /// <summary>사용자 화면에 안 보이게 화면 밖에서 연다.</summary>
    public static T OffScreen<T>(T window, double width = 1300, double height = 850) where T : Window
    {
        (window.WindowStartupLocation, window.Left, window.Top, window.Width, window.Height) = (WindowStartupLocation.Manual, -9000, 0, width, height);
        (window.ShowInTaskbar, window.ShowActivated) = (false, false);
        return window;
    }

    public static Window Host(object content, double width = 900, double height = 800) => OffScreen(new Window { Content = content }, width, height);
}
