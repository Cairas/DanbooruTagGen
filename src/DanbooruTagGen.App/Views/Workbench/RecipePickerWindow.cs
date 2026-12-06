using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using DanbooruTagGen.Core.Models;

namespace DanbooruTagGen.App.Views.Workbench;

/// <summary>작업대 [열기…]: 이름(부분 일치)으로 레시피 하나를 고른다. 레시피가 수백 개라 검색칸이 먼저다.</summary>
public sealed class RecipePickerWindow : Window
{
    private readonly IReadOnlyList<Item> _all;
    private readonly TextBox _search = new() { Margin = new Thickness(0, 0, 0, 6) };
    private readonly ListBox _list = new() { DisplayMemberPath = nameof(Item.Text) };

    private sealed record Item(Recipe Recipe, string Text);

    private RecipePickerWindow(IEnumerable<Recipe> recipes, string title)
    {
        Title = title;
        Width = 520;
        Height = 560;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        _all = recipes.Select(r => new Item(r, string.IsNullOrWhiteSpace(r.Category) ? r.Name : $"{r.Name}  ·  {r.Category}")).ToList();

        var ok = new Button { Content = "열기", IsDefault = true, Padding = new Thickness(14, 2, 14, 2), Margin = new Thickness(0, 0, 6, 0) };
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

        var buttons = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 6, 0, 0) };
        buttons.Children.Add(ok);
        buttons.Children.Add(cancel);
        var root = new DockPanel { Margin = new Thickness(10) };
        DockPanel.SetDock(_search, Dock.Top);
        DockPanel.SetDock(buttons, Dock.Bottom);
        root.Children.Add(new TextBlock { Text = "이름으로 찾기", Margin = new Thickness(0, 0, 0, 2) });
        DockPanel.SetDock(root.Children[0], Dock.Top);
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

    public static Recipe? Pick(Window? owner, IEnumerable<Recipe> recipes, string title = "레시피 열기")
    {
        var win = new RecipePickerWindow(recipes, title) { Owner = owner ?? Application.Current.MainWindow };
        return win.ShowDialog() == true && win._list.SelectedItem is Item item ? item.Recipe : null;
    }
}
