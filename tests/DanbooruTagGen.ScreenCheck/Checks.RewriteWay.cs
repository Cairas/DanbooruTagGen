using DanbooruTagGen.Core.Workbench.Reading;
using DanbooruTagGen.Llm;
using static DanbooruTagGen.ScreenCheck.Probe;

namespace DanbooruTagGen.ScreenCheck;

/// <summary>다시 쓰기가 첫 창의 읽기 방식을 따른다(설계 2026-12-25): [문장 다시 만들기]는 JoyCaption만이면 원본을 JoyCaption이 보고 쓰고
/// (글 모델을 받아 두었으면 끝에 뜻을 옮긴다), 그림도 보기면 그 그림을 실어 쓰고 하나씩 다듬는다. 아니면 전처럼 읽은 내용으로.
/// 모델은 켜지 않는다 — 차림마다 가짜 모델을 끼운다(<see cref="DanbooruTagGen.App.Services.FixSession.ChatOverride"/>).</summary>
internal static partial class Checks
{
    /// <summary>[문장 다시 만들기] 한 번의 기록: 켠 차림 · 차림마다 받은 질문 · 받은 줄 · 앱이 고친 줄의 처음 문장 · 알림 · 멈춘 까닭.</summary>
    private sealed record RemakeRun(List<LlmPhase> Phases, RecordingChat Text, RecordingChat Picture, RecordingChat Caption,
        Dictionary<string, SceneLine> Lines, Dictionary<string, SceneLine> Before, List<string> Failures)
    {
        public string? Stopped { get; set; } = "(돌지 않음)";
    }

