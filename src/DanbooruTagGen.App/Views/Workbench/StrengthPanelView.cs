using System.Windows;
using System.Windows.Controls;
using DanbooruTagGen.App.ViewModels.Workbench;

namespace DanbooruTagGen.App.Views.Workbench;

/// <summary>장면 묶음 · 고정의 [세기 한 번에] 칸: 조절 줄 + 고를 목록. 고르지 않으면 전체에 적용된다(<see cref="StrengthBar"/>).</summary>
public sealed class StrengthPanelView : UserControl
{
    private readonly StrengthBar _bar = new();
    private readonly CheckBox _tags = new()
    {
        Content = "태그도 같이", VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 0, 4),
        ToolTip = "끄면 문장의 세기만 바꿉니다. 켜면 태그 하나하나에도 (태그:세기)를 붙입니다.",
    };
    private readonly ListBox _list = new()
    {
        SelectionMode = SelectionMode.Extended, MaxHeight = 190, Margin = new Thickness(0, 4, 0, 0),
    };
    private bool _restoring;

    public StrengthPanelView()
    {
        var text = new FrameworkElementFactory(typeof(TextBlock));
        text.SetBinding(TextBlock.TextProperty, new System.Windows.Data.Binding(nameof(StrengthRow.Text)) { Mode = System.Windows.Data.BindingMode.OneWay });
        text.SetBinding(ToolTipProperty, new System.Windows.Data.Binding(nameof(StrengthRow.Tip)) { Mode = System.Windows.Data.BindingMode.OneWay });
        text.SetValue(TextBlock.TextTrimmingProperty, TextTrimming.CharacterEllipsis);
        _list.ItemTemplate = new DataTemplate { VisualTree = text };
        ScrollViewer.SetHorizontalScrollBarVisibility(_list, ScrollBarVisibility.Disabled);
        var panel = new StackPanel { Margin = new Thickness(0, 0, 0, 8) };
        panel.Children.Add(_tags);
        panel.Children.Add(_bar);
        panel.Children.Add(_list);
        Content = panel;
        Visibility = Visibility.Collapsed;   // 열었을 때만(DataContext가 있을 때만) 보인다

        _bar.Attach(_list, (picked, change, value) => Panel?.Change(picked, change, value));
        _list.SelectionChanged += (_, _) => { if (!_restoring) Panel?.RememberPicked(StrengthBar.PickedIndices(_list)); };
        _tags.Click += (_, _) => { if (Panel is { } p) p.WithTags = _tags.IsChecked == true; };
        // 편집마다 보드를 새로 만든다 — 고른 카드가 풀리면 [+0.1]을 이어 누를 수 없다
        DataContextChanged += (_, _) => Fill();
    }

    private StrengthPanelViewModel? Panel => DataContext as StrengthPanelViewModel;

    private void Fill()
    {
        _restoring = true;
        try
        {
            Visibility = Panel is null ? Visibility.Collapsed : Visibility.Visible;
            _list.ItemsSource = Panel?.Rows;
            if (Panel is not { } panel) return;
            _bar.Unit = panel.Unit;
            _tags.IsChecked = panel.WithTags;
            StrengthBar.Pick(_list, panel.PickedIndices);
        }
        finally { _restoring = false; }
    }
}
