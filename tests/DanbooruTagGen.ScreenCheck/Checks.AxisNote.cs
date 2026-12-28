using static DanbooruTagGen.ScreenCheck.Probe;

namespace DanbooruTagGen.ScreenCheck;

/// <summary>축 후보의 '켜진 카드에 이미 있음' 알림이 카드를 따라 바뀌는가 — 보드는 카드의 태그 키가 그대로면 지난 카드 색인을 다시 쓴다
/// (다시 그릴 때마다 축 후보 전부를 카드 전부와 맞춰 보아 카드 한 장 고치는 데도 수십 ms가 들었다, 2026-12-28).</summary>
internal static partial class Checks
{
    private static async Task AxisNoteFollowsCardsAsync(WorkbenchViewModel workbench)
    {
        Section("축 후보 알림이 카드를 따름");
        var doc = workbench.Document;
        var target = workbench.Axes.Where(a => doc.Recipe.Slots[a.SlotIndex].IsEnabled)
            .SelectMany(a => a.Chips.Select(c => (Axis: a.SlotIndex, Chip: c)))
            .FirstOrDefault(p => p.Chip.CardNote is null && !BundleTags.IsSentence(p.Chip.Raw) && TagKey.ParsePickWeight(p.Chip.Raw).Weight > 0);
        var card = doc.Recipe.Slots.OfType<AlternativeSlot>().Where(s => s.IsEnabled).SelectMany(s => s.Groups).FirstOrDefault(g => g.Weight > 0);
        if (target.Chip is null || card is null) { Expect("알림 없는 축 후보 · 켜진 카드", false); return; }
        var raw = target.Chip.Raw;
        string? NoteNow() => workbench.Axes.First(a => a.SlotIndex == target.Axis).Chips.FirstOrDefault(c => c.Raw == raw)?.CardNote;

        await Do("카드에 그 태그 넣기", () => { card.Tags.Add(raw); workbench.Commit("점검 축 알림"); }, _window);
        Expect("넣으면 알림이 뜸", NoteNow() is { } note && note.StartsWith("켜진 카드 1장에 이미 있음", StringComparison.Ordinal), NoteNow() ?? "(없음)");
        await Do("다른 카드의 세기만 바꾸기", () =>
        {
            var other = doc.Recipe.Slots.OfType<AlternativeSlot>().Where(s => s.IsEnabled).SelectMany(s => s.Groups).First(g => g.Weight > 0 && !ReferenceEquals(g, card));
            other.Weight += 1;
            workbench.Commit("점검 축 알림 비중");
        }, _window);
        Expect("키가 그대로인 편집 뒤에도 알림 그대로", NoteNow() is { } kept && kept.StartsWith("켜진 카드 1장에 이미 있음", StringComparison.Ordinal), NoteNow() ?? "(없음)");
        await Do("되돌리기 두 번", () => { workbench.UndoCommand.Execute(null); workbench.UndoCommand.Execute(null); }, _window);
        Expect("빼면 알림도 사라짐", NoteNow() is null, NoteNow() ?? "(없음)");
    }
}
