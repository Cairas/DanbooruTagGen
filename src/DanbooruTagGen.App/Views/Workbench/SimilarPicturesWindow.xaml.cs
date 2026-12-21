using System.ComponentModel;
using System.Windows;
using System.Windows.Data;
using System.Windows.Input;
using System.Windows.Media;
using CommunityToolkit.Mvvm.ComponentModel;
using DanbooruTagGen.Core.Workbench;

namespace DanbooruTagGen.App.Views.Workbench;

/// <summary>묶음 속 그림 한 장. 썸네일은 화면에 보일 때 읽는다.</summary>
public sealed partial class SimilarTile(SimilarPicture picture, string name, bool isFirst, Func<string, ImageSource?> thumbnail) : ObservableObject
{
    public string ImageId => picture.ImageId;
    public string Name { get; } = name;
    public string Note => isFirst ? "첫 그림" : picture.Same ? "크기·화질만 다름" : "조금 다름";
    public ImageSource? Thumbnail => thumbnail(ImageId);

    /// <summary>처음에는 크기 · 화질만 다른 것만 빼기로 둔다. 조금 다른 것은 일부러 넣은 차이(표정 · 손)일 수 있다.</summary>
    public bool KeepAtFirst => !picture.Same;

    [ObservableProperty] private bool _keep = !picture.Same;
}

public sealed class SimilarGroupRow
{
    public SimilarGroupRow(SimilarGroup group, Func<string, string> nameOf, Func<string, ImageSource?> thumbnail)
    {
        Tiles = group.Pictures.Select((p, i) => new SimilarTile(p, nameOf(p.ImageId), i == 0, thumbnail)).ToList();
        AllSame = group.AllSame;
        int near = group.Pictures.Skip(1).Count(p => !p.Same), same = group.Pictures.Count - 1 - near;
        Title = $"{Tiles.Count}장 — " + (near == 0 ? "크기·화질만 다름" : same == 0 ? "조금 다름" : $"조금 다른 것 {near}장, 크기·화질만 다른 것 {same}장");
    }

    public IReadOnlyList<SimilarTile> Tiles { get; }
    public bool AllSame { get; }
    public string Title { get; }

    public void KeepFirst()
    {
        for (int i = 0; i < Tiles.Count; i++) Tiles[i].Keep = i == 0;
    }
}

/// <summary>고른 것: 뺄 그림(이미지 Id)과, 묶음마다 함께 남긴 그림.</summary>
public sealed record SimilarChoice(IReadOnlySet<string> Remove, IReadOnlyList<IReadOnlyList<string>> Kept);

/// <summary>거의 같은 그림을 묶음마다 견줘 보고 남길 것을 고르는 창.</summary>
public partial class SimilarPicturesWindow : Window
{
    private readonly IReadOnlyList<SimilarGroupRow> _rows;
    private readonly Func<string, (string? Path, bool FromThumbnail)> _file;
    private readonly ListCollectionView _view;
    private bool _batch;

    internal SimilarPicturesWindow(IReadOnlyList<SimilarGroupRow> rows, Func<string, (string? Path, bool FromThumbnail)> file)
    {
        InitializeComponent();
        _rows = rows;
        _file = file;
        _view = new ListCollectionView(rows.ToList());
        Groups.ItemsSource = _view;

        int same = rows.Count(r => r.AllSame);
        Summary.Text = $"거의 같은 그림 {rows.Count}묶음입니다. 남길 것만 체크해 두면 나머지는 뺍니다. " +
                       "크기나 화질만 다른 것은 한 장만, 조금 다른 것은 모두 남기기로 되어 있습니다.";
        ShowAll.Content = $"전체 {rows.Count}";
        ShowSame.Content = $"크기·화질만 다른 묶음 {same}";
        ShowNear.Content = $"조금 다른 묶음 {rows.Count - same}";
        ShowSame.IsEnabled = same > 0;
        ShowNear.IsEnabled = same < rows.Count;
        ShowAll.IsChecked = true;
        foreach (var r in new[] { ShowAll, ShowSame, ShowNear }) r.Checked += (_, _) => Filter();
        KeepOne.Click += (_, _) => Batch(() => { foreach (var row in Visible()) row.KeepFirst(); });
        KeepAll.Click += (_, _) => Batch(() => { foreach (var tile in Visible().SelectMany(r => r.Tiles)) tile.Keep = true; });
        Finish.Click += (_, _) => { Choice = Read(); Close(); };
        foreach (var tile in rows.SelectMany(r => r.Tiles)) tile.PropertyChanged += (_, _) => { if (!_batch) UpdateCounts(); };
        Closing += OnClosing;
        UpdateCounts();
    }

    /// <summary>고른 것. 취소면 null.</summary>
    internal SimilarChoice? Choice { get; private set; }

    private List<SimilarGroupRow> Visible() => _view.Cast<SimilarGroupRow>().ToList();

    private void Filter()
    {
        bool? same = ShowSame.IsChecked == true ? true : ShowNear.IsChecked == true ? false : null;
        _view.Filter = same is { } wanted ? o => ((SimilarGroupRow)o).AllSame == wanted : null;
    }

    private void Batch(Action change)
    {
        _batch = true;
        change();
        _batch = false;
        UpdateCounts();
    }

    private void UpdateCounts()
    {
        int remove = _rows.Sum(r => r.Tiles.Count(t => !t.Keep));
        Finish.Content = remove > 0 ? $"{remove}장 빼기" : "모두 남기기";
    }

    private SimilarChoice Read() => new(
        _rows.SelectMany(r => r.Tiles).Where(t => !t.Keep).Select(t => t.ImageId).ToHashSet(StringComparer.Ordinal),
        _rows.Select(r => (IReadOnlyList<string>)r.Tiles.Where(t => t.Keep).Select(t => t.ImageId).ToList()).Where(kept => kept.Count > 1).ToList());

    private void OnKeepFirst(object sender, RoutedEventArgs e)
    {
        if ((sender as FrameworkElement)?.DataContext is SimilarGroupRow row) Batch(row.KeepFirst);
    }

    /// <summary>지금 보이는 그림을 크게 보며 넘긴다: ←/→, 스페이스로 남기기/빼기.</summary>
    private void OnPictureClick(object sender, MouseButtonEventArgs e)
    {
        if ((sender as FrameworkElement)?.DataContext is not SimilarTile start) return;
        var tiles = Visible().SelectMany(r => r.Tiles.Select(t => (Tile: t, r.Title))).ToList();
        ImagePreviewWindow.Browse(this, tiles.Count, Math.Max(0, tiles.FindIndex(t => ReferenceEquals(t.Tile, start))),
            i =>
            {
                var (path, small) = _file(tiles[i].Tile.ImageId);
                return new CardPreview(tiles[i].Tile.Name, path, small, tiles[i].Tile.Keep, $"{tiles[i].Tile.Note}  (묶음: {tiles[i].Title})");
            },
            (i, on) => tiles[i].Tile.Keep = on,
            onText: "이 그림 남기기 (스페이스)", textLabel: "");
    }

    /// <summary>고른 뒤 실수로 닫으면 되돌릴 수 없다 — 그때만 한 번 묻는다.</summary>
    private void OnClosing(object? sender, CancelEventArgs e)
    {
        if (Choice is not null || _rows.All(r => r.Tiles.All(t => t.Keep == t.KeepAtFirst))) return;
        e.Cancel = ChoiceDialog.Ask(this, "비슷한 그림", "고른 것이 사라집니다. 아무것도 빼지 않고 닫을까요?", cancelIndex: 1, "빼지 않고 닫기", "돌아가기") != 0;
    }
}
