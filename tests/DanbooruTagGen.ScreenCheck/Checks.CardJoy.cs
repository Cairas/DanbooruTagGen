using System.Windows;
using System.Windows.Controls;
using DanbooruTagGen.App.ViewModels.Fixing;
using DanbooruTagGen.App.Views.Fixing;
using DanbooruTagGen.Core.Workbench.Reading;
using DanbooruTagGen.Llm;
using static DanbooruTagGen.ScreenCheck.Probe;

namespace DanbooruTagGen.ScreenCheck;

/// <summary>카드에서도 JoyCaption 고르기(2026-12-29 AF, 사용자: "Qwen이 잘 표현 못할 때 그건 joy로 받고 싶은데 그 선택이 지금 안 되는 점"):
/// 칩 [고치기…]는 두 모델을 받아 두었고 그 문장을 두 모델로 다 받을 수 있으면 "다시 받을 모델" 칸(글 모델 · JoyCaption)을 보인다.
/// [문장 다시 만들기]는 두 모델이면 작은 메뉴로 방식을 고른다(지금 방식 표시) — 새 버튼 없음. 모델은 켜지 않는다 — 가짜 모델로.</summary>
internal static partial class Checks
{
    private static async Task CardJoyAsync(WorkbenchViewModel workbench, SceneBundleViewModel bundle, ChipViewModel chip, string imageId, FixSession session)
    {
        Section("카드에서 JoyCaption 고르기: 칩 [고치기…] · [문장 다시 만들기]");
        const RetryModel W = RetryModel.Writer, C = RetryModel.Caption;
        const WorkbenchViewModel.RewriteWay Text = WorkbenchViewModel.RewriteWay.Text, Seen = WorkbenchViewModel.RewriteWay.Seen,
            Direct = WorkbenchViewModel.RewriteWay.Direct;
        var image = Image(workbench, imageId);
        var (reading, path) = (image.Reading, image.SourcePath);
        var llm = workbench.Llm;
        var (direct, seeing, remembered) = (llm.Direct, llm.LinesSeePicture, llm.RetryModel);
        var file = Path.Combine(Path.GetTempPath(), "카드조이-" + Guid.NewGuid().ToString("N") + ".jpg");
        File.WriteAllBytes(file, FakeData.Picture(3, 256, 340));
        var phases = new List<LlmPhase>();
        var chat = new RecordingChat(a => a.Plain ? CaptionText : $$"""{"line":"{{RetriedLine}}","line_ko":"빵 쟁반을 든다"}""");
        session.ChatOverride = phase => { lock (phases) phases.Add(phase); return chat; };
        FixDialog? dialog = null;
        try
        {
            (image.Reading, image.SourcePath) = (new ImageReading { Scene = CaptionText }, file);
            (llm.Direct, llm.LinesSeePicture, llm.RetryModel) = (false, false, "both");
            workbench.RetryModelsReadyOverride = true;
            var row = workbench.ChipFixRow(chip, session)!;
            var choice = workbench.ChipRetryChoice(row);
            Expect("두 모델이면 고르기 둘(글 모델 이름 · JoyCaption) · 기억한 '둘 다'는 글 모델로 엶",
                choice is { First: W } && choice.Options.Select(o => o.Model).SequenceEqual([W, C]) && choice.Options[0].Name == llm.Writer.Name,
                choice is null ? "없음" : string.Join(", ", choice.Options));
            dialog = OffScreen(new FixDialog("문장 고치기", row, "넣기", session, "점검", retry: choice), 760, 420);
            await Do("고치기 창(다시 받을 모델 칸)", dialog.Show, dialog);
            var picker = Find<ComboBox>(dialog).SingleOrDefault();
            Expect("'다시 받을 모델' 칸 · 처음은 글 모델 · 창 안에 다 보임", picker?.SelectedItem is RetryOption { Model: W }
                && Find<TextBlock>(dialog).Any(t => t.Text == FixDialog.RetryModelText)
                && picker.TranslatePoint(new Point(picker.ActualWidth, 0), (UIElement)dialog.Content).X <= ((FrameworkElement)dialog.Content).ActualWidth + 0.5);
            await Do("JoyCaption 고르기", () => picker!.SelectedItem = picker.Items.OfType<RetryOption>().First(o => o.Model == C), dialog);
            Expect("고른 값을 기억 · [다시 받기] 그대로 됨", llm.RetryModel == "caption" && row.RetryCommand.CanExecute(null), llm.RetryModel ?? "(없음)");
            await Do("[다시 받기](JoyCaption 고름)", () => row.RetryCommand.ExecuteAsync(null), dialog);
            Expect("원본을 JoyCaption이 다시 봄(글 모델에 묻지 않음)", phases.SequenceEqual([LlmPhase.Caption]) && chat.Asks is [{ Plain: true, Jpeg.Length: > 0 }]
                && row.En == LineFinish.En(CaptionText), $"{string.Join(", ", phases)} · {row.En} · {row.Message}");
            dialog.Close();
            dialog = null;

            Expect("다시 열면 기억한 JoyCaption", workbench.ChipRetryChoice(workbench.ChipFixRow(chip, session)!) is { First: C });
            workbench.RetryModelsReadyOverride = false;
            Expect("한 모델만이면 칸 없음", workbench.ChipRetryChoice(workbench.ChipFixRow(chip, session)!) is null);
            workbench.RetryModelsReadyOverride = true;
            image.SourcePath = Path.Combine(Path.GetTempPath(), "없는-" + Guid.NewGuid().ToString("N") + ".png");
            Expect("원본이 없으면 칸 없음(글 모델 그대로)", workbench.ChipRetryChoice(workbench.ChipFixRow(chip, session)!) is null
                && workbench.ChipFixRow(chip, session)!.CanRetry);
            image.SourcePath = file;

            var text = workbench.RemakeChoices();
            Expect("[문장 다시 만들기] 고르기 둘 · 지금 방식 표시", text.Select(c => c.Way).SequenceEqual([Text, Direct])
                && text[0].Text.EndsWith(WorkbenchViewModel.CurrentWayMark, StringComparison.Ordinal) && !text[1].Text.Contains(WorkbenchViewModel.CurrentWayMark, StringComparison.Ordinal)
                && text[0].Text.StartsWith(llm.Writer.Name, StringComparison.Ordinal) && text[1].Text.StartsWith("JoyCaption", StringComparison.Ordinal),
                string.Join(" / ", text.Select(c => c.Text)));
            llm.LinesSeePicture = true;
            Expect("그림도 보기면 글 모델 쪽은 그 방식", workbench.RemakeChoices() is [{ Way: Seen }, { Way: Direct }]);
            llm.Direct = true;
            Expect("JoyCaption만이면 JoyCaption 쪽이 지금 방식", workbench.RemakeChoices() is [{ Way: Seen } q, { Way: Direct } j]
                && !q.Text.Contains(WorkbenchViewModel.CurrentWayMark, StringComparison.Ordinal) && j.Text.EndsWith(WorkbenchViewModel.CurrentWayMark, StringComparison.Ordinal));
            var menu = App.Views.Workbench.SceneBundleView.RemakeMenu(bundle, workbench.RemakeChoices());
            Expect("메뉴 두 항목(열지 않고 만듦)", menu.Items.OfType<MenuItem>().Select(m => (string)m.Header).SequenceEqual(workbench.RemakeChoices().Select(c => c.Text)) && !menu.IsOpen);
            Expect("확인 창 제목이 고른 방식을 따름", WorkbenchViewModel.RemakeTitle(3, Direct).EndsWith(" · JoyCaption", StringComparison.Ordinal)
                && WorkbenchViewModel.RemakeTitle(3, Text) == "문장 다시 만들기 — 고른 카드 3장");
            workbench.RetryModelsReadyOverride = false;
            Expect("한 모델만이면 고르기 없음(버튼은 지금처럼 바로)", workbench.RemakeChoices().Count == 0);
        }
        finally
        {
            dialog?.Close();
            workbench.RetryModelsReadyOverride = null;
            (image.Reading, image.SourcePath) = (reading, path);
            (llm.Direct, llm.LinesSeePicture, llm.RetryModel) = (direct, seeing, remembered);
            session.ChatOverride = null;
            File.Delete(file);
        }
    }
}
