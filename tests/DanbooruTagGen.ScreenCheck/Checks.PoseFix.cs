using System.Windows.Controls.Primitives;
using DanbooruTagGen.App.ViewModels.Fixing;
using DanbooruTagGen.App.Views.Fixing;
using DanbooruTagGen.Core.Fixing;
using DanbooruTagGen.Core.Workbench.Writing;
using static DanbooruTagGen.ScreenCheck.Probe;

namespace DanbooruTagGen.ScreenCheck;

/// <summary>카드 문장에서 자세 빼기(설계 2026-12-25): 다양성 점검 창의 걸린 카드 머리 [카드 문장에서 자세 빼기…] — 자세가 달라 걸린 짝이 있을 때만,
/// 둘 이상이면 흐린 줄로 알린다. 고칠 곳을 못 고르면(카드가 바뀜 · 근거가 태그에 있음) 고치지 않고 알린다. 고치기 창은 정해진 지시로 바로 고치기 시작.
/// [넣기]면 세기 그대로 그 자리에, 되돌리기 한 번, 그 카드의 줄을 접는다. 언어 모델은 켜지 않는다 — 찾은 짝을 지어서 보이고 고치기 창은 덮개로 대신한다.</summary>
internal static partial class Checks
{
    private const string PoseSentence = "The woman kneels on the bed and holds the sheet";
    private const string PoseFixed = "The woman is on the bed and holds the sheet";
    private const string PoseTag = "kneeling";

    /// <summary>말로 고치기에 받은 지시를 적어 두는 고치기 쪽.</summary>
    private sealed class InstructionHost : IFixHost
    {
        public List<string> Instructions { get; } = new();

        public bool CanRetry(FixRowViewModel row) => false;

        public bool CanRefine(FixRowViewModel row) => true;

        public Task<FixReply> RetryAsync(FixRowViewModel row, CancellationToken ct) => Task.FromResult(FixReply.Failed("없음"));

        public Task<FixReply> RefineAsync(FixRowViewModel row, string instruction, CancellationToken ct)
        {
            Instructions.Add(instruction);
            return Task.FromResult(new FixReply(PoseFixed, "", null));
        }

        public Task<FixReply> KoreanAsync(FixRowViewModel row, CancellationToken ct) => Task.FromResult(FixReply.Failed("없음"));
    }

