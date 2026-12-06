using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Media3D;
using System.Windows.Threading;
using DanbooruTagGen.App.ViewModels.Workbench;

namespace DanbooruTagGen.App.Views;

/// <summary>컨셉 작업대 화면(메인 창 [컨셉 작업대] 탭). 탭을 오갈 때마다 다시 붙는다 — 상태는 VM에 있다.</summary>
public partial class WorkbenchView : UserControl
{
    public WorkbenchView()
    {
        InitializeComponent();
        Loaded += (_, _) => Attach();
        // 태그 데이터를 읽는 동안 이 탭을 열어 두었으면 VM이 나중에 들어온다.
        DataContextChanged += (_, _) => { if (IsLoaded) Attach(); };
        // Ctrl+Enter는 메인 창에서 '생성'이다 — 작업대에서는 보이지 않는 생성 카드가 돌지 않게 여기서 멈춘다.
        KeyDown += (_, e) =>
        {
            if (e.Key == Key.Enter && Keyboard.Modifiers == ModifierKeys.Control) e.Handled = true;
        };
        // 참고 이미지 파일을 작업대 어디에나 끌어 놓을 수 있다. 입력칸(이름 · 태그)이 파일을 먼저 받아 버리지 않게
        // 내려가는(Preview) 단계에서 가로챈다. 칩 끌기는 파일이 아니라서 각 칸이 그대로 받는다.
        AllowDrop = true;
        PreviewDragEnter += OnFileDragOver;
        PreviewDragOver += OnFileDragOver;
        PreviewDrop += OnFileDrop;
    }

    private WorkbenchViewModel? Vm => DataContext as WorkbenchViewModel;

    private void Attach()
    {
        if (Vm is not { } vm) return;
        vm.OwnerWindow = Window.GetWindow(this);
        vm.OnViewShown();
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
        if (e.Data.GetData(DataFormats.FileDrop) is not string[] files || Vm is not { } vm) return;
        e.Handled = true;
        // 장면 묶음(또는 그 카드) 위에 놓았으면 그 묶음에, 아니면 기본 묶음에 카드를 더한다. 카드 글자 위에 놓아도 그 카드다.
        var source = e.OriginalSource as DependencyObject;
        int altOrdinal = ContextAt<SceneCardViewModel>(source)?.AltOrdinal ?? ContextAt<SceneBundleViewModel>(source)?.AltOrdinal ?? -1;
        // 끌어 온 쪽(탐색기)은 이 처리기가 돌아올 때까지 멈춰 있다. 모델 받기 창 같은 대화상자가 뜨기 전에 먼저 돌려보낸다.
        await Dispatcher.Yield(DispatcherPriority.Background);
        await vm.AnalyzeDroppedFilesAsync(files, altOrdinal);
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

    /// <summary>[고정으로 ▾]·[장면으로 ▾]·[변주로 ▾]의 하위 항목. 하위 메뉴는 팝업 안이라 명령 바인딩 대신 여기서 넘긴다.</summary>
    private void MoveMenu_Click(object sender, RoutedEventArgs e)
    {
        if (e.OriginalSource is MenuItem { DataContext: MoveTargetOption option })
            Vm?.Inspector.MoveToCommand.Execute(option);
    }
}
