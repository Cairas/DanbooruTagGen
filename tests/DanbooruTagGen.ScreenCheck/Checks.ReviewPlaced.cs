using DanbooruTagGen.Core.Workbench.Reading;
using static DanbooruTagGen.ScreenCheck.Probe;

namespace DanbooruTagGen.ScreenCheck;

/// <summary>넣은 문장 확인 창: 카드에 지금 든 문장으로 바로 열리고, 고친 줄만 그 자리에(세기 그대로), 되돌리기 한 번.</summary>
internal static partial class Checks
{
    private static async Task PlacedReviewAsync(WorkbenchViewModel workbench, SceneBundleViewModel bundle)
    {
        Section("넣은 문장 확인 창");
        const string read = "A woman reads a book by the window", bench = "A woman sits on a bench in the park",
            cups = "A man pours coffee into two white cups", rain = "A couple walks under one umbrella in the rain",
            sofa = "A woman reads a book on the sofa";
        var recipe = workbench.Document.Recipe;
        var slot = (AlternativeSlot)recipe.Slots[bundle.SlotIndex];
        string ImageOf(int g) => workbench.Document.Meta.SceneLinks.First(l => SceneLinks.Resolve(recipe, l) == slot.Groups[g]).ImageId;
        // 20: 넣은 문장의 세기만 바꿈, 21: 손으로 쓴 문장 하나(기록 없음), 22: 문장 둘(어느 것인지 모름)
        slot.Groups[20].Tags.Insert(0, $"({read}:1.2)");
        workbench.Document.Meta.AutoSentences.Add(new AutoSentence(ImageOf(20), $"({read}:1.7)", "창가에서 책을 읽는다"));
        slot.Groups[21].Tags.Insert(0, $"({bench}:1.5)");
        slot.Groups[22].Tags.Insert(0, $"({cups}:1.7)");
        slot.Groups[22].Tags.Insert(0, $"({rain}:1.7)");
        workbench.Commit("점검 문장");
        Expect("그림이 이어진 묶음이라 [문장 확인 창]이 보임", bundle.HasLinks);

        await using var session = workbench.ChipSession();
        var review = workbench.PlacedReviewOf(bundle.SlotIndex, [20, 21, 22], session)!;
        var rows = review.Setup.Rows;
        ReviewRow Row(int g) => rows.First(r => r.ImageId == ImageOf(g));
        Expect("문장을 찾은 2장만 · 못 찾은 1장은 셈", rows.Count == 2 && review.Missing == 1 && review.Setup.LinesOnly, $"{rows.Count}줄 · 뺀 {review.Missing}");
        Expect("지금 문장(세기를 뺀 본문)과 뜻에서 시작", Row(20).Fix.En == read && Row(20).Fix.Ko == "창가에서 책을 읽는다" && Row(21).Fix.En == bench, Row(20).Fix.En);

        var window = OffScreen(new SentenceReviewWindow(review.Setup), 920, 760);
        await Do("창 열기", window.Show, window);
        await Do("한 줄만 손으로 고치고 넣기", () => { Row(20).Fix.En = sofa; window.Finish(); }, window);
        int steps = workbench.Document.ChangeCount;
        int changed = 0;
        await Do("카드에 넣기", () => changed = workbench.PlaceReviewed(window.Choice!, review), _window);
        var record = workbench.Document.Meta.AutoSentences.First(a => a.ImageId == ImageOf(20));
        Expect("고친 줄만 · 세기 그대로 그 자리에 · 되돌리기 한 단계", changed == 1 && slot.Groups[20].Tags[0] == $"({sofa}:1.2)" && !slot.Groups[20].Tags.Contains($"({read}:1.2)")
            && slot.Groups[21].Tags[0] == $"({bench}:1.5)" && workbench.Document.ChangeCount == steps + 1, slot.Groups[20].Tags[0]);
        Expect("사람이 고친 것으로 표시", record is { ByUser: true } && record.Text == $"({sofa}:1.2)", record.Text);

        await Do("되돌리기", () => workbench.UndoCommand.Execute(null), _window);
        var back = (AlternativeSlot)workbench.Document.Recipe.Slots[bundle.SlotIndex];
        Expect("되돌리기 한 번에 원래 문장", back.Groups[20].Tags[0] == $"({read}:1.2)", back.Groups[20].Tags[0]);
        workbench.UndoCommand.Execute(null);   // 점검 문장도 뺀다
    }
}
