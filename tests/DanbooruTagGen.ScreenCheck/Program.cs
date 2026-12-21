using DanbooruTagGen.ScreenCheck;

internal static class Program
{
    private static readonly TimeSpan GiveUpAfter = TimeSpan.FromMinutes(4);

    [STAThread]
    private static int Main(string[] args)
    {
        var repo = Path.GetFullPath(args.FirstOrDefault(a => !a.StartsWith('-')) ?? ".");
        if (!File.Exists(Path.Combine(repo, "data", "danbooru_tags.csv")))
        {
            Console.Error.WriteLine("저장소 폴더를 첫 인자로 주세요(data/danbooru_tags.csv가 있는 곳).");
            return 2;
        }
        var only = args.FirstOrDefault(a => a.StartsWith("--only="))?["--only=".Length..];
        var codePage = Console.OutputEncoding;
        Console.OutputEncoding = System.Text.Encoding.UTF8;
        var home = Path.Combine(Path.GetTempPath(), "DanbooruTagGen.ScreenCheck." + Environment.ProcessId);
        int exit = 1;
        try
        {
            AppPaths.MoveTo(home);   // 무엇보다 먼저 — 이 뒤로는 사용자의 자료 폴더를 읽지도 쓰지도 않는다
            if (AppPaths.RepoRoot is not null) throw new InvalidOperationException("점검 exe가 저장소 자료를 잡았습니다(출력 폴더 깊이를 확인).");
            // 창이 답을 기다리거나 끝나지 않는 일이 생겨도 빌드가 매달리지 않게
            _ = Task.Run(async () =>
            {
                await Task.Delay(GiveUpAfter);
                Console.WriteLine($"화면 점검이 {GiveUpAfter.TotalMinutes:0}분 안에 끝나지 않아 멈췄습니다(뜻밖의 창이 떠 있을 수 있음).");
                Environment.Exit(1);
            });
            // 앱의 화면 자원만 쓴다. 앱의 시작 절차(사용자 화면에 창 띄우기)는 하지 않는다.
            var app = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
            app.Resources = new ResourceDictionary { Source = new Uri("pack://application:,,,/DanbooruTagGen.App;component/AppResources.xaml") };
            app.DispatcherUnhandledException += (_, e) => { Probe.Expect("처리하지 못한 오류 없음", false, e.Exception.ToString()); e.Handled = true; };
            app.Dispatcher.InvokeAsync(async () =>
            {
                var watch = Stopwatch.StartNew();
                try { await Checks.RunAsync(repo, only); }
                catch (Exception ex) { Probe.Expect("점검이 끝까지 돎", false, ex.ToString()); }
                Probe.Summary(watch.Elapsed);
                app.Shutdown(Probe.Failed ? 1 : 0);
            });
            exit = app.Run();
        }
        finally
        {
            try { if (Directory.Exists(home)) Directory.Delete(home, recursive: true); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { Console.WriteLine("임시 폴더를 지우지 못함: " + home); }
            Console.OutputEncoding = codePage;
        }
        return exit;
    }
}
