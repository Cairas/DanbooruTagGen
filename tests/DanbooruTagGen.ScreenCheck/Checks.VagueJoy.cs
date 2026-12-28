using DanbooruTagGen.App.ViewModels.Fixing;
using DanbooruTagGen.Core.Workbench.Reading;
using static DanbooruTagGen.ScreenCheck.Probe;

namespace DanbooruTagGen.ScreenCheck;

/// <summary>흐릿한 줄은 JoyCaption이 다시 보기(2026-12-29 AF, 사용자: "명확하게 표현을 못할 때 그때 제일 JoyCaption으로 받고 싶었어"):
/// 추측 · 추상 말이 든 줄의 [문제 고치기] · [모두 문제 고치기]는 두 모델을 받아 두었고 원본 그림이 있으면 JoyCaption이 그림을 다시 본다.
/// 모두 고치기는 JoyCaption 줄 → 글 모델 줄 → 글 모델이 JoyCaption 줄의 뜻. 글 모델만이면 지금과 같다. 모델은 켜지 않는다 — 가짜 모델로.</summary>
internal static partial class Checks
{
    private const string VagueLine = "It seems like she is enjoying the moment as she kneels on the rumpled bed and smiles at the camera by the window";
    private const string JoyLine = "A woman kneels on a rumpled bed by the window, cheeks flushed, smiling at the camera with her knees apart";
    private const string JoyKo = "구겨진 침대에 무릎을 벌리고 앉아 볼이 붉은 채 카메라를 보며 웃는다";

