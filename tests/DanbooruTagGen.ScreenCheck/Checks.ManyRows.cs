using System.ComponentModel;
using System.Net.Http;
using DanbooruTagGen.App.ViewModels.Fixing;
using DanbooruTagGen.Core.Fixing;
using DanbooruTagGen.Core.Workbench.Reading;
using static DanbooruTagGen.ScreenCheck.Probe;

namespace DanbooruTagGen.ScreenCheck;

/// <summary>여러 줄 일도 함께(설계 2026-12-26 H): [고른 줄 다시 받기] · [고른 줄 고치기] · 둘 다 받기 · [뜻 없는 n줄 뜻 받기] — 수백 줄이어도 한 번에.
/// 그림 없이 묻는 줄은 여러 줄씩 함께(많아야 4), 그림을 싣는 줄은 그 뒤에 하나씩. [멈추기] · 모델을 못 쓰면 그 자리에서 멈춘다. 모델은 켜지 않는다 — 가짜로.</summary>
internal static partial class Checks
{
    private static string ManyLine(int i) => $"A woman reads a book by the window in scene {i}";

    private static string ManyKo(string en) => "뜻: " + en[(en.LastIndexOf(' ') + 1)..];

    /// <summary>5로 나눠떨어지는 줄은 그림을 싣는 줄(하나씩 <see cref="RetryWithAsync"/>), 나머지는 글 모델이면 함께 보낼 줄(<see cref="PrepareRetry"/>).
    /// 부른 차례를 <see cref="Order"/>에 남긴다: JoyCaption 하나씩 "C키", 글 모델 하나씩 "W키", 함께 보낼 다시 받기 "w키", 함께 보낼 뜻 "m".</summary>
    private sealed class ManyHost : IBatchReviewHost, IRetryModelHost
    {
        private readonly object _gate = new();
        private int _inFlight, _max, _count;
        public RetryModel Model { get; set; } = RetryModel.Writer;
        public int AloneMax => Volatile.Read(ref _max);
        public List<string> Order { get; } = new();
        public List<(int Key, string En)> Prepared { get; } = new();
        public string? FailAlone { get; set; }
        /// <summary>그 키의 줄은 JoyCaption이 답을 못 준다(모델은 그대로 쓸 수 있음).</summary>
        public Func<int, bool>? CaptionFails { get; set; }

        public int AloneCount
        {
            get { lock (_gate) return Order.Count(o => o[0] is 'C' or 'W'); }
        }

        private static int KeyOf(FixRowViewModel row) => (int)row.Key!;

        public string NameOf(RetryModel model) => model == RetryModel.Writer ? "Qwen" : "JoyCaption";
        public bool CanRetryWith(FixRowViewModel row, RetryModel model) => true;
        public bool CanRetry(FixRowViewModel row) => true;
        public bool CanRefine(FixRowViewModel row) => true;
        public bool RetriesTogether(FixRowViewModel row, RetryModel model) => model == RetryModel.Writer && KeyOf(row) % 5 != 0;

        private FixReply Answer(int key, RetryModel model) =>
            new($"{NameOf(model)} line for scene {key} v{Interlocked.Increment(ref _count)}", model == RetryModel.Writer ? "Qwen 뜻" : "", null);

        public async Task<FixReply> RetryWithAsync(FixRowViewModel row, RetryModel model, CancellationToken ct)
        {
            int now = Interlocked.Increment(ref _inFlight);
            for (int seen = Volatile.Read(ref _max); now > seen; seen = Volatile.Read(ref _max))
                if (Interlocked.CompareExchange(ref _max, now, seen) == seen) break;
            try
            {
                int key = KeyOf(row);
                lock (_gate) Order.Add($"{(model == RetryModel.Caption ? 'C' : 'W')}{key}");
                await Task.Delay(10, ct);
                if (model == RetryModel.Caption && CaptionFails?.Invoke(key) == true) return FixReply.Failed("JoyCaption이 그림을 읽지 못했습니다.");
                return FailAlone is { } fail ? FixReply.Failed(fail) with { ModelFailed = true } : Answer(key, model);
            }
            finally { Interlocked.Decrement(ref _inFlight); }
        }

