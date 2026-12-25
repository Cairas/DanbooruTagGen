using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Input;
using System.Windows.Media;
using DanbooruTagGen.App.ViewModels.Workbench;
using DanbooruTagGen.Core.Workbench;

namespace DanbooruTagGen.App.Views.Workbench;

/// <summary>연결 없는 이미지 한 장(썸네일은 줄이 처음 화면에 보일 때 한 번 읽는다).</summary>
internal sealed class OrphanRow(AnalyzedImage image, Func<string, ImageSource?> thumbnail)
{
    private ImageSource? _thumbnail;
    private bool _read;

    public AnalyzedImage Image => image;
    public string Name => image.DisplayName;

    public ImageSource? Thumbnail
    {
        get
        {
            if (!_read) (_thumbnail, _read) = (thumbnail(image.Id), true);
            return _thumbnail;
        }
    }
}

/// <summary>어느 장면 카드에도 연결되지 않은 참고 이미지 목록 — 카드를 수백 장 지웠어도(설계 2026-12-26 J): 여러 장 골라(Shift · Ctrl · [모두 고르기])
/// [고른 N장 지우기]는 되돌리기 한 번, 한 장이면 [카드에 붙이기…]. Delete 키로도 지운다. 썸네일은 보이는 줄만 읽는다. 다 지우면 닫는다.</summary>
public sealed class OrphanImagesWindow : Window
{
    private readonly WorkbenchViewModel _vm;
    private readonly Func<string, ImageSource?> _thumbnail;
    private readonly ListBox _list = new() { MinHeight = 220, SelectionMode = SelectionMode.Extended };
    private readonly Button _all = Plain("모두 고르기"), _attach = Plain("카드에 붙이기…"), _delete = Plain(DeleteLabel(0)), _close = Plain("닫기");
    private readonly TextBlock _count = new() { FontWeight = FontWeights.SemiBold, Margin = new Thickness(0, 0, 0, 4) };

