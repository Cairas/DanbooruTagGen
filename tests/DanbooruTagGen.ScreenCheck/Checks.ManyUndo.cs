using System.Net.Http;
using DanbooruTagGen.App.ViewModels.Fixing;
using DanbooruTagGen.Core.Fixing;
using static DanbooruTagGen.ScreenCheck.Probe;

namespace DanbooruTagGen.ScreenCheck;

/// <summary>여러 줄 되돌리기 · 한 번에 고르기(설계 2026-12-26 I): 수백 줄을 한 번에 바꾼 뒤 되돌리기도 한 번에, 둘 다 받기 뒤 고르기도 한 번에.
/// 그 일이 바꾼 줄만 걷고 그 뒤로 다시 고친 줄은 그대로. 모델은 켜지 않는다 — 가짜로.</summary>
internal static partial class Checks
{
    private static async Task ManyUndoAsync(WorkbenchViewModel workbench)
    {
        Section("여러 줄 되돌리기: 방금 바뀐 300줄");
        const int Count = 300;
        var chat = new SlowChat(5);
        await using var session = new FixSession(workbench.Llm, () => _window, "점검") { ChatOverride = _ => chat };
        var host = new ManyHost();
        var (window, rows, progress) = await OpenManyAsync(Count, host, session);
        var undo = Find<Button>(window).First(b => b.Content is string s && s.StartsWith("방금 바뀐 ", StringComparison.Ordinal));
        Expect("바꾼 일이 없으면 숨김", !undo.IsVisible);

        const string Said = "여러 줄 되돌리기 점검 — 손을 올리게";
        await Do("300줄 같은 말로 고치기", () => window.RefineRows(rows, Said), window);
        _main.FixInstructions.Remove(Said);
        var refined = rows.Select(r => r.Fix.En).ToList();
        await Do("300줄 다시 받기", () => window.RetryRows(rows), window);
        Expect("되돌릴 줄 수 · 끝 글에 되돌리는 길", undo.IsVisible && undo.IsEnabled && Equals(undo.Content, SentenceReviewWindow.UndoLastLabel(Count))
            && Last(progress).EndsWith("[방금 바뀐 줄 되돌리기]로 한 번에, 줄마다 ↶로 앞 문장으로 돌아갑니다.", StringComparison.Ordinal), $"{undo.Content} · {Last(progress)}");

        var hand = rows[7];
        const string HandLine = "A woman raises both hands by the window in scene 7";
        await Do("한 줄 손으로 고치기", () => { hand.Fix.En = HandLine; return Task.CompletedTask; }, window,
            until: () => Equals(undo.Content, SentenceReviewWindow.UndoLastLabel(Count - 1)));
        var stale = Find<Button>(window).First(b => b.Content is string s && s.StartsWith("뜻 없는 ", StringComparison.Ordinal));
        await Do("[뜻 없는 1줄 뜻 받기](판을 쌓지 않는 일)", () => Click(stale), window, until: () => Last(progress).StartsWith("뜻 없는 ", StringComparison.Ordinal));
        Expect("판을 쌓지 않는 일은 되돌릴 것을 바꾸지 않음", Equals(undo.Content, SentenceReviewWindow.UndoLastLabel(Count - 1)) && !hand.Fix.KoStale, $"{undo.Content}");
        session.ChatOverride = _ => new SlowChat(5) { FailWith = new HttpRequestException("점검 오류") };
        await Do("한 줄 다시 받기(모델 오류 — 바꾼 줄 없음)", () => window.RetryRows([rows[8]]), window);
        Expect("바꾼 줄이 없던 일은 앞 일을 그대로 둠", Equals(undo.Content, SentenceReviewWindow.UndoLastLabel(Count - 1)) && Last(progress).StartsWith("요청이 실패했습니다", StringComparison.Ordinal),
            $"{undo.Content} · {Last(progress)}");

        await Do("방금 바뀐 줄 되돌리기", () => Click(undo), window);
        Expect("그 일 앞 문장으로 · 손으로 고친 줄은 그대로 · 버튼 숨김", rows.Select((r, i) => r == hand ? r.Fix.En == HandLine : r.Fix.En == refined[i]).All(ok => ok)
            && !undo.IsVisible && rows.All(r => !r.Fix.IsBusy), rows.FirstOrDefault(r => r != hand && !r.Fix.En.EndsWith($"({Said})", StringComparison.Ordinal))?.Fix.En ?? "");
        Expect("끝 글", Last(progress) == $"방금 바뀐 {Count}줄 중 {Count - 1}줄을 앞 문장으로 되돌렸습니다 — 그 뒤로 다시 고친 1줄은 그대로입니다.", Last(progress));
        Expect("앞 일(고치기)은 줄마다 ↶로 그대로", rows.Where(r => r != hand).All(r => r.Fix.Current.Source == FixSource.Refine && r.Fix.UndoCommand.CanExecute(null)));
        await Do("줄에서 ↶", () => rows[0].Fix.UndoCommand.Execute(null), window);
        Expect("↶면 처음 문장", rows[0].Fix.En == ManyLine(0), rows[0].Fix.En);
        window.Finish();
    }