        public PreparedFix? PrepareRetry(FixRowViewModel row, RetryModel model)
        {
            if (!RetriesTogether(row, model)) return null;
            var (key, en) = (KeyOf(row), row.En);
            lock (_gate)
            {
                Prepared.Add((key, en));
                Order.Add($"w{key}");
            }
            return new PreparedFix(1000, async (chat, ct) =>
            {
                await chat.AskAsync(new ChatAsk(null, en, null, 0.8, 520), ct);
                return Answer(key, RetryModel.Writer);
            });
        }

        public PreparedFix PrepareRefine(FixRowViewModel row, string instruction)
        {
            var en = row.En;
            return new PreparedFix(1000, async (chat, ct) =>
            {
                await chat.AskAsync(new ChatAsk(null, en, null, 0.3, 300), ct);
                return new FixReply($"{en} ({instruction})", "고침", null);
            });
        }

        public PreparedFix PrepareKorean(string en)
        {
            lock (_gate) Order.Add("m");
            return new PreparedFix(500, async (chat, ct) =>
            {
                await chat.AskAsync(new ChatAsk(null, en, null, 0.2, 400), ct);
                return new FixReply(null, ManyKo(en), null);
            });
        }

        public Task<FixReply> RetryAsync(FixRowViewModel row, CancellationToken ct) => RetryWithAsync(row, Model == RetryModel.Caption ? RetryModel.Caption : RetryModel.Writer, ct);
        public Task<FixReply> RefineAsync(FixRowViewModel row, string instruction, CancellationToken ct) => Task.FromResult(new FixReply($"{row.En} ({instruction})", "고침", null));
        public Task<FixReply> KoreanAsync(FixRowViewModel row, CancellationToken ct) => Task.FromResult(new FixReply(null, ManyKo(row.En), null));
        public Task<FixReply> KoreanOfAsync(string en, CancellationToken ct) => Task.FromResult(new FixReply(null, ManyKo(en), null));
    }

    private sealed record ManyRun(SentenceReviewWindow Window, List<ReviewRow> Rows, List<string> Progress);

    private static async Task<ManyRun> OpenManyAsync(int count, ManyHost host, FixSession session, Func<ReviewSetup, ReviewSetup>? with = null)
    {
        var rows = Enumerable.Range(0, count)
            .Select(i => new ReviewRow($"m{i}", $"{i:000}.png", new FixRowViewModel(new FixVersion(ManyLine(i), "창가에서 책을 읽는다", FixSource.First), host, _main.FixInstructions, i), _ => null))
            .ToList();
        var setup = new ReviewSetup(rows, _ => (null, false), EmptyDoubts) { Session = session };
        var window = OffScreen(new SentenceReviewWindow(with?.Invoke(setup) ?? setup), 920, 860);
        var progress = new List<string>();
        window.BulkProgress += progress.Add;
        await Do("창 열기", window.Show, window);
        return new ManyRun(window, rows, progress);
    }

    private static string Last(List<string> progress) => progress.Count > 0 ? progress[^1] : "";

