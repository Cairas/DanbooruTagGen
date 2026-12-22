using DanbooruTagGen.App.Services;
using DanbooruTagGen.Core.Workbench.Reading;
using DanbooruTagGen.Tagging;
using static DanbooruTagGen.ScreenCheck.Probe;

namespace DanbooruTagGen.ScreenCheck;

/// <summary>이미지 넣기 · 문장 분석을 모델 없이 돌린다: 끝난 것부터 채워지는가, 결과가 한꺼번에 넣은 것과 같은가, 도중에 꺼져도 남는가, 진행이 보이는가.</summary>
internal static partial class Checks
{
    private static async Task ImportAsync()
    {
        const int first = 100, more = 50;
        Section($"이미지 {first}장 넣기");
        await TabAsync(MainViewModel.WorkbenchTabIndex, "컨셉 작업대");
        var workbench = _main.Workbench!;
        workbench.Tagger = new FakeTagger(_main.Settings, _data);
        workbench.Document.MarkSaved();   // 앞의 점검이 남긴 변경은 묻지 않고 버린다
        await Do("새 컨셉", () => workbench.NewCommand.ExecuteAsync(null), _window);
        var files = Pictures(first + more);
        int Cards() => workbench.SceneBundles.Sum(b => b.Cards.Count);

        int halfway = 0, strips = 0;
        string strip = "";
        using (Watch(() =>
               {
                   if (Cards() is > 0 and < first) halfway = Math.Max(halfway, Cards());
                   if (_main.Progress.Shown.FirstOrDefault() is { } job) { strips++; strip = $"{job.Title} {job.CountText} · {job.TimeText}"; }
               }))
            await Do("분석해서 채우기", () => workbench.AnalyzeFilesCoreAsync(files.Take(first).ToList(), 0), _window);
        Expect("끝나기 전에 끝난 그림부터 보임", halfway > 0);
        Expect($"진행이 보임({strip})", strips > 0 && strip.Contains('/'));
        Expect("끝나면 진행이 사라짐", _main.Progress.Shown.Count == 0 && !workbench.IsAnalyzing);
        Expect("카드가 모두 있음", Cards() == first, $"{Cards()}장");
        Expect("썸네일이 모두 있음", workbench.Document.Meta.Images.All(i => File.Exists(WorkbenchStore.ThumbPath(AppPaths.WorkbenchDir, workbench.Document.Recipe.Id, i.Id))));
        var once = WorkbenchDocument.CreateNew(workbench.Document.Recipe.Name);
        once.Recipe.Id = workbench.Document.Recipe.Id;
        WorkbenchAssembler.AddAnalyzed(once.Recipe, once.Meta, workbench.Document.Meta.Images.ToList(), 0, workbench.Context);
        Expect("한꺼번에 넣은 것과 결과가 같음", WorkbenchDocument.Serialize(once.Recipe) == WorkbenchDocument.Serialize(workbench.Document.Recipe));
        Expect("되돌리기 한 번에 모두 빠짐", workbench.Document.Undo() && workbench.Document.Meta.Images.Count == 0 && !workbench.Document.CanUndo);
        workbench.RedoCommand.Execute(null);

        // 넣는 동안 고치기: 고친 것이 남고, 그림은 한 번씩만 들어간다. 진행 표시는 꺼 둔다.
        var choice = _main.Progress.Choices.First(c => c.Kind == WorkKind.ImageImport);
        choice.IsOn = false;
        strips = 0;
        string? edited = null;
        using (Watch(() =>
               {
                   strips += _main.Progress.Shown.Count;
                   if (edited is not null || Cards() <= first) return;
                   edited = workbench.SceneBundles[0].Cards[1].Chips[0].Raw;
                   workbench.RemoveChip(workbench.SceneBundles[0].Cards[1].Chips[0]);
               }))
            await Do($"{more}장 더 넣으며 고치기", () => workbench.AnalyzeFilesCoreAsync(files.Skip(first).ToList(), 0), _window);
        choice.IsOn = true;
        Expect("도중에 고침", edited is not null);
        Expect("고친 것이 그대로", edited is not null && workbench.SceneBundles[0].Cards[1].Chips.All(c => c.Raw != edited));
        Expect("그림이 한 번씩만 들어감", Cards() == first + more && workbench.Document.Meta.Images.Select(i => i.Id).Distinct().Count() == workbench.Document.Meta.Images.Count
            && workbench.Document.Meta.Images.Count == first + more, $"카드 {Cards()}장 · 그림 {workbench.Document.Meta.Images.Count}장");
        Expect("진행 표시를 끄면 안 보임", strips == 0);

        await workbench.SimilarSearch;
        Expect("서로 다른 그림을 비슷하다고 알리지 않음", !workbench.HasSimilar && !workbench.HasSkippedSame, workbench.SimilarText);

        await RepeatsAsync(workbench, files);
        await ReadingAsync(workbench);
        await ReadingWindowAsync(workbench);
    }

