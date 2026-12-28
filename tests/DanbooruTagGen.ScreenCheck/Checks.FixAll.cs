using System.ComponentModel;
using System.Net.Http;
using DanbooruTagGen.App.ViewModels.Fixing;
using DanbooruTagGen.Core.Fixing;
using DanbooruTagGen.Core.Workbench.Reading;
using static DanbooruTagGen.ScreenCheck.Probe;

namespace DanbooruTagGen.ScreenCheck;

/// <summary>[문제 있는 줄 모두 고치기](설계 2026-12-26 G): 문제 있는 줄이 수백이어도 한 번에. 그림 없는 줄은 여러 줄씩 함께(많아야 4), 그림 있는 줄은 그 뒤에 하나씩.
/// 줄은 제 차례에 바빠진다 · 기다리는 동안 손으로 고친 글로 묻는다 · [멈추기] · 모델을 못 쓰면 그 자리에서 멈춘다 · 끝 글의 셈. 모델은 켜지 않는다 — 가짜로.</summary>
internal static partial class Checks
{
    private const string FixAllBlonde = "long blonde hair";

    private static string FixAllLine(int i) => $"She flips her {FixAllBlonde} on the bed in scene {i}";

    /// <summary>줄 번호로 정한 답: 7로 나눠 3이 남으면 받을 답이 없음, 11로 나눠 4가 남으면 일부만(추측 말이 남음), 나머지는 다 고침.</summary>
    private static FixReply FixAllAnswer(string en)
    {
        int i = int.Parse(en[(en.LastIndexOf(' ') + 1)..]);
        if (i % 7 == 3) return FixReply.Failed("문제를 줄인 답을 받지 못했습니다 — 원래 문장을 둡니다.");
        return i % 11 == 4 ? new FixReply($"She seems shy on the bed in scene {i}", "부끄러운 듯 침대에", "일부 고쳤습니다 — 아직 남음: 추측 · 추상 말.")
            : new FixReply($"She kneels on the bed in scene {i}", "침대에 무릎을 꿇는다", "문제를 고쳤습니다.");
    }

    /// <summary>생김새 낱말이 든 줄은 ⚠ 생김새, "seems"가 든 줄은 ⚠ 추측 말(진짜는 <see cref="PictureLineCheck"/>).</summary>
    private static IReadOnlyDictionary<string, IReadOnlyList<string>> FixAllDoubts(IReadOnlyList<ReviewRow> rows) =>
        rows.Select(r => (r.ImageId, Doubts: (IReadOnlyList<string>)new[]
            {
                r.Fix.En.Contains("blonde", StringComparison.Ordinal) ? PictureLineCheck.Looks : null,
                r.Fix.En.Contains("seems", StringComparison.Ordinal) ? PictureLineCheck.Vague : null,
            }.OfType<string>().ToList()))
            .Where(x => x.Doubts.Count > 0).ToDictionary(x => x.ImageId, x => x.Doubts);

    /// <summary>5로 나눠떨어지는 줄은 원본 그림이 있는 줄(하나씩 <see cref="FixProblemsAsync"/>), 나머지는 함께 보낼 줄(<see cref="PrepareFixProblems"/>).</summary>
    private sealed class FixAllHost : IProblemFixHost
    {
        private int _inFlight, _max;
        public int PictureMax => Volatile.Read(ref _max);
        public List<string> Pictures { get; } = new();
        public List<string> Prepared { get; } = new();
        public int PictureDelay { get; init; } = 15;
        public string? FailPictures { get; set; }

        public bool CanRetry(FixRowViewModel row) => false;
        public bool CanRefine(FixRowViewModel row) => true;
        public Task<FixReply> RetryAsync(FixRowViewModel row, CancellationToken ct) => Task.FromResult(FixReply.Failed("다시 받지 않습니다."));
        public Task<FixReply> RefineAsync(FixRowViewModel row, string instruction, CancellationToken ct) => Task.FromResult(FixReply.Failed("말로 고치지 않습니다."));
        public Task<FixReply> KoreanAsync(FixRowViewModel row, CancellationToken ct) => Task.FromResult(new FixReply(null, "뜻", null));
        public bool CanFixProblems(FixRowViewModel row) => true;
        public bool FixesWithPicture(FixRowViewModel row) => (int)row.Key! % 5 == 0;