    private static async Task ManyRowJobsAsync(WorkbenchViewModel workbench)
    {
        Section("여러 줄 일도 함께: 고른 줄 300개 다시 받기");
        const int Count = 300;
        var chat = new SlowChat(40);
        await using (var session = new FixSession(workbench.Llm, () => _window, "점검") { ChatOverride = _ => chat })
        {
            var host = new ManyHost();
            var (window, rows, progress) = await OpenManyAsync(Count, host, session);
            await Do("모두 고르기", Find<ListBox>(window).First().SelectAll, window);
            var retry = Find<Button>(window).First(b => Equals(b.Content, $"고른 줄 {Count}개 다시 받기"));
            int busy = 0, mostBusy = 0;
            void OnBusy(object? s, PropertyChangedEventArgs e)
            {
                if (e.PropertyName != nameof(FixRowViewModel.IsBusy)) return;
                busy += ((FixRowViewModel)s!).IsBusy ? 1 : -1;
                mostBusy = Math.Max(mostBusy, busy);
            }
            foreach (var r in rows) r.Fix.PropertyChanged += OnBusy;
            var edited = rows[^3];
            const string EditedLine = "A woman reads a letter by the door in scene 297";
            await Do("누르기(가짜 모델)", () => Click(retry), window, until: () => chat.Count >= 1);
            Expect("누르는 동안 버튼은 잠김 · 기다리는 줄은 바쁘지 않음", !retry.IsEnabled && !edited.Fix.IsBusy);
            await Do("기다리는 줄 손으로 고치기", () => edited.Fix.En = EditedLine, window);
            await Do("끝날 때까지", () => Task.CompletedTask, window, until: () => Last(progress).Contains("줄 바뀜", StringComparison.Ordinal));
            foreach (var r in rows) r.Fix.PropertyChanged -= OnBusy;

            var aloneKeys = Enumerable.Range(0, Count).Where(i => i % 5 == 0).Select(i => $"W{i}").ToList();
            Expect("그림 없이 묻는 줄은 여러 줄씩 함께(많아야 4)", chat.MaxInFlight >= 2 && chat.MaxInFlight <= ChatParallel.MaxParallel && chat.Count == Count - aloneKeys.Count,
                $"동시 {chat.MaxInFlight} · {chat.Count}번");
            Expect("그림을 싣는 줄은 그 뒤에 하나씩 · 모두", host.AloneMax == 1 && host.Order.Where(o => o[0] == 'W').SequenceEqual(aloneKeys)
                && host.Order.FindIndex(o => o[0] == 'W') > host.Order.FindLastIndex(o => o[0] == 'w'), $"동시 {host.AloneMax} · {host.AloneCount}줄");
            Expect("한 번에 바쁜 줄은 묶음만큼", mostBusy is > 1 and <= SentenceReviewWindow.TogetherChunk, $"{mostBusy}줄");
            Expect("기다리는 동안 고친 글을 앞 문장으로 묻는다", host.Prepared.Contains((297, EditedLine)), string.Join(" / ", host.Prepared.Where(p => p.Key == 297)));
            Expect("모든 줄이 새 문장 · 제 줄에 · ↶", rows.All(r => !r.Fix.IsBusy && r.Fix.En.StartsWith($"Qwen line for scene {r.Fix.Key} ", StringComparison.Ordinal)
                && r.Fix.UndoCommand.CanExecute(null) && r.Fix.Message == FixRowViewModel.RetriedMessage), rows.FirstOrDefault(r => !r.Fix.En.StartsWith("Qwen", StringComparison.Ordinal) || r.Fix.IsBusy)?.Fix.En ?? "");
            Expect("진행 글: 함께 · 하나씩", progress.Any(p => p.StartsWith("다시 받는 중 ", StringComparison.Ordinal) && p.EndsWith("— 그림 없는 줄 4줄씩 함께", StringComparison.Ordinal))
                && progress.Any(p => p.EndsWith($"/{Count} — 그림과 함께 하나씩", StringComparison.Ordinal)), string.Join(" · ", progress.Take(3)));
            Expect("끝 글: 바뀐 줄 수 · 걸린 시간", Last(progress).StartsWith($"{Count}줄 중 {Count}줄 바뀜. 걸린 시간 ", StringComparison.Ordinal)
                && Last(progress).EndsWith("줄마다 ↶로 앞 문장으로 돌아갑니다.", StringComparison.Ordinal) && retry.IsEnabled, Last(progress));

            Section("여러 줄 일도 함께: 고른 줄 300개 같은 말로 고치기");
            const string Said = "여러 줄 점검 — 카메라를 보게";
            var refine = new SlowChat(30);
            session.ChatOverride = _ => refine;
            await Do("고른 줄 300개 고치기", () => window.RefineRows(rows, Said), window);
            Expect("여러 줄씩 함께(많아야 4) · 모두", refine.MaxInFlight >= 2 && refine.MaxInFlight <= ChatParallel.MaxParallel && refine.Count == Count, $"동시 {refine.MaxInFlight} · {refine.Count}번");
            Expect("줄마다 고친 문장 · 지시 칸에 그 말 · ↶", rows.All(r => r.Fix.En.EndsWith($"({Said})", StringComparison.Ordinal) && r.Fix.Instruction == Said
                && r.Fix.Current.Source == FixSource.Refine && r.Fix.UndoCommand.CanExecute(null)));
            Expect("최근 말에 한 번", _main.FixInstructions.Recent.Count(x => x == Said) == 1, string.Join(" · ", _main.FixInstructions.Recent));
            _main.FixInstructions.Remove(Said);
            Expect("끝 글", Last(progress).StartsWith($"{Count}줄 중 {Count}줄 바뀜. 걸린 시간 ", StringComparison.Ordinal), Last(progress));

            Section("[뜻 없는 n줄 뜻 받기]");
            var mean = Find<Button>(window).First(b => b.Content is string s && s.StartsWith("뜻 없는 ", StringComparison.Ordinal));
            Expect("뜻이 다 맞으면 숨김", !mean.IsVisible && rows.All(r => !r.Fix.KoStale));
            var stale = rows.Where((_, i) => i % 10 == 1).ToList();
            await Do($"{stale.Count}줄 손으로 고치기", () => { foreach (var r in stale) r.Fix.En = $"A woman waters the plants on a balcony in scene {r.Fix.Key}"; return Task.CompletedTask; }, window,
                until: () => mean.IsVisible);
            Expect("뜻 없는 줄 수 · 누를 수 있음", Equals(mean.Content, SentenceReviewWindow.MeanAllLabel(stale.Count)) && mean.IsEnabled && stale.All(r => r.Fix.KoStale), $"{mean.Content}");
            await Do("한 줄은 줄에서 [뜻 받기]", () => stale[0].Fix.KoreanCommand.ExecuteAsync(null), window,
                until: () => Equals(mean.Content, SentenceReviewWindow.MeanAllLabel(stale.Count - 1)));
            Expect("줄에서 받으면 수가 줄어듦", !stale[0].Fix.KoStale, $"{mean.Content}");
            var meanings = new SlowChat(30);
            session.ChatOverride = _ => meanings;
            await Do("누르기", () => Click(mean), window, until: () => Last(progress).StartsWith("뜻 없는 ", StringComparison.Ordinal));
            Expect("여러 줄씩 함께 · 뜻은 제 줄에 · 다 받으면 숨김", meanings.MaxInFlight >= 2 && meanings.Count == stale.Count - 1
                && stale.All(r => !r.Fix.KoStale && r.Fix.Ko == ManyKo(r.Fix.En)) && !mean.IsVisible, $"동시 {meanings.MaxInFlight} · {meanings.Count}번");
            Expect("끝 글", Last(progress).StartsWith($"뜻 없는 {stale.Count - 1}줄 중 {stale.Count - 1}줄의 뜻을 받았습니다", StringComparison.Ordinal), Last(progress));
            window.Finish();
        }
        await ManyBothAsync(workbench);
        await ManyStopAsync(workbench);
        await ManyUndoAsync(workbench);
        await ManyPickAsync(workbench);
    }