    private static async Task VagueJoyAsync(WorkbenchViewModel workbench)
    {
        Section("[문제 고치기]: 흐릿한 줄은 JoyCaption이 다시 봄");
        var picks = workbench.Document.Meta.Images.Where(i => !PictureLineCheck.Find([(i, CleanLine)]).ContainsKey(i.Id)).Take(3).ToList();
        if (picks.Count < 3) { Expect("⚠ 없는 그림 3장", false); return; }
        var (a, b, c) = (picks[0], picks[1], picks[2]);
        var pages = picks.Select((img, n) => new PageNote(img.Id, img.DisplayName, new ImageReading { Scene = $"scene-{n}: a woman on a bed" })).ToList();
        var lines = new Dictionary<string, SceneLine>(StringComparer.Ordinal)
        {
            [a.Id] = new SceneLine(true, VagueLine, "그 순간을 즐기는 듯하다"),
            [b.Id] = new SceneLine(true, VagueLine, "그 순간을 즐기는 듯하다"),
            [c.Id] = new SceneLine(true, LineFinish.En(LooksLine)!, LooksKo),
        };
        var text = new WorkbenchViewModel.TextResult(null, [], lines);
        static bool Yes() => true;
        Expect("이야기 창은 흐릿해도 글 모델 · 흐릿하지 않으면 글 모델", !WorkbenchViewModel.FixesWithCaption(story: true, Yes, Yes, VagueLine)
            && WorkbenchViewModel.FixesWithCaption(story: false, Yes, Yes, VagueLine) && !WorkbenchViewModel.FixesWithCaption(story: false, Yes, Yes, LooksLine));

        var lastBefore = workbench.Document.Meta.LastAnalysis;
        var sources = picks.Select(i => i.SourcePath).ToList();
        var file = Path.Combine(Path.GetTempPath(), "흐릿한줄-" + Guid.NewGuid().ToString("N") + ".jpg");
        await using var session = workbench.ChipSession();
        try
        {
            File.WriteAllBytes(file, FakeData.Picture(2, 256, 340));
            a.SourcePath = file;
            b.SourcePath = Path.Combine(Path.GetTempPath(), $"없는-그림-{Guid.NewGuid():N}.png");
            c.SourcePath = Path.Combine(Path.GetTempPath(), $"없는-그림-{Guid.NewGuid():N}.png");
            workbench.RetryModelsReadyOverride = true;
            var phases = new List<LlmPhase>();
            var chat = new RecordingChat(ask => ask.Plain ? JoyLine
                : ask.User.Contains(KoreanMark, StringComparison.Ordinal) ? $$"""{"korean":"{{JoyKo}}"}""" : $$"""{"line":"{{BetterLine}}"}""");
            session.ChatOverride = phase => { lock (phases) phases.Add(phase); return chat; };

            var setup = workbench.PicturesReviewOf(text, pages, session);
            var window = OffScreen(new SentenceReviewWindow(setup), 920, 760);
            await Do("확인 창(두 모델 · 흐릿한 줄 둘 · 생김새 줄 하나)", window.Show, window);
            await Do("전체 보기", () => window.ShowRows(ReviewFilter.All), window);
            var (rowA, rowB, rowC) = (setup.Rows.First(r => r.ImageId == a.Id), setup.Rows.First(r => r.ImageId == b.Id), setup.Rows.First(r => r.ImageId == c.Id));
            Expect("세 줄 모두 [문제 고치기]", rowA.HasFixable && rowB.HasFixable && rowC.HasFixable);

            await Do("[문제 고치기] — 흐릿한 줄 · 원본 있음", () => { rowA.FixProblemsCommand.Execute(null); return Task.CompletedTask; }, window,
                until: () => !rowA.Fix.IsBusy && chat.Asks.Count > 0);
            Expect("JoyCaption이 그림을 다시 봄 · 글 모델에 고치기를 묻지 않음 · 알림 · ↶",
                chat.Asks.Count(x => x.Plain) == 1 && !chat.Asks.Any(IsProblemFix) && phases.Contains(LlmPhase.Caption) && rowA.Fix.En == LineFinish.En(JoyLine)
                && rowA.Fix.Message.StartsWith(WorkbenchViewModel.VagueCaptionNote, StringComparison.Ordinal) && rowA.Fix.UndoCommand.CanExecute(null)
                && (rowA.Fix.Ko.Length == 0) == rowA.Fix.Message.Contains("[뜻 받기]", StringComparison.Ordinal),
                $"{string.Join(",", phases)} · {rowA.Fix.En} · {rowA.Fix.Message}");
            await Do("↶", () => { rowA.Fix.UndoCommand.Execute(null); return Task.CompletedTask; }, window, until: () => rowA.HasFixable);

            chat.Asks.Clear();
            lock (phases) phases.Clear();
            var button = FixAllButton(window);
            Expect("세 줄을 셈", Equals(button.Content, SentenceReviewWindow.FixAllLabel(3)) && button.IsEnabled, $"{button.Content}");
            await Do("[모두 문제 고치기](가짜 모델)", () => Click(button), window, until: () => BulkLine(window).Length > 0);
            var fixes = chat.Asks.Where(IsProblemFix).ToList();
            int firstCaption = phases.IndexOf(LlmPhase.Caption), firstText = phases.IndexOf(LlmPhase.Text);
            Expect("흐릿하고 원본 있는 줄은 JoyCaption 먼저 · 나머지는 글 모델(원본 없는 흐릿한 줄 포함)",
                chat.Asks.Count(x => x.Plain) == 1 && firstCaption >= 0 && firstText > firstCaption
                && fixes.Any(x => x.User.Contains("picture: scene-1", StringComparison.Ordinal)) && fixes.Any(x => x.User.Contains("picture: scene-2", StringComparison.Ordinal))
                && !fixes.Any(x => x.User.Contains("picture: scene-0", StringComparison.Ordinal)),
                $"{string.Join(",", phases)} · 고치기 {fixes.Count}번");
            Expect("JoyCaption 줄의 뜻은 끝에 글 모델이 · 알림은 남고 [뜻 받기] 안내는 빠짐", rowA.Fix.En == LineFinish.En(JoyLine) && rowA.Fix.Ko == JoyKo
                && rowA.Fix.Message.StartsWith(WorkbenchViewModel.VagueCaptionNote, StringComparison.Ordinal) && !rowA.Fix.Message.Contains("[뜻 받기]", StringComparison.Ordinal)
                && phases.LastIndexOf(LlmPhase.Text) > phases.LastIndexOf(LlmPhase.Caption), $"{rowA.Fix.Ko} · {rowA.Fix.Message}");
            Expect("글 모델 줄은 지금처럼 고침 · 끝 글", rowB.Fix.En == LineFinish.En(BetterLine) && rowC.Fix.En == LineFinish.En(BetterLine)
                && BulkLine(window).StartsWith("문제 있는 3줄 중 ", StringComparison.Ordinal), BulkLine(window));
            window.Finish();

            // JoyCaption이 다시 본 답에도 흐릿한 말이 남으면: 알림대로 [문제 고치기]가 그 곳만 고치게 — 다음은 글 모델(JoyCaption이 또 통째로 받지 않음)
            const string stillVague = "A woman seems to kneel on a rumpled bed by the window, smiling at the camera with her knees apart";
            var vagueJoy = new RecordingChat(ask => ask.Plain ? stillVague
                : ask.User.Contains(KoreanMark, StringComparison.Ordinal) ? $$"""{"korean":"{{JoyKo}}"}""" : $$"""{"line":"{{BetterLine}}"}""");
            session.ChatOverride = _ => vagueJoy;
            var again = workbench.PicturesReviewOf(text, pages, session);
            var twice = OffScreen(new SentenceReviewWindow(again), 920, 760);
            await Do("확인 창(JoyCaption 답도 흐릿함)", twice.Show, twice);
            await Do("전체 보기", () => twice.ShowRows(ReviewFilter.All), twice);
            var row2 = again.Rows.First(r => r.ImageId == a.Id);
            await Do("[문제 고치기] — 첫 번째(JoyCaption)", () => { row2.FixProblemsCommand.Execute(null); return Task.CompletedTask; }, twice,
                until: () => !row2.Fix.IsBusy && vagueJoy.Asks.Count > 0);
            Expect("JoyCaption 답에 남은 흐릿한 말을 알림", row2.Fix.En == LineFinish.En(stillVague) && row2.Fix.Message.Contains("아직 남음: 추측 · 추상 말", StringComparison.Ordinal),
                row2.Fix.Message);
            await Do("까닭 다시 보기", () => Task.CompletedTask, twice, until: () => row2.HasFixable);
            int plainBefore = vagueJoy.Asks.Count(x => x.Plain);
            await Do("[문제 고치기] — 두 번째(글 모델이 그 곳만)", () => { row2.FixProblemsCommand.Execute(null); return Task.CompletedTask; }, twice,
                until: () => !row2.Fix.IsBusy && vagueJoy.Asks.Any(IsProblemFix));
            Expect("두 번째는 글 모델이 그 곳만 고침(JoyCaption을 다시 부르지 않음)", vagueJoy.Asks.Count(x => x.Plain) == plainBefore && vagueJoy.Asks.Any(IsProblemFix)
                && row2.Fix.En == LineFinish.En(BetterLine), $"{row2.Fix.En} · {row2.Fix.Message}");
            twice.Finish();
            session.ChatOverride = phase => { lock (phases) phases.Add(phase); return chat; };

            // 글 모델만 받아 둔 때: 흐릿해도 지금처럼 글 모델이 그림과 함께 고친다
            workbench.RetryModelsReadyOverride = false;
            chat.Asks.Clear();
            var single = workbench.PicturesReviewOf(text, pages, session);
            var alone = OffScreen(new SentenceReviewWindow(single), 920, 760);
            await Do("확인 창(글 모델만)", alone.Show, alone);
            await Do("전체 보기", () => alone.ShowRows(ReviewFilter.All), alone);
            var onlyA = single.Rows.First(r => r.ImageId == a.Id);
            await Do("[문제 고치기] — 흐릿한 줄(글 모델만)", () => { onlyA.FixProblemsCommand.Execute(null); return Task.CompletedTask; }, alone,
                until: () => !onlyA.Fix.IsBusy && chat.Asks.Count > 0);
            Expect("JoyCaption을 부르지 않고 글 모델이 그림과 함께", !chat.Asks.Any(x => x.Plain) && chat.Asks.Where(IsProblemFix).Any(x => x.Jpeg is { Length: > 0 })
                && !onlyA.Fix.Message.StartsWith(WorkbenchViewModel.VagueCaptionNote, StringComparison.Ordinal), onlyA.Fix.Message);
            alone.Finish();
        }
        finally
        {
            for (int i = 0; i < picks.Count; i++) picks[i].SourcePath = sources[i];
            workbench.RetryModelsReadyOverride = null;
            session.ChatOverride = null;
            File.Delete(file);
            workbench.WaitForAnalysisWrite();   // 창을 닫으며 남긴 지난 결과를 되돌린다
            if (lastBefore is not null) workbench.KeepAnalysis(lastBefore);
            else
            {
                workbench.Document.Meta.LastAnalysis = null;
                WorkbenchStore.DeleteAnalysis(AppPaths.WorkbenchDir, workbench.Document.Recipe.Id);
            }
        }
    }
}