        public bool FixesWithCaption(FixRowViewModel row) => false;

        public async Task<FixReply> FixProblemsAsync(FixRowViewModel row, CancellationToken ct)
        {
            int now = Interlocked.Increment(ref _inFlight);
            for (int seen = Volatile.Read(ref _max); now > seen; seen = Volatile.Read(ref _max))
                if (Interlocked.CompareExchange(ref _max, now, seen) == seen) break;
            try
            {
                lock (Pictures) Pictures.Add(row.En);
                await Task.Delay(PictureDelay, ct);
                return FailPictures is { } fail ? FixReply.Failed(fail) with { ModelFailed = true } : FixAllAnswer(row.En);
            }
            finally { Interlocked.Decrement(ref _inFlight); }
        }

        public PreparedFix? PrepareFixProblems(FixRowViewModel row)
        {
            var en = row.En;
            if (!en.Contains(FixAllBlonde, StringComparison.Ordinal)) return null;
            Prepared.Add(en);
            return new PreparedFix(1000, async (chat, ct) =>
            {
                await chat.AskAsync(new ChatAsk(null, en, null, 0.3, 300), ct);
                return FixAllAnswer(en);
            });
        }
    }

    private sealed record FixAllRun(SentenceReviewWindow Window, List<ReviewRow> Rows, List<ReviewRow> Clean, FixAllHost Host);

    private static async Task<FixAllRun> OpenFixAllAsync(int count, FixSession session, FixAllHost? host = null)
    {
        host ??= new FixAllHost();
        var rows = Enumerable.Range(0, count)
            .Select(i => new ReviewRow($"p{i}", $"{i:000}.png", new FixRowViewModel(new FixVersion(FixAllLine(i), "금발을 넘긴다", FixSource.First), host, _main.FixInstructions, i), _ => null))
            .ToList();
        var clean = Enumerable.Range(count, 10)
            .Select(i => new ReviewRow($"p{i}", $"{i:000}.png", new FixRowViewModel(new FixVersion($"She kneels on the bed in scene {i}", "무릎을 꿇는다", FixSource.First), host, _main.FixInstructions, i), _ => null))
            .ToList();
        var window = OffScreen(new SentenceReviewWindow(new ReviewSetup([.. rows, .. clean], _ => (null, false), FixAllDoubts) { Session = session }), 920, 860);
        await Do("창 열기", window.Show, window);
        return new FixAllRun(window, rows, clean, host);
    }

    private static Button FixAllButton(SentenceReviewWindow window) =>
        Find<Button>(window).First(b => b.Content is string s && s.StartsWith("문제 있는 ", StringComparison.Ordinal) && s.EndsWith("모두 고치기", StringComparison.Ordinal));

    private static string BulkLine(SentenceReviewWindow window) =>
        Find<TextBlock>(window).Select(t => t.Text).FirstOrDefault(t => t.Contains("문제 있는 ", StringComparison.Ordinal) && t.Contains("줄 중 ", StringComparison.Ordinal)) ?? "";