    /// <summary>둘 다 받기: JoyCaption은 모두 하나씩 먼저, 글 모델은 그림을 싣는 줄을 하나씩 먼저 한 뒤 나머지를 함께, 뜻은 함께.</summary>
    private static async Task ManyBothAsync(WorkbenchViewModel workbench)
    {
        Section("여러 줄 일도 함께: 둘 다 받기 24줄");
        var chat = new SlowChat(30);
        await using var session = new FixSession(workbench.Llm, () => _window, "점검") { ChatOverride = _ => chat };
        var host = new ManyHost { Model = RetryModel.Both };
        var (window, rows, progress) = await OpenManyAsync(24, host, session, s => s with
        {
            RetryOptions = [new(RetryModel.Writer, "Qwen", "읽은 내용으로"), new(RetryModel.Caption, "JoyCaption", "그림을 다시 봄"), new(RetryModel.Both, "둘 다", "나란히")],
            RetryModel = RetryModel.Both,
            RetryModelChanged = m => host.Model = m,
        });
        await Do("고른 줄 24개 둘 다 받기", () => window.RetryRows(rows), window);
        var order = host.Order;
        Expect("JoyCaption은 모두 하나씩 먼저", order.Take(24).All(o => o[0] == 'C') && host.AloneMax == 1, string.Join(",", order.Take(30)));
        Expect("글 모델: 그림을 싣는 줄을 하나씩 먼저, 나머지는 함께 · 뜻은 끝에 함께", order.Skip(24).Take(5).SequenceEqual(["W0", "W5", "W10", "W15", "W20"])
            && order.Skip(29).Take(19).All(o => o[0] == 'w') && order.Skip(48).SequenceEqual(Enumerable.Repeat("m", 24)) && chat.MaxInFlight >= 2,
            $"{string.Join(",", order.Skip(24).Take(8))} … 동시 {chat.MaxInFlight}");
        Expect("줄마다 고를 문장 둘 · JoyCaption 문장에 뜻 · 지금 문장 그대로", rows.All(r => r.Fix.Choices.Count == 2 && r.Fix.Choices[0] is { Label: "JoyCaption", En: { } en } c
            && c.Ko == ManyKo(en) && r.Fix.Choices[1].Label == "Qwen" && r.Fix.En == ManyLine((int)r.Fix.Key!) && !r.Fix.IsBusy));
        Expect("끝 글", Last(progress).StartsWith("24줄에 두 모델의 문장을 받았습니다", StringComparison.Ordinal) && Last(progress).Contains("걸린 시간 ", StringComparison.Ordinal), Last(progress));
        window.Finish();
    }

