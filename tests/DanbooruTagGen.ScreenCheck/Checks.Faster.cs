using System.Net.Http;
using System.Text.Json;
using System.Windows;
using System.Windows.Input;
using DanbooruTagGen.App.Services;
using DanbooruTagGen.App.ViewModels.Workbench;
using DanbooruTagGen.App.Views.Workbench;
using DanbooruTagGen.Core.Fixing;
using DanbooruTagGen.Core.Models;
using DanbooruTagGen.Core.Workbench.Reading;
using DanbooruTagGen.Core.Workbench.Writing;
using static DanbooruTagGen.ScreenCheck.Probe;

namespace DanbooruTagGen.ScreenCheck;

/// <summary>B(설계 2026-12-25): [모두에 요청]을 세션 한 번 사용 안에서 여러 줄 동시에. 모델은 가짜 — 답이 늦게 오고, 동시에 든 요청 수를 잰다.</summary>
internal static partial class Checks
{
    /// <summary>답이 <paramref name="delayMs"/> 뒤에 오는 가짜 채팅. 받은 원문 뒤에 말을 붙여 돌려주고, 동시에 든 요청 수의 최댓값을 잰다.
    /// <see cref="FailWith"/>가 있으면 기다린 뒤 그 예외를 낸다. 처음 <see cref="FastFirst"/>개 요청은 30ms 만에 답한다.</summary>
    private sealed class SlowChat(int delayMs) : ILlmChat
    {
        private int _inFlight, _max, _count;
        public int MaxInFlight => Volatile.Read(ref _max);
        public int Count => Volatile.Read(ref _count);
        public Exception? FailWith { get; init; }
        public int FastFirst { get; init; }

        public async Task<ChatReply> AskAsync(ChatAsk ask, CancellationToken ct)
        {
            int now = Interlocked.Increment(ref _inFlight);
            int number = Interlocked.Increment(ref _count);
            for (int seen = Volatile.Read(ref _max); now > seen; seen = Volatile.Read(ref _max))
                if (Interlocked.CompareExchange(ref _max, now, seen) == seen) break;
            try
            {
                await Task.Delay(number <= FastFirst ? 30 : delayMs, ct);
                if (FailWith is { } fail) throw fail;
                var original = ask.User.Split('\n').FirstOrDefault(l => l.StartsWith("Original sentence: ", StringComparison.Ordinal))?["Original sentence: ".Length..].Trim() ?? "";
                return new ChatReply(JsonSerializer.Serialize(new { change = "wet with sweat", en = original + ", her skin wet with sweat", ko = "땀에 젖은" }), "stop");
            }
            finally { Interlocked.Decrement(ref _inFlight); }
        }
    }

    private static readonly string[] FasterTexts =
    [
        "she glances at the viewer over her left shoulder",
        "she bites her lower lip and looks at the camera",
        "she covers her mouth with one hand and giggles",
        "she closes her eyes and tilts her head back",
        "she smiles softly with her cheeks flushed and warm",
        "she stares straight at the viewer and parts her lips",
    ];

