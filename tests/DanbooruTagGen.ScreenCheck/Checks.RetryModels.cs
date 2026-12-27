using DanbooruTagGen.App.ViewModels.Fixing;
using DanbooruTagGen.App.Views.Fixing;
using DanbooruTagGen.Core.Fixing;
using DanbooruTagGen.Core.Workbench.Reading;
using static DanbooruTagGen.ScreenCheck.Probe;

namespace DanbooruTagGen.ScreenCheck;

/// <summary>다시 받을 모델 고르기(설계 2026-12-23): 글 모델 · JoyCaption · 둘 다(나란히 받아 [이걸로]). 모델은 켜지 않는다 — 가짜 호스트로.</summary>
internal static partial class Checks
{
    /// <summary>가짜: 글 모델은 "Qwen line for 키 n"(뜻 있음), JoyCaption은 "JoyCaption line for 키 n"(영어만 — 뜻이 빈다). 부른 차례를 남긴다.
    /// <see cref="NoReading"/>의 줄은 글 모델로 받을 수 없다. <see cref="Hold"/>가 있으면 글 모델 답을, <see cref="MeaningHold"/>가 있으면 뜻을 그때까지 붙든다.</summary>
    private sealed class FakeModelHost : IRetryModelHost
    {
        private int _count;
        public RetryModel Model { get; set; } = RetryModel.Both;
        public List<(object? Key, RetryModel Model)> Calls { get; } = new();
        public HashSet<object> NoReading { get; } = new();
        public TaskCompletionSource? Hold { get; set; }
        public TaskCompletionSource? MeaningHold { get; set; }
        public bool MeaningFails { get; set; }
        public List<string> Meanings { get; } = new();
        public int Delay { get; init; } = 5;

        public string NameOf(RetryModel model) => model == RetryModel.Writer ? "Qwen" : "JoyCaption";

        public bool CanRetryWith(FixRowViewModel row, RetryModel model) => model switch
        {
            RetryModel.Writer => row.Key is null || !NoReading.Contains(row.Key),
            RetryModel.Caption => true,
            _ => CanRetryWith(row, RetryModel.Writer) || CanRetryWith(row, RetryModel.Caption),
        };

        public bool CanRetry(FixRowViewModel row) => CanRetryWith(row, Model);
        public bool CanRefine(FixRowViewModel row) => true;

        public async Task<FixReply> RetryWithAsync(FixRowViewModel row, RetryModel model, CancellationToken ct)
        {
            Calls.Add((row.Key, model));
            await Task.Delay(Delay, CancellationToken.None);
            if (model == RetryModel.Writer && Hold is { } hold) await hold.Task;
            if (!CanRetryWith(row, model)) return FixReply.Failed("읽은 내용이 없습니다.");
            return new FixReply($"{NameOf(model)} line for {row.Key} {++_count}", model == RetryModel.Writer ? "Qwen 뜻" : "", null);
        }

        public async Task<FixReply> KoreanOfAsync(string en, CancellationToken ct)
        {
            Meanings.Add(en);
            await Task.Delay(Delay, CancellationToken.None);
            if (MeaningHold is { } hold) await hold.Task;
            return MeaningFails ? FixReply.Failed("뜻을 받지 못했습니다.") : new FixReply(null, MovedKo, null);
        }

        public Task<FixReply> RetryAsync(FixRowViewModel row, CancellationToken ct) =>
            RetryWithAsync(row, Model == RetryModel.Caption ? RetryModel.Caption : RetryModel.Writer, ct);

        public Task<FixReply> RefineAsync(FixRowViewModel row, string instruction, CancellationToken ct) => Task.FromResult(new FixReply($"{row.En} ({instruction})", "고침", null));
        public Task<FixReply> KoreanAsync(FixRowViewModel row, CancellationToken ct) => Task.FromResult(new FixReply(null, "뜻", null));
    }

    private const string RetryStart = "A woman reads a book by the window";
    private const string MovedKo = "옮긴 뜻";

    private static FixRowViewModel ModelRow(IFixHost host, string key) => new(new FixVersion(RetryStart, "창가에서 책을 읽는다", FixSource.First), host, _main.FixInstructions, key);