    private static async Task PoseFixAsync(WorkbenchViewModel workbench)
    {
        Section("카드 문장에서 자세 빼기");
        var axes = workbench.CoherenceAxes().Where(a => a.Suggested).Select(a => a.Slot).ToList();
        var first = workbench.CoherencePlanFor(axes);
        var axis = first.Axes.FirstOrDefault(a => a.Options.Count >= 3);
        if (first.Scenes.Count == 0 || axis is null) { Expect("점검할 카드와 후보 셋 이상인 축이 있음", false); return; }
        var (slotIndex, groupIndex) = (first.Scenes[0].Slot, first.Scenes[0].Card);
        var card = ((AlternativeSlot)workbench.Document.Recipe.Slots[slotIndex]).Groups[groupIndex];
        int blocksBefore = workbench.Document.Recipe.PairBlocks?.Count ?? 0, tagsBefore = card.Tags.Count;
        card.Tags.Insert(0, $"({PoseSentence}:1.7)");
        card.Tags.Insert(1, PoseTag);   // 자세가 태그에 있는 경우를 보려고
        workbench.Commit("점검 문장");
        var plan = workbench.CoherencePlanFor(axes);
        var scene = plan.Scenes.First(s => s.Slot == slotIndex && s.Card == groupIndex);
        var options = plan.Axes.First(a => a.Where == axis.Where).Options.Take(3).ToList();
        var clashes = new List<Clash>
        {
            new(scene, options[0], "점검용 자세", ClashKind.Posture),
            new(scene, options[1], "점검용 자세", ClashKind.Posture),
            new(scene, options[2], "점검용 이유"),
        };
        workbench.BlockClashes([clashes[2]]);   // 고치면 이 막기는 풀린다(짝 막기 설계 2026-12-24) — 창이 알린다
        var run = new CoherenceRun(new CoherenceResult(clashes, clashes.Count, 0, 0) { PoseWords = new Dictionary<LinePart, string> { [scene] = "kneels" } }, null);
        static Task Click(Button b) { b.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent)); return Task.CompletedTask; }
        IEnumerable<Button> OkButtons(Window w) => Find<Button>(w).Where(b => Equals(b.Content, "괜찮음"));

        var window = OffScreen(new VarietyWindow(workbench, _window), 520, 640);
        await Do("다양성 점검 창", window.Show, window);
        await Do("자세가 달라 걸린 짝 둘 · 다른 짝 하나", () => window.ShowClashes(run), window);
        var fix = Find<Button>(window).Where(b => Equals(b.Content, "카드 문장에서 자세 빼기…")).ToList();
        Expect("걸린 카드 머리에 [카드 문장에서 자세 빼기…] 하나", fix.Count == 1, $"{fix.Count}개");
        Expect("자세가 달라 걸린 수를 알림", Find<TextBlock>(window).Any(t => t.Text.Contains("자세가 달라 걸린 것이 2가지입니다", StringComparison.Ordinal)));

        Expect("확인한 뒤 카드가 바뀌었으면 고치지 않음", workbench.PoseFixOf(scene with { Text = scene.Text + " x" }, "kneels") is { Raw: null, Note: { } changed }
            && changed.Contains("바뀌었습니다", StringComparison.Ordinal));
        var tagText = PairText.Of(PoseTag);
        Expect("자세 근거가 태그에 있으면 고치지 않고 그 태그를 알림", workbench.PoseFixOf(scene, tagText) is { Raw: null, Note: { } inTag }
            && inTag.Contains($"태그 '{tagText}'", StringComparison.Ordinal), workbench.PoseFixOf(scene, tagText).Note ?? "(알림 없음)");

        FixRowViewModel? asked = null;
        window.AskPoseFixOverride = (row, _) => { asked = row; return Task.FromResult<FixVersion?>(null); };
        await Do("[카드 문장에서 자세 빼기…] → 취소", () => Click(fix[0]), window, until: () => asked is not null);
        Expect("고치기 줄은 세기를 뺀 그 문장에서 시작", asked?.Current.En == PoseSentence, asked?.Current.En ?? "(없음)");
        Expect("취소하면 카드 그대로 · 걸린 줄 그대로", card.Tags[0] == $"({PoseSentence}:1.7)" && OkButtons(window).Count(b => b.IsVisible) == 3
            && Find<TextBlock>(window).Any(t => t.Text == "카드 문장을 그대로 두었습니다."), card.Tags[0]);

        int steps = workbench.Document.ChangeCount;
        window.AskPoseFixOverride = (_, _) => Task.FromResult<FixVersion?>(new FixVersion(PoseFixed, "", FixSource.Refine));
        await Do("[카드 문장에서 자세 빼기…] → 넣기", () => Click(fix[0]), window, until: () => card.Tags[0] != $"({PoseSentence}:1.7)");
        Expect("세기 그대로 그 자리에 · 되돌리기 한 단계", card.Tags[0] == $"({PoseFixed}:1.7)" && workbench.Document.ChangeCount == steps + 1, card.Tags[0]);
        Expect("그 카드의 걸린 줄은 모두 접힘 · 버튼은 꺼짐", OkButtons(window).All(b => !b.IsVisible) && !fix[0].IsEnabled);
        Expect("고쳤다는 알림 · 문장이 바뀌어 풀린 막은 짝 수", Find<TextBlock>(window).Any(t => t.Text.Contains("고쳤습니다", StringComparison.Ordinal)
                && t.Text.Contains("같이 안 나오게 해 둔 짝 1개", StringComparison.Ordinal)),
            string.Join(" / ", Find<TextBlock>(window).Select(t => t.Text).Where(t => t.Contains("고쳤", StringComparison.Ordinal))));
        window.Close();

        var host = new InstructionHost();
        var fixRow = new FixRowViewModel(new FixVersion(PoseSentence, "", FixSource.First), host, _main.FixInstructions);
        var dialog = OffScreen(new FixDialog("카드 문장에서 자세 빼기", fixRow, "넣기", null, null, startRefine: CoherenceCheck.DropPoseInstruction), 760, 300);
        await Do("정해진 지시로 여는 고치기 창", () => { dialog.Show(); return Task.CompletedTask; }, dialog, until: () => host.Instructions.Count > 0 && !fixRow.IsBusy);
        Expect("열자마자 그 지시로 고치기 · 지시 칸은 비어 있음", host.Instructions.SequenceEqual([CoherenceCheck.DropPoseInstruction]) && fixRow.Instruction.Length == 0
            && fixRow.En == PoseFixed, string.Join(" | ", host.Instructions));
        dialog.Close();

        workbench.UndoCommand.Execute(null);   // 자세 빼기
        var back = ((AlternativeSlot)workbench.Document.Recipe.Slots[slotIndex]).Groups[groupIndex];
        Expect("되돌리기 한 번에 처음 문장", back.Tags[0] == $"({PoseSentence}:1.7)", back.Tags[0]);
        workbench.UndoCommand.Execute(null);   // 막기
        workbench.UndoCommand.Execute(null);   // 점검 문장
        back = ((AlternativeSlot)workbench.Document.Recipe.Slots[slotIndex]).Groups[groupIndex];
        Expect("되돌려 처음 상태", !back.Tags.Any(t => t.Contains(PoseSentence, StringComparison.Ordinal) || t.Contains(PoseFixed, StringComparison.Ordinal))
            && back.Tags.Count == tagsBefore && (workbench.Document.Recipe.PairBlocks?.Count ?? 0) == blocksBefore);
    }
}