    /// <summary>동시에 많아야 4줄 · 답은 제 줄에 · 끝 문구, [멈추기]면 답 안 온 줄은 그대로, 모델 오류면 남은 줄에 한국어 한 줄.</summary>
    private static async Task FasterRequestAsync(WorkbenchViewModel workbench)
    {
        Section("모두에 요청: 동시 보내기");
        var recipe = workbench.Document.Recipe;
        var axis = new RandomPoolSlot { Label = "점검 동시" };
        foreach (var t in FasterTexts) axis.Tags.Add($"({t}:1.2)");
        recipe.Slots.Add(axis);
        workbench.Commit("점검 동시");
        int slot = recipe.Slots.Count - 1;

        var quick = new SlowChat(80);
        await using (var session = new FixSession(workbench.Llm, () => _window, "점검") { ChatOverride = _ => quick })
        {
            var (window, mine) = await OpenFasterAsync(workbench, session, slot);
            Expect("보내기 전에는 '보낸 줄 중 안 바뀐 줄' 버튼을 못 누름", Find<Button>(window).Any(b => Equals(b.Content, ConceptRequestWindow.UnchangedText) && !b.IsEnabled));
            await Do("6줄 보내기", () => Click(Find<Button>(window).First(b => Equals(b.Content, ConceptRequestWindow.SendText))), window, () => window.Pending.IsCompleted);
            Expect("여러 줄을 함께(많아야 4)", quick.MaxInFlight >= 2 && quick.MaxInFlight <= ChatParallel.MaxParallel, $"동시 {quick.MaxInFlight}");
            Expect("답은 제 줄에", mine.Count == FasterTexts.Length && mine.Select(r => r.Fix.En).SequenceEqual(FasterTexts.Select(t => t + ", her skin wet with sweat")),
                string.Join(" | ", mine.Select(r => r.Fix.En)));
            Expect("끝 문구 · 걸린 시간(켜 둔 모델)", Find<TextBlock>(window).Any(t => t.Text.StartsWith("6줄 중 6줄이 바뀌었습니다. 걸린 시간 ", StringComparison.Ordinal)
                && !t.Text.Contains("모델 켜기", StringComparison.Ordinal)));
            await Do("안 바뀐 줄만 체크(다 바뀜)", () => Click(Find<Button>(window).First(b => Equals(b.Content, ConceptRequestWindow.UnchangedText))), window);
            Expect("바뀐 줄은 체크가 꺼짐", mine.All(r => !r.Use));

            // 설계 I: 방금 보내 바뀐 줄을 한 번에 — 그 뒤로 손으로 고친 줄은 그대로
            var undo = Find<Button>(window).First(b => b.Content is string s && s.StartsWith("방금 바뀐 ", StringComparison.Ordinal));
            Expect("되돌릴 줄 수 · 끝 문구에 되돌리는 길", undo.IsVisible && undo.IsEnabled && Equals(undo.Content, ConceptRequestWindow.UndoLastLabel(6))
                && Find<TextBlock>(window).Any(t => t.Text.Contains("[방금 바뀐 줄 되돌리기]로 한 번에, 줄마다 ↶로 앞 문장으로 돌아갑니다. 넣을 줄만", StringComparison.Ordinal)), $"{undo.Content}");
            const string HandLine = "she waves at the viewer with both hands";
            await Do("한 줄 손으로 고치기", () => { mine[2].Fix.En = HandLine; return Task.CompletedTask; }, window, until: () => Equals(undo.Content, ConceptRequestWindow.UndoLastLabel(5)));
            await Do("방금 바뀐 5줄 되돌리기", () => Click(undo), window);
            Expect("보내기 전 문장으로 · 손으로 고친 줄은 그대로 · 버튼 숨김", mine.Where((_, i) => i != 2).All(r => !r.Changed && r.Fix.Current.Source != FixSource.Refine)
                && mine[2].Fix.En == HandLine && !undo.IsVisible
                && Find<TextBlock>(window).Any(t => t.Text == "방금 바뀐 6줄 중 5줄을 보내기 전 문장으로 되돌렸습니다 — 그 뒤로 다시 고친 1줄은 그대로입니다."),
                string.Join(" | ", mine.Select(r => r.Fix.En)));
            window.Close();
        }

        var slow = new SlowChat(5000);
        await using (var session = new FixSession(workbench.Llm, () => _window, "점검") { ChatOverride = _ => slow })
        {
            var (window, mine) = await OpenFasterAsync(workbench, session, slot);
            await Do("보내기(답이 늦음)", () => Click(Find<Button>(window).First(b => Equals(b.Content, ConceptRequestWindow.SendText))), window, () => slow.Count >= 1);
            Expect("보내는 동안 범위 · 줄 칸은 잠김", Find<ComboBox>(window).Where(c => ReferenceEquals(c.ItemsSource, ConceptRequestWindow.Scopes) || ReferenceEquals(c.ItemsSource, ConceptRequestWindow.Problems))
                .Count(c => !c.IsEnabled) == 2);
            await Do("멈추기", () => Click(Find<Button>(window).First(b => Equals(b.Content, "멈추기"))), window, () => window.Pending.IsCompleted);
            Expect("멈추면 답 안 온 줄은 그대로 · 멈췄다고 알림", mine.All(r => !r.Changed && !r.Fix.IsBusy)
                && Find<TextBlock>(window).Any(t => t.Text.StartsWith("멈췄습니다 — 6줄 중 0줄의 답을 받았고", StringComparison.Ordinal)),
                string.Join(" / ", Find<TextBlock>(window).Select(t => t.Text).Where(t => t.Contains("줄", StringComparison.Ordinal)).Take(3)));
            window.Close();
        }

        var partly = new SlowChat(5000) { FastFirst = 2 };
        await using (var session = new FixSession(workbench.Llm, () => _window, "점검") { ChatOverride = _ => partly })
        {
            var (window, mine) = await OpenFasterAsync(workbench, session, slot);
            mine[^1].Use = false;   // 이 줄은 보내지 않는다 — 아래 '보낸 줄 중 안 바뀐 줄'에 들지 않아야 한다
            await Do("보내기(두 줄만 빨리 옴)", () => Click(Find<Button>(window).First(b => Equals(b.Content, ConceptRequestWindow.SendText))), window,
                () => mine.Count(r => r.Changed) >= 2);
            await Do("멈추기(두 줄 받은 뒤)", () => Click(Find<Button>(window).First(b => Equals(b.Content, "멈추기"))), window, () => window.Pending.IsCompleted);
            Expect("멈추면 받은 줄 수를 바로 셈", mine.Count(r => r.Changed) == 2 && mine.All(r => !r.Fix.IsBusy)
                && Find<TextBlock>(window).Any(t => t.Text.StartsWith("멈췄습니다 — 5줄 중 2줄의 답을 받았고 2줄이 바뀌었습니다.", StringComparison.Ordinal)),
                string.Join(" / ", Find<TextBlock>(window).Select(t => t.Text).Where(t => t.StartsWith("멈췄", StringComparison.Ordinal)).Take(1)));
            foreach (var r in window.VisibleRows) r.Use = false;
            await Do("보낸 줄 중 안 바뀐 줄만 체크(멈춤)", () => Click(Find<Button>(window).First(b => Equals(b.Content, ConceptRequestWindow.UnchangedText))), window);
            Expect("답 안 온 셋만 체크 · 안 보낸 줄은 그대로", window.VisibleRows.Where(r => r.Use).ToHashSet().SetEquals(mine.SkipLast(1).Where(r => !r.Changed))
                && mine.SkipLast(1).Count(r => !r.Changed) == 3 && !mine[^1].Use,
                $"체크 {window.VisibleRows.Count(r => r.Use)}줄 · 보이는 줄 {window.VisibleRows.Count}");
            window.Close();
        }

        var failing = new SlowChat(30) { FailWith = new HttpRequestException("점검 오류") };
        await using (var session = new FixSession(workbench.Llm, () => _window, "점검") { ChatOverride = _ => failing })
        {
            var (window, mine) = await OpenFasterAsync(workbench, session, slot);
            await Do("보내기(모델 오류)", () => Click(Find<Button>(window).First(b => Equals(b.Content, ConceptRequestWindow.SendText))), window, () => window.Pending.IsCompleted);
            Expect("모델 오류면 줄마다 한국어 한 줄 · 문장은 그대로", mine.All(r => !r.Changed && r.Fix.Message == "요청이 실패했습니다 — 점검 오류")
                && Find<TextBlock>(window).Any(t => t.Text.StartsWith("요청이 실패했습니다 — 점검 오류 — 6줄 중 0줄", StringComparison.Ordinal)),
                string.Join(" / ", mine.Select(r => r.Fix.Message)));
            foreach (var r in mine) r.Use = false;
            await Do("안 바뀐 줄만 체크(실패한 줄)", () => Click(Find<Button>(window).First(b => Equals(b.Content, ConceptRequestWindow.UnchangedText))), window);
            Expect("실패한 줄이 다시 체크됨", mine.All(r => r.Use));
            window.Close();
        }
        await Do("점검 축 지우기", () => workbench.UndoCommand.Execute(null), _window);
        await ProblemFilterAsync(workbench);
    }

