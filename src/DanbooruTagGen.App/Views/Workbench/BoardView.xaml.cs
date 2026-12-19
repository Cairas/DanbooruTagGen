using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Threading;
using DanbooruTagGen.App.ViewModels.Workbench;

namespace DanbooruTagGen.App.Views.Workbench;

/// <summary>작업대 보드: 고정 · 장면 · 변주 · 제외.</summary>
public partial class BoardView : UserControl
{
    private WorkbenchViewModel? _revealSource;

    public BoardView()
    {
        InitializeComponent();
        DataContextChanged += (_, _) =>
        {
            FillAxisMenu();
            if (IsLoaded) ListenForReveal();
        };
        // 탭을 바꾸면 보드가 내려갔다 다시 뜬다 — 뜬 동안만 듣고, 뜰 때 밀린 요청(탭을 바꾸며 온 것)을 처리한다
        Loaded += (_, _) => ListenForReveal();
        Unloaded += (_, _) => StopListening();
    }

    private void ListenForReveal()
    {
        StopListening();
        if (DataContext is not WorkbenchViewModel vm) return;
        _revealSource = vm;
        vm.RevealRequested += OnRevealRequested;
        OnRevealRequested();
    }

    private void StopListening()
    {
        if (_revealSource is not null) _revealSource.RevealRequested -= OnRevealRequested;
        _revealSource = null;
    }

    /// <summary>보여 줄 자리를 꺼내, 그려진 뒤에(탭을 막 바꿨거나 거르기를 막 풀었으면 아직이다) 찾아 스크롤하고 테두리를 칠한다.</summary>
    private void OnRevealRequested()
    {
        if (_revealSource?.TakePendingReveal() is not { } target) return;
        Dispatcher.BeginInvoke(DispatcherPriority.Loaded, () =>
        {
            if (FindShown(this, target) is { } element) Show(element);
            // 카드 보기·목록 보기는 보이는 줄만 만든다 — 아직 안 만든 카드면 그 줄을 만들게 한 뒤 다시 찾는다.
            else if (CardRows.Realize(this, target))
                Dispatcher.BeginInvoke(DispatcherPriority.Loaded, () =>
                {
                    if (FindShown(this, target) is { } made) Show(made);
                });
        });
    }

    private static void Show(FrameworkElement element)
    {
        element.BringIntoView();
        RevealAdorner.Flash(element);
    }

    /// <summary>그 VM을 그린 것 중 가장 바깥(항목 칸)의, 지금 보이는 것. 카드는 격자와 목록 두 벌이 있어 보이는 쪽을 고른다.</summary>
    private static FrameworkElement? FindShown(DependencyObject root, object target)
    {
        var queue = new Queue<DependencyObject>();
        queue.Enqueue(root);
        while (queue.Count > 0)
        {
            var node = queue.Dequeue();
            if (node is FrameworkElement { IsVisible: true } element && ReferenceEquals(element.DataContext, target)) return element;
            for (int i = 0; i < VisualTreeHelper.GetChildrenCount(node); i++) queue.Enqueue(VisualTreeHelper.GetChild(node, i));
        }
        return null;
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
