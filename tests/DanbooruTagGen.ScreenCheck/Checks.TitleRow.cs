using System.Windows.Controls.Primitives;
using static DanbooruTagGen.ScreenCheck.Probe;

namespace DanbooruTagGen.ScreenCheck;

/// <summary>작업대 제목줄 · 도구줄 · 묶음 머리줄 정리(사용자 지적 2026-12-28 Q — 버튼이 많아 쓰기 어렵고, 줄 끝의 🔞가 잘려 사라져 보였다):
/// 🔞는 이름 앞에 있고 폭 1280 · 긴 이름에서도 잘리지 않는다. 드물게 쓰는 것은 [컨셉 ▾] · [문장 ▾] · [장면 ▾] · 묶음 [⋯]에 모였다.
/// 태그로는 성인인데 이름에 🔞가 없으면 [🔞]가 눈에 띈다. 저장 안 된 변경이 없을 때 부르고, 끝나면 같은 상태로 돌려 둔다.</summary>
internal static partial class Checks
{
    private static async Task TitleRowAsync(WorkbenchViewModel workbench)
    {
        Section("제목줄 · 도구줄 · 묶음 머리줄");
        var row = Find<DockPanel>(_window).First(d => d.Name == "TitleRow");
        var adult = Find<ToggleButton>(row).First(t => t.Content as string == "🔞");
        var name = Find<TextBox>(row).First(t => t.GetBindingExpression(TextBox.TextProperty)?.ParentBinding.Path.Path == nameof(WorkbenchViewModel.RecipeName));
        var save = Find<Button>(row).First(b => b.Content as string == "저장");
        var menu = MenuButton("ConceptMenuButton");
        var arrows = Find<Button>(row).Where(b => b.Content as string is "◀" or "▶").ToList();
        double X(FrameworkElement e) => e.TranslatePoint(new Point(0, 0), row).X;
        bool Whole(FrameworkElement e) => e.IsVisible && e.ActualWidth > 10 && X(e) >= -0.5 && X(e) + e.ActualWidth <= row.ActualWidth + 0.5;
        string Places() => $"줄 {row.ActualWidth:0} · 🔞 {X(adult):0}+{adult.ActualWidth:0} · 이름 {X(name):0}+{name.ActualWidth:0} · 저장 {X(save):0}+{save.ActualWidth:0}";

        Expect("🔞는 이름 칸 앞(왼쪽) · [컨셉 ▾] · ◀ ▶ 다음", X(adult) < X(name) && arrows.Count == 2 && arrows.All(a => X(a) < X(adult)) && X(menu) < X(arrows[0]), Places());
        var width = _window.Width;
        try
        {
            await Do("창 폭 1280", () => _window.Width = 1280, _window);
            Expect("폭 1280: 🔞 · [컨셉 ▾] · ◀ ▶ · [저장]이 다 보임 · 이름 칸 160 이상", new FrameworkElement[] { adult, menu, save }.Concat(arrows).All(Whole) && name.ActualWidth >= 160, Places());
            double before = X(adult);
            // 이름 칸만 바꾼다(칸을 벗어나야 문서에 들어간다) — 긴 이름이 줄을 밀어 🔞 · [저장]을 잘라 내지 않는가
            await Do("이름 칸에 긴 이름", () => name.Text = string.Concat(Enumerable.Repeat("아주 긴 컨셉 이름 ", 30)), _window);
            Expect("긴 이름에도 🔞 · [저장]이 제자리에 다 보임", Whole(adult) && Whole(save) && Math.Abs(X(adult) - before) < 0.5 && X(name) + name.ActualWidth <= X(save) + 0.5, Places());
        }
        finally
        {
            name.GetBindingExpression(TextBox.TextProperty)!.UpdateTarget();
            _window.Width = width;
            await IdleAsync();
        }
        Expect("이름 칸은 원래 이름 · 문서는 그대로", name.Text == workbench.RecipeName && workbench.Document.ChangeCount == 0, name.Text);

        // 태그로는 성인(점검 카드에 nsfw · explicit 안전 태그)인데 이름에 🔞가 없다 → 눈에 띄게, 붙이면 보통으로
        var warning = (SolidColorBrush)_window.FindResource("Wb.Warning");
        bool Lit() => adult.BorderBrush is SolidColorBrush b && b.Color == warning.Color;
        Expect("태그로 성인인데 표시 없음 → [🔞]가 눈에 띔 · 설명", !workbench.HasAdultMark && workbench.AdultUnmarked && Lit()
            && adult.ToolTip is string tip && tip.Contains("표시가 없습니다", StringComparison.Ordinal), adult.ToolTip as string ?? "");
        await Do("[🔞] 누르기", () => workbench.HasAdultMark = true, _window);
        Expect("붙이면 이름 앞에 🔞 · 보통 모양", workbench.RecipeName.StartsWith("🔞", StringComparison.Ordinal) && adult.IsChecked == true && !workbench.AdultUnmarked && !Lit()
            && adult.ToolTip as string == WorkbenchViewModel.AdultMarkTipText, workbench.RecipeName);
        await Do("되돌리기", () => workbench.UndoCommand.Execute(null), _window);
        Expect("되돌리면 표시 없음 · 다시 눈에 띔 · 변경 없음", !workbench.HasAdultMark && Lit() && workbench.Document.ChangeCount == 0);

        // 메뉴에 모인 것: 머리글 → 명령. 단축키는 그대로
        Expect("[컨셉 ▾]: 새 컨셉 · 열기 · 비우기 · 다른 이름으로 저장 · 편집기로 열기 · 삭제", Holds("ConceptMenuButton",
            ("＋ 새 컨셉", workbench.NewCommand), ("열기…", workbench.OpenCommand), ("비우기…", workbench.EmptyCommand),
            ("다른 이름으로 저장", workbench.SaveAsCommand), ("편집기로 열기", workbench.OpenInEditorCommand), ("삭제…", workbench.DeleteCommand)), Headers("ConceptMenuButton"));
        Expect("[문장 ▾]: 문장 분석 · 만들기 · 모두에 요청 · 표현 제안 · 그림 문장 세기", Holds("SentenceMenuButton",
            ("문장 분석", workbench.ReadSentencesCommand), ("문장 만들기…", workbench.WriteSentencesCommand), ("모두에 요청…", workbench.RequestAllCommand),
            ("표현 제안…", workbench.SuggestIdeasCommand), ("그림 문장 세기…", workbench.ChangePictureStrengthCommand)), Headers("SentenceMenuButton"));
        Expect("[장면 ▾]: 빈 장면 · 장면 묶음", Holds("SceneMenuButton", ("+ 빈 장면", workbench.AddEmptySceneToFirstCommand), ("+ 장면 묶음", workbench.AddSceneBundleCommand)),
            Headers("SceneMenuButton"));
        Expect("단축키 Ctrl+N · O · S · Z · Y", Bound(workbench.NewCommand, System.Windows.Input.Key.N) && Bound(workbench.OpenCommand, System.Windows.Input.Key.O)
            && Bound(workbench.SaveCommand, System.Windows.Input.Key.S) && Bound(workbench.UndoCommand, System.Windows.Input.Key.Z) && Bound(workbench.RedoCommand, System.Windows.Input.Key.Y));
        var tools = Find<WrapPanel>(_window).First(w => w.Name == "ToolRow").Children.OfType<Button>().Where(b => b.IsVisible).ToList();
        Expect("도구줄 버튼은 ↶ ↷ · + 이미지 · 문장 ▾ · 장면 ▾ · 가이드(이미지가 있으면 비슷한 그림 찾기는 따로)", tools.Count == 6,
            string.Join(" · ", tools.Select(b => b.Content)));

        // 묶음 머리줄: 찾기 · [목록 보기] · [⋯]. 연 칸은 그 칸의 [닫기] · [고르기 끝]으로 닫는다
        var bundle = workbench.SceneBundles[0];
        var view = Find<SceneBundleView>(_window).First(v => v.DataContext == bundle);
        var gone = new[] { "여러 장 고르기", "세기 한 번에", "태그 모아 보기", "묶음 지우기", "카드 보기", "문장 확인 창" };
        Expect("머리줄에 예전 버튼 없음", !Find<ButtonBase>(view).Any(b => b.IsVisible && gone.Contains(b.Content as string)));
        var dots = Find<Button>(view).First(b => b.Name == "BundleMenuButton");
        var items = Opened(dots);
        MenuItem Of(string header) => items.First(m => m.Header as string == header);
        Expect("[⋯]: 문장 확인 창 · 여러 장 고르기 · 세기 · 태그 모아 보기 · 빈 장면 · 묶음 지우기",
            Of("문장 확인 창").Command == bundle.ReviewSentencesCommand && Of("+ 빈 장면").Command == bundle.AddCardCommand && Of("묶음 지우기").Command == bundle.DeleteCommand
            && new[] { "여러 장 고르기", "세기 한 번에", "태그 모아 보기" }.All(h => Of(h).IsCheckable), string.Join(" · ", items.Select(m => m.Header)));
        var list = Find<ToggleButton>(view).First(t => t.Content as string == "목록 보기");
        await Do("[목록 보기]", () => list.IsChecked = true, _window);
        Expect("목록으로", bundle.IsListView);
        await Do("[목록 보기] 다시", () => list.IsChecked = false, _window);
        Expect("카드로", !bundle.IsListView);

        await Do("⋯ → 여러 장 고르기", () => Of("여러 장 고르기").IsChecked = true, _window);
        Expect("고르기 켜짐 · [고르기 끝] 보임", bundle.IsPicking && Find<Button>(view).Any(b => b.IsVisible && b.Content as string == "고르기 끝"));
        await Do("[고르기 끝]", () => bundle.EndPickingCommand.Execute(null), _window);
        Expect("고르기 꺼짐 · 메뉴 표시도", !bundle.IsPicking && Of("여러 장 고르기").IsChecked == false);
        await Do("⋯ → 세기 한 번에", () => Of("세기 한 번에").IsChecked = true, _window);
        Expect("세기 칸 열림 · [닫기] 보임", bundle.IsStrengthOpen && Closer(view, bundle.CloseStrengthCommand) is { IsVisible: true });
        await Do("세기 [닫기]", () => Closer(view, bundle.CloseStrengthCommand)!.Command.Execute(null), _window);
        Expect("세기 칸 닫힘", !bundle.IsStrengthOpen && Of("세기 한 번에").IsChecked == false);
        await Do("⋯ → 태그 모아 보기", () => Of("태그 모아 보기").IsChecked = true, _window);
        Expect("모아 보기 열림 · [닫기] 보임", bundle.IsTagsOpen && Closer(view, bundle.CloseTagsCommand) is { IsVisible: true });
        await Do("모아 보기 [닫기]", () => Closer(view, bundle.CloseTagsCommand)!.Command.Execute(null), _window);
        Expect("모아 보기 닫힘 · 변경 없음", !bundle.IsTagsOpen && Of("태그 모아 보기").IsChecked == false && workbench.Document.ChangeCount == 0);
        dots.ContextMenu!.ClearValue(FrameworkElement.DataContextProperty);   // 보드는 편집마다 다시 맞춘다 — 넣어 둔 값이 남지 않게
    }