    /// <summary>똑같은 그림은 건너뛰고, 거의 같은 그림은 찾아서 고른 것만 카드째 뺀다.</summary>
    private static async Task RepeatsAsync(WorkbenchViewModel workbench, IReadOnlyList<string> files)
    {
        Section("겹치는 그림");
        int Cards() => workbench.SceneBundles.Sum(b => b.Cards.Count);
        int Images() => workbench.Document.Meta.Images.Count;
        int cards = Cards(), steps = workbench.Document.ChangeCount;

        await Do("똑같은 그림 3장 다시 넣기", () => workbench.AnalyzeFilesCoreAsync(files.Take(3).ToList(), 0), _window);
        Expect("건너뛰고 알림", Cards() == cards && workbench.Document.ChangeCount == steps && workbench.HasSkippedSame && workbench.SkippedSameText.Contains("3장"), workbench.SkippedSameText);
        await Do("그래도 넣기", () => workbench.AddSkippedSameCommand.ExecuteAsync(null), _window);
        Expect("넣고 알림이 사라짐", Cards() == cards + 3 && !workbench.HasSkippedSame, $"{Cards()}장");

        var small = Enumerable.Range(10, 2).Select(i =>
        {
            var path = Path.Combine(Path.GetDirectoryName(files[0])!, $"작은 그림 {i:000}.jpg");
            File.WriteAllBytes(path, FakeData.Picture(i, 600, 800));
            return path;
        }).ToList();
        await Do("크기만 다른 그림 2장 넣기", () => workbench.AnalyzeFilesCoreAsync(small, 0), _window);
        await workbench.SimilarSearch;
        Expect("방금 넣은 것이 든 묶음만 알림", workbench.HasSimilar && workbench.SimilarText.Contains("2묶음(4장)"), workbench.SimilarText);
        workbench.UndoCommand.Execute(null);
        Expect("되돌리면 알림도 사라짐", !workbench.HasSimilar);
        workbench.RedoCommand.Execute(null);

        int before = Images();
        var groups = (await workbench.SearchSimilarAsync(workbench.Document.Meta.KeptTogether))!;
        Expect("앞에 넣은 똑같은 것까지 모두 찾음", groups.Count == 5 && groups.All(g => g.AllSame && g.Pictures.Count == 2), $"{groups.Count}묶음");
        var choice = await ChooseAsync(workbench.SimilarWindow(groups), null);
        await Do("고른 5장 빼기", () => workbench.ApplySimilarAsync(choice), _window);
        Expect("그림과 카드가 함께 빠짐", Images() == before - 5 && Cards() == cards && !workbench.HasOrphans && !workbench.HasSimilar, $"그림 {Images()}장 · 카드 {Cards()}장");
        workbench.UndoCommand.Execute(null);
        Expect("되돌리기 한 번에 돌아옴", Images() == before && Cards() == cards + 5);

        choice = await ChooseAsync(workbench.SimilarWindow(groups), "KeepAll");
        await Do("모두 남기기", () => workbench.ApplySimilarAsync(choice), _window);
        Expect("남긴 것은 다시 찾지 않음", Images() == before && (await workbench.SearchSimilarAsync(workbench.Document.Meta.KeptTogether))!.Count == 0);
    }

