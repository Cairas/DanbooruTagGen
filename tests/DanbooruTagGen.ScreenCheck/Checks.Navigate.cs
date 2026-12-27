using System.Windows.Input;
using static DanbooruTagGen.ScreenCheck.Probe;

namespace DanbooruTagGen.ScreenCheck;

/// <summary>작업대에서 컨셉 옮겨 다니기(사용자 요청 2026-12-27 — "기존 걸 열고 다음 것이나 새로 하려 할 때 버튼이 없다"):
/// [컨셉 ▾](＋ 새 컨셉 · 열기…) · [◀] · [▶]이 제목줄 이름 앞에 보이고(2026-12-28 Q에 메뉴로 모음), 앞 · 뒤는 [열기…] 목록(라이브러리) 차례로 연다.
/// 라이브러리에 없는 새 컨셉 · 첫 · 마지막 레시피에서는 그쪽 버튼이 꺼진다. 저장 안 된 변경이 없을 때만 부른다(묻는 창이 뜬다).</summary>
internal static partial class Checks
{
    private static async Task NavigateAsync(WorkbenchViewModel workbench)
    {
        Section($"컨셉 옮겨 다니기(레시피 {_main.SavedRecipes.Count}개)");
        var recipes = _main.SavedRecipes;
        int at = recipes.FindIndex(r => r.Id == FakeData.CardsId);
        var buttons = Find<Button>(_window).Where(b => b.IsVisible).ToList();
        Button? Named(string text) => buttons.FirstOrDefault(b => b.Content as string == text);
        var name = Find<TextBox>(_window).FirstOrDefault(t => t.IsVisible && t.GetBindingExpression(TextBox.TextProperty)?.ParentBinding.Path.Path == nameof(WorkbenchViewModel.RecipeName));
        var shown = new[] { "컨셉 ▾", "◀", "▶" }.Select(Named).ToList();
        Expect("[컨셉 ▾] · [◀] · [▶]이 보임", shown.All(b => b is { ActualWidth: > 0 }), string.Join(" · ", shown.Select(b => b?.Content ?? "없음")));
        Expect("이름 칸 앞(왼쪽)에", name is not null && shown.All(b => b is not null && b.TranslatePoint(new Point(0, 0), _window).X < name.TranslatePoint(new Point(0, 0), _window).X));
        Expect("[컨셉 ▾] 맨 위에 [＋ 새 컨셉] · [열기…]", MenuItems("ConceptMenuButton") is [var first, var second, ..]
            && first.Header as string == "＋ 새 컨셉" && first.Command == workbench.NewCommand && first.InputGestureText == "Ctrl+N"
            && second.Header as string == "열기…" && second.Command == workbench.OpenCommand && second.InputGestureText == "Ctrl+O", Headers("ConceptMenuButton"));
        Expect("오른쪽 끝의 [새로]는 없음(같은 버튼 둘)", Named("새로") is null);
        Expect("차례 글", workbench.PlaceText == $"{at + 1} / {recipes.Count}", workbench.PlaceText);
        Expect("단축키 Ctrl+N · Ctrl+O", Bound(workbench.NewCommand, Key.N) && Bound(workbench.OpenCommand, Key.O));

        await Do("[▶]", () => workbench.OpenNextCommand.ExecuteAsync(null), _window, until: () => !workbench.IsOpening);
        Expect("다음 레시피가 열림", workbench.Document.Recipe.Id == recipes[at + 1].Id && workbench.PlaceText == $"{at + 2} / {recipes.Count}", workbench.Document.Recipe.Name);
        await Do("[◀]", () => workbench.OpenPreviousCommand.ExecuteAsync(null), _window, until: () => !workbench.IsOpening);
        Expect("처음 컨셉으로 돌아옴", workbench.Document.Recipe.Id == FakeData.CardsId);

        await Do("첫 레시피 열기", () => workbench.OpenRecipeCommand.ExecuteAsync(recipes[0]), _window);
        Expect("첫 레시피: 이전 꺼짐 · 다음 켜짐", !workbench.OpenPreviousCommand.CanExecute(null) && workbench.OpenNextCommand.CanExecute(null) && workbench.PlaceText == $"1 / {recipes.Count}");
        await Do("마지막 레시피 열기", () => workbench.OpenRecipeCommand.ExecuteAsync(recipes[^1]), _window);
        Expect("마지막 레시피: 다음 꺼짐 · 이전 켜짐", workbench.OpenPreviousCommand.CanExecute(null) && !workbench.OpenNextCommand.CanExecute(null));
        await Do("[＋ 새 컨셉]", () => workbench.NewCommand.ExecuteAsync(null), _window);
        Expect("새 컨셉: 차례 글 없음 · 앞뒤 꺼짐", workbench.PlaceText == "" && !workbench.OpenPreviousCommand.CanExecute(null) && !workbench.OpenNextCommand.CanExecute(null));

        // 라이브러리가 다른 곳에서 바뀌어도(지움 · 더함) 탭에 돌아오면 맞춘다 — 화면의 글과 버튼으로 본다(뷰모델 값은 읽을 때마다 새로 센다)
        await Do("마지막 레시피 다시 열기", () => workbench.OpenRecipeCommand.ExecuteAsync(recipes[^1]), _window);
        var next = Named("▶")!;
        var place = Find<TextBlock>(_window).First(t => t.GetBindingExpression(TextBlock.TextProperty)?.ParentBinding.Path.Path == nameof(WorkbenchViewModel.PlaceText));
        Expect("마지막: 화면의 [▶] 꺼짐 · 차례 글", !next.IsEnabled && place.Text == $"{recipes.Count} / {recipes.Count}", place.Text);
        var extra = WorkbenchDocument.Clone(recipes[0]);
        extra.Id = "check-navigate-extra";
        recipes.Add(extra);   // 다른 곳(라이브러리 · MCP)에서 하나 더해진 것처럼
        await TabAsync(0, "일괄 생성");
        await TabAsync(MainViewModel.WorkbenchTabIndex, "컨셉 작업대");
        Expect("탭에 돌아오면 화면의 [▶] · 차례 글이 맞음", next.IsEnabled && place.Text == $"{recipes.Count - 1} / {recipes.Count}", place.Text);
        recipes.Remove(extra);
        workbench.RefreshPlace();
        await Do("처음 컨셉 다시 열기", () => workbench.OpenRecipeCommand.ExecuteAsync(Stored(FakeData.CardsId)), _window);
        Expect("처음 컨셉 · 차례 글", workbench.Document.Recipe.Id == FakeData.CardsId && place.Text == $"{at + 1} / {recipes.Count}", place.Text);
    }

    /// <summary>작업대 화면의 단축키가 그 명령에 걸렸는가(Ctrl+키).</summary>
    private static bool Bound(ICommand command, Key key) =>
        Find<WorkbenchView>(_window).FirstOrDefault() is { } view
        && view.InputBindings.OfType<KeyBinding>().Any(b => b.Command == command && b.Key == key && b.Modifiers == ModifierKeys.Control);
}