    private static async Task RetryChoicesAsync()
    {
        Section("다시 받을 모델: 둘 다 나란히");
        var host = new FakeModelHost();
        var a = ModelRow(host, "a");
        var b = ModelRow(host, "b");
        var c = ModelRow(host, "c");
        var d = ModelRow(host, "d");
        var panel = new StackPanel();
        foreach (var row in new[] { a, b, c, d }) panel.Children.Add(new FixRowView { DataContext = row, Margin = new Thickness(0, 0, 0, 12) });
        var window = Host(panel, 900, 700);
        await Do("창 열기", window.Show, window);

        await Do("둘 다 받기", () => a.RetryCommand.ExecuteAsync(null), window);
        Expect("JoyCaption 먼저 · 두 모델 문장이 고를 것으로 · 지금 문장은 그대로", a.Choices.Count == 2 && a.Choices[0] is { Label: "JoyCaption", CanPick: true } && a.Choices[1] is { Label: "Qwen", CanPick: true }
            && a.En == RetryStart && !a.IsChanged && host.Calls.Select(x => x.Model).SequenceEqual([RetryModel.Caption, RetryModel.Writer]),
            $"{a.Choices.Count}개 · {a.En} · {string.Join(",", host.Calls.Select(x => x.Model))}");
        Expect("JoyCaption 문장에 글 모델이 옮긴 뜻(글 모델 문장의 뜻은 그대로)", a.Choices[0].Ko == MovedKo && a.Choices[1].Ko == "Qwen 뜻"
            && host.Meanings.SequenceEqual([a.Choices[0].En!]) && !a.IsBusy && a.Message.StartsWith("고를 문장입니다", StringComparison.Ordinal), $"{a.Choices[0].Ko} · {a.Message}");
        var view = Find<FixRowView>(window).First(v => ReferenceEquals(v.DataContext, a));
        var picks = Find<Button>(view).Where(x => x.Content as string == "이걸로" && x.IsVisible).ToList();
        Expect("[이걸로] 둘이 나란히(같은 높이, 왼쪽이 JoyCaption)", picks.Count == 2
            && Math.Abs(picks[0].TranslatePoint(new Point(), view).Y - picks[1].TranslatePoint(new Point(), view).Y) < 1
            && picks[0].TranslatePoint(new Point(), view).X < picks[1].TranslatePoint(new Point(), view).X, $"{picks.Count}개");
        Expect("두 문장과 뜻이 보임", Find<TextBlock>(view).Count(t => t.IsVisible && t.Text.StartsWith("Qwen line for a", StringComparison.Ordinal)) == 1
            && Find<TextBlock>(view).Any(t => t.IsVisible && t.Text == MovedKo));
        await Do("JoyCaption 것 고르기", () => picks[0].Command.Execute(picks[0].CommandParameter), window);
        Expect("고른 문장이 새 판(옮긴 뜻과 함께) · 고를 것은 사라짐", a.En.StartsWith("JoyCaption line for a", StringComparison.Ordinal) && a.Ko == MovedKo && !a.KoStale && a.Choices.Count == 0
            && a.Current.Source == FixSource.Retry && a.History.Versions.Count == 2 && !Find<Button>(view).Any(x => x.Content as string == "이걸로" && x.IsVisible), a.En);
        await Do("↶", () => a.UndoCommand.Execute(null), window);
        Expect("↶로 처음 문장", a.En == RetryStart && !a.IsChanged, a.En);

        host.NoReading.Add("b");
        int meanings = host.Meanings.Count;
        await Do("읽은 내용 없는 줄 둘 다 받기", () => b.RetryCommand.ExecuteAsync(null), window);
        Expect("글 모델 쪽은 까닭 · JoyCaption 쪽은 고를 수 있음", b.Choices.Count == 2 && b.Choices[1] is { CanPick: false, Failure: "읽은 내용이 없습니다." } && b.Choices[0].CanPick,
            string.Join(" / ", b.Choices.Select(x => x.Failure ?? x.En)));
        Expect("글 모델이 못 받았으면 뜻은 묻지 않음(모델을 바꿔 끼우지 않는다)", host.Meanings.Count == meanings && b.Choices[0].Ko.Length == 0, $"{host.Meanings.Count - meanings}번");
        var bView = Find<FixRowView>(window).First(v => ReferenceEquals(v.DataContext, b));
        Expect("까닭이 보이고 그쪽 [이걸로]는 누를 수 없음", Find<TextBlock>(bView).Any(t => t.IsVisible && t.Text == "읽은 내용이 없습니다.")
            && Find<Button>(bView).Count(x => x.Content as string == "이걸로" && x.IsVisible && x.IsEnabled) == 1);
        await Do("닫기", () => b.DropChoicesCommand.Execute(null), window);
        Expect("닫으면 고를 것만 사라지고 문장은 그대로", b.Choices.Count == 0 && b.En == RetryStart && !b.IsChanged);

        host.Hold = new TaskCompletionSource();
        Task running = Task.CompletedTask;
        meanings = host.Meanings.Count;
        await Do("글 모델 답을 붙든 채 둘 다 받기", () => { running = c.RetryCommand.ExecuteAsync(null); return Task.CompletedTask; }, window, until: () => c.Choices.Count == 1 && c.IsBusy);
        await Do("받는 중에 JoyCaption 것 고르기", () => c.PickCommand.Execute(c.Choices[0]), window);
        host.Hold.SetResult();
        await Do("늦은 답 기다리기", () => running, window);
        Expect("늦게 온 글 모델 답은 붙지 않고 뜻도 묻지 않음", c.Choices.Count == 0 && c.En.StartsWith("JoyCaption line for c", StringComparison.Ordinal) && !c.IsBusy
            && host.Meanings.Count == meanings && c.KoStale, $"{c.Choices.Count} · {c.En}");
        host.Hold = null;

        host.Model = RetryModel.Writer;
        await Do("글 모델 하나로 받기", () => c.RetryCommand.ExecuteAsync(null), window);
        Expect("모델 하나면 예전처럼 바로 바꿈", c.Choices.Count == 0 && c.En.StartsWith("Qwen line for c", StringComparison.Ordinal) && c.History.Versions.Count == 3, c.En);
        host.Model = RetryModel.Caption;
        await Do("JoyCaption 하나로 받기", () => c.RetryCommand.ExecuteAsync(null), window);
        Expect("JoyCaption으로 바로 바꿈 · 뜻은 [뜻 받기]로(모델을 바꿔 끼우지 않는다)", c.Choices.Count == 0 && c.En.StartsWith("JoyCaption line for c", StringComparison.Ordinal)
            && c.KoStale && host.Meanings.Count == meanings, c.En);

        host.Model = RetryModel.Both;
        host.MeaningHold = new TaskCompletionSource();
        Task meaning = Task.CompletedTask;
        await Do("뜻을 붙든 채 둘 다 받기", () => { meaning = d.RetryCommand.ExecuteAsync(null); return Task.CompletedTask; }, window,
            until: () => host.Meanings.Count > meanings && d.IsBusy);
        Expect("뜻 받는 중임을 알림", d.Choices.Count == 2 && d.Message == "JoyCaption 문장의 뜻 받는 중…", d.Message);
        await Do("뜻 받는 중에 JoyCaption 것 고르기", () => d.PickCommand.Execute(d.Choices[0]), window);
        host.MeaningHold.SetResult();
        await Do("늦은 뜻 기다리기", () => meaning, window);
        Expect("늦게 온 뜻은 붙지 않음 · [뜻 받기]로", d.Choices.Count == 0 && d.En.StartsWith("JoyCaption line for d", StringComparison.Ordinal) && d.KoStale && !d.IsBusy,
            $"{d.Choices.Count} · {d.Ko}");
        host.MeaningHold = null;
        host.MeaningFails = true;
        await Do("뜻을 못 받는 둘 다 받기", () => d.RetryCommand.ExecuteAsync(null), window);
        Expect("JoyCaption 것은 뜻 없이 고를 수 있음 · 알림", d.Choices.Count == 2 && d.Choices[0] is { CanPick: true, Ko.Length: 0 }
            && d.Message.EndsWith("JoyCaption 문장의 뜻은 받지 못했습니다([이걸로] 뒤 [뜻 받기]).", StringComparison.Ordinal), d.Message);
        host.MeaningFails = false;
        window.Close();

        await RetryWindowAsync();
    }

