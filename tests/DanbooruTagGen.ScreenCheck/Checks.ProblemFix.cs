using DanbooruTagGen.Core.Workbench.Reading;
using static DanbooruTagGen.ScreenCheck.Probe;

namespace DanbooruTagGen.ScreenCheck;

/// <summary>[문제 고치기](설계 2026-12-26 F): ⚠에 고칠 문제가 있는 줄에만 버튼. 누르면 그 줄의 문제(생김새 · 그림과 다른 곳 …)를 모두 짚어 묻고,
/// 문제가 줄지 않았거나 다른 문제가 생긴 답은 받지 않는다. 원본 그림을 못 열면 설명만으로 고치고 알린다. 고치면 ⚠와 버튼이 사라지고 ↶로 앞 문장.
/// 모델은 켜지 않는다 — 가짜 모델로.</summary>
internal static partial class Checks
{
    private const string PillowPhrase = "the pillow";
    private const string BetterLine = "She kneels on the rumpled bed by the window and smiles at the camera";
    private const string BetterKo = "구겨진 침대에 무릎을 꿇고 카메라를 보며 웃는다";

    /// <summary>생김새는 빼도 "없는 것을 말하는 말"이 새로 생긴 답 — 문제 수는 줄어도 받지 않는다.</summary>
    private const string WorseLine = "Her hair spills over the bed as she kneels there without her shoes and smiles at the camera";

    private static bool IsProblemFix(ChatAsk a) => a.User.Contains("Problems:", StringComparison.Ordinal);

