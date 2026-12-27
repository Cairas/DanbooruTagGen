using DanbooruTagGen.App.ViewModels.Fixing;
using DanbooruTagGen.Core.Workbench.Reading;
using static DanbooruTagGen.ScreenCheck.Probe;

namespace DanbooruTagGen.ScreenCheck;

/// <summary>[문제 고치기]를 문장마다(설계 2026-12-27 P): 사용자가 거듭 본 "문제를 줄인 답을 받지 못했습니다". 여러 문장인 줄은 문제 있는 문장만 묻고 나머지는 글자 그대로,
/// 끝내 못 고친 곳은 앱이 그 부분을 빼고 알린다(↶로 되돌림). 모델은 켜지 않는다 — 가짜 모델로.</summary>
internal static partial class Checks
{
    private const string PatchFirst = "She kneels on the bed by the window.";
    private const string PatchHidden = "Her face is not visible above the frame.";
    private const string PatchLast = "She smiles at the camera";
    private const string PatchFixed = "Her head tilts toward the window.";

    private static async Task SentencePatchAsync(SentenceReviewWindow window, ReviewRow row, FixSession session)
    {
        Section("[문제 고치기]: 여러 문장인 줄은 문제 있는 문장만");
        var before = row.Fix.En;
        var multi = $"{PatchFirst} {PatchHidden} {PatchLast}";
        await Do("세 문장 줄을 손으로(가운데 문장에 '없는 것을 말하는 말')", () => { row.Fix.En = multi; return Task.CompletedTask; }, window, until: () => row.HasFixable);

        var one = new RecordingChat(ask => ask.User.Contains(KoreanMark, StringComparison.Ordinal) ? """{"korean":"뜻"}"""
            : $$$"""{"sentences": {"2": "{{{PatchFixed}}}"}}""");
        session.ChatOverride = _ => one;
        await Do("[문제 고치기] — 가운데 문장만 고친 답(가짜 모델)", () => { row.FixProblemsCommand.Execute(null); return Task.CompletedTask; }, window,
            until: () => !row.Fix.IsBusy && one.Asks.Count > 0);
        var asked = one.Asks.Where(IsProblemFix).ToList();
        Expect("한 번 물음 · 번호 붙인 문장을 보이고 2번 문장만 짚음", asked is [var ask] && ask.User.Contains($"1. {PatchFirst}\n2. {PatchHidden}\n3. {PatchLast}", StringComparison.Ordinal)
            && ask.User.Contains("Sentence 2:\n- It says what is absent", StringComparison.Ordinal) && !ask.User.Contains("Sentence 1:", StringComparison.Ordinal),
            $"{asked.Count}번");
        Expect("가운데 문장만 바뀌고 나머지는 글자 그대로 · 고쳤다고 알림 · ↶", row.Fix.En == $"{PatchFirst} {PatchFixed} {PatchLast}"
            && row.Fix.Message.StartsWith("문제를 고쳤습니다", StringComparison.Ordinal) && row.Fix.UndoCommand.CanExecute(null), $"{row.Fix.En} · {row.Fix.Message}");
        await Do("↶", () => { row.Fix.UndoCommand.Execute(null); return Task.CompletedTask; }, window, until: () => row.Fix.En == multi);

        var stuck = new RecordingChat(ask => ask.User.Contains(KoreanMark, StringComparison.Ordinal) ? """{"korean":"뜻"}"""
            : """{"sentences": {"2": "Her face seems hidden above the frame."}}""");
        session.ChatOverride = _ => stuck;
        await Do("[문제 고치기] — 답마다 다른 문제가 생김(가짜 모델)", () => { row.FixProblemsCommand.Execute(null); return Task.CompletedTask; }, window,
            until: () => !row.Fix.IsBusy && stuck.Asks.Count > 0);
        Expect("세 번 물은 뒤 앱이 그 문장을 빼고 알림 · 짧아졌다고도 알림 · ↶", row.Fix.En == $"{PatchFirst} {PatchLast}" && stuck.Asks.Count(IsProblemFix) == 3
            && row.Fix.Message.Contains("끝내 못 고친 곳 1군데는 앱이 그 부분을 뺐습니다", StringComparison.Ordinal)
            && row.Fix.Message.Contains("낱말로 짧아졌습니다", StringComparison.Ordinal) && row.Fix.UndoCommand.CanExecute(null), $"{row.Fix.En} · {row.Fix.Message}");
        await Do("↶", () => { row.Fix.UndoCommand.Execute(null); return Task.CompletedTask; }, window, until: () => row.Fix.En == multi);
        Expect("↶로 앞 문장", row.Fix.En == multi, row.Fix.En);
        await Do("처음 줄로 되돌리기", () => { row.Fix.En = before; return Task.CompletedTask; }, window, until: () => row.HasFixable && row.Fix.En == before);
    }
}