    private static async Task RewriteWayAsync(WorkbenchViewModel workbench, WorkJobViewModel job)
    {
        Section("다시 쓰기: 첫 창의 읽기 방식");
        const WorkbenchViewModel.RewriteWay Text = WorkbenchViewModel.RewriteWay.Text, Seen = WorkbenchViewModel.RewriteWay.Seen,
            Direct = WorkbenchViewModel.RewriteWay.Direct;
        var images = workbench.DirectPages().Take(2).Select(p => Image(workbench, p.ImageId)).ToList();
        if (images.Count < 2) { Expect("카드에 이어지고 원본이 있는 그림 2장", false, $"{images.Count}장"); return; }
        var saved = images.Select(i => (i.Reading, i.SourcePath)).ToList();
        static bool IsMeaning(ChatAsk a) => a.User.Contains(KoreanMark, StringComparison.Ordinal);
        static bool IsFix(ChatAsk a) => a.User.Contains("Fix only those problems", StringComparison.Ordinal);
        static string Answer(ChatAsk a) => IsMeaning(a) ? $$"""{"korean":"{{SeenKo}}"}"""
            : IsFix(a) ? $$"""{"line":"{{SeenLine}}"}"""
            : a.User.Contains("nude_or_sex", StringComparison.Ordinal) ? $$"""{"nude_or_sex":true,"line":"{{GuessedLine}}","line_ko":"빵"}"""
            : $$"""{"line":"{{GuessedLine}}","line_ko":"빵"}""";

        async Task<RemakeRun> RunAsync(string what, WorkbenchViewModel.RewriteWay way, bool mean)
        {
            var run = new RemakeRun([], new(Answer), new(Answer), new(_ => CaptionText), new(StringComparer.Ordinal), new(StringComparer.Ordinal), []);
            await using var session = workbench.ChipSession();
            session.ChatOverride = phase =>
            {
                lock (run.Phases) run.Phases.Add(phase);
                return phase switch { LlmPhase.Caption => run.Caption, LlmPhase.Pages => run.Picture, _ => run.Text };
            };
            var pages = workbench.RemakePages(images, way);
            await Do(what, async () => run.Stopped = await workbench.RemakeLinesAsync(session, pages, way, story: false, premise: "", mean, run.Lines, run.Before,
                run.Failures, job, default), _window);
            return run;
        }

        try
        {
            images[0].Reading = new ImageReading { Scene = CaptionText };
            images[1].Reading = null;
            Expect("JoyCaption만이면 원본이 있는 그림 모두 · 그 밖에는 읽은 그림만", workbench.RemakePages(images, Direct).Count == 2
                && workbench.RemakePages(images, Text).Count == 1 && workbench.RemakePages(images, Seen).Count == 1);
            images[1].SourcePath = Path.Combine(Path.GetTempPath(), "없는-" + Guid.NewGuid().ToString("N") + ".png");
            Expect("원본이 없는 그림은 JoyCaption으로 다시 만들지 않음", workbench.RemakePages(images, Direct).Select(p => p.ImageId).SequenceEqual([images[0].Id]));
            images[1].SourcePath = saved[1].SourcePath;
            images[1].Reading = new ImageReading { Scene = CaptionText };

            var joy = await RunAsync("JoyCaption만 · 글 모델도 있음", Direct, mean: true);
            Expect("JoyCaption 다음에 글 모델(뜻)", joy.Phases.SequenceEqual([LlmPhase.Caption, LlmPhase.Text]) && joy.Stopped is null, string.Join(", ", joy.Phases));
            Expect("JoyCaption이 그림마다 한 번 · 글 그대로", joy.Caption.Asks.Count == 2 && joy.Caption.Asks.All(a => a.Plain && a.Jpeg is { Length: > 0 }),
                $"{joy.Caption.Asks.Count}번");
            Expect("두 줄 모두 영어 · 뜻은 글 모델이 옮김 · 다듬지 않음", joy.Lines.Count == 2
                && joy.Lines.Values.All(l => l.En == LineFinish.En(CaptionText) && l.Ko == SeenKo) && joy.Before.Count == 0
                && joy.Text.Asks.Count == 2 && joy.Text.Asks.All(a => IsMeaning(a) && a.Jpeg is null),
                string.Join(" / ", joy.Lines.Values.Select(l => $"{l.En} · {l.Ko}")));

            var bare = await RunAsync("JoyCaption만 · 글 모델 없음", Direct, mean: false);
            Expect("JoyCaption만 · 뜻은 빔 · 알림 없음", bare.Phases.SequenceEqual([LlmPhase.Caption]) && bare.Lines.Count == 2
                && bare.Lines.Values.All(l => l.En.Length > 0 && l.Ko.Length == 0) && bare.Failures.Count == 0 && bare.Stopped is null,
                $"{string.Join(", ", bare.Phases)} · {string.Join(" / ", bare.Failures)}");

            var seen = await RunAsync("그림도 보기", Seen, mean: false);
            var lineAsks = seen.Picture.Asks.Where(a => !IsMeaning(a) && !IsFix(a)).ToList();
            var fixAsks = seen.Picture.Asks.Where(IsFix).ToList();
            Expect("그림을 싣는 차림 하나", seen.Phases.SequenceEqual([LlmPhase.Pages]) && seen.Text.Asks.Count == 0 && seen.Stopped is null, string.Join(", ", seen.Phases));
            Expect("줄마다 그 그림 · 다듬기는 글만", lineAsks.Count == 2 && lineAsks.All(a => a.Jpeg is { Length: > 0 } && a.User.Contains("The picture itself is attached", StringComparison.Ordinal))
                && fixAsks.Count == 2 && fixAsks.All(a => a.Jpeg is null), $"줄 {lineAsks.Count}번 · 다듬기 {fixAsks.Count}번");
            Expect("다듬은 줄로 · 처음 줄은 따로", seen.Lines.Count == 2 && seen.Lines.Values.All(l => l.En == LineFinish.En(SeenLine)) && seen.Before.Count == 2
                && seen.Failures.Count == 0, string.Join(" / ", seen.Lines.Values.Select(l => l.En)));

            var plain = await RunAsync("글로(그림 안 봄)", Text, mean: false);
            Expect("글 차림 하나 · 그림 없음 · 전처럼 다듬음", plain.Phases.SequenceEqual([LlmPhase.Text]) && plain.Text.Asks.Count > 0 && plain.Text.Asks.All(a => a.Jpeg is null)
                && plain.Lines.Values.All(l => l.En == LineFinish.En(SeenLine)) && plain.Before.Count == 2 && plain.Stopped is null, string.Join(", ", plain.Phases));

            // 읽은 내용을 바꾼 뒤의 안내도 방식을 따른다: JoyCaption만이면 [문장 다시 만들기]는 읽은 내용을 쓰지 않는다(원본 그림을 다시 본다)
            var llm = workbench.Llm;
            bool wasDirect = llm.Direct;
            try
            {
                string SavedNote(bool direct)
                {
                    llm.Direct = direct;
                    workbench.SaveReading(images[0].Id, new ImageReading { Scene = CaptionText + " Edited." });
                    var note = workbench.StatusText;
                    workbench.UndoCommand.Execute(null);
                    return note;
                }
                var plainNote = SavedNote(false);
                var joyNote = SavedNote(true);
                Expect("읽은 내용을 고친 뒤 보통은 [문장 다시 만들기]를 권함", plainNote.Contains("바꾸려면 [문장 다시 만들기]", StringComparison.Ordinal), plainNote);
                Expect("JoyCaption만이면 [문장 다시 만들기]는 읽은 내용을 쓰지 않는다고 하고 읽은 내용 창의 버튼을 권함",
                    !joyNote.Contains("바꾸려면 [문장 다시 만들기]", StringComparison.Ordinal) && joyNote.Contains("읽은 내용을 쓰지 않습니다", StringComparison.Ordinal)
                    && joyNote.Contains("[저장하고 이 그림의 문장 다시 만들기]", StringComparison.Ordinal), joyNote);
                llm.Direct = true;
                var joyAsk = workbench.RemakeHint(afterReading: true);
                llm.Direct = false;
                var plainAsk = workbench.RemakeHint(afterReading: true);
                Expect("[그림 다시 읽기] 전에 묻는 말도: 보통은 다 읽은 뒤 [문장 다시 만들기], JoyCaption만이면 읽은 내용을 쓰지 않는다고",
                    plainAsk == "바꾸려면 다 읽은 뒤 [문장 다시 만들기]." && joyAsk.Contains("읽은 내용을 쓰지 않습니다", StringComparison.Ordinal), joyAsk);
            }
            finally { llm.Direct = wasDirect; }
        }
        finally
        {
            for (int i = 0; i < images.Count; i++) (images[i].Reading, images[i].SourcePath) = saved[i];
        }
    }
}