    /// <param name="thumbnail">썸네일 읽기(없으면 작업대의 것 — 화면 점검은 몇 번 읽는지 센다).</param>
    internal OrphanImagesWindow(WorkbenchViewModel vm, Func<string, ImageSource?>? thumbnail = null)
    {
        _vm = vm;
        _thumbnail = thumbnail ?? vm.ThumbnailOf;
        Title = "연결 없는 이미지";
        Width = 560;
        Height = 560;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;

        _list.ItemTemplate = RowTemplate();
        VirtualizingPanel.SetIsVirtualizing(_list, true);
        VirtualizingPanel.SetVirtualizationMode(_list, VirtualizationMode.Recycling);
        VirtualizingPanel.SetScrollUnit(_list, ScrollUnit.Pixel);
        _list.SelectionChanged += (_, _) => UpdateButtons();
        _list.PreviewKeyDown += (_, e) =>
        {
            if (e.Key != Key.Delete || Picked().Count == 0) return;
            e.Handled = true;
            DeletePicked();
        };
        _all.Click += (_, _) => _list.SelectAll();
        _attach.ToolTip = "고른 이미지 한 장을 장면 카드에 다시 붙입니다.";
        _attach.Click += (_, _) => { if (Picked() is [var row] && _vm.AttachOrphan(row.Image)) Refill(); };
        _delete.ToolTip = "고른 이미지를 분석 기록에서 뺍니다(Delete 키 · 태그는 레시피에 그대로 · Ctrl+Z로 한 번에 되돌리기).";
        _delete.Click += (_, _) => DeletePicked();
        _close.IsCancel = true;
        _close.Click += (_, _) => Close();

        var row = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 10, 0, 0) };
        row.Children.Add(_all);
        row.Children.Add(_attach);
        row.Children.Add(_delete);
        row.Children.Add(_close);
        var top = new StackPanel { Margin = new Thickness(0, 0, 0, 8) };
        top.Children.Add(_count);
        top.Children.Add(new TextBlock
        {
            Text = "분석은 했지만 카드에서 떼었거나 카드를 지웠거나, 카드 이름이 다른 곳에서 바뀌어 연결을 잃은 이미지입니다. 태그는 레시피에 그대로 있습니다. " +
                   "여러 장을 골라(Shift · Ctrl) 한 번에 지울 수 있습니다.",
            TextWrapping = TextWrapping.Wrap,
        });
        var dock = new DockPanel { Margin = new Thickness(12) };
        DockPanel.SetDock(top, Dock.Top);
        DockPanel.SetDock(row, Dock.Bottom);
        dock.Children.Add(top);
        dock.Children.Add(row);
        dock.Children.Add(_list);
        Content = dock;
        Refill();
    }

    public static void Show(Window? owner, WorkbenchViewModel vm) =>
        new OrphanImagesWindow(vm) { Owner = owner ?? Application.Current.MainWindow }.ShowDialog();

    /// <summary>[고른 N장 지우기]의 글.</summary>
    internal static string DeleteLabel(int picked) => picked > 0 ? $"고른 {picked}장 지우기" : "지우기";

    /// <summary>지금 목록의 줄(화면 점검용).</summary>
    internal IReadOnlyList<OrphanRow> Rows => _list.Items.Cast<OrphanRow>().ToList();

    private List<OrphanRow> Picked() => _list.SelectedItems.Cast<OrphanRow>().ToList();

    /// <summary>고른 이미지를 한 번에 지운다(되돌리기 한 번). 지운 뒤 그 자리 다음 줄을 고른다.</summary>
    internal void DeletePicked()
    {
        var picked = Picked();
        if (picked.Count == 0) return;
        int at = picked.Min(r => _list.Items.IndexOf(r));
        _vm.DeleteOrphans(picked.Select(r => r.Image).ToList());
        Refill(at);
    }

    private void Refill(int at = 0)
    {
        var rows = _vm.OrphanImages().Select(i => new OrphanRow(i, _thumbnail)).ToList();
        _list.ItemsSource = rows;
        _count.Text = $"연결 없는 이미지 {rows.Count}장";
        if (rows.Count > 0) _list.SelectedIndex = Math.Clamp(at, 0, rows.Count - 1);
        else if (IsLoaded) Close();
        UpdateButtons();
    }

    private void UpdateButtons()
    {
        int picked = _list.SelectedItems.Count;
        _attach.IsEnabled = picked == 1;
        _delete.IsEnabled = picked > 0;
        _delete.Content = DeleteLabel(picked);
        _all.IsEnabled = picked < _list.Items.Count;
    }

    private static DataTemplate RowTemplate()
    {
        var panel = new FrameworkElementFactory(typeof(StackPanel));
        panel.SetValue(StackPanel.OrientationProperty, Orientation.Horizontal);
        panel.SetValue(MarginProperty, new Thickness(2));
        var image = new FrameworkElementFactory(typeof(Image));
        image.SetValue(WidthProperty, 64.0);
        image.SetValue(HeightProperty, 64.0);
        image.SetValue(Image.StretchProperty, Stretch.Uniform);
        image.SetValue(MarginProperty, new Thickness(0, 0, 8, 0));
        image.SetBinding(Image.SourceProperty, new Binding(nameof(OrphanRow.Thumbnail)));
        panel.AppendChild(image);
        var name = new FrameworkElementFactory(typeof(TextBlock));
        name.SetValue(VerticalAlignmentProperty, VerticalAlignment.Center);
        name.SetBinding(TextBlock.TextProperty, new Binding(nameof(OrphanRow.Name)));
        panel.AppendChild(name);
        return new DataTemplate { VisualTree = panel };
    }

    private static Button Plain(string text) => new() { Content = text, Padding = new Thickness(12, 3, 12, 3), Margin = new Thickness(6, 0, 0, 0) };
}
