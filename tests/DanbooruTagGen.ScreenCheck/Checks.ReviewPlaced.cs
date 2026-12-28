using DanbooruTagGen.App.ViewModels.Fixing;
using DanbooruTagGen.Core.Workbench.Reading;
using DanbooruTagGen.Core.Workbench.Writing;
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

        // 첫 창의 읽기 방식(설계 2026-12-25): JoyCaption만이면 처음 고른 모델이 JoyCaption, 그림도 보기면 글 모델이 읽은 내용과 그림으로
        var llm = workbench.Llm;
        var (direct, seeing, remembered) = (llm.Direct, llm.LinesSeePicture, llm.RetryModel);
        workbench.RetryModelsReadyOverride = true;
        llm.RetryModel = null;
        try
        {
            llm.Direct = true;
            var joy = workbench.PlacedReviewOf(bundle.SlotIndex, [20, 21, 22], session)!.Setup;
            Expect("JoyCaption만이면 처음 고른 모델이 JoyCaption", joy.RetryModel == RetryModel.Caption, $"{joy.RetryModel}");
            (llm.Direct, llm.LinesSeePicture) = (false, true);
            var seen = workbench.PlacedReviewOf(bundle.SlotIndex, [20, 21, 22], session)!.Setup;
            var note = seen.RetryOptions.FirstOrDefault(o => o.Model == RetryModel.Writer)?.Note;
            Expect("그림도 보기면 글 모델이 읽은 내용과 그림으로", seen.RetryModel == RetryModel.Writer && note == "읽은 내용과 그림으로", note ?? "(없음)");
        }
        finally
        {
            (llm.Direct, llm.LinesSeePicture, llm.RetryModel) = (direct, seeing, remembered);
            workbench.RetryModelsReadyOverride = null;
        }

        var window = OffScreen(new SentenceReviewWindow(review.Setup), 920, 760);
        await Do("창 열기", window.Show, window);
        Expect("넣은 문장 확인 창에는 세기 고르기가 없음(있던 세기를 지킴)", !window.LineWeightShown);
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

        Section("장면 문장 세기 기억");
        Expect("처음은 1.7", _main.SceneSentenceWeight == 1.7, $"{_main.SceneSentenceWeight}");
        await Do("세기 한 번에 열기", () => bundle.IsStrengthOpen = true, _window);
        await Do("고른 카드만 1.3으로", () => workbench.ChangeBoardStrength("가짜", [bundle.Strength!.Rows[20]], StrengthChange.Set, 1.3), _window);
        Expect("고른 것만 바꾸면 기억하지 않음", _main.SceneSentenceWeight == 1.7 && back.Groups[20].Tags[0] == $"({read}:1.3)", $"{_main.SceneSentenceWeight} · {back.Groups[20].Tags[0]}");
        await Do("전체 1.4로", () => workbench.ChangeBoardStrength("가짜", bundle.Strength!.Rows, StrengthChange.Set, 1.4, whole: true), _window);
        Expect("전체를 한 값으로 맞추면 기억하고 알림", _main.SceneSentenceWeight == 1.4 && _main.Settings.SceneSentenceWeight == 1.4
            && workbench.StatusText.Contains("다음에 넣는 장면 문장도 세기 1.4로", StringComparison.Ordinal), workbench.StatusText);
        // 사용자는 둘을 따로 누른다 — 한 동작으로 묶어 재면 두 번 멈춘 시간이 더해진다.
        await Do("한 장만 1.0으로", () => workbench.ChangeBoardStrength("가짜", [bundle.Strength!.Rows[21]], StrengthChange.Set, 1.0), _window);
        await Do("전체 +0.1", () => workbench.ChangeBoardStrength("가짜", bundle.Strength!.Rows, StrengthChange.Up, 0.1, whole: true), _window);
        Expect("값이 갈리면 기억 그대로", _main.SceneSentenceWeight == 1.4, $"{_main.SceneSentenceWeight}");
        _main.Settings.SceneSentenceWeight = 9;
        Expect("설정 파일 값이 범위 밖이면 1.7", _main.SceneSentenceWeight == 1.7, $"{_main.SceneSentenceWeight}");
        _main.SceneSentenceWeight = 1.7;
        for (int i = 0; i < 4; i++) workbench.UndoCommand.Execute(null);
        await Do("세기 닫기", () => bundle.IsStrengthOpen = false, _window);
        var undone = ((AlternativeSlot)workbench.Document.Recipe.Slots[bundle.SlotIndex]).Groups[20].Tags[0];
        Expect("되돌리면 세기도 원래대로", undone == $"({read}:1.2)", undone);
        workbench.UndoCommand.Execute(null);   // 점검 문장도 뺀다
    }
}
