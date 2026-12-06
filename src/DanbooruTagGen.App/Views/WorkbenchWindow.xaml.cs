using System.ComponentModel;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Media3D;
using System.Windows.Threading;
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
        Loaded += (_, _) => vm.OfferDraftRestore();
        // 참고 이미지 파일을 창 어디에나 끌어 놓을 수 있다. 입력칸(이름 · 태그)이 파일을 먼저 받아 버리지 않게
        // 내려가는(Preview) 단계에서 창이 가로챈다. 칩 끌기는 파일이 아니라서 각 칸이 그대로 받는다.
        AllowDrop = true;
        PreviewDragEnter += OnFileDragOver;
        PreviewDragOver += OnFileDragOver;
        PreviewDrop += OnFileDrop;
    }

    private static void OnFileDragOver(object sender, DragEventArgs e)
    {
        if (!e.Data.GetDataPresent(DataFormats.FileDrop)) return;
        e.Effects = e.Data.GetData(DataFormats.FileDrop) is string[] files && files.Any(WorkbenchViewModel.IsImageFile)
            ? DragDropEffects.Copy
            : DragDropEffects.None;
        e.Handled = true;
    }

    private async void OnFileDrop(object sender, DragEventArgs e)
    {
        if (e.Data.GetData(DataFormats.FileDrop) is not string[] files) return;
        e.Handled = true;
        // 장면 묶음(또는 그 카드) 위에 놓았으면 그 묶음에, 아니면 기본 묶음에 카드를 더한다. 카드 글자 위에 놓아도 그 카드다.
        var source = e.OriginalSource as DependencyObject;
        int altOrdinal = ContextAt<SceneCardViewModel>(source)?.AltOrdinal ?? ContextAt<SceneBundleViewModel>(source)?.AltOrdinal ?? -1;
        // 끌어 온 쪽(탐색기)은 이 처리기가 돌아올 때까지 멈춰 있다. 모델 받기 창 같은 대화상자가 뜨기 전에 먼저 돌려보낸다.
        await Dispatcher.Yield(DispatcherPriority.Background);
        await Vm.AnalyzeDroppedFilesAsync(files, altOrdinal);
    }

    /// <summary><paramref name="source"/>에서 위로 올라가며 처음 만나는 <typeparamref name="T"/> 데이터 문맥.
    /// 글자 조각(Run)처럼 화면 요소가 아닌 것은 논리 부모를 따라 올라간다.</summary>
    internal static T? ContextAt<T>(DependencyObject? source) where T : class
    {
        for (var d = source; d is not null; d = ParentOf(d))
        {
            var context = d switch
            {
                FrameworkElement fe => fe.DataContext,
                FrameworkContentElement fce => fce.DataContext,
                _ => null,
            };
            if (context is T found) return found;
        }
        return null;
    }

    private static DependencyObject? ParentOf(DependencyObject d) =>
        d is Visual or Visual3D ? VisualTreeHelper.GetParent(d) ?? LogicalTreeHelper.GetParent(d) : LogicalTreeHelper.GetParent(d);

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
        Vm.OnWindowClosed();
        base.OnClosed(e);
    }
}
