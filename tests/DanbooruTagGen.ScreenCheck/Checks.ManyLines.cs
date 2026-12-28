using static DanbooruTagGen.ScreenCheck.Probe;

namespace DanbooruTagGen.ScreenCheck;

/// <summary>결과 여러 줄 한 번에(설계 2026-12-26 K): 결과 창에서 수백 줄을 골라 한 번에 다시 뽑기 · 잠그기 · 풀기 · 복사할 글,
/// 모순 있는 줄 · 토큰 넘는 줄을 한 번에 다시 뽑기, 마지막 여러 줄 일을 한 번에 되돌리기(그 뒤 고친 줄은 그대로).</summary>
internal static partial class Checks
{
    private static async Task ManyLinesAsync(GenerationViewModel gen)
    {
        const int Picked = 200;
        var window = OffScreen(new ResultsWindow { DataContext = gen }, 1050, 700);
        await Do("결과 창 열기", window.Show, window);
        Section($"결과 여러 줄 한 번에: {gen.ResultLines.Count:N0}줄 중 {Picked}줄");
        var list = window.LineList;
        Button Named(string text) => Find<Button>(window).First(b => Equals(b.Content, text));
        // 명령에 묶인 버튼은 Click 이벤트로는 돌지 않는다 — 켜져 있고 보일 때 그 명령을 부른다.
        static Task Press(Button b)
        {
            if (b.IsVisible && b.IsEnabled && b.Command?.CanExecute(b.CommandParameter) == true) b.Command.Execute(b.CommandParameter);
            return Task.CompletedTask;
        }
        Expect("고르기 전에는 여러 줄 버튼이 숨음", !gen.HasManyPicked && !Find<Button>(window).Any(b => b.Content is string s && s.StartsWith("고른 ", StringComparison.Ordinal) && b.IsVisible));

        var picked = gen.ResultLines.Where(l => !l.IsLocked).Take(Picked).ToList();
        var others = gen.ResultLines.Except(picked).Select(l => (l, l.RawText)).ToList();
        var first = picked.Select(l => l.RawText).ToList();
        await Do($"{Picked}줄 고르기", () => { list.SelectedItems.Clear(); foreach (var line in picked) list.SelectedItems.Add(line); }, window);
        Expect("고른 줄 버튼 · 한 줄 버튼은 숨음", Named(GenerationViewModel.RerollPickedLabel(Picked)).IsVisible && Named($"고른 {Picked}줄 잠그기").IsVisible
            && Named($"고른 {Picked}줄 복사").IsVisible && !Find<Button>(window).Any(b => Equals(b.Content, "이 줄만 다시 뽑기") && b.IsVisible));
        Expect("복사할 글은 목록 순서대로 고른 줄", gen.PickedLinesText() == string.Join("\n", picked.OrderBy(l => l.Number).Select(l => l.DisplayText)));

        await Do($"고른 {Picked}줄 다시 뽑기", () => gen.RerollPickedCommand.ExecuteAsync(null), window);
        var changed = picked.Where((l, i) => l.RawText != first[i]).ToList();
        Expect("고른 줄이 바뀌고 📌 잠김 · 다른 줄 그대로", changed.Count >= Picked * 9 / 10 && changed.All(l => l.IsLocked && l.CanUndo)
            && others.All(o => o.l.RawText == o.RawText), $"바뀐 {changed.Count}줄 · {_main.Status}");
        Expect("끝 글 · 되돌리는 길", _main.Status.StartsWith($"고른 {Picked}줄 중 {changed.Count}줄을 다시 뽑아 📌 잠갔습니다", StringComparison.Ordinal)
            && gen.HasUndoLines && gen.UndoLinesText == GenerationViewModel.UndoLinesLabel(changed.Count), _main.Status);
        Expect("같은 레시피의 줄끼리 겹치지 않음", gen.ResultLines.GroupBy(l => l.LockKey).All(g => g.Where(l => l.LineKey.Length > 0).Select(l => l.LineKey).Distinct().Count() == g.Count(l => l.LineKey.Length > 0)));
        Expect("미리보기 글에 새 줄", gen.PreviewText.Split('\n').Length == gen.ResultLines.Count && changed.All(l => gen.PreviewText.Split('\n')[gen.ResultLines.IndexOf(l)] == l.DisplayText));

        // 나올 수 있는 줄이 셋뿐인 레시피: 세 줄이 다 목록에 있으면 다시 뽑아도 바뀌지 않고(목록에 있는 줄은 피함), 바뀐 줄이 없는 일은 앞 일을 그대로 둔다
        var tiny = gen.ResultLines.Where(l => l.LockKey == FakeData.TinyId).ToList();
        var tinyFirst = tiny.Select(l => l.RawText).ToList();
        await Do("셋뿐인 레시피의 세 줄 고르기", () => { list.SelectedItems.Clear(); foreach (var line in tiny) list.SelectedItems.Add(line); }, window);
        await Do("세 줄 다시 뽑기", () => gen.RerollPickedCommand.ExecuteAsync(null), window);
        Expect("목록에 있는 줄은 피함 — 바뀌지 않고 까닭을 말함", tiny.Count == 3 && tiny.Select(l => l.RawText).SequenceEqual(tinyFirst) && tiny.All(l => !l.CanUndo)
            && _main.Status == "고른 3줄 중 바뀐 줄이 없습니다 — 3줄은 목록에 없는 다른 줄이 나오지 않아 그대로(조합이 바닥남).", $"{tiny.Count}줄 · {_main.Status}");
        Expect("바뀐 줄이 없는 일은 앞 일을 그대로", gen.UndoLinesText == GenerationViewModel.UndoLinesLabel(changed.Count), gen.UndoLinesText);
        await Do($"다시 {Picked}줄 고르기", () => { list.SelectedItems.Clear(); foreach (var line in picked) list.SelectedItems.Add(line); }, window);

        var hand = changed[3];
        var panel = gen.PreviewLines.ToList();
        await Do("한 줄 손으로 고치기", () => gen.SetLine(hand, "1girl, solo, reading, window"), window);
        Expect("미리보기 칸은 바뀐 자리만 새로(다시 채우지 않음)", gen.PreviewLines.Count == panel.Count && panel.Count > 100
            && gen.PreviewLines.Where((p, i) => !ReferenceEquals(p, panel[i])).Count() <= 1, $"{panel.Count}칸");
        Expect("손으로 고친 줄은 되돌릴 수에서 빠짐", gen.UndoLinesText == GenerationViewModel.UndoLinesLabel(changed.Count - 1), gen.UndoLinesText);
        await Do("[방금 바뀐 줄 되돌리기]", () => Press(Named(gen.UndoLinesText)), window, until: () => !gen.HasUndoLines);
        Expect("다시 뽑기 앞 줄로 · 손으로 고친 줄은 그대로 · 잠금은 그대로", picked.Select((l, i) => l == hand ? l.RawText == "1girl, solo, reading, window" : l.RawText == first[i]).All(ok => ok)
            && changed.All(l => l.IsLocked) && !gen.HasUndoLines, _main.Status);
        Expect("되돌린 끝 글", _main.Status == $"방금 바뀐 {changed.Count}줄 중 {changed.Count - 1}줄을 앞 줄로 되돌렸습니다 — 그 뒤로 다시 고친 1줄은 그대로입니다.", _main.Status);

        await Do("고른 줄 잠금 풀기(모두 잠겨 있지 않으면 잠그기)", () => { list.SelectedItems.Clear(); foreach (var line in changed) list.SelectedItems.Add(line); }, window);
        Expect("모두 잠긴 줄을 고르면 [잠금 풀기]", gen.LockPickedText == $"고른 {changed.Count}줄 잠금 풀기", gen.LockPickedText);
        await Do("[잠금 풀기]", () => Press(Named(gen.LockPickedText)), window);
        Expect("모두 풀림 · 잠근 수", changed.All(l => !l.IsLocked) && gen.LockPickedText == $"고른 {changed.Count}줄 잠그기"
            && gen.LockedCountText == (gen.ResultLines.Any(l => l.IsLocked) ? $"📌 {gen.ResultLines.Count(l => l.IsLocked)}줄 잠김" : ""), gen.LockedCountText);
        await Do("[잠그기]", () => Press(Named(gen.LockPickedText)), window);
        Expect("모두 잠김", changed.All(l => l.IsLocked) && gen.LockedCountText == $"📌 {gen.ResultLines.Count(l => l.IsLocked)}줄 잠김", gen.LockedCountText);
        gen.UnlockAllCommand.Execute(null);
        Expect("[잠금 해제]는 한 번에 모두", gen.ResultLines.All(l => !l.IsLocked) && gen.LockedCountText == "");

        // 모순 있는 줄: 가짜 모순 규칙의 두 태그를 넣은 줄 다섯 개 + 원래 걸린 줄
        var rule = File.ReadLines(AppPaths.ConflictsFile).First().Split('|')[1].Split(',');
        var made = gen.ResultLines.Where(l => !l.HasConflict).Skip(500).Take(5).ToList();
        await Do("모순 줄 다섯 만들기", () => { foreach (var line in made) gen.SetLine(line, $"1girl, {rule[0]}, {rule[1]}"); }, window);
        int conflicts = gen.ResultLines.Count(l => l.HasConflict);
        Expect("모순 줄 수가 버튼에", made.All(l => l.HasConflict) && Named(GenerationViewModel.RerollConflictsLabel(conflicts)).IsVisible, $"{conflicts}줄");
        await Do($"모순 있는 {conflicts}줄 다시 뽑기", () => Press(Named(GenerationViewModel.RerollConflictsLabel(conflicts))), window,
            until: () => _main.Status.StartsWith($"모순 있는 {conflicts}줄 중", StringComparison.Ordinal));
        Expect("만든 모순 줄은 레시피 줄로 바뀜", made.All(l => !l.HasConflict && l.RawText != $"1girl, {rule[0]}, {rule[1]}"), _main.Status);
        Expect("남은 모순 줄은 끝 글과 버튼에", gen.ResultLines.Count(l => l.HasConflict) is var left
            && (left == 0 ? !gen.HasConflictLines : gen.RerollConflictsText == GenerationViewModel.RerollConflictsLabel(left) && _main.Status.Contains($"⚠ {left}줄에 모순이 남았습니다", StringComparison.Ordinal)),
            _main.Status);
        await Do("되돌리기", () => gen.UndoLinesCommand.Execute(null), window);
        Expect("만든 모순 줄로 돌아감", made.All(l => l.HasConflict), _main.Status);

        // 토큰 넘는 줄 · 앞 일이 끝나기 전 다른 일
        int over = gen.ResultLines.Count(l => l.IsOverLimit);
        Expect("토큰 넘는 줄이 버튼에", over > 0 && Named(GenerationViewModel.RerollOverLabel(over)).IsVisible, $"{over}줄");
        Task? running = null;
        await Do($"토큰 넘는 {over}줄 다시 뽑기 · 그동안 [고른 줄 다시 뽑기]", async () =>
        {
            running = gen.RerollOverCommand.ExecuteAsync(null);
            bool blocked = !gen.RerollPickedCommand.CanExecute(null) && !gen.RerollConflictsCommand.CanExecute(null);
            await gen.RerollManyAsync(picked, "고른");
            Expect("앞 일이 끝나기 전에는 다른 여러 줄 일을 받지 않음", blocked && _main.Status == GenerationViewModel.LineJobBusyText, _main.Status);
            await running;
        }, window);
        Expect("토큰 넘는 줄을 다시 뽑음 · 끝 글", _main.Status.StartsWith($"토큰 넘는 {over}줄 중 ", StringComparison.Ordinal) && gen.HasUndoLines, _main.Status);

        await Do("다시 미리보기", () => gen.PreviewCommand.ExecuteAsync(null), window);
        Expect("새 결과면 되돌릴 일 · 고른 줄이 비워짐", !gen.HasUndoLines && !gen.HasManyPicked, $"{gen.UndoLinesText}");
        gen.UnlockAllCommand.Execute(null);
        window.Close();
    }
}