    private static async Task RetryWindowAsync()
    {
        Section("다시 받을 모델: 문장 확인 창");
        const RetryModel W = RetryModel.Writer, C = RetryModel.Caption;
        var host = new FakeModelHost { Model = W };
        host.NoReading.Add("r5");
        var changes = new List<RetryModel>();
        var rows = Enumerable.Range(0, 6).Select(i => new ReviewRow($"r{i}", $"{i:000}.png", ModelRow(host, $"r{i}"), _ => null)).ToList();
        var setup = new ReviewSetup(rows, _ => (null, false), EmptyDoubts)
        {
            RetryOptions = [new(W, "Qwen", "읽은 내용으로"), new(C, "JoyCaption", "그림을 다시 봄"), new(RetryModel.Both, "둘 다", "나란히 보고 고르기")],
            RetryModel = W,
            RetryModelChanged = m => { host.Model = m; changes.Add(m); },
        };
        var window = OffScreen(new SentenceReviewWindow(setup), 920, 760);
        await Do("창 열기", window.Show, window);
        await Do("전체 보기", () => window.ShowRows(ReviewFilter.All), window);
        var picker = Find<ComboBox>(window).FirstOrDefault(x => x.Items.Count == 3 && x.Items[0] is RetryOption);
        await BulkRowLayoutAsync(window);
        Expect("고르기 셋 · 처음은 글 모델", window.RetryModelShown && picker is { SelectedItem: RetryOption { Model: W }, IsVisible: true }, $"{picker?.SelectedItem}");
        Expect("읽은 내용 없는 줄은 글 모델로 [다시 받기] 없음", !rows[5].Fix.CanRetry && rows[0].Fix.CanRetry);
        await Do("JoyCaption 고르기", () => window.RetryModel = C, window);
        Expect("바꾸면 알리고 줄 버튼이 다시 맞음", changes.SequenceEqual([C]) && rows[5].Fix.CanRetry && picker?.SelectedItem is RetryOption { Model: C }, string.Join(",", changes));

        await Do("둘 다 고르기", () => window.RetryModel = RetryModel.Both, window);
        var progress = new List<string>();
        window.BulkProgress += progress.Add;
        host.Calls.Clear();
        await Do("고른 줄 넷 둘 다 받기", () => window.RetryRows(rows.Take(4).ToList()), window);
        Expect("모든 줄을 JoyCaption으로 받은 뒤 글 모델로(모델 바꾸기 한 번)", host.Calls.Select(x => x.Model).SequenceEqual([C, C, C, C, W, W, W, W])
            && host.Calls.Take(4).Select(x => x.Key as string).SequenceEqual(["r0", "r1", "r2", "r3"]), string.Join(",", host.Calls.Select(x => $"{x.Key}:{x.Model}")));
        Expect("줄마다 고를 문장 둘 · 지금 문장 그대로 · JoyCaption 문장에 뜻", rows.Take(4).All(r => r.Fix.Choices.Count == 2 && r.Fix.En == RetryStart && !r.Fix.IsChanged
            && r.Fix.Choices[0] is { Label: "JoyCaption", Ko: MovedKo }) && host.Meanings.Count == 4);
        Expect("진행 글은 모델 이름과 n/m · 뜻 · 끝 글", progress.Contains("다시 받는 중(JoyCaption) 1/4") && progress.Contains("다시 받는 중(Qwen) 4/4")
            && progress.Contains("뜻 받는 중(JoyCaption 문장) 4/4")
            && progress.IndexOf("다시 받는 중(Qwen) 4/4") < progress.IndexOf("뜻 받는 중(JoyCaption 문장) 1/4")
            && progress.Last().StartsWith("4줄에 두 모델의 문장을 받았습니다", StringComparison.Ordinal), string.Join(" · ", progress));

        host.Calls.Clear();
        host.Hold = new TaskCompletionSource();
        Task bulk = Task.CompletedTask;
        int bulkMeanings = host.Meanings.Count;
        await Do("글 모델 차례에서 붙든 채 넷 둘 다 받기", () => { bulk = window.RetryRows(rows.Take(4).ToList()); return Task.CompletedTask; }, window,
            until: () => host.Calls.Count(x => x.Model == W) == 1);
        await Do("셋째 줄은 JoyCaption 것을 미리 고름", () => rows[2].Fix.PickCommand.Execute(rows[2].Fix.Choices[0]), window);
        host.Hold.SetResult();
        await Do("나머지 기다리기", () => bulk, window);
        host.Hold = null;
        Expect("고른 줄은 글 모델 차례와 뜻을 건너뜀", host.Calls.Where(x => x.Model == W).Select(x => x.Key as string).SequenceEqual(["r0", "r1", "r3"])
            && rows[2].Fix.Choices.Count == 0 && rows[2].Fix.En.StartsWith("JoyCaption line for r2", StringComparison.Ordinal) && host.Meanings.Count == bulkMeanings + 3,
            string.Join(",", host.Calls.Select(x => $"{x.Key}:{x.Model}")));

        host.Calls.Clear();
        await Do("보이는 줄 다시 받기", window.RetryShown, window);
        Expect("보이는 줄 다시 받기는 늘 글 모델로 바로(읽은 내용 없는 줄은 뺌)", host.Calls.Count == 5 && host.Calls.All(x => x.Model == W)
            && rows.Take(5).All(r => r.Fix.Choices.Count == 0 && r.Fix.En.StartsWith("Qwen line", StringComparison.Ordinal)), string.Join(",", host.Calls.Select(x => $"{x.Key}:{x.Model}")));

        await Do("한 줄 둘 다 받기", () => rows[1].Fix.RetryCommand.ExecuteAsync(null), window);
        var now = rows[1].Fix.En;
        await Do("고르지 않고 넣기", () => window.Finish(), window);
        Expect("고르지 않은 줄은 지금 문장을 넣음", window.Choice is { } choice && choice.Lines["r1"].En == now && rows[1].Fix.Choices.Count == 2, window.Choice?.Lines["r1"].En ?? "(없음)");
    }

