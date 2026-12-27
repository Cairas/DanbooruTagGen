using DanbooruTagGen.Core.Workbench.Reading;
using System.Text.Json;
using static DanbooruTagGen.ScreenCheck.Probe;

namespace DanbooruTagGen.ScreenCheck;

/// <summary>카드의 큰 자세 · 장소(설계 2026-12-26): 어긋난 조합 찾기가 읽은 것이 카드 보기 · 목록 요약에 보이고, 카드 글을 바꾸면 사라진다.
/// 모델은 켜지 않는다 — 장면 읽기에 가짜 답을 준다(<see cref="WorkbenchViewModel.RunOverride"/>).</summary>
internal static partial class Checks
{
    private const string LabelPlace = "check room";

    private static async Task SceneLabelsAsync(WorkbenchViewModel workbench)
    {
        Section("카드의 자세 · 장소");
        // 후보가 가장 적은 축 하나 — 장면 읽기만 보면 되고, 질문이 수천 개면 가짜 답도 오래 걸린다
        var axes = workbench.CoherenceAxes().Where(a => a.Options > 0).OrderBy(a => a.Options).Take(1).Select(a => a.Slot).ToList();
        var plan = workbench.CoherencePlanFor(axes);
        var scenes = plan.Scenes.Distinct().ToList();
        if (scenes.Count < 2 || plan.Axes.Count == 0) { Expect("점검할 카드 둘과 축이 있음", false, $"카드 {scenes.Count} · 축 {plan.Axes.Count}"); return; }
        var first = scenes[0];
        var other = scenes.First(s => s.Text != first.Text);
        SceneCardViewModel CardOf(LinePart scene) => workbench.SceneBundles.First(b => b.SlotIndex == scene.Slot).Cards[scene.Card];
        var words = first.Text[..Math.Min(12, first.Text.Length)];
        var read = JsonSerializer.Serialize(new { words, pose = "kneeling", place = LabelPlace });
        var chat = new RecordingChat(a => !a.User.StartsWith("Read one scene", StringComparison.Ordinal) ? "{}"
            : a.User.Contains(":\n" + first.Text + "\n\n", StringComparison.Ordinal) ? read
            : """{"words":"","pose":"none","place":"none"}""");
        int changes = workbench.Document.ChangeCount;
        bool undo = workbench.UndoCommand.CanExecute(null);
        var note = $"자세 {CoherenceCheck.PostureKo["kneeling"]} · 장소 {LabelPlace}";

        workbench.RunOverride = async (_, work) => { await work(new ServerChat(chat)); return null; };
        CoherenceRun? run = null;
        try { await Do("어긋난 조합 찾기(가짜 답)", async () => run = await workbench.CheckCoherenceAsync(axes, new Progress<string>(), default), _window); }
        finally { workbench.RunOverride = null; }

        Expect("점검이 끝남", run?.Result is not null, run?.Stopped ?? "");
        Expect("장면마다 한 번 읽음", chat.Asks.Count(a => a.User.StartsWith("Read one scene", StringComparison.Ordinal)) == scenes.Count,
            $"{chat.Asks.Count}번 물음");
        Expect("읽은 카드에 자세 · 장소", CardOf(first).PoseNote == note, CardOf(first).PoseNote ?? "(없음)");
        Expect("목록 요약 앞에도", CardOf(first).Summary.StartsWith($"[{note}] ", StringComparison.Ordinal), CardOf(first).Summary);
        Expect("요약 설명에 틀릴 수 있다는 말", CardOf(first).SummaryTooltip.Contains(SceneCardViewModel.PoseNoteTip, StringComparison.Ordinal));
        Expect("둘 다 none인 카드는 표시 없음", CardOf(other).PoseNote is null && !CardOf(other).Summary.StartsWith('['), CardOf(other).Summary);
        Expect("편집 기록은 늘지 않음", workbench.Document.ChangeCount == changes && workbench.UndoCommand.CanExecute(null) == undo);
        Expect("카드 글로 기억", workbench.Document.Meta.SceneLabels.TryGetValue(first.Text, out var kept) && kept == new SceneLabel("kneeling", LabelPlace));
        Expect("화면에 보임", Find<TextBlock>(_window).Any(t => t.Text == note || t.Text.StartsWith($"[{note}] ", StringComparison.Ordinal)),
            string.Join(" / ", Find<TextBlock>(_window).Select(t => t.Text).Where(t => t.Contains("자세", StringComparison.Ordinal)).Take(5)));

        if (CardOf(first).Chips.FirstOrDefault(c => AnimaTags.IsSafetyRaw(c.Raw)) is { } rating)
        {
            await Do("읽은 카드의 안전 태그 지우기", () => workbench.RemoveChip(rating), _window);
            Expect("등급은 카드 글이 아니라 표시가 남음", CardOf(first).PoseNote == note, CardOf(first).Summary);
            await Do("되돌리기", () => workbench.UndoCommand.Execute(null), _window);
        }
        var chip = CardOf(first).Chips.First(c => !AnimaTags.IsSafetyRaw(c.Raw));
        await Do("읽은 카드의 태그 하나 지우기", () => workbench.RemoveChip(chip), _window);
        Expect("글이 바뀌면 표시가 사라짐", CardOf(first).PoseNote is null && !CardOf(first).Summary.StartsWith('['), CardOf(first).Summary);
        Expect("화면에서도 사라짐", !Find<TextBlock>(_window).Any(t => t.Text == note || t.Text.StartsWith($"[{note}] ", StringComparison.Ordinal)));
        await Do("되돌리기", () => workbench.UndoCommand.Execute(null), _window);
        Expect("글이 돌아오면 표시도 돌아옴", CardOf(first).PoseNote == note, CardOf(first).PoseNote ?? "(없음)");
    }

    /// <summary>답을 서버처럼 다른 스레드에서 돌려준다 — 곧바로 끝나는 가짜 답은 수천 개 질문을 모두 화면 스레드에서 이어 돌려
    /// 실제로는 없는 멈춤을 만든다.</summary>
    private sealed class ServerChat(ILlmChat inner) : ILlmChat
    {
        public async Task<ChatReply> AskAsync(ChatAsk ask, CancellationToken ct)
        {
            await Task.Delay(1, ct).ConfigureAwait(false);
            return await inner.AskAsync(ask, ct).ConfigureAwait(false);
        }
    }
}
