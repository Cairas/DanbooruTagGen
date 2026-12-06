using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using DanbooruTagGen.App.ViewModels.Workbench;
using DanbooruTagGen.Core.Workbench;

namespace DanbooruTagGen.App.Views.Workbench;

/// <summary>어느 장면 카드에도 연결되지 않은 참고 이미지 목록: [카드에 붙이기…] / [지우기].</summary>
public sealed class OrphanImagesWindow : Window
{
    private readonly WorkbenchViewModel _vm;
    private readonly ListBox _list = new() { MinHeight = 220 };

    private OrphanImagesWindow(WorkbenchViewModel vm)
    {
        _vm = vm;
        Title = "연결 없는 이미지";
        Width = 520;
        Height = 480;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;

        var attach = new Button { Content = "카드에 붙이기…", Padding = new Thickness(12, 3, 12, 3), Margin = new Thickness(6, 0, 0, 0) };
        var delete = new Button { Content = "지우기", Padding = new Thickness(12, 3, 12, 3), Margin = new Thickness(6, 0, 0, 0) };
        var close = new Button { Content = "닫기", Padding = new Thickness(12, 3, 12, 3), Margin = new Thickness(6, 0, 0, 0), IsCancel = true };
        attach.Click += (_, _) => { if (Selected() is { } img && _vm.AttachOrphan(img)) Refill(); };
        delete.Click += (_, _) => { if (Selected() is { } img) { _vm.DeleteOrphan(img); Refill(); } };
        close.Click += (_, _) => Close();

        var row = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 10, 0, 0) };
        row.Children.Add(attach);
        row.Children.Add(delete);
        row.Children.Add(close);
        var hint = new TextBlock
        {
            Text = "분석은 했지만 카드에서 떼었거나, 카드 이름이 다른 곳에서 바뀌어 연결을 잃은 이미지입니다. 태그는 레시피에 그대로 있습니다.",
            TextWrapping = TextWrapping.Wrap,
            Margin = new Thickness(0, 0, 0, 8),
        };
        var dock = new DockPanel { Margin = new Thickness(12) };
        DockPanel.SetDock(hint, Dock.Top);
        DockPanel.SetDock(row, Dock.Bottom);
        dock.Children.Add(hint);
        dock.Children.Add(row);
        dock.Children.Add(_list);
        Content = dock;
        Refill();
    }

    public static void Show(Window? owner, WorkbenchViewModel vm) =>
        new OrphanImagesWindow(vm) { Owner = owner ?? Application.Current.MainWindow }.ShowDialog();

    private AnalyzedImage? Selected() => (_list.SelectedItem as FrameworkElement)?.Tag as AnalyzedImage;

    private void Refill()
    {
        _list.Items.Clear();
        foreach (var img in _vm.OrphanImages())
        {
            var item = new StackPanel { Orientation = Orientation.Horizontal, Tag = img, Margin = new Thickness(2) };
            if (_vm.ThumbnailOf(img.Id) is { } thumb)
                item.Children.Add(new Image { Source = thumb, Width = 64, Height = 64, Stretch = Stretch.Uniform, Margin = new Thickness(0, 0, 8, 0) });
            item.Children.Add(new TextBlock { Text = img.DisplayName, VerticalAlignment = VerticalAlignment.Center });
            _list.Items.Add(item);
        }
        if (_list.Items.Count > 0) _list.SelectedIndex = 0;
        else if (IsLoaded) Close();
    }
}