    /// <summary>[모두에 요청]의 '줄' 거르기: 살펴볼 말(생김새 · 애매한 말 …)이 든 줄만 보이고, 그 종류에 맞는 요청을 채운다(사람이 쓴 요청은 두고).
    /// 줄마다 살펴볼 말을 보인다.</summary>
    private static async Task ProblemFilterAsync(WorkbenchViewModel workbench)
    {
        Section("모두에 요청: 살펴볼 말이 든 줄만");
        string looks = "she flips her long blonde hair over one shoulder", vague = "she seems shy as she glances at the viewer", clean = "she bites her lower lip and looks at the camera";
        var recipe = workbench.Document.Recipe;
        var axis = new RandomPoolSlot { Label = "점검 거르기" };
        foreach (var t in new[] { looks, vague, clean }) axis.Tags.Add($"({t}:1.2)");
        recipe.Slots.Add(axis);
        workbench.Commit("점검 거르기");
        int slot = recipe.Slots.Count - 1;
        await using (var session = new FixSession(workbench.Llm, () => _window, "점검") { ChatOverride = _ => new SlowChat(10) })
        {
            var rows = workbench.RequestRowsOf(session);
            var mine = rows.Where(r => r.Sentence.At.SlotIndex == slot).ToList();
            var window = OffScreen(new ConceptRequestWindow(rows, session), 940, 760);
            await Do("창 열기", window.Show, window);
            var problem = Find<ComboBox>(window).First(c => ReferenceEquals(c.ItemsSource, ConceptRequestWindow.Problems));
            var request = Find<TextBox>(window).First(t => t.ToolTip is string tip && tip.StartsWith("예: 더 노골적으로", StringComparison.Ordinal));
            List<string> Seen() => window.VisibleRows.Where(mine.Contains).Select(r => r.Fix.En).ToList();
            Expect("처음에는 모든 줄 · 살펴볼 줄 수를 알림", Seen().Count == 3 && request.Text.Length == 0
                && Find<TextBlock>(window).Any(t => t.Text.StartsWith("살펴볼 말이 든 줄 ", StringComparison.Ordinal) && t.Text.Contains("줄: '살펴볼 말이 든 줄'", StringComparison.Ordinal)),
                string.Join(" / ", Find<TextBlock>(window).Select(t => t.Text).Where(t => t.StartsWith("살펴볼", StringComparison.Ordinal))));
            Expect("줄마다 살펴볼 말", mine[0].Note.Contains("생김새 'long blonde hair'", StringComparison.Ordinal) && mine[1].Note.Contains("애매한 말 'seems'", StringComparison.Ordinal)
                && mine[2].Note.Length == 0, string.Join(" / ", mine.Select(r => r.Note)));

            var looksProblem = ConceptRequestWindow.Problems.First(p => p.Kinds == IssueKinds.Looks);
            var vagueProblem = ConceptRequestWindow.Problems.First(p => p.Kinds == IssueKinds.Vague);
            await Do("줄: 남은 생김새", () => problem.SelectedItem = looksProblem, window);
            // 옷이 빼기인 컨셉(캐릭터 몫, 설계 2026-12-28 R)이면 옷 이름도 빼라고 채운다
            var looksRequest = workbench.Owned().Clothing ? ConceptRequestWindow.LooksClothingRequest : looksProblem.Request;
            Expect("생김새가 든 줄만 · 맞는 요청을 채움", Seen().SequenceEqual([looks]) && request.Text == looksRequest, string.Join(" / ", Seen()) + " | " + request.Text);
            Expect("몇 줄인지 알림", Find<TextBlock>(window).Any(t => t.Text.StartsWith(looksProblem.Name + ": ", StringComparison.Ordinal)));
            await Do("줄: 애매한 말", () => problem.SelectedItem = vagueProblem, window);
            Expect("애매한 말이 든 줄만 · 채운 요청은 바뀜", Seen().SequenceEqual([vague]) && request.Text == vagueProblem.Request, string.Join(" / ", Seen()) + " | " + request.Text);
            await Do("요청 고쳐 쓰기", () => request.Text = "보이는 것만 또렷하게", window);
            await Do("줄: 살펴볼 말 모두", () => problem.SelectedItem = ConceptRequestWindow.Problems.First(p => p.Kinds == IssueKinds.All), window);
            Expect("둘 다 보임 · 사람이 쓴 요청은 그대로", Seen().SequenceEqual([looks, vague]) && request.Text == "보이는 것만 또렷하게", string.Join(" / ", Seen()) + " | " + request.Text);
            await Do("줄: 모든 줄", () => problem.SelectedIndex = 0, window);
            Expect("다시 모든 줄", Seen().Count == 3);
            await Do("요청 칸에서 Enter", () => { PressEnter(request); return Task.CompletedTask; }, window, () => window.Pending.IsCompleted && mine.All(r => r.Changed));
            Expect("Enter면 체크한 줄에 보냄", mine.All(r => r.Changed && r.Fix.En.EndsWith("her skin wet with sweat", StringComparison.Ordinal)),
                string.Join(" / ", mine.Select(r => r.Fix.En)));
            window.Close();

            rows = workbench.RequestRowsOf(session);
            var looksRow = rows.Single(r => r.Sentence.At.SlotIndex == slot && r.Fix.En == looks);
            window = OffScreen(new ConceptRequestWindow(rows, session), 940, 760);
            await Do("창 다시 열기", window.Show, window);
            problem = Find<ComboBox>(window).First(c => ReferenceEquals(c.ItemsSource, ConceptRequestWindow.Problems));
            await Do("줄: 남은 생김새 → 보내기", () => { problem.SelectedItem = looksProblem; return Click(Find<Button>(window).First(b => Equals(b.Content, ConceptRequestWindow.SendText))); },
                window, () => window.Pending.IsCompleted && looksRow.Changed);
            string reply = looks + ", her skin wet with sweat";
            Expect("모델이 남긴 생김새를 앱이 마저 덞(↶면 모델의 답)", looksRow.Fix.En == LookWords.Strip(reply) && looksRow.Fix.En != reply && !LookWords.Has(looksRow.Fix.En)
                && looksRow.Fix.Current.Source == FixSource.Auto && Find<TextBlock>(window).Any(t => t.Text.Contains("앱이 마저 덜었습니다", StringComparison.Ordinal)),
                looksRow.Fix.En + " | " + string.Join(" / ", Find<TextBlock>(window).Select(t => t.Text).Where(t => t.Contains("바뀌었", StringComparison.Ordinal))));
            await Do("↶", () => looksRow.Fix.UndoCommand.Execute(null), window);
            Expect("↶면 모델의 답", looksRow.Fix.En == reply, looksRow.Fix.En);
            await Do("한 번 더 보내기(남은 생김새)", () => Click(Find<Button>(window).First(b => Equals(b.Content, ConceptRequestWindow.SendText))),
                window, () => window.Pending.IsCompleted && looksRow.Fix.Current.Source == FixSource.Auto);
            var undo = Find<Button>(window).First(b => b.Content is string s && s.StartsWith("방금 바뀐 ", StringComparison.Ordinal));
            await Do("방금 바뀐 줄 되돌리기", () => Click(undo), window);
            Expect("앱이 덜어 얹은 판까지 한 번에 · 보내기 전 문장", looksRow.Fix.En == reply && looksRow.Fix.Current.Source != FixSource.Auto && !undo.IsVisible, looksRow.Fix.En);
            window.Close();
        }
        await Do("점검 축 지우기", () => workbench.UndoCommand.Execute(null), _window);
    }