    /// <summary>아래 버튼 줄(사용자 지적 2026-12-28 — 창 폭 940에서 안내 글이 한 글자씩 꺾여 줄이 세로로 길어졌다): 폭이 어떻든 버튼은 한 줄 높이,
    /// 안내 글은 한 줄로 다 보이고(자리가 없으면 다음 줄로), 줄 안의 것은 창 밖으로 나가지 않는다.</summary>
    private static async Task BulkRowLayoutAsync(SentenceReviewWindow window)
    {
        double width = window.Width;
        var hint = Find<TextBlock>(window).Single(t => t.Text == SentenceReviewWindow.BulkHintText);
        var row = (Panel)hint.Parent;
        // 창 안쪽과 견준다 — 가로로 늘어놓기만 하는 줄은 넘치면 제 폭도 같이 늘어나 줄과 견주면 늘 안에 있다
        var inside = (FrameworkElement)window.Content;
        foreach (var w in new[] { 1400.0, 940, 920, 640 })
        {
            await Do($"창 폭 {w}", () => window.Width = w, window);
            var items = row.Children.OfType<FrameworkElement>().Where(e => e.IsVisible).ToList();
            var tall = items.OfType<Button>().Where(x => x.ActualHeight > 32).Select(x => $"{x.Content}({x.ActualHeight:0})").ToList();
            var probe = new TextBlock { Text = hint.Text, FontFamily = hint.FontFamily, FontSize = hint.FontSize };
            probe.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
            var outside = items.Where(e => e.TranslatePoint(new Point(e.ActualWidth, 0), inside).X > inside.ActualWidth + 0.5).Select(e => e.GetType().Name).ToList();
            Expect($"폭 {w}: 버튼 한 줄 높이 · 안내 글 한 줄로 다 보임 · 창 안", tall.Count == 0 && hint.ActualHeight < 24 && hint.ActualWidth + 0.5 >= probe.DesiredSize.Width && outside.Count == 0,
                $"높은 버튼 {string.Join(", ", tall)} · 글 {hint.ActualWidth:0}×{hint.ActualHeight:0}/{probe.DesiredSize.Width:0} · 밖 {string.Join(", ", outside)} · 줄 높이 {row.ActualHeight:0}");
        }
        await Do("창 폭 되돌리기", () => window.Width = width, window);
    }