    /// <summary>둘 다 받기 뒤: [n줄 모두 그 모델 것으로] · [고를 문장 모두 버리기] — 그 모델의 문장이 없는 줄은 고를 문장을 남긴다. 고른 것도 한 번에 되돌린다.</summary>
    private static async Task ManyPickAsync(WorkbenchViewModel workbench)
    {
        Section("한 번에 고르기: 둘 다 받기 24줄");
        var chat = new SlowChat(5);
        await using var session = new FixSession(workbench.Llm, () => _window, "점검") { ChatOverride = _ => chat };
        var host = new ManyHost { Model = RetryModel.Both, CaptionFails = key => key % 6 == 0 };
        var (window, rows, progress) = await OpenManyAsync(24, host, session, s => s with
        {
            RetryOptions = [new(RetryModel.Writer, "Qwen", "읽은 내용으로"), new(RetryModel.Caption, "JoyCaption", "그림을 다시 봄"), new(RetryModel.Both, "둘 다", "나란히")],
            RetryModel = RetryModel.Both,
            RetryModelChanged = m => host.Model = m,
        });
        Button Pick(string model) => Find<Button>(window).First(b => b.Content is string s && s.EndsWith($" 모두 {model} 것으로", StringComparison.Ordinal));
        var drop = Find<Button>(window).First(b => Equals(b.Content, SentenceReviewWindow.DropChoicesText));
        Expect("고를 문장이 없으면 숨김", !Pick("Qwen").IsVisible && !drop.IsVisible);

        await Do("24줄 둘 다 받기", () => window.RetryRows(rows), window);
        var failed = rows.Where((_, i) => i % 6 == 0).ToList();
        Expect("모델마다 고를 수 있는 줄 수", Pick("Qwen").IsVisible && Equals(Pick("Qwen").Content, SentenceReviewWindow.PickAllLabel("Qwen", 24))
            && Equals(Pick("JoyCaption").Content, SentenceReviewWindow.PickAllLabel("JoyCaption", 24 - failed.Count)) && Pick("JoyCaption").IsEnabled && drop.IsEnabled,
            $"{Pick("Qwen").Content} · {Pick("JoyCaption").Content}");

        var own = rows[1];
        await Do("한 줄은 줄에서 Qwen 것 [이걸로]", () => { own.Fix.PickCommand.Execute(own.Fix.Choices.First(c => c.Model == RetryModel.Writer)); return Task.CompletedTask; }, window,
            until: () => Equals(Pick("JoyCaption").Content, SentenceReviewWindow.PickAllLabel("JoyCaption", 24 - failed.Count - 1)));
        Expect("줄에서 고르면 수가 줄어듦", Equals(Pick("Qwen").Content, SentenceReviewWindow.PickAllLabel("Qwen", 23)) && own.Fix.En.StartsWith("Qwen line", StringComparison.Ordinal),
            $"{Pick("Qwen").Content}");
        var dropped = rows[2];   // 판은 그대로 — 고를 문장만 바뀌어도 다시 센다
        await Do("한 줄은 줄에서 [버리기]", () => { dropped.Fix.DropChoicesCommand.Execute(null); return Task.CompletedTask; }, window,
            until: () => Equals(Pick("JoyCaption").Content, SentenceReviewWindow.PickAllLabel("JoyCaption", 24 - failed.Count - 2)));

        await Do("JoyCaption 것으로", () => Click(Pick("JoyCaption")), window);
        var picked = rows.Except(failed).Where(r => r != own && r != dropped).ToList();
        Expect("그 모델의 문장 · 뜻 · 고를 문장 비움 — 없는 줄은 남김", picked.All(r => r.Fix.En.StartsWith("JoyCaption line for scene", StringComparison.Ordinal) && r.Fix.Ko == ManyKo(r.Fix.En)
            && !r.Fix.HasChoices) && failed.All(r => r.Fix.En == ManyLine((int)r.Fix.Key!) && r.Fix.Choices.Count == 2),
            string.Join(" / ", rows.Take(3).Select(r => $"{r.Fix.En} · {r.Fix.Choices.Count}")));
        Expect("끝 글", Last(progress) == $"고를 문장이 있는 22줄 중 {picked.Count}줄에 JoyCaption의 문장을 넣었습니다({picked.Count}줄 바뀜). " +
            $"{failed.Count}줄은 JoyCaption의 문장이 없어 고를 문장을 그대로 둡니다. [방금 바뀐 줄 되돌리기]로 한 번에, 줄마다 ↶로 앞 문장으로 돌아갑니다.", Last(progress));
        await Do("남은 수 다시 세기", () => Task.CompletedTask, window, until: () => Equals(Pick("Qwen").Content, SentenceReviewWindow.PickAllLabel("Qwen", failed.Count)));
        Expect("남은 줄만 셈 · 없는 모델은 못 누름", Equals(Pick("JoyCaption").Content, SentenceReviewWindow.PickAllLabel("JoyCaption", 0)) && !Pick("JoyCaption").IsEnabled);

        await Do("고를 문장 모두 버리기", () => Click(drop), window);
        Expect("고를 문장만 버림 · 문장 그대로 · 칸 숨김", failed.All(r => !r.Fix.HasChoices && r.Fix.En == ManyLine((int)r.Fix.Key!)) && !drop.IsVisible
            && Last(progress) == $"{failed.Count}줄의 고를 문장을 버렸습니다(지금 문장 그대로).", Last(progress));

        var undo = Find<Button>(window).First(b => b.Content is string s && s.StartsWith("방금 바뀐 ", StringComparison.Ordinal));
        Expect("고른 것도 되돌릴 일(버리기는 아님)", Equals(undo.Content, SentenceReviewWindow.UndoLastLabel(picked.Count)), $"{undo.Content}");
        await Do("방금 바뀐 줄 되돌리기", () => Click(undo), window);
        Expect("그 일이 고른 줄만 고르기 앞 문장으로 · 줄에서 고른 줄은 그대로", rows.Where(r => r != own).All(r => r.Fix.En == ManyLine((int)r.Fix.Key!) && !r.Fix.UndoCommand.CanExecute(null))
            && own.Fix.En.StartsWith("Qwen line", StringComparison.Ordinal) && !undo.IsVisible,
            rows.FirstOrDefault(r => r != own && r.Fix.En != ManyLine((int)r.Fix.Key!))?.Fix.En ?? own.Fix.En);
        window.Finish();
    }
}
