using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using DanbooruTagGen.App.ViewModels.Workbench;

namespace DanbooruTagGen.App.Views.Workbench;

/// <summary>장면 묶음 하나(카드 보기 / 목록 보기).</summary>
public partial class SceneBundleView : UserControl
{
    public SceneBundleView() => InitializeComponent();

    /// <summary>태그 모아 보기의 [고정으로 옮기기 ▾]·[변주로 옮기기 ▾] 하위 항목. 하위 메뉴는 팝업 안이라 명령 바인딩 대신 여기서 넘긴다.</summary>
    private void BundleMoveMenu_Click(object sender, RoutedEventArgs e)
    {
        if (e.OriginalSource is MenuItem { DataContext: MoveTargetOption option } && sender is FrameworkElement { DataContext: SceneBundleViewModel bundle })
            bundle.MoveSelectedTagCommand.Execute(option);
    }

    /// <summary>[문장 다시 만들기]: 두 모델이면 버튼 아래 작은 메뉴로 방식을 고른다(새 버튼 없이, 2026-12-29 AF). 하나면 지금처럼 바로.</summary>
    private void RemakePicked_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not Button { DataContext: SceneBundleViewModel bundle } button) return;
        var choices = bundle.RemakeChoices();
        if (choices.Count == 0)
        {
            bundle.RemakePickedCommand.Execute(null);
            return;
        }
        var menu = RemakeMenu(bundle, choices);
        menu.PlacementTarget = button;
        menu.Placement = PlacementMode.Bottom;
        menu.IsOpen = true;
    }

    /// <summary>방식마다 한 항목(열지 않고 만든다 — 점검도 쓴다).</summary>
    internal static ContextMenu RemakeMenu(SceneBundleViewModel bundle, IReadOnlyList<(WorkbenchViewModel.RewriteWay Way, string Text)> choices)
    {
        var menu = new ContextMenu();
        foreach (var (way, text) in choices)
        {
            var item = new MenuItem { Header = text };
            item.Click += async (_, _) => await bundle.RemakePickedAsync(way);
            menu.Items.Add(item);
        }
        return menu;
    }
}
