using System.IO;
using DanbooruTagGen.App.ViewModels.Fixing;
using DanbooruTagGen.Core.Workbench.Reading;
using DanbooruTagGen.Llm;
using static DanbooruTagGen.ScreenCheck.Probe;

namespace DanbooruTagGen.ScreenCheck;

/// <summary>문장 쓸 때 그림도 보기(설계 2026-12-24): 첫 창의 칸(지난번 것이 남음 · JoyCaption만이면 회색 · [시작]에 실림)과 단계 순서 —
/// 이어지는 작품은 글 단계(줄거리 · 전제) 다음 그림 단계(장면 문장 · 다듬기), 서로 다른 그림은 그림 단계만. 줄 요청에는 그 그림이 붙고 다듬기는 글만.
/// 모델은 켜지 않는다 — 단계마다 가짜 모델을 끼운다(<see cref="WorkbenchViewModel.RunOverride"/>).</summary>
internal static partial class Checks
{
    private const string SeenLine = "A woman kneels on the bakery floor beside the counter and holds a tray of bread.";
    private const string GuessedLine = "She seems to kneel on the bakery floor beside the counter and holds a tray of bread.";
    private const string SeenKo = "빵집 바닥에 무릎을 꿇고 빵 쟁반을 든다";

    private static CheckBox JoyBox(Window dialog) => BoxStarting(dialog, "그림 묘사에 JoyCaption");

    private static CheckBox BoxStarting(Window dialog, string text) =>
        Find<CheckBox>(dialog).Single(c => c.Content is TextBlock t && t.Text.StartsWith(text, StringComparison.Ordinal));

