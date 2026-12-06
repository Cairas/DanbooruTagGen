using System.Windows;
using System.Windows.Controls;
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
}
