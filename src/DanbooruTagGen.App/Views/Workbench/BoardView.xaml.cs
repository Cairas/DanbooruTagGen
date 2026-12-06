using System.Windows;
using System.Windows.Controls;
using DanbooruTagGen.App.ViewModels.Workbench;

namespace DanbooruTagGen.App.Views.Workbench;

/// <summary>작업대 보드: 고정 · 장면 · 변주 · 제외.</summary>
public partial class BoardView : UserControl
{
    public BoardView() => InitializeComponent();

    /// <summary>[+ 축 추가 ▾]의 하위 항목(분류 이름)을 눌렀을 때. 하위 메뉴는 팝업 안이라 바인딩으로 창 VM을 찾기 어렵다.</summary>
    private void AddAxisMenu_Click(object sender, RoutedEventArgs e)
    {
        if (e.OriginalSource is MenuItem { DataContext: string group } && DataContext is WorkbenchViewModel vm)
            vm.AddAxisCommand.Execute(group);
    }
}
