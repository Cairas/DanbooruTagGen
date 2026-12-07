using System.ComponentModel;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using DanbooruTagGen.App.ViewModels.Workbench;
using DanbooruTagGen.Core.Workbench;

namespace DanbooruTagGen.App.Views.Workbench;

/// <summary>작업대 가이드: 일곱 단계의 짧은 설명과 [해 보기] 버튼. 열어 둔 채 작업하는 보조 창(모달 아님).
/// 작업대가 바뀔 때마다 버튼을 켜고 끄며, 못 누르는 까닭을 버튼 아래에 회색으로 보인다.</summary>
public sealed class GuideWindow : Window
{
    private readonly WorkbenchViewModel _vm;
    private readonly List<(GuideAction Action, Button Button, TextBlock Reason)> _buttons = new();

    public GuideWindow(WorkbenchViewModel vm, Window? owner)
    {
        _vm = vm;
        Title = "가이드 — 초안부터 다양성까지";
        Width = 460;
        Height = 640;
        MinWidth = 340;
        MinHeight = 300;
        ShowInTaskbar = false;
        Owner = owner;
        PlaceBeside(this, owner);

        var steps = new StackPanel { Margin = new Thickness(14, 12, 14, 4) };
        steps.Children.Add(new TextBlock
        {
            Text = "작업하면서 열어 두세요. 버튼은 작업대에 있는 기능을 그대로 엽니다(넣을 자리를 미리 골라서).",
            TextWrapping = TextWrapping.Wrap,
            Foreground = Brushes.Gray,
            Margin = new Thickness(0, 0, 0, 12),
        });
        int number = 0;
        foreach (var step in WorkbenchGuide.Steps) steps.Children.Add(StepView(++number, step));

        var close = new Button { Content = "닫기", Padding = new Thickness(12, 3, 12, 3), IsCancel = true, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 6, 14, 12) };
        close.Click += (_, _) => Close();
        var root = new DockPanel();
        DockPanel.SetDock(close, Dock.Bottom);
        root.Children.Add(close);
        root.Children.Add(new ScrollViewer { Content = steps, VerticalScrollBarVisibility = ScrollBarVisibility.Auto });
        Content = root;

        _vm.PropertyChanged += OnWorkbenchChanged;
        Closed += (_, _) => _vm.PropertyChanged -= OnWorkbenchChanged;
        Refresh();
    }

    private UIElement StepView(int number, GuideStep step)
    {
        var box = new StackPanel { Margin = new Thickness(0, 0, 0, 16) };
        box.Children.Add(new TextBlock { Text = $"{number}. {step.Title}", FontWeight = FontWeights.Bold, FontSize = 14 });
        box.Children.Add(new TextBlock { Text = step.Body, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 4, 0, 0) });
        if (step.Buttons.Count == 0) return box;

        var row = new WrapPanel { Margin = new Thickness(0, 8, 0, 0) };
        var reason = new TextBlock { Foreground = Brushes.Gray, FontSize = 11, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 2, 0, 0), Visibility = Visibility.Collapsed };
        foreach (var guide in step.Buttons)
        {
            var button = new Button { Content = guide.Label, Padding = new Thickness(10, 2, 10, 2), Margin = new Thickness(0, 0, 6, 0) };
            var action = guide.Action;
            button.Click += async (_, _) => await _vm.RunGuideAction(action);
            row.Children.Add(button);
            _buttons.Add((action, button, reason));
        }
        box.Children.Add(row);
        box.Children.Add(reason);
        return box;
    }

    private void OnWorkbenchChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (Dispatcher.CheckAccess()) Refresh();
        else Dispatcher.BeginInvoke(Refresh);
    }

    /// <summary>버튼마다 켜고 끄기, 단계마다 까닭(같은 까닭은 한 번만).</summary>
    private void Refresh()
    {
        foreach (var step in _buttons.GroupBy(b => b.Reason))
        {
            var reasons = new List<string>();
            foreach (var (action, button, _) in step)
            {
                var why = _vm.GuideBlock(action);
                button.IsEnabled = why is null;
                if (why is not null && !reasons.Contains(why)) reasons.Add(why);
            }
            step.Key.Text = string.Join(" ", reasons);
            step.Key.Visibility = reasons.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
        }
    }

    /// <summary>작업대를 덜 가리게 주인 창의 오른쪽 위에 둔다(최대화·다른 모니터에서도 화면 좌표로). 못 재면 가운데.
    /// <paramref name="shift"/>만큼 왼쪽 아래로 비켜 둔다(가이드 창과 겹쳐 뜨지 않게).</summary>
    internal static void PlaceBeside(Window window, Window? owner, double shift = 0)
    {
        window.WindowStartupLocation = WindowStartupLocation.CenterOwner;
        if (owner is null || PresentationSource.FromVisual(owner)?.CompositionTarget is not { } target) return;
        var topLeft = target.TransformFromDevice.Transform(owner.PointToScreen(new Point(0, 0)));
        window.WindowStartupLocation = WindowStartupLocation.Manual;
        window.Left = Math.Max(topLeft.X, topLeft.X + owner.ActualWidth - window.Width - 28 - shift);
        window.Top = topLeft.Y + 70 + shift;
        window.Height = Math.Max(window.MinHeight, Math.Min(window.Height, owner.ActualHeight - 110 - shift));
    }
}