    private static async Task FixAllAsync(WorkbenchViewModel workbench)
    {
        Section("[문제 있는 줄 모두 고치기]: 300줄 한 번에");
        await FixAllSessionAsync(workbench);
        const int Count = 300;
        var chat = new SlowChat(40);
        await using (var session = new FixSession(workbench.Llm, () => _window, "점검") { ChatOverride = _ => chat })
        {
            var (window, rows, clean, host) = await OpenFixAllAsync(Count, session);
            var button = FixAllButton(window);
            Expect("보이는 줄 가운데 문제 있는 줄 수 · 누를 수 있음", Equals(button.Content, SentenceReviewWindow.FixAllLabel(Count)) && button.IsEnabled, $"{button.Content}");
            await Do("전체 보기", () => window.ShowRows(ReviewFilter.All), window);
            Expect("문제 없는 줄은 세지 않음", Equals(button.Content, SentenceReviewWindow.FixAllLabel(Count)), $"{button.Content}");

            int busy = 0, mostBusy = 0;
            void OnBusy(object? s, PropertyChangedEventArgs e)
            {
                if (e.PropertyName != nameof(FixRowViewModel.IsBusy)) return;
                busy += ((FixRowViewModel)s!).IsBusy ? 1 : -1;
                mostBusy = Math.Max(mostBusy, busy);
            }
            foreach (var r in rows) r.Fix.PropertyChanged += OnBusy;
            var textRows = rows.Where((_, i) => i % 5 != 0).ToList();
            var edited = textRows[^3];   // 마지막 묶음 — 첫 묶음이 도는 동안 고친다
            var skipped = textRows[^2];
            const string EditedLine = "She flips her long blonde hair by the door in scene 996";
            await Do("누르기(가짜 모델 · 그림 없는 줄은 함께)", () => Click(button), window, until: () => chat.Count >= 1);
            Expect("누르는 동안 버튼은 잠김 · 기다리는 줄은 바쁘지 않음", !button.IsEnabled && !edited.Fix.IsBusy && !skipped.Fix.IsBusy);
            await Do("기다리는 줄 손으로 고치기", () => { edited.Fix.En = EditedLine; skipped.Fix.En = "She kneels on the floor in scene 998"; }, window);
            await Do("끝날 때까지", () => Task.CompletedTask, window, until: () => BulkLine(window).Length > 0);
            foreach (var r in rows) r.Fix.PropertyChanged -= OnBusy;

            Expect("그림 없는 줄은 여러 줄씩 함께(많아야 4)", chat.MaxInFlight >= 2 && chat.MaxInFlight <= ChatParallel.MaxParallel, $"동시 {chat.MaxInFlight}");
            Expect("그림 있는 줄은 하나씩 · 모두", host.PictureMax == 1 && host.Pictures.Count == Count / 5, $"동시 {host.PictureMax} · {host.Pictures.Count}줄");
            Expect("한 번에 바쁜 줄은 묶음만큼", mostBusy is > 1 and <= SentenceReviewWindow.TogetherChunk, $"{mostBusy}줄");
            Expect("기다리는 동안 고친 글로 묻고 · 문제가 없어진 줄은 건너뜀", host.Prepared.Contains(EditedLine) && !host.Prepared.Any(p => p.Contains("998", StringComparison.Ordinal))
                && host.Prepared.Count == textRows.Count - 1 && edited.Fix.En == "She kneels on the bed in scene 996" && skipped.Fix.En == "She kneels on the floor in scene 998",
                $"{host.Prepared.Count}줄 · {edited.Fix.En}");

            bool Refused(ReviewRow r) => r.Fix.En.Contains(FixAllBlonde, StringComparison.Ordinal);
            var refused = rows.Where(Refused).ToList();
            var partly = rows.Where(r => r.Fix.En.Contains("seems", StringComparison.Ordinal)).ToList();
            int done = Count - refused.Count - partly.Count;
            Expect("답은 제 줄에 · 받지 못한 줄은 그대로 · 까닭은 줄마다", rows.All(r => !r.Fix.IsBusy) && refused.Count > 0 && partly.Count > 0
                && refused.All(r => r.Fix.Message.StartsWith("문제를 줄인 답을 받지 못했습니다", StringComparison.Ordinal))
                && rows.Where(r => r != skipped && r != edited && !Refused(r)).All(r => r.Fix.UndoCommand.CanExecute(null) && r.Fix.En.EndsWith($"scene {r.Fix.Key}", StringComparison.Ordinal)),
                $"그대로 {refused.Count} · 일부 {partly.Count}");
            Expect("문제 없는 줄은 건드리지 않음", clean.All(r => r.Fix.Current.Source == FixSource.First && r.Fix.Message.Length == 0));
            Expect("끝 글: 다 고친 줄 · 일부 · 그대로 · 걸린 시간", BulkLine(window).StartsWith(
                    $"문제 있는 {Count}줄 중 {done}줄을 다 고쳤고 {partly.Count}줄은 일부만, {refused.Count}줄은 그대로입니다(까닭은 줄마다). 걸린 시간 ", StringComparison.Ordinal)
                && BulkLine(window).EndsWith("줄마다 ↶로 앞 문장으로 돌아갑니다.", StringComparison.Ordinal), BulkLine(window));
            Expect("다시 누르면 남은 줄만", Equals(button.Content, SentenceReviewWindow.FixAllLabel(refused.Count + partly.Count)) && button.IsEnabled, $"{button.Content}");

            // 설계 I: 그 일이 바꾼 줄만 한 번에 — 손으로 문제를 없애 건너뛴 줄은 그 일이 바꾼 줄이 아니다
            var undo = Find<Button>(window).First(b => b.Content is string s && s.StartsWith("방금 바뀐 ", StringComparison.Ordinal));
            int byJob = Count - refused.Count - 1;
            Expect("방금 바뀐 줄 되돌리기: 그 일이 바꾼 줄 수", undo.IsVisible && undo.IsEnabled && Equals(undo.Content, SentenceReviewWindow.UndoLastLabel(byJob)), $"{undo.Content}");
            await Do("방금 바뀐 줄 되돌리기", () => Click(undo), window);
            Expect("그 일 앞 문장으로(기다리는 동안 고친 글 · 건너뛴 줄은 그대로) · 버튼 숨김", edited.Fix.En == EditedLine && skipped.Fix.En == "She kneels on the floor in scene 998"
                && rows.Where(r => r != edited && r != skipped).All(r => r.Fix.Current.Source == FixSource.First) && !undo.IsVisible
                && Find<TextBlock>(window).Any(t => t.Text == $"방금 바뀐 {byJob}줄을 앞 문장으로 되돌렸습니다."),
                string.Join(" / ", Find<TextBlock>(window).Select(t => t.Text).Where(t => t.StartsWith("방금 바뀐 ", StringComparison.Ordinal)))
                + $" · {edited.Fix.En} · {skipped.Fix.En} · {rows.Count(r => r != edited && r != skipped && r.Fix.Current.Source != FixSource.First)}줄 남음");
            window.Finish();
        }
        await FixAllStopAsync(workbench);
    }

