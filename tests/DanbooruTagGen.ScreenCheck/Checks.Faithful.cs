using DanbooruTagGen.Core.Workbench.Reading;
using DanbooruTagGen.Llm;
using static DanbooruTagGen.ScreenCheck.Probe;

namespace DanbooruTagGen.ScreenCheck;

/// <summary>그림대로 보강(설계 2026-12-25): 첫 창의 칸(처음에는 켜짐 · JoyCaption만이면 회색 · [시작]에 실림), 설정의 처음 값(예전 설정 파일에 없어도 켜짐),
/// 그리고 앱이 만드는 문장 분석이 모두 그 값을 싣는지 — 켜면 글 모델 질문은 그림 먼저 · 좁은 후보 · "확실히 보이는 것만", JoyCaption 질문은 차례와 후보가 그대로.
/// 끄면 전과 같다. 모델은 켜지 않는다 — 가짜 모델에 들어온 질문만 본다.</summary>
internal static partial class Checks
{
    private const string PageReply = """{"text":[],"page_type":"illustration","scene":"A baker sets bread on a counter.","scene_ko":"제빵사가 빵을 진열한다.","story_ko":""}""";

    private static async Task FaithfulAsync(WorkbenchViewModel workbench, WorkJobViewModel job)
    {
        Section("그림대로 보강: 첫 창");
        var dialog = OffScreen(new ReadKindDialog(ImagesKind.Story, (_, m) => m.Direct ? new ReadCounts(4, 2, 0) : new ReadCounts(3, 0, 0),
            new ReadMode(LlmModels.Qwen3Vl8B.Id, Caption: true), null), 560, 720);
        await Do("창 열기", dialog.Show, dialog);
        var faithful = BoxStarting(dialog, "그림대로 보강");
        var models = Find<ComboBox>(dialog).Single();
        Expect("처음에는 켜짐", faithful is { IsChecked: true, IsEnabled: true });
        Expect("풀이에 견주는 법([모두 다시 읽기])", faithful.ToolTip is string tip && tip.Contains("[모두 다시 읽기]", StringComparison.Ordinal), $"{faithful.ToolTip}");
        await Do("JoyCaption만 고르기", () => models.SelectedIndex = LlmModels.Writers.Count, dialog);
        Expect("JoyCaption만이면 회색(고른 것은 남음)", faithful is { IsEnabled: false, IsChecked: true });
        await Do("글 모델 다시 고르기", () => models.SelectedIndex = 0, dialog);
        Expect("다시 켜짐", faithful.IsEnabled);
        await Do("끄기", () => faithful.IsChecked = false, dialog);
        await Do("[시작]", () => Find<Button>(dialog).Single(b => b.Content as string == "시작").RaiseEvent(new RoutedEventArgs(Button.ClickEvent)), _window);
        Expect("[시작]에 실림", dialog.Result is { Faithful: false }, $"{dialog.Result}");

        var off = OffScreen(new ReadKindDialog(ImagesKind.Separate, (_, _) => new ReadCounts(3, 0, 0), new ReadMode(LlmModels.Qwen3Vl8B.Id, Caption: false), null,
            faithful: false), 560, 720);
        await Do("지난번에 끈 창", off.Show, off);
        Expect("끈 것이 남음", BoxStarting(off, "그림대로 보강").IsChecked == false);
        off.Close();

        Section("그림대로 보강: 설정");
        Expect("처음 값은 켜짐", new Settings().FaithfulReading);
        var file = Path.Combine(AppPaths.AppDataDir, "faithful-" + Guid.NewGuid().ToString("N") + ".json");
        try
        {
            File.WriteAllText(file, "{}");
            Expect("예전 설정 파일(값 없음)도 켜짐", JsonStore.LoadOrDefault(file, new Settings()).FaithfulReading);
        }
        finally { File.Delete(file); }

        Section("그림대로 보강: 문장 분석이 그 값을 실음");
        var llm = workbench.Llm;
        bool was = llm.FaithfulReading;
        try
        {
            llm.FaithfulReading = true;
            var page = new RecordingChat(_ => PageReply);
            await Do("쪽 읽기(켬)", () => workbench.NewReader(page).ReadPageAsync(new byte[] { 1 }, null, default), _window);
            Expect("글 모델: 그림 먼저 · 좁은 후보", page.Asks.Count > 0 && page.Asks.All(a => a is { ImageFirst: true, TopP: 0.8, TopK: 20 }), Asked(page));
            Expect("글 모델: 확실히 보이는 것만", page.Asks.Count > 0 && page.Asks[0].User.Contains("mention only what you can clearly see", StringComparison.Ordinal));

            var caption = new RecordingChat(_ => CaptionText);
            await Do("JoyCaption 묘사(켬)", () => workbench.NewReader(caption).DescribeAsync(new byte[] { 1 }, default), _window);
            // 보강 값은 싣지 않는다 — JoyCaption은 제 권장값(top_p 0.9)으로(설계 2026-12-25)
            Expect("JoyCaption: 차례는 그대로 · 제 권장 후보", caption.Asks.Count > 0 && caption.Asks.All(a => a is { Plain: true, TopP: SentenceReading.CaptionTopP, TopK: null, ImageFirst: false }), Asked(caption));
            Expect("JoyCaption: 확실히 보이는 것만", caption.Asks.Count > 0 && caption.Asks[0].User.Contains("Mention only what you can clearly see", StringComparison.Ordinal));

            var link = workbench.Document.Meta.SceneLinks.First(l => SceneLinks.Resolve(workbench.Document.Recipe, l) is not null);
            var line = new RecordingChat(_ => """{"line":"A woman sets bread on the counter","line_ko":"빵을 놓는다"}""");
            var note = new PageNote(link.ImageId, "그림", new ImageReading { Scene = CaptionText });
            await Do("장면 문장(켬)", () => workbench.ComposePicturesAsync(line, new WorkbenchViewModel.Composing([note], [note]), job, default), _window);
            Expect("장면 문장 질문도 좁은 후보", line.Asks.Count > 0 && line.Asks.All(a => a is { TopP: 0.8, TopK: 20 }), Asked(line));

            llm.FaithfulReading = false;
            var plain = new RecordingChat(_ => PageReply);
            await Do("쪽 읽기(끔)", () => workbench.NewReader(plain).ReadPageAsync(new byte[] { 1 }, null, default), _window);
            Expect("끄면 전과 같음", plain.Asks.Count > 0 && plain.Asks.All(a => a is { ImageFirst: false, TopP: null, TopK: null })
                && plain.Asks[0].User == ReadingPrompts.Page(null), Asked(plain));
        }
        finally { llm.FaithfulReading = was; }
    }

    /// <summary>받은 질문들의 차례 · 후보 폭(틀렸을 때 보일 것).</summary>
    private static string Asked(RecordingChat chat) =>
        string.Join(" / ", chat.Asks.Select(a => $"그림 먼저 {a.ImageFirst} · top_p {a.TopP?.ToString() ?? "-"} · top_k {a.TopK?.ToString() ?? "-"} · 그대로 {a.Plain}"));
}
