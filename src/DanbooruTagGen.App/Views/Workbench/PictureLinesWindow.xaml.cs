using System.ComponentModel;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Input;
using System.Windows.Media;
using CommunityToolkit.Mvvm.ComponentModel;
using DanbooruTagGen.App.Services;
using DanbooruTagGen.Core.Workbench.Reading;

namespace DanbooruTagGen.App.Views.Workbench;

/// <summary>확인 창의 한 줄: 그림 하나와 그 문장. 썸네일은 화면에 보일 때 읽는다.</summary>
public sealed partial class PictureLineRow(string imageId, string name, SceneLine line, IReadOnlyList<string> doubts, Func<string, ImageSource?> thumbnail) : ObservableObject
{
    private readonly string _madeEn = line.En, _madeKo = line.Ko;

    public string ImageId { get; } = imageId;
    public string Name { get; } = name;
    public bool HasDoubts { get; } = doubts.Count > 0;
    public string DoubtText { get; } = doubts.Count > 0 ? "  ⚠ " + string.Join(" · ", doubts) : "";
    public ImageSource? Thumbnail => thumbnail(ImageId);

    [ObservableProperty] private bool _use = true;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(Ko))]
    private string _en = line.En;

    /// <summary>영어를 고치면 한국어 뜻은 더는 맞지 않는다.</summary>
    public string Ko => En == _madeEn ? (_madeKo.Length > 0 ? _madeKo : En.Length > 0 ? "(한국어 뜻 없음)" : "") : "(고친 문장 — 한국어 뜻은 처음 것과 다를 수 있어 뺐습니다)";

    public bool IsChanged => !Use || En != _madeEn;
    public bool WillInsert => Use && SentenceGuard.Clean(En).Length > 0;

    public SceneLine Result => new(true, SentenceGuard.Clean(En), En == _madeEn ? _madeKo : "");
}

/// <summary>고른 것: 넣을 문장(이미지 Id → 문장), 카드를 끌 그림, 꺼진 카드를 다시 켤지.</summary>
public sealed record PictureLinesChoice(IReadOnlyDictionary<string, SceneLine> Lines, IReadOnlySet<string> TurnOff, IReadOnlySet<string> LeftOut, bool TurnOnStoryCards);

/// <summary>서로 다른 그림의 문장 확인 창. 수백 장이라도 하나씩 고르지 않게: 처음부터 모두 넣기로 되어 있고, 앱이 고른
/// "확인할 것"(<see cref="PictureLineCheck"/>)만 먼저 보인다. 볼 것이 없으면 그대로 [넣기].</summary>
public partial class PictureLinesWindow : Window
{
    private readonly IReadOnlyList<PictureLineRow> _rows;
    private readonly Func<string, (string? Path, bool FromThumbnail)> _file;
    private readonly ListCollectionView _view;
    private bool _batch;
    private PictureLinesChoice? _choice;

    internal PictureLinesWindow(IReadOnlyList<PictureLineRow> rows, int storyCardsOff, int oldPremises, Func<string, (string? Path, bool FromThumbnail)> file)
    {
        InitializeComponent();
        _rows = rows;
        _file = file;
        _view = new ListCollectionView(rows.ToList());
        Rows.ItemsSource = _view;

        int doubts = rows.Count(r => r.HasDoubts);
        Summary.Text = $"그림 {rows.Count}장의 문장입니다. 처음부터 모두 넣기로 되어 있으니 뺄 것만 체크를 끄면 됩니다. " +
                       (doubts > 0 ? $"확인해 볼 만한 {doubts}장만 먼저 보입니다." : "따로 확인할 것은 없습니다.");
        ShowDoubts.Content = $"확인할 것 {doubts}";
        ShowDoubts.IsEnabled = doubts > 0;
        ShowAll.Content = $"전체 {rows.Count}";
        TurnOn.Content = $"지난 분석에서 이야기 쪽으로 꺼진 것으로 보이는 카드 {storyCardsOff}장 다시 켜기";
        TurnOn.Visibility = storyCardsOff > 0 ? Visibility.Visible : Visibility.Collapsed;
        PremiseNote.Text = $"지난번에 자동으로 넣은 전제 {oldPremises}개는 뺍니다(직접 고치거나 넣은 전제는 남깁니다).";
        PremiseNote.Visibility = oldPremises > 0 ? Visibility.Visible : Visibility.Collapsed;

        foreach (var row in rows) row.PropertyChanged += OnRowChanged;
        (doubts > 0 ? ShowDoubts : ShowAll).IsChecked = true;
        foreach (var r in new[] { ShowDoubts, ShowAll, ShowOut }) r.Checked += (_, _) => Filter();
        Search.TextChanged += (_, _) => Filter();
        AllIn.Click += (_, _) => SetUse(Visible(), true);
        AllOut.Click += (_, _) => SetUse(Visible(), false);
        Browse.Click += (_, _) => Preview(Rows.SelectedItem as PictureLineRow);
        Insert.Click += (_, _) => Finish();
        Rows.PreviewKeyDown += OnRowsKey;
        Closing += OnClosing;
        Filter();
        UpdateCounts();
    }