    /// <summary>[멈추기]면 답 안 온 줄은 그대로 · 바쁜 줄 없음. 모델을 쓰지 못하면(함께 보내는 줄 · 하나씩 묻는 줄) 그 자리에서 멈추고 남은 줄은 묻지 않는다.</summary>
    private static async Task ManyStopAsync(WorkbenchViewModel workbench)
    {
        Section("여러 줄 일도 함께: 멈추기 · 모델을 못 쓰면 멈춤");
        bool Untouched(ReviewRow r) => !r.Fix.IsBusy && r.Fix.En == ManyLine((int)r.Fix.Key!);
        var slow = new SlowChat(5000);
        await using (var session = new FixSession(workbench.Llm, () => _window, "점검") { ChatOverride = _ => slow })
        {
            var host = new ManyHost();
            var (window, rows, progress) = await OpenManyAsync(60, host, session);
            var running = window.RetryRows(rows);
            await Do("다시 받기(답이 늦음)", () => Task.CompletedTask, window, until: () => slow.Count >= 2);
            await Do("멈추기", () => Click(Find<Button>(window).First(b => Equals(b.Content, "멈추기"))), window, until: () => running.IsCompleted);
            Expect("멈추면 바쁜 줄 없음 · 문장은 그대로 · 그림을 싣는 줄은 묻지 않음", rows.All(Untouched) && host.AloneCount == 0 && slow.Count <= SentenceReviewWindow.TogetherChunk,
                $"{slow.Count}번 · {host.AloneCount}줄");
            Expect("멈췄다고", Last(progress).StartsWith("멈췄습니다 — 60줄 중 0줄 바뀜. 걸린 시간 ", StringComparison.Ordinal), Last(progress));
            window.Finish();
        }

        var failing = new SlowChat(20) { FailWith = new HttpRequestException("점검 오류") };
        await using (var session = new FixSession(workbench.Llm, () => _window, "점검") { ChatOverride = _ => failing })
        {
            var host = new ManyHost();
            var (window, rows, progress) = await OpenManyAsync(60, host, session);
            await Do("다시 받기(모델 오류)", () => window.RetryRows(rows), window);
            Expect("첫 묶음에서 멈춤 · 그 줄들에 한국어 한 줄 · 남은 줄은 묻지 않음", failing.Count <= ChatParallel.MaxParallel && host.AloneCount == 0 && rows.All(Untouched)
                && rows.Count(r => r.Fix.Message == "요청이 실패했습니다 — 점검 오류") is > 0 and <= SentenceReviewWindow.TogetherChunk,
                $"{failing.Count}번 · {rows.Count(r => r.Fix.Message.Length > 0)}줄");
            Expect("끝 글에 까닭", Last(progress).StartsWith("요청이 실패했습니다 — 점검 오류 — 60줄 중 0줄 바뀜.", StringComparison.Ordinal)
                && Last(progress).EndsWith("답을 못 받은 줄은 그대로입니다.", StringComparison.Ordinal), Last(progress));
            window.Finish();
        }

        await using (var session = new FixSession(workbench.Llm, () => _window, "점검") { ChatOverride = _ => new SlowChat(5) })
        {
            var host = new ManyHost { FailAlone = "GPU 메모리가 부족해 모델을 켜지 못했습니다 — 다른 프로그램을 줄이고 다시 해 보세요." };
            var (window, rows, progress) = await OpenManyAsync(60, host, session);
            await Do("다시 받기(그림을 싣는 줄에서 모델을 못 씀)", () => window.RetryRows(rows), window);
            var alone = rows.Where((_, i) => i % 5 == 0).ToList();
            Expect("함께 보낸 줄은 모두 받고 · 하나씩 묻는 첫 줄에서 멈춤(줄마다 다시 켜지 않음)", host.AloneCount == 1
                && rows.Where((_, i) => i % 5 != 0).All(r => r.Fix.En.StartsWith("Qwen line", StringComparison.Ordinal))
                && alone[0].Fix.Message == host.FailAlone && alone.Skip(1).All(r => Untouched(r) && r.Fix.Message.Length == 0),
                $"{host.AloneCount}줄 · {alone[0].Fix.Message}");
            Expect("끝 글에 까닭", Last(progress).StartsWith(host.FailAlone + " — 60줄 중 48줄 바뀜.", StringComparison.Ordinal), Last(progress));
            window.Finish();
        }
    }

