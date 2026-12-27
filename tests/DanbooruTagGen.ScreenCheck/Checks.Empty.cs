using System.Text.Json;
using static DanbooruTagGen.ScreenCheck.Probe;

namespace DanbooruTagGen.ScreenCheck;

/// <summary>작업대 [비우기…](사용자 요청 2026-12-27 O — "이미지처럼 초기 상태로 가는 것이 없다"): 같은 컨셉의 카드 · 축 · 고정 태그 · 이미지를 비워
/// 새 컨셉처럼 만들고(이름 · Id는 그대로), Ctrl+Z 한 번으로 모두 돌아온다. 확인 창에서 [취소]면 아무것도 바뀌지 않고, 분석하는 동안에는 하지 않는다.
/// 저장 안 된 변경이 없을 때 부르고, 끝나면 같은 상태(변경 없음)로 돌려 둔다.</summary>
internal static partial class Checks
{
    private static async Task EmptyAsync(WorkbenchViewModel workbench)
    {
        var doc = workbench.Document;
        int cards = doc.Recipe.Slots.OfType<AlternativeSlot>().Sum(s => s.Groups.Count), images = doc.Meta.Images.Count;
        Section($"비우기(카드 {cards}장 · 이미지 {images}장)");
        string Recipe() => WorkbenchDocument.Serialize(workbench.Document.Recipe);
        string Meta() => JsonSerializer.Serialize(workbench.Document.Meta, JsonStore.Options);
        var (recipeBefore, metaBefore, id, name) = (Recipe(), Meta(), doc.Recipe.Id, doc.Recipe.Name);
        var button = Find<Button>(_window).FirstOrDefault(b => b.IsVisible && b.Content as string == "비우기…");
        var open = Find<Button>(_window).FirstOrDefault(b => b.IsVisible && b.Content as string == "열기…");
        Expect("[비우기…]가 [열기…] 옆에 보이고 켜짐", button is { ActualWidth: > 0, IsEnabled: true } && open is not null
            && button.TranslatePoint(new Point(0, 0), _window).X > open.TranslatePoint(new Point(0, 0), _window).X);
        Expect("설명에 [＋ 새 컨셉]과의 차이 · 되돌리기", button?.ToolTip is string tip && tip.Contains("[＋ 새 컨셉]", StringComparison.Ordinal) && tip.Contains("Ctrl+Z", StringComparison.Ordinal));
        Expect("비울 것이 있으면 시작 전 화면에 카드 · 축", workbench.SceneBundles.Count > 0 && workbench.Axes.Count > 0 && cards > 0 && images > 0);

        string? asked = null;
        try
        {
            workbench.EmptyConfirmOverride = q => { asked = q; return false; };
            await Do("[비우기…] → 취소", () => workbench.EmptyCommand.Execute(null), _window);
            Expect("취소면 그대로", Recipe() == recipeBefore && Meta() == metaBefore && workbench.Document.ChangeCount == 0);
            Expect("묻는 글: 비는 수 · 남는 것 · 되돌리기 · 저장하면 빔 · [＋ 새 컨셉]", asked is { } q
                && q.Contains($"장면 카드 {cards}장", StringComparison.Ordinal) && q.Contains($"이미지 {images}장", StringComparison.Ordinal)
                && q.Contains("이름 · 분류 · 라벨은 그대로", StringComparison.Ordinal) && q.Contains("Ctrl+Z 한 번으로", StringComparison.Ordinal)
                && q.Contains("라이브러리의 이 레시피도 빈 채로", StringComparison.Ordinal) && q.Contains("[＋ 새 컨셉]", StringComparison.Ordinal), asked ?? "묻지 않음");

            workbench.IsAnalyzing = true;
            asked = null;
            try { await Do("분석하는 동안 [비우기…]", () => workbench.EmptyCommand.Execute(null), _window); }
            finally { workbench.IsAnalyzing = false; }
            Expect("분석하는 동안에는 묻지도 비우지도 않음", asked is null && Recipe() == recipeBefore && workbench.StatusText.Contains("분석하는 동안", StringComparison.Ordinal), workbench.StatusText);

            await Do("축 표 펼치기", () => workbench.Axes[0].IsExpanded = true, _window);
            workbench.EmptyConfirmOverride = _ => true;
            await Do("[비우기…] → 비우기", () => workbench.EmptyCommand.Execute(null), _window);
            var now = workbench.Document;
            Expect("내용이 새 컨셉처럼 빔", now.Recipe.Slots.Count == 0 && now.Meta.Images.Count == 0 && now.Meta.SceneLinks.Count == 0 && now.Meta.AnalysisBorn
                && workbench.SceneBundles.Count == 0 && workbench.Axes.Count == 0 && workbench.FixedRows.All(r => r.Chips.Count == 0));
            Expect("같은 컨셉(Id · 이름) · 변경 1 · 라이브러리는 그대로", now.Recipe.Id == id && now.Recipe.Name == name && now.ChangeCount == 1
                && Stored(id) is { } stored && WorkbenchDocument.Serialize(stored) == recipeBefore);
            Expect("알림에 되돌리기", workbench.StatusText.Contains("Ctrl+Z", StringComparison.Ordinal), workbench.StatusText);
            await IdleAsync();
            Expect("비운 뒤 [비우기…] 꺼짐", button is { IsEnabled: false } && !workbench.EmptyCommand.CanExecute(null));

            await Do("Ctrl+Z", () => workbench.UndoCommand.Execute(null), _window);
            Expect("되돌리면 레시피 · 기록(그림 · 연결 · 읽은 내용)이 모두 돌아옴", Recipe() == recipeBefore && Meta() == metaBefore && workbench.Document.ChangeCount == 0
                && workbench.SceneBundles.Sum(b => b.Cards.Count) > 0 && workbench.Axes.Count > 0);
            Expect("펼친 칸 기억도 새로(칸 번호로 남아 비운 뒤 새로 만든 칸에 이어지지 않게)", !workbench.Axes[0].IsExpanded);
            await IdleAsync();
            Expect("되돌린 뒤 [비우기…] 다시 켜짐", button is { IsEnabled: true });
            await Do("다시 하기 → 되돌리기", () => { workbench.RedoCommand.Execute(null); workbench.UndoCommand.Execute(null); }, _window);
            Expect("한 번 더 되돌려도 같음", Recipe() == recipeBefore && Meta() == metaBefore && workbench.Document.ChangeCount == 0);
        }
        finally { workbench.EmptyConfirmOverride = null; }

        await Do("[＋ 새 컨셉]", () => workbench.NewCommand.ExecuteAsync(null), _window);
        Expect("새 컨셉은 비울 것이 없어 꺼짐", !workbench.EmptyCommand.CanExecute(null));
        await Do("처음 컨셉 다시 열기", () => workbench.OpenRecipeCommand.ExecuteAsync(Stored(id)), _window);
        Expect("처음 컨셉 · 그대로", workbench.Document.Recipe.Id == id && Recipe() == recipeBefore && workbench.Document.ChangeCount == 0);
    }
}