    /// <summary>고른 것, 취소면 null.</summary>
    internal static PictureLinesChoice? Ask(Window? owner, IReadOnlyList<PictureLineRow> rows, int storyCardsOff, int oldPremises, Func<string, (string? Path, bool FromThumbnail)> file)
    {
        var window = new PictureLinesWindow(rows, storyCardsOff, oldPremises, file) { Owner = owner ?? Application.Current.MainWindow };
        window.ShowDialog();
        return window._choice;
    }

    private List<PictureLineRow> Visible() => _view.Cast<PictureLineRow>().ToList();

    /// <summary>보기와 찾기를 바꿀 때만 다시 거른다 — 체크를 끄는 순간 그 줄이 사라지면 잘못 누른 것을 되돌릴 수 없다.</summary>
    private void Filter()
    {
        var terms = new SearchTerms(Search.Text);
        bool doubts = ShowDoubts.IsChecked == true, left = ShowOut.IsChecked == true;
        var shown = _rows.Where(r => (!doubts || r.HasDoubts) && (!left || !r.Use)
                                     && (terms.IsEmpty || terms.Matches(SearchTerms.Normalize($"{r.Name} {r.Ko} {r.En}")))).ToHashSet();
        _view.Filter = o => shown.Contains((PictureLineRow)o);
        Empty.Visibility = shown.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
        Browse.IsEnabled = AllIn.IsEnabled = AllOut.IsEnabled = shown.Count > 0;
    }

    private void OnRowChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (!_batch) UpdateCounts();
    }

    private void UpdateCounts()
    {
        int insert = _rows.Count(r => r.WillInsert);
        Insert.Content = $"{insert}장 넣기";
        Insert.IsEnabled = insert > 0;
        ShowOut.Content = $"뺀 것 {_rows.Count(r => !r.Use)}";
    }

    private void SetUse(IReadOnlyList<PictureLineRow> rows, bool use)
    {
        _batch = true;
        foreach (var row in rows) row.Use = use;
        _batch = false;
        UpdateCounts();
    }

    private void OnRowsKey(object sender, KeyEventArgs e)
    {
        if (e.Key != Key.Space || e.OriginalSource is TextBox) return;   // 문장을 고치는 중에는 그냥 빈칸
        var selected = Rows.SelectedItems.Cast<PictureLineRow>().ToList();
        if (selected.Count == 0) return;
        SetUse(selected, !selected.All(r => r.Use));
        e.Handled = true;
    }

    private void OnThumbClick(object sender, MouseButtonEventArgs e)
    {
        if ((sender as FrameworkElement)?.DataContext is PictureLineRow row) Preview(row);
    }

    /// <summary>지금 보이는 것만 크게 보며 넘긴다: ←/→, 스페이스로 넣기/빼기.</summary>
    private void Preview(PictureLineRow? start)
    {
        var rows = Visible();
        if (rows.Count == 0) return;
        ImagePreviewWindow.Browse(this, rows.Count, start is null ? 0 : Math.Max(0, rows.IndexOf(start)),
            i =>
            {
                var (path, small) = _file(rows[i].ImageId);
                return new CardPreview(rows[i].Name + rows[i].DoubtText, path, small, rows[i].Use, $"{rows[i].Ko}\n{rows[i].En}");
            },
            (i, on) => rows[i].Use = on,
            onText: "이 그림 넣기 (스페이스)", textLabel: "");
    }

    private void Finish()
    {
        var leftOut = _rows.Where(r => !r.Use).Select(r => r.ImageId).ToHashSet(StringComparer.Ordinal);
        _choice = new PictureLinesChoice(
            _rows.Where(r => r.WillInsert).ToDictionary(r => r.ImageId, r => r.Result, StringComparer.Ordinal),
            OffWhenOut.IsChecked == true ? leftOut : new HashSet<string>(),
            leftOut,
            TurnOn.Visibility == Visibility.Visible && TurnOn.IsChecked == true);
        Close();
    }

    /// <summary>고르거나 고친 뒤 실수로 닫으면 되돌릴 수 없다 — 그때만 한 번 묻는다.</summary>
    private void OnClosing(object? sender, CancelEventArgs e)
    {
        if (_choice is not null || !_rows.Any(r => r.IsChanged)) return;
        e.Cancel = ChoiceDialog.Ask(this, "문장 분석", "고르거나 고친 것이 사라집니다. 넣지 않고 닫을까요?", cancelIndex: 1, "넣지 않고 닫기", "돌아가기") != 0;
    }
}