    /// <summary>설계 H: 실제로 맡는 쪽으로 [고른 줄 다시 받기] · [뜻 없는 n줄 뜻 받기] · [고른 줄 고치기] — 그림 없이 묻는 줄은 함께 보내도 알림 · 앱의 고침이
    /// 한 줄씩 할 때와 같다(받은 줄의 자동 다듬기 · 뜻 · ↶). 새 창으로.</summary>
    private static async Task RealManyRowsAsync(WorkbenchViewModel workbench, WorkbenchViewModel.TextResult text, IReadOnlyList<PageNote> pages, FixSession session)
    {
        Section("여러 줄 일도 함께: 실제로 맡는 쪽");
        var setup = workbench.PicturesReviewOf(text, pages, session);
        var window = OffScreen(new SentenceReviewWindow(setup), 920, 760);
        var progress = new List<string>();
        window.BulkProgress += progress.Add;
        await Do("확인 창", window.Show, window);
        await Do("전체 보기", () => window.ShowRows(ReviewFilter.All), window);
        var rows = setup.Rows.ToList();

        // 처음 문장만큼 길게 — 많이 짧으면 한 번 더 묻는다(하나씩 받을 때와 같은 규칙)
        string[] lines = ["She sits on the rumpled bed by the window with her knees together and waves at the camera",
            "She lies on her side on the rumpled bed by the window and looks back at the camera"];
        int n = 0;
        var retry = new RecordingChat(ask => ask.User.Contains(KoreanMark, StringComparison.Ordinal) ? $$"""{"korean":"{{BetterKo}}"}"""
            : IsProblemFix(ask) ? $$"""{"line":"{{RetryMended}}"}""" : $$"""{"line":"{{lines[Interlocked.Increment(ref n) % 2]}}","line_ko":"창가 침대"}""");
        var phases = new List<LlmPhase>();
        session.ChatOverride = phase => { lock (phases) phases.Add(phase); return retry; };
        await Do("두 줄 다시 받기(가짜 모델)", () => window.RetryRows(rows), window);
        var asks = retry.Asks.Where(a => !a.User.Contains(KoreanMark, StringComparison.Ordinal)).ToList();
        Expect("그림 없이 함께 · 그림마다 제 설명으로", asks.Count == 2 && asks.All(a => a.Jpeg is null) && phases.All(p => p == LlmPhase.Text)
            && asks.Any(a => a.User.Contains("scene-0", StringComparison.Ordinal)) && asks.Any(a => a.User.Contains("scene-1", StringComparison.Ordinal))
            && progress.Any(p => p.Contains("— 그림 없는 줄 ", StringComparison.Ordinal)), $"{asks.Count}번 · {string.Join(",", phases)} · {string.Join(" | ", asks.Select(a => $"{a.Temperature}{(IsProblemFix(a) ? " 고치기" : "")} {a.User[..Math.Min(70, a.User.Length)].ReplaceLineEndings(" ")}"))}");
        Expect("알림은 한 줄씩 받을 때와 같음", rows.All(r => lines.Contains(r.Fix.En) && r.Fix.Message == FixRowViewModel.RetriedMessage && r.Fix.UndoCommand.CanExecute(null)),
            string.Join(" / ", rows.Select(r => $"{r.Fix.En} · {r.Fix.Message}")));

        var mend = new RecordingChat(ask => ask.User.Contains(KoreanMark, StringComparison.Ordinal) ? $$"""{"korean":"{{RetryMendedKo}}"}"""
            : IsProblemFix(ask) ? $$"""{"line":"{{RetryMended}}"}""" : $$"""{"line":"{{RetryAbsent}}","line_ko":"신발 없이 무릎을 꿇는다"}""");
        session.ChatOverride = _ => mend;
        await Do("두 줄 다시 받기 — 고를 종류가 든 답", () => window.RetryRows(rows), window);
        Expect("받은 줄을 같은 요청 안에서 고침 · 새 뜻 · 알림", rows.All(r => r.Fix.En == LineFinish.En(RetryMended) && r.Fix.Ko == RetryMendedKo
            && r.Fix.Message.StartsWith("새로 받아 앱이 고쳤습니다(없는 것을 말하는 말)", StringComparison.Ordinal)) && mend.Asks.Count(IsProblemFix) >= 2,
            string.Join(" / ", rows.Select(r => r.Fix.Message)));

        var meaning = new RecordingChat(ask => ask.User.Contains(KoreanMark, StringComparison.Ordinal) ? $$"""{"korean":"{{BetterKo}}"}""" : "{}");
        session.ChatOverride = _ => meaning;
        const string Hand = "She kneels on the floor by the window and smiles at the camera";
        var mean = Find<Button>(window).First(b => b.Content is string s && s.StartsWith("뜻 없는 ", StringComparison.Ordinal));
        await Do("한 줄 손으로 고치기", () => { rows[1].Fix.En = Hand; return Task.CompletedTask; }, window, until: () => mean.IsVisible);
        await Do("[뜻 없는 1줄 뜻 받기]", () => Click(mean), window, until: () => Last(progress).StartsWith("뜻 없는 ", StringComparison.Ordinal));
        Expect("고친 문장의 뜻을 받음", rows[1].Fix.Ko == BetterKo && !rows[1].Fix.KoStale && meaning.Asks.Count == 1 && meaning.Asks[0].User.Contains(Hand, StringComparison.Ordinal),
            $"{rows[1].Fix.Ko} · {meaning.Asks.Count}번");

        const string Refined = "She kneels on the bed by the window and smiles warmly at the camera";
        var refine = new RecordingChat(_ => $$"""{"change":"warmly","en":"{{Refined}}","ko":"따뜻하게 웃는다"}""");
        session.ChatOverride = _ => refine;
        const string Said = "여러 줄 점검 — 더 따뜻하게";
        await Do("두 줄 같은 말로 고치기", () => window.RefineRows(rows, Said), window);
        Expect("함께 고침 · 알림 · ↶", refine.Asks.Count == 2 && rows.All(r => r.Fix.En == LineFinish.En(Refined) && r.Fix.Current.Source == FixSource.Refine
            && r.Fix.Message == "고쳤습니다. 앞 문장은 ↶로 돌아갑니다." && r.Fix.UndoCommand.CanExecute(null)), string.Join(" / ", rows.Select(r => $"{r.Fix.En} · {r.Fix.Message}")));
        _main.FixInstructions.Remove(Said);
        window.Finish();
    }
}
