using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using DanbooruTagGen.Core.Workbench.Reading;
using DanbooruTagGen.Core.Workbench.Writing;

namespace DanbooruTagGen.App.Views.Workbench;

/// <summary>[그림 문장 세기…](설계 2026-12-23): 그림에서 나온 장면 문장만 모든 묶음에서 한 값으로. 몇 개가 지금 어떤 세기인지 보이고
/// 새 세기를 고른다. 태그 · 전제 · 직접 쓴 문장은 바꾸지 않는다. 닫거나 취소면 null.</summary>
public sealed class PictureStrengthDialog : Window
{
    private readonly ComboBox _weight = new() { MinWidth = 70, ItemStringFormat = "0.##", VerticalContentAlignment = VerticalAlignment.Center };
    private double? _result;

    internal PictureStrengthDialog(IReadOnlyList<double> weights)
    {
        Title = "그림 문장 세기 한 번에";
        Width = 460;
        SizeToContent = SizeToContent.Height;
        ResizeMode = ResizeMode.NoResize;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;

        var groups = weights.GroupBy(w => Math.Round(w, 2)).OrderByDescending(g => g.Count()).ThenByDescending(g => g.Key).ToList();
        var panel = new StackPanel { Margin = new Thickness(14) };
        panel.Children.Add(new TextBlock { Text = $"그림에서 나온 장면 문장 {weights.Count}개", FontWeight = FontWeights.SemiBold });
        panel.Children.Add(new TextBlock
        {
            Text = "지금 세기: " + string.Join(" · ", groups.Select(g => $"{SentenceStrength.Format(g.Key)} {g.Count()}개")),
            TextWrapping = TextWrapping.Wrap,
            Margin = new Thickness(0, 4, 0, 0),
        });
        panel.Children.Add(new TextBlock
        {
            Text = "문장 분석으로 넣은 문장만 바꿉니다. 태그 · 전제 · 직접 쓴 문장은 그대로이고, 꺼진 카드의 문장도 같이 바꿉니다. "
                 + "고른 세기는 다음에 넣는 장면 문장에도 씁니다. Ctrl+Z로 한 번에 되돌립니다.",
            Foreground = Brushes.Gray,
            TextWrapping = TextWrapping.Wrap,
            Margin = new Thickness(0, 6, 0, 0),
        });

        var choices = Enumerable.Range(5, 16).Select(i => i / 10.0).ToList();   // 0.5~2.0을 0.1씩. 지금 가장 많은 값이 그 사이 값(예: 1.25)이면 그것도
        double start = groups.Count > 0 ? groups[0].Key : SentenceAssembler.SceneWeight;
        if (!choices.Contains(start)) choices.Add(start);
        foreach (var w in choices.Order()) _weight.Items.Add(w);
        _weight.SelectedItem = start;

        var row = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 12, 0, 0) };
        row.Children.Add(new TextBlock { Text = "새 세기", VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 6, 0) });
        row.Children.Add(_weight);
        var change = new Button { Content = "바꾸기", Padding = new Thickness(12, 3, 12, 3), Margin = new Thickness(18, 0, 0, 0), IsDefault = true };
        change.Click += (_, _) =>
        {
            _result = _weight.SelectedItem is double w ? w : null;
            Close();
        };
        var cancel = new Button { Content = "취소", Padding = new Thickness(12, 3, 12, 3), Margin = new Thickness(6, 0, 0, 0), IsCancel = true };
        row.Children.Add(change);
        row.Children.Add(cancel);
        panel.Children.Add(row);
        Content = panel;
    }

    /// <summary>[바꾸기]로 고른 세기. 닫거나 취소면 null.</summary>
    internal double? Result => _result;

    public static double? Ask(Window? owner, IReadOnlyList<double> weights)
    {
        var dialog = new PictureStrengthDialog(weights) { Owner = owner ?? Application.Current.MainWindow };
        dialog.ShowDialog();
        return dialog._result;
    }
}