    /// <summary>작업대의 진짜 호스트: 고르기 셋(글 모델 이름), 글 모델은 읽은 내용이 있는 그림만 · JoyCaption은 원본이 있는 그림만, 고른 값은 기억.</summary>
    private static async Task RetryWorkbenchAsync(WorkbenchViewModel workbench, SceneBundleViewModel bundle)
    {
        Section("다시 받을 모델: 작업대");
        const RetryModel W = RetryModel.Writer, C = RetryModel.Caption, B = RetryModel.Both;
        Expect("처음 값: 기억이 없거나 모르는 값이면 받은 방식대로", WorkbenchViewModel.FirstRetryModel(null, direct: false) == W && WorkbenchViewModel.FirstRetryModel(null, direct: true) == C
            && WorkbenchViewModel.FirstRetryModel("both", direct: true) == B && WorkbenchViewModel.FirstRetryModel("모름", direct: false) == W);
        var recipe = workbench.Document.Recipe;
        var slot = (AlternativeSlot)recipe.Slots[bundle.SlotIndex];
        string ImageOf(int g) => workbench.Document.Meta.SceneLinks.First(l => SceneLinks.Resolve(recipe, l) == slot.Groups[g]).ImageId;
        var (read, unread) = (Image(workbench, ImageOf(30)), Image(workbench, ImageOf(31)));
        static ReviewRow Row(ReviewSetup setup, string id) => setup.Rows.First(r => r.ImageId == id);
        var file = Path.Combine(Path.GetTempPath(), "다시받기-" + Guid.NewGuid().ToString("N") + ".png");
        File.WriteAllBytes(file, [0]);
        var llm = workbench.Llm;
        var remembered = llm.RetryModel;
        var saved = (read.Reading, read.SourcePath, unread.Reading, unread.SourcePath);
        slot.Groups[30].Tags.Insert(0, "(A woman reads a book by the window:1.7)");
        slot.Groups[31].Tags.Insert(0, "(A woman sits on a bench in the park:1.7)");
        workbench.Commit("점검 문장");
        try
        {
            read.Reading = new ImageReading { Scene = "A woman reads by the window." };
            unread.Reading = null;
            read.SourcePath = unread.SourcePath = file;
            llm.RetryModel = null;
            workbench.RetryModelsReadyOverride = true;
            await using var session = workbench.ChipSession();
            var setup = workbench.PlacedReviewOf(bundle.SlotIndex, [30, 31], session)!.Setup;
            Expect("둘 다 받아 두었으면 고르기 셋 · 글 모델 이름 · 처음은 글 모델", setup.RetryOptions.Select(o => o.Model).SequenceEqual([W, C, B])
                && setup.RetryOptions[0].Name == llm.Writer.Name && setup.RetryModel == W, string.Join(", ", setup.RetryOptions));
            Expect("글 모델은 읽은 내용이 있는 그림만", Row(setup, read.Id).Fix.CanRetry && !Row(setup, unread.Id).Fix.CanRetry);
            setup.RetryModelChanged!(C);
            Expect("JoyCaption은 원본이 있으면 · 고른 값을 기억", Row(setup, unread.Id).Fix.CanRetry && llm.RetryModel == "caption" && _main.Settings.ReviewRetryModel == "caption");
            setup.RetryModelChanged!(B);
            unread.SourcePath = null;
            var again = workbench.PlacedReviewOf(bundle.SlotIndex, [30, 31], session)!.Setup;
            Expect("다시 열면 기억한 값 · 원본도 읽은 내용도 없는 그림은 [다시 받기] 없음", again.RetryModel == B && Row(again, read.Id).Fix.CanRetry && !Row(again, unread.Id).Fix.CanRetry);
            workbench.RetryModelsReadyOverride = false;
            var single = workbench.PlacedReviewOf(bundle.SlotIndex, [30, 31], session)!.Setup;
            Expect("하나만 받아 두었으면 고르기 없이 예전처럼 글 모델", single.RetryOptions.Count == 0 && Row(single, read.Id).Fix.CanRetry && !Row(single, unread.Id).Fix.CanRetry);
        }
        finally
        {
            workbench.RetryModelsReadyOverride = null;
            llm.RetryModel = remembered;
            (read.Reading, read.SourcePath, unread.Reading, unread.SourcePath) = saved;
            workbench.UndoCommand.Execute(null);
            File.Delete(file);
        }
    }
}