    private static async Task SeePictureAsync(WorkbenchViewModel workbench, WorkJobViewModel job)
    {
        Section("문장 쓸 때 그림도 보기: 첫 창");
        var dialog = OffScreen(new ReadKindDialog(ImagesKind.Story, (_, m) => m.Direct ? new ReadCounts(4, 2, 0) : new ReadCounts(3, 0, 0),
            new ReadMode(LlmModels.Qwen3Vl8B.Id, Caption: true), null, seePicture: true), 560, 680);
        await Do("창 열기", dialog.Show, dialog);
        var see = BoxStarting(dialog, "문장 쓸 때 그림도 보기");
        var models = Find<ComboBox>(dialog).Single();
        Expect("지난번에 고른 것이 남음", see is { IsChecked: true, IsEnabled: true });
        await Do("JoyCaption만 고르기", () => models.SelectedIndex = LlmModels.Writers.Count, dialog);
        Expect("JoyCaption만이면 회색(고른 것은 남음)", see is { IsEnabled: false, IsChecked: true });
        await Do("글 모델 다시 고르기", () => models.SelectedIndex = 0, dialog);
        Expect("다시 켜짐", see.IsEnabled);
        await Do("[시작]", () => Find<Button>(dialog).Single(b => b.Content as string == "시작").RaiseEvent(new RoutedEventArgs(Button.ClickEvent)), _window);
        Expect("[시작]에 실림", dialog.Result is { SeePicture: true, Kind: ImagesKind.Story, Mode.Caption: true }, $"{dialog.Result}");

        var plain = OffScreen(new ReadKindDialog(ImagesKind.Separate, (_, _) => new ReadCounts(3, 0, 0), new ReadMode(LlmModels.Qwen3Vl8B.Id, Caption: false), null), 560, 680);
        await Do("처음 연 창", plain.Show, plain);
        Expect("처음에는 꺼짐", BoxStarting(plain, "문장 쓸 때 그림도 보기").IsChecked == false);
        await Do("[시작]", () => Find<Button>(plain).Single(b => b.Content as string == "시작").RaiseEvent(new RoutedEventArgs(Button.ClickEvent)), _window);
        Expect("끈 채로 시작", plain.Result is { SeePicture: false, Kind: ImagesKind.Separate }, $"{plain.Result}");

        Section("문장 쓸 때 그림도 보기: 단계 순서");
        var pages = workbench.DirectPages().Take(2).Select(p => p with { Reading = new ImageReading { Scene = CaptionText, Text = ["HI"] } }).ToList();
        Expect("카드에 이어지고 원본이 있는 그림 2장", pages.Count == 2, $"{pages.Count}장");
        var phases = new List<LlmPhase>();
        var text = new RecordingChat(_ => """{"woman":"a baker","story_ko":"빵집 이야기"}""");
        var picture = new RecordingChat(a => a.User.Contains(KoreanMark, StringComparison.Ordinal) ? $$"""{"korean":"{{SeenKo}}"}"""
            : a.User.Contains("Fix only those problems", StringComparison.Ordinal) ? $$"""{"line":"{{SeenLine}}"}"""
            : a.User.Contains("nude_or_sex", StringComparison.Ordinal) ? $$"""{"nude_or_sex":true,"line":"{{GuessedLine}}","line_ko":"빵"}"""
            : $$"""{"line":"{{GuessedLine}}","line_ko":"빵"}""");
        workbench.RunOverride = async (phase, work) =>
        {
            phases.Add(phase);
            await work(phase == LlmPhase.Text ? text : picture);
            return null;
        };
        try
        {
            var story = new WorkbenchViewModel.Composing(pages, pages);
            var failures = new List<string>();
            await Do("이어지는 작품 · 그림도 보기", () => workbench.ComposeRunAsync(story, separate: false, seePicture: true, failures, job, new Progress<string>(), default), _window);
            Expect("글 단계(줄거리 · 전제) 다음 그림 단계", phases.SequenceEqual([LlmPhase.Text, LlmPhase.Pages]), string.Join(", ", phases));
            Expect("글 단계에서는 장면 문장을 묻지 않음", text.Asks.Count > 0 && text.Asks.All(a => a.Jpeg is null && !a.User.Contains("nude_or_sex", StringComparison.Ordinal)));
            var lineAsks = picture.Asks.Where(a => a.User.Contains("nude_or_sex", StringComparison.Ordinal)).ToList();
            var fixAsks = picture.Asks.Where(a => a.User.Contains("Fix only those problems", StringComparison.Ordinal)).ToList();
            Expect("장면 문장마다 그 그림이 붙음", lineAsks.Count == 2 && lineAsks.All(a => a.Jpeg is { Length: > 0 } && a.User.Contains("The picture itself is attached", StringComparison.Ordinal)),
                $"{lineAsks.Count}번");
            Expect("다듬기도 그 단계에서 · 글만", fixAsks.Count == 2 && fixAsks.All(a => a.Jpeg is null) && story.Mended.All(m => m?.En == LineFinish.En(SeenLine)),
                $"{fixAsks.Count}번 · " + string.Join(" / ", story.Mended.Select(m => m?.En)));
            var meaningAsks = picture.Asks.Where(a => a.User.Contains(KoreanMark, StringComparison.Ordinal)).ToList();
            Expect("고친 줄의 뜻도 그 단계에서 · 글만", meaningAsks.Count == 2 && meaningAsks.All(a => a.Jpeg is null) && story.Mended.All(m => m?.Ko == SeenKo),
                $"{meaningAsks.Count}번");
            Expect("모자란 것 없음", failures.Count == 0, string.Join(", ", failures));

            phases.Clear();
            int textBefore = text.Asks.Count, pictureBefore = picture.Asks.Count;
            await Do("서로 다른 그림 · 그림도 보기", () => workbench.ComposeRunAsync(new WorkbenchViewModel.Composing(pages, pages), separate: true, seePicture: true, failures, job,
                new Progress<string>(), default), _window);
            Expect("그림 단계만", phases.SequenceEqual([LlmPhase.Pages]) && text.Asks.Count == textBefore, string.Join(", ", phases));
            Expect("그림마다 그 그림이 붙음", picture.Asks.Skip(pictureBefore).Count(a => a.Jpeg is { Length: > 0 }) == 2);

            var gone = new PageNote("없는-그림", "없는 그림", new ImageReading { Scene = CaptionText });
            var missing = new WorkbenchViewModel.Composing([gone], [gone]);
            var missed = new List<string>();
            pictureBefore = picture.Asks.Count;
            await Do("원본이 없는 그림", () => workbench.ComposeRunAsync(missing, separate: true, seePicture: true, missed, job, new Progress<string>(), default), _window);
            var ask = picture.Asks.Skip(pictureBefore).First();
            Expect("묘사만으로 쓰고 알림", ask.Jpeg is null && !ask.User.Contains("The picture itself is attached", StringComparison.Ordinal)
                && missing.Answers.Lines[0] is { En.Length: > 0 } && missed.SequenceEqual(["없는 그림 — 원본 파일이 없습니다(그림 없이 묘사만으로 썼습니다)"]), string.Join(", ", missed));

            phases.Clear();
            textBefore = text.Asks.Count;
            await Do("그림을 보지 않으면 전처럼", () => workbench.ComposeRunAsync(new WorkbenchViewModel.Composing(pages, pages), separate: true, seePicture: false, new(), job,
                new Progress<string>(), default), _window);
            Expect("글 단계 하나 · 그림 없음", phases.SequenceEqual([LlmPhase.Text]) && text.Asks.Count > textBefore && text.Asks.Skip(textBefore).All(a => a.Jpeg is null),
                string.Join(", ", phases));
        }
        finally { workbench.RunOverride = null; }

        await SeenRetryAsync(workbench, pages);
    }