    private static async Task ProblemFixAsync(WorkbenchViewModel workbench)
    {
        Section("[문제 고치기]: 줄의 ⚠를 모두 짚어 그 곳만 고침");
        var images = workbench.Document.Meta.Images;
        var bad = images.FirstOrDefault(i => PictureLineCheck.Find([(i, LooksLine)]).GetValueOrDefault(i.Id) is { } d && d.Contains(PictureLineCheck.Looks)
            && !d.Contains(PictureLineCheck.ManNotTagged));
        var clean = images.FirstOrDefault(i => i.Id != bad?.Id && !PictureLineCheck.Find([(i, CleanLine)]).ContainsKey(i.Id));
        if (bad is null || clean is null) { Expect("생김새만 짚히는 그림과 ⚠ 없는 그림이 있음", false); return; }
        var pages = new[] { (bad, "scene-0"), (clean, "scene-1") }
            .Select(x => new PageNote(x.Item1.Id, x.Item1.DisplayName, new ImageReading { Scene = $"{x.Item2}: a woman on a bed" })).ToList();
        // 분석 때의 자동 다듬기는 같은 문장을 돌려줘 받지 않게 — 확인 창에 문제가 남은 줄이 보이도록
        var compose = new RecordingChat(ask =>
            ask.User.Contains(KoreanMark, StringComparison.Ordinal) ? """{"korean":"뜻"}"""
            : IsProblemFix(ask) ? $$"""{"line":"{{LooksLine}}"}"""
            : ask.User.Contains("scene-0", StringComparison.Ordinal) ? $$"""{"line":"{{LooksLine}}","line_ko":"{{LooksKo}}"}"""
            : $$"""{"line":"{{CleanLine}}","line_ko":"창가 침대에 무릎을 꿇고 웃는다"}""");
        using var job = _main.Progress.Begin(WorkKind.SentenceReading, "문제 고치기");
        var composing = new WorkbenchViewModel.Composing(pages, pages);
        await Do("그림 2장 분석(가짜 모델)", () => workbench.ComposePicturesAsync(compose, composing, job, default), _window);
        composing.Checks = [new LineCheck([PillowPhrase], null), null];   // 맞대보기가 베개를 짚었다고
        var text = composing.Result();
        Expect("문제가 남은 줄 그대로 · 맞대보기가 짚은 곳", text.Lines[bad.Id].En == LineFinish.En(LooksLine) && text.Unseen.ContainsKey(bad.Id), text.Lines[bad.Id].En);

        var lastBefore = workbench.Document.Meta.LastAnalysis;
        var sourceBefore = bad.SourcePath;
        var file = Path.Combine(Path.GetTempPath(), "문제고치기-" + Guid.NewGuid().ToString("N") + ".jpg");
        await using var session = workbench.ChipSession();
        try
        {
            var setup = workbench.PicturesReviewOf(text, pages, session);
            var window = OffScreen(new SentenceReviewWindow(setup), 920, 760);
            await Do("확인 창", window.Show, window);
            await Do("전체 보기", () => window.ShowRows(ReviewFilter.All), window);
            var row = setup.Rows.First(r => r.ImageId == bad.Id);
            var other = setup.Rows.First(r => r.ImageId == clean.Id);
            bool Shown(ReviewRow r) => Find<Button>(window).Any(b => Equals(b.Content, SentenceReviewWindow.FixProblemsText) && b.IsVisible && ReferenceEquals(b.DataContext, r)
                && ReferenceEquals(b.Command, r.FixProblemsCommand));
            Expect("⚠에 생김새 · 그림과 다른 곳", row.Doubts.Contains(PictureLineCheck.Looks) && row.Doubts.Any(d => d.StartsWith(WorkbenchViewModel.UnseenDoubt, StringComparison.Ordinal)),
                string.Join(" · ", row.Doubts));
            Expect("문제가 있는 줄에만 [문제 고치기]", Shown(row) && !Shown(other) && row.FixProblemsCommand.CanExecute(null) && !other.HasFixable,
                $"{Shown(row)} · {Shown(other)}");

            // 그림을 못 여는 동안(원본 파일이 없음): 나빠진 답은 받지 않고, 나은 답은 설명만으로 고쳤다고 알린다
            bad.SourcePath = Path.Combine(Path.GetTempPath(), $"없는-그림-{Guid.NewGuid():N}.png");
            var worse = new RecordingChat(ask => ask.User.Contains(KoreanMark, StringComparison.Ordinal) ? """{"korean":"뜻"}""" : $$"""{"line":"{{WorseLine}}"}""");
            session.ChatOverride = _ => worse;
            await Do("[문제 고치기] — 다른 문제가 생긴 답(가짜 모델)", () => { row.FixProblemsCommand.Execute(null); return Task.CompletedTask; }, window,
                until: () => !row.Fix.IsBusy && worse.Asks.Count > 0);
            var asked = worse.Asks.Where(IsProblemFix).ToList();
            Expect("문제를 모두 짚어 그림 설명과 함께 물음(그림 없이)", asked.Count > 0 && asked.All(a => a.Jpeg is null && a.User.Contains("picture: scene-0", StringComparison.Ordinal)
                    && a.User.Contains("It describes the woman's looks", StringComparison.Ordinal) && a.User.Contains($"\"{PillowPhrase}\"", StringComparison.Ordinal)),
                $"{asked.Count}번");
            Expect("다른 문제가 생긴 답은 받지 않음 · 원래 문장 그대로", row.Fix.En == LineFinish.En(LooksLine) && row.Fix.Message.Contains("문제를 줄인 답을 받지 못했습니다", StringComparison.Ordinal)
                && asked.Count == 2, $"{asked.Count}번 · {row.Fix.Message}");

            var better = new RecordingChat(ask => ask.User.Contains(KoreanMark, StringComparison.Ordinal) ? $$"""{"korean":"{{BetterKo}}"}""" : $$"""{"line":"{{BetterLine}}"}""");
            session.ChatOverride = _ => better;
            await Do("[문제 고치기] — 나은 답(가짜 모델)", () => { row.FixProblemsCommand.Execute(null); return Task.CompletedTask; }, window,
                until: () => !row.Fix.IsBusy && row.Fix.En == LineFinish.En(BetterLine));
            Expect("고침 · 뜻도 받음 · 설명만으로 고쳤다고 알림 · ↶", row.Fix.Ko == BetterKo && row.Fix.Message.Contains("문제를 고쳤습니다", StringComparison.Ordinal)
                && row.Fix.Message.Contains("설명만으로", StringComparison.Ordinal) && row.Fix.Message.Contains("원본 파일이 없습니다", StringComparison.Ordinal)
                && row.Fix.UndoCommand.CanExecute(null), row.Fix.Message);
            await Do("까닭 다시 보기", () => Task.CompletedTask, window, until: () => !row.HasDoubts);
            Expect("⚠와 버튼이 사라짐", !row.HasDoubts && !Shown(row), string.Join(" · ", row.Doubts));

            await Do("↶", () => { row.Fix.UndoCommand.Execute(null); return Task.CompletedTask; }, window, until: () => row.HasFixable);
            Expect("↶로 앞 문장 · 버튼이 다시", row.Fix.En == LineFinish.En(LooksLine) && Shown(row), row.Fix.En);
            File.WriteAllBytes(file, FakeData.Picture(1, 256, 340));
            bad.SourcePath = file;
            var seen = new RecordingChat(ask => ask.User.Contains(KoreanMark, StringComparison.Ordinal) ? $$"""{"korean":"{{BetterKo}}"}""" : $$"""{"line":"{{BetterLine}}"}""");
            var phases = new List<LlmPhase>();
            session.ChatOverride = phase => { lock (phases) phases.Add(phase); return seen; };
            await Do("[문제 고치기] — 원본 그림이 있을 때", () => { row.FixProblemsCommand.Execute(null); return Task.CompletedTask; }, window,
                until: () => !row.Fix.IsBusy && row.Fix.En == LineFinish.En(BetterLine));
            Expect("원본 그림을 함께 실음(그림 단계) · 설명만으로라는 말은 없음", seen.Asks.Where(IsProblemFix).ToList() is [{ Jpeg.Length: > 0 }] && phases.Contains(LlmPhase.Pages)
                && !row.Fix.Message.Contains("설명만으로", StringComparison.Ordinal), $"{seen.Asks.Count(IsProblemFix)}번 · {string.Join(",", phases)} · {row.Fix.Message}");
            window.Finish();
        }
        finally
        {
            bad.SourcePath = sourceBefore;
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