    /// <summary>[멈추기]면 답 안 온 줄은 그대로 · 바쁜 줄 없음. 모델을 쓰지 못하면(그림 없는 줄 · 그림 있는 줄) 그 자리에서 멈추고 남은 줄은 보내지 않는다.</summary>
    private static async Task FixAllStopAsync(WorkbenchViewModel workbench)
    {
        Section("[문제 있는 줄 모두 고치기]: 멈추기 · 모델을 못 쓰면 멈춤");
        var slow = new SlowChat(5000);
        await using (var session = new FixSession(workbench.Llm, () => _window, "점검") { ChatOverride = _ => slow })
        {
            var (window, rows, _, host) = await OpenFixAllAsync(60, session);
            var button = FixAllButton(window);
            await Do("누르기(답이 늦음)", () => Click(button), window, until: () => slow.Count >= 2);
            await Do("멈추기", () => Click(Find<Button>(window).First(b => Equals(b.Content, "멈추기"))), window, until: () => button.IsEnabled);
            Expect("멈추면 바쁜 줄 없음 · 문장은 그대로 · 그림 있는 줄은 보내지 않음", rows.All(r => !r.Fix.IsBusy && r.Fix.En == FixAllLine((int)r.Fix.Key!)) && host.Pictures.Count == 0
                && slow.Count <= SentenceReviewWindow.TogetherChunk, $"{slow.Count}번");
            Expect("멈췄다고 · 이어서 고칠 수 있다고", BulkLine(window).StartsWith("멈췄습니다 — 문제 있는 60줄 중 0줄을 다 고쳤고", StringComparison.Ordinal)
                && BulkLine(window).Contains("다시 누르면 남은 줄을 이어서 고칩니다.", StringComparison.Ordinal) && Equals(button.Content, SentenceReviewWindow.FixAllLabel(60)), BulkLine(window));
            window.Finish();
        }

        var failing = new SlowChat(20) { FailWith = new HttpRequestException("점검 오류") };
        await using (var session = new FixSession(workbench.Llm, () => _window, "점검") { ChatOverride = _ => failing })
        {
            var (window, rows, _, host) = await OpenFixAllAsync(60, session);
            var button = FixAllButton(window);
            await Do("누르기(모델 오류)", () => Click(button), window, until: () => button.IsEnabled);
            Expect("첫 묶음에서 멈춤 · 그 줄들에 한국어 한 줄 · 남은 줄은 보내지 않음", failing.Count <= ChatParallel.MaxParallel && host.Pictures.Count == 0
                && rows.All(r => !r.Fix.IsBusy && r.Fix.En == FixAllLine((int)r.Fix.Key!))
                && rows.Count(r => r.Fix.Message == "요청이 실패했습니다 — 점검 오류") is > 0 and <= SentenceReviewWindow.TogetherChunk,
                $"{failing.Count}번 · {rows.Count(r => r.Fix.Message.Length > 0)}줄");
            Expect("끝 글에 까닭 · 이어서", BulkLine(window).StartsWith("요청이 실패했습니다 — 점검 오류 — 문제 있는 60줄 중 0줄", StringComparison.Ordinal), BulkLine(window));
            window.Finish();
        }

        await using (var session = new FixSession(workbench.Llm, () => _window, "점검") { ChatOverride = _ => new SlowChat(5) })
        {
            var host = new FixAllHost { FailPictures = "GPU 메모리가 부족해 모델을 켜지 못했습니다 — 다른 프로그램을 줄이고 다시 해 보세요." };
            var (window, rows, _, _) = await OpenFixAllAsync(30, session, host);
            var button = FixAllButton(window);
            await Do("누르기(그림 있는 줄에서 모델을 못 씀)", () => Click(button), window, until: () => button.IsEnabled);
            var pictureRows = rows.Where((_, i) => i % 5 == 0).ToList();
            Expect("그림 없는 줄은 모두 답을 받고 · 그림 있는 첫 줄에서 멈춤(줄마다 다시 켜지 않음)", host.Pictures.Count == 1
                && rows.Where((_, i) => i % 5 != 0).All(r => r.Fix.Message.Length > 0)
                && pictureRows[0].Fix.Message == host.FailPictures && pictureRows.Skip(1).All(r => r.Fix.Message.Length == 0 && r.Fix.Current.Source == FixSource.First),
                $"{host.Pictures.Count}줄 · {pictureRows[0].Fix.Message}");
            Expect("끝 글에 까닭", BulkLine(window).StartsWith("GPU 메모리가 부족해 모델을 켜지 못했습니다", StringComparison.Ordinal), BulkLine(window));
            window.Finish();
        }
    }

