using DanbooruTagGen.App.ViewModels.Fixing;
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

    private const string RetryAbsent = "She kneels on the bed without her shoes and smiles at the camera by the window";
    private const string RetryMended = "She kneels barefoot on the bed by the window and smiles at the camera";
    private const string RetryMendedKo = "맨발로 창가 침대에 무릎을 꿇고 웃는다";
    private const string RetryPillow = "She kneels on the bed and rests her cheek on the pillow while smiling at the camera";
    private const string CaptionAbsent = "She kneels on the rumpled bed without her shoes by the window and smiles at the camera";

    private static bool IsProblemFix(ChatAsk a) => a.User.Contains("Problems:", StringComparison.Ordinal);

    /// <summary>생김새만 뺀 답(베개는 남음) — 일부 고침.</summary>
    private const string PartLine = "She kneels on the bed, rests her head on the pillow and smiles at the camera";

    /// <summary>못 쓰는 낱말이 든 답 — 통째로 버린다. 옷 이름 안의 낱말("in a school uniform")은 옷 빼기가 기본이라 옷째 덜고 받는다(2026-12-28 T) — 옷이 아닌 낱말로.</summary>
    private const string BlockedLine = "She kneels on the bed in the student lounge and smiles at the camera";

    private const string BlockedWord = "student";

    private const string AvoidMark = "could not be used";

    /// <summary>[다시 받기](설계 2026-12-26 F): 글 모델로 받은 줄은 처음 분석처럼 고른 종류를 앱이 바로 고치고, 고칠 수 없는 것이 남으면 알린다.
    /// JoyCaption이 받은 줄은 고치지 않고 남은 것만 알린다.</summary>
    private static async Task RetryMendAsync(SentenceReviewWindow window, ReviewRow row, FixSession session)
    {
        Section("[다시 받기]: 받은 줄도 앱이 고침 · 남은 것은 알림");
        var retry = new RecordingChat(ask => ask.User.Contains(KoreanMark, StringComparison.Ordinal) ? $$"""{"korean":"{{RetryMendedKo}}"}"""
            : IsProblemFix(ask) ? $$"""{"line":"{{RetryMended}}"}""" : $$"""{"line":"{{RetryAbsent}}","line_ko":"신발 없이 무릎을 꿇는다"}""");
        session.ChatOverride = _ => retry;
        await Do("[다시 받기] — 고를 종류가 든 답(가짜 모델)", () => { row.Fix.RetryCommand.Execute(null); return Task.CompletedTask; }, window,
            until: () => !row.Fix.IsBusy && retry.Asks.Count > 0);
        var fixes = retry.Asks.Where(IsProblemFix).ToList();
        Expect("받은 줄의 '없는 것을 말하는 말'을 같은 요청 안에서 고침 · 새 뜻 · 알림 · ↶", row.Fix.En == LineFinish.En(RetryMended) && row.Fix.Ko == RetryMendedKo
            && fixes.Count > 0 && fixes.All(a => a.User.Contains("It says what is absent", StringComparison.Ordinal) && a.User.Contains("without", StringComparison.Ordinal))
            && row.Fix.Message.StartsWith("새로 받아 앱이 고쳤습니다(없는 것을 말하는 말)", StringComparison.Ordinal) && row.Fix.UndoCommand.CanExecute(null),
            $"{fixes.Count}번 · {row.Fix.En} · {row.Fix.Message}");

        var left = new RecordingChat(ask => ask.User.Contains(KoreanMark, StringComparison.Ordinal) ? """{"korean":"뜻"}"""
            : IsProblemFix(ask) ? $$"""{"line":"{{RetryMended}}"}""" : $$"""{"line":"{{RetryPillow}}","line_ko":"베개에 뺨을 대고 웃는다"}""");
        session.ChatOverride = _ => left;
        await Do("[다시 받기] — 앱이 고치지 않는 것이 든 답", () => { row.Fix.RetryCommand.Execute(null); return Task.CompletedTask; }, window,
            until: () => !row.Fix.IsBusy && left.Asks.Count > 0);
        Expect("그대로 받고 남은 것을 알림 · [문제 고치기]를 일러 줌", row.Fix.En == LineFinish.En(RetryPillow) && !left.Asks.Any(IsProblemFix)
            && row.Fix.Message.Contains("아직 남음: 그림에 없는 것", StringComparison.Ordinal) && row.Fix.Message.Contains("[문제 고치기]", StringComparison.Ordinal),
            row.Fix.Message);
        await Do("까닭 다시 보기", () => Task.CompletedTask, window, until: () => row.HasFixable);
        Expect("⚠ '그림과 다른 곳'과 [문제 고치기]가 다시 보임", row.HasFixable && row.Doubts.Any(d => d.StartsWith(WorkbenchViewModel.UnseenDoubt, StringComparison.Ordinal)),
            string.Join(" · ", row.Doubts));

        var phases = new List<LlmPhase>();
        var caption = new RecordingChat(ask => ask.Plain ? CaptionAbsent
            : ask.User.Contains(KoreanMark, StringComparison.Ordinal) ? """{"korean":"뜻"}""" : $$"""{"line":"{{RetryMended}}"}""");
        session.ChatOverride = phase => { lock (phases) phases.Add(phase); return caption; };
        await Do("[다시 받기] — JoyCaption", () => row.Fix.RetryWithAsync(RetryModel.Caption), window, until: () => !row.Fix.IsBusy);
        Expect("JoyCaption이 받은 줄은 앱이 고치지 않음 · 남은 것은 알림", phases.Contains(LlmPhase.Caption) && !caption.Asks.Any(IsProblemFix)
            && row.Fix.En.Contains("without her shoes", StringComparison.Ordinal) && row.Fix.Message.Contains("아직 남음: 없는 것을 말하는 말", StringComparison.Ordinal),
            $"{string.Join(",", phases)} · {row.Fix.En} · {row.Fix.Message}");

        // 사용자가 본 "알림에 못 쓰는 낱말이 안 나왔다"(2026-12-27): 다시 받은 답마다 못 쓰는 낱말이면 그 낱말을 짚어 한 번 더 묻고, 그래도 못 받으면 알림이 그 낱말을 말한다
        string kept = row.Fix.En;
        var blocked = new RecordingChat(ask => ask.Plain ? BlockedLine : $$"""{"line":"{{BlockedLine}}","line_ko":"교복"}""");
        session.ChatOverride = _ => blocked;
        await Do("[다시 받기] — 글 모델 · 답마다 못 쓰는 낱말(가짜 모델)", () => row.Fix.RetryWithAsync(RetryModel.Writer), window, until: () => !row.Fix.IsBusy);
        Expect("원래 문장 그대로 · 3번 물음 · 뒤 질문은 그 낱말을 짚음 · 알림이 그 낱말을 말함", row.Fix.En == kept && blocked.Asks.Count == 3
            && !blocked.Asks[0].User.Contains(AvoidMark, StringComparison.Ordinal) && blocked.Asks.Skip(1).All(a => a.User.Contains(AvoidMark, StringComparison.Ordinal))
            && row.Fix.Message.StartsWith(BlockedRetryNote, StringComparison.Ordinal), $"{blocked.Asks.Count}번 · {row.Fix.Message}");
        int asked = blocked.Asks.Count;
        await Do("[다시 받기] — JoyCaption · 답마다 못 쓰는 낱말", () => row.Fix.RetryWithAsync(RetryModel.Caption), window, until: () => !row.Fix.IsBusy);
        var joy = blocked.Asks.Skip(asked).ToList();
        Expect("JoyCaption도 그 낱말을 짚어 한 번 더 · 알림이 그 낱말을 말함", row.Fix.En == kept && joy.Count == 3 && joy.All(a => a.Plain)
            && joy.Skip(1).All(a => a.User.Contains($"Do NOT use these words: \"{BlockedWord}\".", StringComparison.Ordinal))
            && row.Fix.Message.StartsWith(BlockedRetryNote, StringComparison.Ordinal), $"{joy.Count}번 · {row.Fix.Message}");
    }

    private const string BlockedRetryNote = "쓸 문장을 받지 못했습니다(못 쓰는 낱말 '" + BlockedWord + "')";

    /// <summary>설계 G: 실제로 맡는 쪽으로 [문제 있는 줄 모두 고치기] — 원본이 없는 줄은 먼저 설명만으로(한 줄씩 고칠 때와 같은 알림), 원본이 있는 줄은 그 뒤에
    /// 그림과 함께(그림 읽기 차림). 새 창으로(원본이 있는지는 창마다 한 번 본다).</summary>
    private static async Task RealFixAllAsync(WorkbenchViewModel workbench, WorkbenchViewModel.TextResult text, IReadOnlyList<PageNote> pages, FixSession session,
        AnalyzedImage bad, AnalyzedImage clean)
    {
        Section("[문제 있는 줄 모두 고치기]: 실제로 맡는 쪽");
        clean.SourcePath = Path.Combine(Path.GetTempPath(), $"없는-그림-{Guid.NewGuid():N}.png");
        var setup = workbench.PicturesReviewOf(text, pages, session);
        var window = OffScreen(new SentenceReviewWindow(setup), 920, 760);
        await Do("확인 창", window.Show, window);
        await Do("전체 보기", () => window.ShowRows(ReviewFilter.All), window);
        var row = setup.Rows.First(r => r.ImageId == bad.Id);
        var other = setup.Rows.First(r => r.ImageId == clean.Id);
        await Do("원본이 없는 그림의 줄에 생김새를 손으로", () => { other.Fix.En = LooksLine; return Task.CompletedTask; }, window, until: () => other.HasFixable);
        var chat = new RecordingChat(ask => ask.User.Contains(KoreanMark, StringComparison.Ordinal) ? $$"""{"korean":"{{BetterKo}}"}""" : $$"""{"line":"{{BetterLine}}"}""");
        var phases = new List<LlmPhase>();
        session.ChatOverride = phase => { lock (phases) phases.Add(phase); return chat; };
        var button = FixAllButton(window);
        Expect("두 줄을 셈", Equals(button.Content, SentenceReviewWindow.FixAllLabel(2)) && button.IsEnabled, $"{button.Content}");
        await Do("누르기(가짜 모델)", () => Click(button), window, until: () => BulkLine(window).Length > 0);
        var asks = chat.Asks.Where(IsProblemFix).ToList();
        var plain = asks.TakeWhile(a => a.Jpeg is null).ToList();
        var seen = asks.Skip(plain.Count).ToList();
        Expect("원본이 없는 줄은 먼저 그림 없이(글 차림) · 있는 줄은 그 뒤에 그림과 함께(그림 읽기 차림)",
            plain.Count > 0 && plain.All(a => a.User.Contains("picture: scene-1", StringComparison.Ordinal))
            && seen.Count > 0 && seen.All(a => a.Jpeg is { Length: > 0 } && a.User.Contains("picture: scene-0", StringComparison.Ordinal))
            && phases.IndexOf(LlmPhase.Text) >= 0 && phases.IndexOf(LlmPhase.Text) < phases.IndexOf(LlmPhase.Pages) && session.Serving == LlmPhase.Pages,
            $"{plain.Count}+{seen.Count}번 · {string.Join(",", phases)}");
        Expect("알림은 한 줄씩 고칠 때와 같음", other.Fix.En == LineFinish.En(BetterLine) && other.Fix.Message.Contains("설명만으로", StringComparison.Ordinal)
            && other.Fix.Message.Contains("원본 파일이 없습니다", StringComparison.Ordinal) && row.Fix.En == LineFinish.En(BetterLine)
            && !row.Fix.Message.Contains("설명만으로", StringComparison.Ordinal), $"{other.Fix.Message} / {row.Fix.Message}");
        // 생김새만 빼라 했는데 글이 크게 줄었다(설계 2026-12-27 N): 길게 다시 물어도 짧게만 오면 그 답을 쓰고 줄었다고 알린다 — 문제를 남기지 않는다
        Expect("짧게만 오면 길이를 짚어 다시 묻고, 끝내 짧으면 쓰되 줄었다고 알림", plain.Count == 3 && plain.Skip(1).All(a => a.User.Contains("Your last answer was too short (", StringComparison.Ordinal))
            && other.Fix.Message.Contains("낱말로 짧아졌습니다", StringComparison.Ordinal) && !row.Fix.Message.Contains("짧아졌습니다", StringComparison.Ordinal), other.Fix.Message);
        Expect("끝 글", BulkLine(window).StartsWith("문제 있는 2줄 중 ", StringComparison.Ordinal), BulkLine(window));
        window.Finish();
    }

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
        var cleanSourceBefore = clean.SourcePath;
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
            // 첫 분석에서 못 쓰는 낱말 탓에 빈 줄은 창을 열 때부터 그 낱말을 알린다(빈 답은 알림 없음 — 전과 같다)
            var blankLines = new Dictionary<string, SceneLine>(text.Lines, StringComparer.Ordinal)
            {
                [clean.Id] = new SceneLine(true, "", "") { Blocked = ["school uniform"] },
                [bad.Id] = new SceneLine(true, "", ""),
            };
            var blankRows = workbench.PicturesReviewOf(text with { Lines = blankLines }, pages, session).Rows;
            var (named, plain) = (blankRows.First(r => r.ImageId == clean.Id).Fix.Message, blankRows.First(r => r.ImageId == bad.Id).Fix.Message);
            Expect("낱말 탓에 빈 줄은 처음부터 그 낱말을 알림", named.StartsWith("문장을 만들지 못했습니다(못 쓰는 낱말 'school uniform')", StringComparison.Ordinal)
                && named.Contains("[다시 받기]", StringComparison.Ordinal) && plain.Length == 0, $"{named} / {plain}");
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
            Expect("다른 문제가 생긴 답은 받지 않음 · 원래 문장 그대로 · 물은 수와 까닭", row.Fix.En == LineFinish.En(LooksLine)
                && row.Fix.Message.StartsWith("문제를 줄인 답을 받지 못했습니다(3번 물음 · 문제가 줄지 않거나 다른 문제가 생김)", StringComparison.Ordinal)
                && asked.Count == 3 && asked.Select(a => a.Temperature).SequenceEqual([0.3, 0.6, 0.9]), $"{asked.Count}번 · {row.Fix.Message}");

            // 사용자가 본 "[문제 고치기]를 여러 번 눌러야 했다"(2026-12-27): 일부만 고친 답 · 못 쓰는 낱말이 든 답이 와도 한 번 누름 안에서 이어 고친다
            var stepwise = new RecordingChat(ask => ask.User.Contains(KoreanMark, StringComparison.Ordinal) ? """{"korean":"뜻"}"""
                : ask.User.Contains(AvoidMark, StringComparison.Ordinal) ? $$"""{"line":"{{BetterLine}}"}"""
                : ask.User.Contains("text: " + LineFinish.En(PartLine), StringComparison.Ordinal) ? $$"""{"line":"{{BlockedLine}}"}""" : $$"""{"line":"{{PartLine}}"}""");
            session.ChatOverride = _ => stepwise;
            await Do("[문제 고치기] — 일부 고친 답 → 못 쓰는 낱말 → 나은 답(가짜 모델)", () => { row.FixProblemsCommand.Execute(null); return Task.CompletedTask; }, window,
                until: () => !row.Fix.IsBusy && stepwise.Asks.Count > 0);
            var steps = stepwise.Asks.Where(IsProblemFix).ToList();
            Expect("한 번 눌러 끝까지 고침 · 둘째는 고친 글로 · 셋째는 그 낱말을 짚어 · 뜻은 한 번",
                row.Fix.En == LineFinish.En(BetterLine) && row.Fix.Message.StartsWith("문제를 고쳤습니다", StringComparison.Ordinal) && steps.Count == 3
                && steps[1].User.Contains("text: " + LineFinish.En(PartLine), StringComparison.Ordinal) && !steps[1].User.Contains(AvoidMark, StringComparison.Ordinal)
                && steps[2].User.Contains($"\"{BlockedWord}\"", StringComparison.Ordinal) && stepwise.Asks.Count(a => a.User.Contains(KoreanMark, StringComparison.Ordinal)) == 1,
                $"{steps.Count}번 · {row.Fix.En} · {row.Fix.Message}");
            await Do("↶ 한 번에 처음 문장", () => { row.Fix.UndoCommand.Execute(null); return Task.CompletedTask; }, window, until: () => row.HasFixable);
            Expect("이어 고친 것도 판 하나", row.Fix.En == LineFinish.En(LooksLine), row.Fix.En);

            var stuck = new RecordingChat(ask => ask.User.Contains(KoreanMark, StringComparison.Ordinal) ? """{"korean":"뜻"}""" : $$"""{"line":"{{BlockedLine}}"}""");
            session.ChatOverride = _ => stuck;
            await Do("[문제 고치기] — 답마다 못 쓰는 낱말(가짜 모델)", () => { row.FixProblemsCommand.Execute(null); return Task.CompletedTask; }, window,
                until: () => !row.Fix.IsBusy && stuck.Asks.Count > 0);
            Expect("원래 문장 그대로 · 그 낱말을 알림", row.Fix.En == LineFinish.En(LooksLine)
                && row.Fix.Message.StartsWith($"문제를 줄인 답을 받지 못했습니다(3번 물음 · 못 쓰는 낱말 '{BlockedWord}')", StringComparison.Ordinal), row.Fix.Message);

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
            await SentencePatchAsync(window, row, session);
            File.WriteAllBytes(file, FakeData.Picture(1, 256, 340));
            bad.SourcePath = file;
            var seen = new RecordingChat(ask => ask.User.Contains(KoreanMark, StringComparison.Ordinal) ? $$"""{"korean":"{{BetterKo}}"}""" : $$"""{"line":"{{BetterLine}}"}""");
            var phases = new List<LlmPhase>();
            session.ChatOverride = phase => { lock (phases) phases.Add(phase); return seen; };
            await Do("[문제 고치기] — 원본 그림이 있을 때", () => { row.FixProblemsCommand.Execute(null); return Task.CompletedTask; }, window,
                until: () => !row.Fix.IsBusy && row.Fix.En == LineFinish.En(BetterLine));
            Expect("원본 그림을 함께 실음(그림 단계) · 설명만으로라는 말은 없음", seen.Asks.Where(IsProblemFix).ToList() is [{ Jpeg.Length: > 0 }] && phases.Contains(LlmPhase.Pages)
                && !row.Fix.Message.Contains("설명만으로", StringComparison.Ordinal), $"{seen.Asks.Count(IsProblemFix)}번 · {string.Join(",", phases)} · {row.Fix.Message}");
            await RetryMendAsync(window, row, session);
            window.Finish();
            await RealFixAllAsync(workbench, text, pages, session, bad, clean);
            await RealManyRowsAsync(workbench, text, pages, session);
        }
        finally
        {
            bad.SourcePath = sourceBefore;
            clean.SourcePath = cleanSourceBefore;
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
