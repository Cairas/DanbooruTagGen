using System.Net.Http;
using System.Text.Json;
using DanbooruTagGen.App.Services;
using DanbooruTagGen.App.ViewModels.Workbench;
using DanbooruTagGen.App.Views.Workbench;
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
            await Do("6줄 보내기", () => Click(Find<Button>(window).First(b => Equals(b.Content, ConceptRequestWindow.SendText))), window, () => window.Pending.IsCompleted);
            Expect("여러 줄을 함께(많아야 4)", quick.MaxInFlight >= 2 && quick.MaxInFlight <= ChatParallel.MaxParallel, $"동시 {quick.MaxInFlight}");
            Expect("답은 제 줄에", mine.Count == FasterTexts.Length && mine.Select(r => r.Fix.En).SequenceEqual(FasterTexts.Select(t => t + ", her skin wet with sweat")),
                string.Join(" | ", mine.Select(r => r.Fix.En)));
            Expect("끝 문구 · 걸린 시간(켜 둔 모델)", Find<TextBlock>(window).Any(t => t.Text.StartsWith("6줄 중 6줄이 바뀌었습니다. 걸린 시간 ", StringComparison.Ordinal)
                && !t.Text.Contains("모델 켜기", StringComparison.Ordinal)));
            await Do("안 바뀐 줄만 체크(다 바뀜)", () => Click(Find<Button>(window).First(b => Equals(b.Content, ConceptRequestWindow.UnchangedText))), window);
            Expect("바뀐 줄은 체크가 꺼짐", mine.All(r => !r.Use));
            window.Close();
        }

        var slow = new SlowChat(5000);
        await using (var session = new FixSession(workbench.Llm, () => _window, "점검") { ChatOverride = _ => slow })
        {
            var (window, mine) = await OpenFasterAsync(workbench, session, slot);
            await Do("보내기(답이 늦음)", () => Click(Find<Button>(window).First(b => Equals(b.Content, ConceptRequestWindow.SendText))), window, () => slow.Count >= 1);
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
            await Do("보내기(두 줄만 빨리 옴)", () => Click(Find<Button>(window).First(b => Equals(b.Content, ConceptRequestWindow.SendText))), window,
                () => mine.Count(r => r.Changed) >= 2);
            await Do("멈추기(두 줄 받은 뒤)", () => Click(Find<Button>(window).First(b => Equals(b.Content, "멈추기"))), window, () => window.Pending.IsCompleted);
            Expect("멈추면 받은 줄 수를 바로 셈", mine.Count(r => r.Changed) == 2 && mine.All(r => !r.Fix.IsBusy)
                && Find<TextBlock>(window).Any(t => t.Text.StartsWith("멈췄습니다 — 6줄 중 2줄의 답을 받았고 2줄이 바뀌었습니다.", StringComparison.Ordinal)),
                string.Join(" / ", Find<TextBlock>(window).Select(t => t.Text).Where(t => t.StartsWith("멈췄", StringComparison.Ordinal)).Take(1)));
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
    }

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
