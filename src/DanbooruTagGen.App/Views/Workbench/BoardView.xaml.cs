using System.Windows;
using System.Windows.Controls;
using DanbooruTagGen.App.ViewModels.Workbench;

namespace DanbooruTagGen.App.Views.Workbench;

/// <summary>작업대 보드: 고정 · 장면 · 변주 · 제외.</summary>
public partial class BoardView : UserControl
{
    public BoardView()
    {
        InitializeComponent();
        DataContextChanged += (_, _) => FillAxisMenu();
    }

    /// <summary>[+ 축 추가 ▾]의 하위 항목: 맨 위 "풀로 만들기…", 구분선, 분류 이름들. 하위 메뉴는 팝업 안이라
    /// 바인딩으로 창 VM을 찾기 어려워 코드로 채운다(분류 목록은 고정).</summary>
    private void FillAxisMenu()
    {
        AddAxisMenu.Items.Clear();
        if (DataContext is not WorkbenchViewModel vm) return;
        AddAxisMenu.Items.Add(new MenuItem
        {
            Header = "풀로 만들기…",
            Command = vm.AddAxisFromPoolCommand,
            ToolTip = "공용 풀을 골라 그 풀이 붙은 축을 바로 만듭니다(한 줄 1개, 발동 100%).",
        });
        AddAxisMenu.Items.Add(new Separator());
        foreach (var group in vm.AxisGroupChoices)
        {
            var item = new MenuItem { Header = group };
            item.Click += (_, _) => vm.AddAxisCommand.Execute(group);
            AddAxisMenu.Items.Add(item);
        }
    }
}
