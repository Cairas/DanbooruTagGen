using System.ComponentModel;
using System.Windows;
using System.Windows.Controls;
using DanbooruTagGen.App.ViewModels.Workbench;

namespace DanbooruTagGen.App.Views;

/// <summary>컨셉 작업대 창. 한 번에 하나만 연다(MainViewModel.ShowWorkbench).</summary>
public partial class WorkbenchWindow : Window
{
    public WorkbenchWindow(WorkbenchViewModel vm)
    {
        InitializeComponent();
        // Fluent 모양은 이 창에만 켠다(앱 전체는 나중의 화면 다듬기 작업). 고대비 모드에서는 .NET 9 Fluent가 죽는 문제가 있어
        // (dotnet/wpf#10043) 켜지 않는다. ThemeMode는 .NET 9에서 실험 API라 이 한 줄만 경고를 끈다.
#pragma warning disable WPF0001
        if (!SystemParameters.HighContrast) ThemeMode = ThemeMode.Light;
#pragma warning restore WPF0001
        DataContext = vm;
        vm.OwnerWindow = this;
    }

    private WorkbenchViewModel Vm => (WorkbenchViewModel)DataContext;

    /// <summary>[고정으로 ▾]·[장면으로 ▾]·[변주로 ▾]의 하위 항목. 하위 메뉴는 팝업 안이라 명령 바인딩 대신 여기서 넘긴다.</summary>
    private void MoveMenu_Click(object sender, RoutedEventArgs e)
    {
        if (e.OriginalSource is MenuItem { DataContext: MoveTargetOption option })
            Vm.Inspector.MoveToCommand.Execute(option);
    }

    protected override void OnClosing(CancelEventArgs e)
    {
        if (!Vm.ConfirmDiscard()) e.Cancel = true;
        base.OnClosing(e);
    }

    protected override void OnClosed(EventArgs e)
    {
        Vm.StopBackgroundWork();
        base.OnClosed(e);
    }
}
