using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using DanbooruTagGen.Core.Tags;

namespace DanbooruTagGen.App.Views.Workbench;

/// <summary>작업대의 모든 "+ 태그" 입력칸. 영어면 앞글자 자동완성, 한국어면 뜻·별칭 검색으로 후보를 띄운다.
/// 입력은 바인딩 대신 TextChanged로 받는다 — 한글 IME 조합 중에도 후보가 바로 바뀌어야 해서(TagSearchView와 같은 이유).</summary>
public partial class TagAutocompleteBox : UserControl
{
    private const int SuggestionLimit = 8;
    private const int MeaningMaxLength = 40;

    public static readonly DependencyProperty TagDbProperty =
        DependencyProperty.Register(nameof(TagDb), typeof(TagDatabase), typeof(TagAutocompleteBox));

    public static readonly DependencyProperty PlaceholderProperty =
        DependencyProperty.Register(nameof(Placeholder), typeof(string), typeof(TagAutocompleteBox), new PropertyMetadata("+ 태그"));

    /// <summary>넣은 뒤 화면을 다시 만들어도 같은 칸에 커서를 돌려놓으려고 쓰는 이름(칸마다 달라야 한다).</summary>
    public static readonly DependencyProperty FocusKeyProperty =
        DependencyProperty.Register(nameof(FocusKey), typeof(string), typeof(TagAutocompleteBox));

    /// <summary>방금 태그를 넣은 칸. 작업대는 태그가 바뀐 줄을 다시 만들어 입력칸도 새로 생길 수 있다 — 새 칸이 이 이름이면 커서를 가져간다.</summary>
    internal static string? PendingFocusKey;

    public TagAutocompleteBox()
    {
        InitializeComponent();
        Loaded += (_, _) =>
        {
            if (FocusKey is { } key && key == PendingFocusKey)
            {
                PendingFocusKey = null;
                Dispatcher.BeginInvoke(() => Input.Focus());
            }
        };
    }

    public TagDatabase? TagDb
    {
        get => (TagDatabase?)GetValue(TagDbProperty);
        set => SetValue(TagDbProperty, value);
    }

    public string Placeholder
    {
        get => (string)GetValue(PlaceholderProperty);
        set => SetValue(PlaceholderProperty, value);
    }

    public string? FocusKey
    {
        get => (string?)GetValue(FocusKeyProperty);
        set => SetValue(FocusKeyProperty, value);
    }

    /// <summary>Enter로 확정한 태그들(쉼표로 나눈 순서). 원문 그대로 — 사전에 없는 자유 문구도 받는다.</summary>
    public event EventHandler<IReadOnlyList<string>>? Committed;

    private sealed record Suggestion(string Name, string Display, string Meaning, string CountText);

    private void Input_TextChanged(object sender, TextChangedEventArgs e)
    {
        Hint.Visibility = Input.Text.Length == 0 ? Visibility.Visible : Visibility.Collapsed;
        var query = LastPart(Input.Text).Trim();
        if (query.Length == 0 || TagDb is not { } db) { SuggestionPopup.IsOpen = false; return; }

        var tags = query.All(c => c < 128)
            ? db.Autocomplete(query.Replace(' ', '_'), SuggestionLimit)
            : db.SearchRanked(query, SuggestionLimit);
        List.ItemsSource = tags.Select(t => new Suggestion(t.Name, t.Name.Replace('_', ' '), Shorten(t.Description), t.PostCount.ToString("N0"))).ToList();
        List.SelectedIndex = -1;
        SuggestionPopup.IsOpen = tags.Count > 0 && Input.IsKeyboardFocused;
    }

    private void Input_PreviewKeyDown(object sender, KeyEventArgs e)
    {
        switch (e.Key)
        {
            case Key.Down when SuggestionPopup.IsOpen:
                List.SelectedIndex = Math.Min(List.SelectedIndex + 1, List.Items.Count - 1);
                List.ScrollIntoView(List.SelectedItem);
                e.Handled = true;
                break;
            case Key.Up when SuggestionPopup.IsOpen:
                List.SelectedIndex = Math.Max(List.SelectedIndex - 1, -1);
                if (List.SelectedItem != null) List.ScrollIntoView(List.SelectedItem);
                e.Handled = true;
                break;
            case Key.Enter:
                CommitInput();
                e.Handled = true;
                break;
            case Key.Escape when SuggestionPopup.IsOpen:
                SuggestionPopup.IsOpen = false;
                e.Handled = true;
                break;
        }
    }

    private void List_PreviewMouseLeftButtonUp(object sender, MouseButtonEventArgs e)
    {
        if (ItemsControl.ContainerFromElement(List, (DependencyObject)e.OriginalSource) is ListBoxItem item)
        {
            List.SelectedItem = item.DataContext;
            CommitInput();
            e.Handled = true;
        }
    }

    private void Input_LostKeyboardFocus(object sender, KeyboardFocusChangedEventArgs e) => SuggestionPopup.IsOpen = false;

    private void CommitInput()
    {
        var parts = SplitTopLevel(Input.Text);
        if (SuggestionPopup.IsOpen && List.SelectedItem is Suggestion s)
        {
            if (parts.Count == 0) parts.Add(s.Name);
            else parts[^1] = s.Name;
        }
        var raws = parts.Select(p => p.Trim()).Where(p => p.Length > 0).ToList();
        SuggestionPopup.IsOpen = false;
        if (raws.Count == 0) return;
        Input.Text = "";
        PendingFocusKey = FocusKey;
        Committed?.Invoke(this, raws);
        // 입력칸이 새로 생기지 않고 그대로 남았으면(장면 카드) 커서는 이미 여기 있다. 이름을 거두지 않으면 나중에 이 칸이 다시 만들어질 때(스크롤) 커서를 빼앗는다.
        Dispatcher.BeginInvoke(System.Windows.Threading.DispatcherPriority.Background, () =>
        {
            if (IsLoaded && PendingFocusKey == FocusKey) PendingFocusKey = null;
        });
    }

    private static string Shorten(string s) => s.Length <= MeaningMaxLength ? s : s[..MeaningMaxLength] + "…";

    private static string LastPart(string text) => SplitTopLevel(text) is { Count: > 0 } parts ? parts[^1] : "";

    /// <summary>괄호 밖 쉼표로 자른다 — "(문장, 쉼표:1.2)" 같은 가중치 문장은 한 덩어리로 둔다.</summary>
    private static List<string> SplitTopLevel(string text)
    {
        var parts = new List<string>();
        int depth = 0, start = 0;
        for (int i = 0; i < text.Length; i++)
        {
            switch (text[i])
            {
                case '(': depth++; break;
                case ')': depth = Math.Max(0, depth - 1); break;
                case ',' when depth == 0:
                    parts.Add(text[start..i]);
                    start = i + 1;
                    break;
            }
        }
        parts.Add(text[start..]);
        return parts;
    }
}