    private const string RetriedLine = "A woman kneels on the bakery floor and lifts a tray of warm bread toward the counter";

    /// <summary>그림도 보고 받은 분석의 확인 창: 글 모델의 [다시 받기]도 그 그림을 싣고 그림을 싣는 차림에서. 보지 않은 분석은 전처럼 글 차림.
    /// 원본이 없으면 묘사만으로 받고 알린다. 모델 고르기 칸의 글 모델 설명도 그에 맞춘다.</summary>
    private static async Task SeenRetryAsync(WorkbenchViewModel workbench, List<PageNote> pages)
    {
        Section("문장 쓸 때 그림도 보기: 확인 창의 [다시 받기]");
        var phases = new List<LlmPhase>();
        var chat = new RecordingChat(_ => $$"""{"line":"{{RetriedLine}}","line_ko":"빵 쟁반을 든다"}""");
        await using var session = workbench.ChipSession();
        session.ChatOverride = phase => { lock (phases) phases.Add(phase); return chat; };
        var lines = pages.ToDictionary(p => p.ImageId, _ => new SceneLine(true, GuessedLine, "빵"), StringComparer.Ordinal);
        var image = workbench.Document.Meta.Images.First(i => i.Id == pages[0].ImageId);
        var source = image.SourcePath;
        workbench.RetryModelsReadyOverride = true;
        try
        {
            async Task<(FixRowViewModel Row, string Note, IReadOnlyList<ChatAsk> Asks)> RetryAsync(bool seen)
            {
                phases.Clear();
                int before = chat.Asks.Count;
                var setup = workbench.PicturesReviewOf(new WorkbenchViewModel.TextResult(null, [], lines) { Seen = seen }, pages, session);
                var row = setup.Rows.First(r => r.ImageId == pages[0].ImageId).Fix;
                await Do("[다시 받기](글 모델)", () => row.RetryWithAsync(RetryModel.Writer), _window);
                return (row, setup.RetryOptions.FirstOrDefault(o => o.Model == RetryModel.Writer)?.Note ?? "", chat.Asks.Skip(before).ToList());
            }

            var seen = await RetryAsync(seen: true);
            Expect("그림을 싣는 차림에서 그 그림과 함께", phases.SequenceEqual([LlmPhase.Pages]) && seen.Asks.Count == 1 && seen.Asks[0].Jpeg is { Length: > 0 }
                && seen.Asks[0].User.Contains("The picture itself is attached", StringComparison.Ordinal) && seen.Row.En == LineFinish.En(RetriedLine),
                $"{string.Join(", ", phases)} · {seen.Row.Message}");
            Expect("모델 고르기의 글 모델: 읽은 내용과 그림으로", seen.Note == "읽은 내용과 그림으로", seen.Note);

            var plain = await RetryAsync(seen: false);
            Expect("그림을 보지 않은 분석은 전처럼 글 차림 · 그림 없음", phases.SequenceEqual([LlmPhase.Text]) && plain.Asks.All(a => a.Jpeg is null)
                && plain.Row.En == LineFinish.En(RetriedLine), string.Join(", ", phases));
            Expect("모델 고르기의 글 모델: 읽은 내용으로", plain.Note == "읽은 내용으로", plain.Note);

            image.SourcePath = Path.Combine(Path.GetTempPath(), "dtg-없는-원본.png");
            var missed = await RetryAsync(seen: true);
            Expect("원본이 없으면 묘사만으로 받고 알림", phases.SequenceEqual([LlmPhase.Text]) && missed.Asks.All(a => a.Jpeg is null)
                && missed.Row.En == LineFinish.En(RetriedLine) && missed.Row.Message.Contains("묘사만으로", StringComparison.Ordinal), missed.Row.Message);
        }
        finally
        {
            image.SourcePath = source;
            workbench.RetryModelsReadyOverride = null;
        }
    }
}