    private static void PressEnter(UIElement target) =>
        target.RaiseEvent(new KeyEventArgs(Keyboard.PrimaryDevice, PresentationSource.FromVisual(target)!, 0, Key.Enter) { RoutedEvent = Keyboard.PreviewKeyDownEvent });

    /// <summary>점검 축의 줄만 체크하고 범위를 변주 축으로 둔 창을 연다(말까지 써 둔다).</summary>
    private static async Task<(ConceptRequestWindow Window, List<ConceptRequestRow> Mine)> OpenFasterAsync(WorkbenchViewModel workbench, FixSession session, int slot)
    {
        var rows = workbench.RequestRowsOf(session);
        var mine = rows.Where(r => r.Sentence.At.SlotIndex == slot).ToList();
        foreach (var r in rows) r.Use = mine.Contains(r);
        var window = OffScreen(new ConceptRequestWindow(rows, session), 940, 760);
        await Do("창 열기", window.Show, window);
        Find<ComboBox>(window).First(c => ReferenceEquals(c.ItemsSource, ConceptRequestWindow.Scopes)).SelectedIndex = 2;
        Find<TextBox>(window).First(t => t.ToolTip is string tip && tip.StartsWith("예: 더 노골적으로", StringComparison.Ordinal)).Text = "온몸이 땀에 젖게";
        return (window, mine);
    }
}
