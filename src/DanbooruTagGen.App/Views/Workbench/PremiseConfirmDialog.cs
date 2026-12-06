using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using DanbooruTagGen.Core.Workbench.Reading;

namespace DanbooruTagGen.App.Views.Workbench;

/// <summary>사용자가 고른 것. <see cref="Premise"/>가 null이면 전제는 넣지 않는다.</summary>
public sealed record PremiseChoice(PremiseCandidate? Premise, bool DisableStoryCards);

/// <summary>문장 분석 확인 창. 모델이 뽑은 전제는 돌릴 때마다 흔들려서(실험) 사람이 고르고 고친다:
/// 위에 한국어 줄거리, 전제 후보(영어 + 한국어 뜻), 고른 영어를 고치는 칸, 이야기 쪽 카드 끄기, 넣을 장면 문장 수.
/// [넣기] / [전제 빼고 넣기] / [취소](null — 아무것도 넣지 않는다).</summary>
public sealed class PremiseConfirmDialog : Window
{
    private const int MaxListedCards = 15;

    private readonly TextBox _edit;
    private readonly CheckBox _disable;
    private PremiseCandidate? _selected;
    private PremiseChoice? _choice;

    private PremiseConfirmDialog(string storyKo, IReadOnlyList<PremiseCandidate> candidates, IReadOnlyList<string> storyCardNames, int lineCount)
    {
        Title = "문장 분석 — 전제 고르기";
        Width = 660;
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

        panel.Children.Add(Header("전제 후보 — 모든 장면에 깔릴 한 문장(가중치 1.3)"));
        if (candidates.Count == 0)
            panel.Children.Add(Muted("후보를 만들지 못했습니다. 아래 칸에 직접 쓰거나 [전제 빼고 넣기]를 누르세요."));
        _edit = new TextBox { TextWrapping = TextWrapping.Wrap, AcceptsReturn = false, MinHeight = 54, Margin = new Thickness(0, 6, 0, 0) };
        for (int i = 0; i < candidates.Count; i++)
        {
            var candidate = candidates[i];
            var body = new StackPanel();
            body.Children.Add(new TextBlock { Text = candidate.En, TextWrapping = TextWrapping.Wrap });
            if (candidate.Ko.Length > 0) body.Children.Add(Muted(candidate.Ko));
            var radio = new RadioButton { Content = body, GroupName = "premise", Margin = new Thickness(0, 4, 0, 0) };
            radio.Checked += (_, _) => { _selected = candidate; _edit.Text = candidate.En; };
            panel.Children.Add(radio);
            if (i == 0) radio.IsChecked = true;
        }
        panel.Children.Add(Muted("고른 전제(영어 — 고쳐도 됩니다. 한국어는 보기용입니다)"));
        panel.Children.Add(_edit);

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
        row.Children.Add(MakeButton("넣기", isDefault: true, () => Finish(withPremise: true)));
        row.Children.Add(MakeButton("전제 빼고 넣기", isDefault: false, () => Finish(withPremise: false)));
        var cancel = MakeButton("취소", isDefault: false, Close);
        cancel.IsCancel = true;
        row.Children.Add(cancel);
        panel.Children.Add(row);
        Content = panel;
    }

    /// <summary>고른 것, 취소면 null.</summary>
    public static PremiseChoice? Ask(Window? owner, string storyKo, IReadOnlyList<PremiseCandidate> candidates, IReadOnlyList<string> storyCardNames, int lineCount)
    {
        var dialog = new PremiseConfirmDialog(storyKo, candidates, storyCardNames, lineCount) { Owner = owner ?? Application.Current.MainWindow };
        dialog.ShowDialog();
        return dialog._choice;
    }

    private void Finish(bool withPremise)
    {
        PremiseCandidate? premise = null;
        if (withPremise)
        {
            // 가중치 문법을 깨는 글자만 뺀다. 사용자가 직접 쓴 문장이라 낱말은 거르지 않는다.
            var en = SentenceGuard.Clean(_edit.Text);
            if (en.Length > 0) premise = new PremiseCandidate(en, _selected is { } s && s.En == en ? s.Ko : "");
        }
        _choice = new PremiseChoice(premise, _disable.Visibility == Visibility.Visible && _disable.IsChecked == true);
        Close();
    }

    private static TextBlock Header(string text) => new() { Text = text, FontWeight = FontWeights.SemiBold, Margin = new Thickness(0, 10, 0, 4) };

    private static TextBlock Muted(string text) => new() { Text = text, TextWrapping = TextWrapping.Wrap, Foreground = Brushes.Gray, Margin = new Thickness(0, 2, 0, 0) };

    private static Button MakeButton(string text, bool isDefault, Action click)
    {
        var b = new Button { Content = text, Padding = new Thickness(12, 3, 12, 3), Margin = new Thickness(6, 0, 0, 0), IsDefault = isDefault };
        b.Click += (_, _) => click();
        return b;
    }
}