    private static Button? Closer(DependencyObject view, System.Windows.Input.ICommand command) =>
        Find<Button>(view).FirstOrDefault(b => b.Command == command);

    /// <summary>작업대의 메뉴 버튼(x:Name).</summary>
    private static Button MenuButton(string name) => Find<Button>(_window).First(b => b.Name == name);

    private static List<MenuItem> MenuItems(string button) => Opened(MenuButton(button));

    /// <summary>메뉴 항목. 메뉴는 열 때 버튼의 데이터(DataContext)를 물려받는다 — 화면 밖 창에서 열면 사용자 화면 가장자리에 뜨므로,
    /// 열지 않고 열 때와 같은 값을 넣어 머리글 · 명령 · 켜짐을 본다.</summary>
    private static List<MenuItem> Opened(Button button)
    {
        var menu = button.ContextMenu!;
        if (menu.DataContext != button.DataContext) menu.DataContext = button.DataContext;
        return menu.Items.OfType<MenuItem>().ToList();
    }

    /// <summary>메뉴 버튼의 머리글이 <paramref name="header"/>인 항목.</summary>
    private static MenuItem? ItemOf(string button, string header) => MenuItems(button).FirstOrDefault(m => m.Header as string == header);

    private static string Headers(string button) => string.Join(" · ", MenuItems(button).Select(m => $"{m.Header}{(m.Command is null ? "(명령 없음)" : "")}"));

    /// <summary>메뉴가 이 머리글 · 명령을 이 차례로 모두 가졌는가(다른 항목은 없음).</summary>
    private static bool Holds(string button, params (string Header, System.Windows.Input.ICommand Command)[] expected)
    {
        var items = MenuItems(button);
        return items.Count == expected.Length && items.Zip(expected).All(p => p.First.Header as string == p.Second.Header && p.First.Command == p.Second.Command);
    }
}