    /// <summary>견주는 창을 띄워 <paramref name="button"/>(있으면)과 끝내기 버튼을 누르고, 고른 것을 돌려준다.</summary>
    private static async Task<SimilarChoice> ChooseAsync(SimilarPicturesWindow window, string? button)
    {
        void Press(string name) => ((Button)window.FindName(name)).RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Primitives.ButtonBase.ClickEvent));
        await Do("견주는 창 열기", OffScreen(window, 920, 760).Show, window);
        if (button is not null) Press(button);
        Press("Finish");
        return window.Choice!;
    }

    private static async Task ReadingAsync(WorkbenchViewModel workbench)
    {
        Section("문장 분석");
        const int stopAt = WorkbenchViewModel.StoreEvery * 2 + 5;
        var readings = new Dictionary<string, ImageReading>();
        var failures = new List<string>();
        var steps = workbench.Document.ChangeCount;
        using var job = _main.Progress.Begin(WorkKind.SentenceReading, "문장 분석");
        await Do($"그림 읽기(도중에 끊김)", async () =>
        {
            try { await workbench.ReadPagesAsync(new FakeChat(stopAt), workbench.Document.Meta.Images.ToList(), 0.35f, readings, failures, job, default); }
            catch (OperationCanceledException) { }
        }, _window);
        int saved = 0;
        for (int i = 0; i < 20 && saved < WorkbenchViewModel.StoreEvery * 2; i++)   // 앞의 것을 쓰는 중이면 1초 뒤에 다시 쓴다
        {
            await Task.Delay(200);
            workbench.WaitForDraftWrite();
            saved = WorkbenchStore.LoadDraft(AppPaths.WorkbenchDir)?.Meta.Images.Count(x => x.Reading is not null) ?? 0;
        }
        Expect($"{WorkbenchViewModel.StoreEvery}장마다 임시 저장됨", saved == WorkbenchViewModel.StoreEvery * 2 && failures.Count == 0, $"{saved}장 · 실패 {failures.Count}장");
        Expect("읽는 동안에는 되돌리기 단계가 안 생김", workbench.Document.ChangeCount == steps);
    }

    /// <summary>화면이 도는 동안 자주 들여다본다. Dispose하면 그만.</summary>
    private static Watcher Watch(Action look) => new(look);

    private sealed class Watcher : IDisposable
    {
        private readonly DispatcherTimer _timer;
        public Watcher(Action look)
        {
            _timer = new DispatcherTimer(TimeSpan.FromMilliseconds(50), DispatcherPriority.Background, (_, _) => look(), Dispatcher.CurrentDispatcher);
            _timer.Start();
        }
        public void Dispose() => _timer.Stop();
    }


    private static List<string> Pictures(int count)
    {
        var folder = Path.Combine(AppPaths.AppDataDir, "pictures");
        Directory.CreateDirectory(folder);
        var paths = Enumerable.Range(0, count).Select(i => Path.Combine(folder, $"그림 {i:000}.jpg")).ToList();
        Parallel.For(0, count, i => File.WriteAllBytes(paths[i], FakeData.Picture(i, 1200, 1600)));
        return paths;
    }

    /// <summary>모델 대신 정해진 점수를 돌려준다.</summary>
    private sealed class FakeTagger(Settings settings, FakeData data) : TaggerService(AppPaths.ModelsDir, settings)
    {
        private int _count;
        public override bool ModelReady => true;

        public override async Task<AnalyzedImage> AnalyzeAsync(string imagePath, PixelBuffer pixels, CancellationToken ct)
        {
            await Task.Delay(40, ct);
            var image = data.Image(_count++);
            image.DisplayName = Path.GetFileNameWithoutExtension(imagePath);
            return image;
        }
    }

    private sealed class FakeChat(int stopAt) : ILlmChat
    {
        private int _asked;

        public Task<ChatReply> AskAsync(ChatAsk ask, CancellationToken ct) => ++_asked > stopAt
            ? throw new OperationCanceledException()
            : Task.FromResult(new ChatReply("""{"text":[],"page_type":"illustration","scene":"A baker sets bread on a counter.","scene_ko":"제빵사가 빵을 진열한다.","story_ko":""}""", "stop"));
    }
}
