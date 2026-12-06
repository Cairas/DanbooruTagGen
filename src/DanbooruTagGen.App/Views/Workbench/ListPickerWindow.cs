using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;

namespace DanbooruTagGen.App.Views.Workbench;

/// <summary>검색칸 + 목록에서 하나를 고르는 작은 창(레시피 열기, 축에 풀 붙이기). 항목이 수백 개라 검색칸이 먼저다.</summary>
public sealed class ListPickerWindow : Window
{
    private readonly IReadOnlyList<Item> _all;
    private readonly TextBox _search = new() { Margin = new Thickness(0, 0, 0, 6) };
    private readonly ListBox _list = new() { DisplayMemberPath = nameof(Item.Text) };

    private sealed record Item(object Value, string Text);

    private ListPickerWindow(IEnumerable<Item> items, string title, string okText)
    {
        Title = title;
        Width = 560;
        Height = 560;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        _all = items.ToList();

        var ok = new Button { Content = okText, IsDefault = true, Padding = new Thickness(14, 2, 14, 2), Margin = new Thickness(0, 0, 6, 0) };
        var cancel = new Button { Content = "취소", IsCancel = true, Padding = new Thickness(14, 2, 14, 2) };
        ok.Click += (_, _) => { if (_list.SelectedItem != null) DialogResult = true; };
        _list.MouseDoubleClick += (_, _) => { if (_list.SelectedItem != null) DialogResult = true; };
        _search.TextChanged += (_, _) => Filter();
        _search.PreviewKeyDown += (_, e) =>
        {
            if (e.Key != Key.Down || _list.Items.Count == 0) return;
            _list.SelectedIndex = 0;
            ((ListBoxItem?)_list.ItemContainerGenerator.ContainerFromIndex(0))?.Focus();
            e.Handled = true;
        };

        var label = new TextBlock { Text = "이름으로 찾기", Margin = new Thickness(0, 0, 0, 2) };
        var buttons = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 6, 0, 0) };
        buttons.Children.Add(ok);
        buttons.Children.Add(cancel);
        var root = new DockPanel { Margin = new Thickness(10) };
        DockPanel.SetDock(label, Dock.Top);
        DockPanel.SetDock(_search, Dock.Top);
        DockPanel.SetDock(buttons, Dock.Bottom);
        root.Children.Add(label);
        root.Children.Add(_search);
        root.Children.Add(buttons);
        root.Children.Add(_list);
        Content = root;
        Filter();
        Loaded += (_, _) => _search.Focus();
    }

    private void Filter()
    {
        var q = _search.Text.Trim();
        _list.ItemsSource = q.Length == 0 ? _all : _all.Where(i => i.Text.Contains(q, StringComparison.OrdinalIgnoreCase)).ToList();
    }

    public static T? Pick<T>(Window? owner, IEnumerable<T> items, Func<T, string> text, string title, string okText = "고르기") where T : class
    {
        var win = new ListPickerWindow(items.Select(i => new Item(i, text(i))), title, okText) { Owner = owner ?? Application.Current.MainWindow };
        return win.ShowDialog() == true && win._list.SelectedItem is Item item ? (T)item.Value : null;
    }
}