    /// <summary>모델 세션(설계 2026-12-26 G): 그림 읽기 차림이 든 동안 글 요청 여럿은 그 서버가 하나씩 받고(문맥 4,096칸), 바꿔 켜라고 하면 글 차림으로 바꿔 함께.</summary>
    private static async Task FixAllSessionAsync(WorkbenchViewModel workbench)
    {
        var onPages = new SlowChat(30);
        await using var session = new FixSession(workbench.Llm, () => _window, "점검") { ChatOverride = _ => onPages };
        await session.PagesAsync<object>((_, _) => Task.FromResult<object>(0), default);
        var runs = Enumerable.Range(0, 6).Select(_ => (Func<ILlmChat, CancellationToken, Task<FixReply>>)(async (chat, ct) =>
        {
            await chat.AskAsync(new ChatAsk(null, "Original sentence: x", null, 0.3, 100), ct);
            return new FixReply("x", "", null);
        })).ToList();
        var told = new List<int>();
        await session.ManyAsync(runs, 4, (_, _) => { }, default, onStart: n => told.Add(n));
        Expect("그림 읽기 차림이 들면 하나씩 · 그 서버 그대로", onPages.MaxInFlight == 1 && session.Serving == LlmPhase.Pages && told.SequenceEqual([1]),
            $"동시 {onPages.MaxInFlight} · {session.Serving} · {string.Join(",", told)}");
        var switched = new SlowChat(30);
        session.ChatOverride = _ => switched;
        await session.ManyAsync(runs, 4, (_, _) => { }, default, switchToText: true, onStart: n => told.Add(n));
        Expect("바꿔 켜라면 글 차림으로 바꿔 함께", switched.MaxInFlight >= 2 && session.Serving == LlmPhase.Text && told.SequenceEqual([1, 4]),
            $"동시 {switched.MaxInFlight} · {session.Serving} · {string.Join(",", told)}");
    }
}
