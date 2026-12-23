using System.Windows.Controls.Primitives;
using static DanbooruTagGen.ScreenCheck.Probe;

namespace DanbooruTagGen.ScreenCheck;

/// <summary>찾은 짝 막기(설계 2026-12-24): 다양성 점검 창의 [같이 안 나오게] · [이 카드의 N가지 모두 …] · [막은 짝 모두 풀기].
/// 언어 모델은 켜지 않는다 — 찾은 짝을 지어서 보인다.</summary>
internal static partial class Checks
{
    private static async Task PairBlocksAsync(WorkbenchViewModel workbench)
    {
        Section("찾은 짝 막기");
        // 창이 처음 골라 두는 축(체위 축, 없으면 모두) — 범위 안내가 그 축으로 센다.
        var plan = workbench.CoherencePlanFor(workbench.CoherenceAxes().Where(a => a.Suggested).Select(a => a.Slot));
        var axis = plan.Axes.FirstOrDefault(a => a.Options.Count >= 3);
        if (plan.Scenes.Count == 0 || axis is null) { Expect("점검할 카드와 후보 셋 이상인 축이 있음", false); return; }
        var scene = plan.Scenes[0];
        var options = axis.Options.Take(3).ToList();
        var clashes = options.Select(o => new Clash(scene, o, "점검용 이유")).ToList();
        int Blocks() => workbench.Document.Recipe.PairBlocks?.Count ?? 0;
        int before = Blocks();
        static void Click(Button b) => b.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));

        var window = OffScreen(new VarietyWindow(workbench, _window), 520, 640);
        await Do("다양성 점검 창", window.Show, window);
        await Do("찾은 짝 셋 보이기", () => window.ShowClashes(new CoherenceRun(new CoherenceResult(clashes, clashes.Count, 0, 0), null)), window);
        var one = Find<Button>(window).Where(b => Equals(b.Content, "같이 안 나오게")).ToList();
        Expect("후보마다 [같이 안 나오게]", one.Count == 3, $"{one.Count}개");
        await Do("짝 하나 같이 안 나오게", () => Click(one[0]), window);
        Expect("레시피에 그 짝 하나", Blocks() == before + 1 && workbench.Document.Recipe.PairBlocks!.Contains(CoherenceCheck.BlockOf(scene, options[0])));
        Expect("되돌릴 수 있게 기록", workbench.UndoCommand.CanExecute(null));
        Expect("다음 점검에서 묻지 않음", CoherenceCheck.Questions(plan, workbench.PairBlockKeys)
            .All(q => q.Scene != scene || !q.Options.Contains(options[0])));
        Expect("범위 안내에 막은 짝", Find<TextBlock>(window).Any(t => t.Text.Contains("같이 안 나오게 한 짝 1개")),
            string.Join(" / ", Find<TextBlock>(window).Select(t => t.Text).Where(t => t.Contains("같이"))));

        var all = Find<Button>(window).First(b => b.Content is string s && s.StartsWith("이 카드의 3가지 모두", StringComparison.Ordinal));
        await Do("남은 둘 모두 같이 안 나오게", () => Click(all), window);
        Expect("셋 다 막힘(이미 막은 것은 겹치지 않음)", Blocks() == before + 3, $"{Blocks()}개");
        Expect("막은 줄은 접힘", one.All(b => !b.IsVisible));

        await Do("되돌리기", () => workbench.UndoCommand.Execute(null), window);
        Expect("되돌리면 하나만 남음", Blocks() == before + 1);
        var clear = Find<Button>(window).First(b => Equals(b.Content, "막은 짝 모두 풀기"));
        await Do("막은 짝 모두 풀기", () => Click(clear), window);
        Expect("모두 풀면 저장할 칸도 비움", workbench.Document.Recipe.PairBlocks is null);
        window.Close();

        workbench.UndoCommand.Execute(null);   // 모두 풀기
        workbench.UndoCommand.Execute(null);   // 하나 막기
        Expect("되돌려 처음 상태", Blocks() == before);
    }
}
