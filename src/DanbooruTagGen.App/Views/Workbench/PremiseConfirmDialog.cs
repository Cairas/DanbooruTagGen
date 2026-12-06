using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using DanbooruTagGen.Core.Workbench.Reading;

namespace DanbooruTagGen.App.Views.Workbench;

/// <summary>사용자가 고른 것. <see cref="Premises"/>가 비어 있으면 전제는 넣지 않는다.</summary>
public sealed record PremiseChoice(IReadOnlyList<PremiseCandidate> Premises, bool DisableStoryCards);

/// <summary>문장 분석 확인 창. 모델이 뽑은 전제는 돌릴 때마다 흔들려서(실험) 사람이 고르고 고친다:
/// 위에 한국어 줄거리, 전제 후보마다 체크칸 + 고칠 수 있는 영어 + 한국어 뜻, 이야기 쪽 카드 끄기, 넣을 장면 문장 수.
/// 여럿을 체크하면 줄마다 그중 하나가 나온다. [넣기] / [전제 빼고 넣기] / [취소](null — 아무것도 넣지 않는다).</summary>
public sealed class PremiseConfirmDialog : Window
{
    private const int MaxListedCards = 15;

    private readonly List<(CheckBox Use, TextBox Edit, PremiseCandidate Original)> _rows = new();
    private readonly CheckBox _disable;
    private PremiseChoice? _choice;

    private PremiseConfirmDialog(string storyKo, IReadOnlyList<PremiseCandidate> candidates, IReadOnlyList<string> storyCardNames, int lineCount)
    {
        Title = "문장 분석 — 전제 고르기";
        Width = 680;
        SizeToContent = SizeToContent.Height;
        ResizeMode = ResizeMode.NoResize;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;

        var panel = new StackPanel { Margin = new Thickness(14) };
        panel.Children.Add(Header("줄거리"));
        panel.Children.Add(new ScrollViewer
        {
            MaxHeight = 160,
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
            Content = new TextBlock { Text = storyKo.Length > 0 ? storyKo : "(줄거리를 정리하지 못했습니다)", TextWrapping = TextWrapping.Wrap },
        });

        panel.Children.Add(Header("전제 — 체크한 것 중 줄마다 하나가 들어갑니다(가중치 1.3). 영어는 고쳐도 되고, 한국어는 보기용입니다"));
        if (candidates.Count == 0)
            panel.Children.Add(Muted("후보를 만들지 못했습니다. 아래 칸에 직접 쓰거나 [전제 빼고 넣기]를 누르세요."));
        foreach (var candidate in candidates.Count > 0 ? candidates : new[] { new PremiseCandidate("", "") })
            panel.Children.Add(Row(candidate));

        _disable = new CheckBox
        {
            Content = $"이야기 쪽으로 보이는 카드 {storyCardNames.Count}장 끄기(비중 0, 다시 켤 수 있음)",
            IsChecked = true,
            Margin = new Thickness(0, 12, 0, 0),
            Visibility = storyCardNames.Count > 0 ? Visibility.Visible : Visibility.Collapsed,
        };
        panel.Children.Add(_disable);
        if (storyCardNames.Count > 0)
        {
            var names = string.Join(", ", storyCardNames.Take(MaxListedCards))
                        + (storyCardNames.Count > MaxListedCards ? $" 외 {storyCardNames.Count - MaxListedCards}장" : "");
            panel.Children.Add(Muted(names));
        }
        panel.Children.Add(new TextBlock { Text = $"장면 문장 {lineCount}장을 각 카드 맨 앞에 넣습니다(가중치 1.7).", Margin = new Thickness(0, 10, 0, 0) });

        var row = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 14, 0, 0) };
        row.Children.Add(MakeButton("넣기", isDefault: true, () => Finish(withPremises: true)));
        row.Children.Add(MakeButton("전제 빼고 넣기", isDefault: false, () => Finish(withPremises: false)));
        var cancel = MakeButton("취소", isDefault: false, Close);
        cancel.IsCancel = true;
        row.Children.Add(cancel);
        panel.Children.Add(row);
        Content = panel;
    }

    /// <summary>후보 한 줄: [체크] 고칠 수 있는 영어, 그 아래 한국어 뜻.</summary>
    private UIElement Row(PremiseCandidate candidate)
    {
        var use = new CheckBox { IsChecked = true, VerticalAlignment = VerticalAlignment.Top, Margin = new Thickness(0, 4, 6, 0) };
        var edit = new TextBox { Text = candidate.En, TextWrapping = TextWrapping.Wrap, MinHeight = 38 };
        _rows.Add((use, edit, candidate));
        var body = new StackPanel();
        body.Children.Add(edit);
        if (candidate.Ko.Length > 0) body.Children.Add(Muted(candidate.Ko));
        var grid = new Grid { Margin = new Thickness(0, 6, 0, 0) };
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        grid.ColumnDefinitions.Add(new ColumnDefinition());
        Grid.SetColumn(body, 1);
        grid.Children.Add(use);
        grid.Children.Add(body);
        return grid;
    }

    /// <summary>고른 것, 취소면 null.</summary>
    public static PremiseChoice? Ask(Window? owner, string storyKo, IReadOnlyList<PremiseCandidate> candidates, IReadOnlyList<string> storyCardNames, int lineCount)
    {
        var dialog = new PremiseConfirmDialog(storyKo, candidates, storyCardNames, lineCount) { Owner = owner ?? Application.Current.MainWindow };
        dialog.ShowDialog();
        return dialog._choice;
    }

    private void Finish(bool withPremises)
    {
        var premises = new List<PremiseCandidate>();
        if (withPremises)
            foreach (var (use, edit, original) in _rows.Where(r => r.Use.IsChecked == true))
            {
                // 가중치 문법을 깨는 글자만 뺀다. 사용자가 고르고 고친 문장이라 낱말은 거르지 않는다.
                var en = SentenceGuard.Clean(edit.Text);
                if (en.Length > 0) premises.Add(new PremiseCandidate(en, en == original.En ? original.Ko : ""));
            }
        _choice = new PremiseChoice(premises, _disable.Visibility == Visibility.Visible && _disable.IsChecked == true);
        Close();
    }

    private static TextBlock Header(string text) => new() { Text = text, FontWeight = FontWeights.SemiBold, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 10, 0, 4) };

    private static TextBlock Muted(string text) => new() { Text = text, TextWrapping = TextWrapping.Wrap, Foreground = Brushes.Gray, Margin = new Thickness(0, 2, 0, 0) };

    private static Button MakeButton(string text, bool isDefault, Action click)
    {
        var b = new Button { Content = text, Padding = new Thickness(12, 3, 12, 3), Margin = new Thickness(6, 0, 0, 0), IsDefault = isDefault };
        b.Click += (_, _) => click();
        return b;
    }
}
