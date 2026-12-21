using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace DanbooruTagGen.App.Views.Workbench;

/// <summary>크게 볼 카드 한 장. <see cref="Path"/>가 null이면 이미지 파일을 찾지 못한 것, <see cref="FromThumbnail"/>이면 원본 대신 작은 썸네일.</summary>
public sealed record CardPreview(string Title, string? Path, bool FromThumbnail, bool IsOn, string Tags);

/// <summary>장면 카드의 참고 이미지를 크게 본다. 카드가 작아 넣을지 말지 판단하기 어렵다는 말에서 나왔다:
/// ←/→로 같은 묶음의 다음 카드, 스페이스나 체크칸으로 그 자리에서 켜고 끈다, Esc로 닫는다.</summary>
public sealed class ImagePreviewWindow : Window
{
    private static readonly Brush ImageBackground = new SolidColorBrush(Color.FromRgb(0x26, 0x26, 0x26));

    private readonly int _count;
    private readonly Func<int, CardPreview> _get;
    private readonly Action<int, bool> _setOn;
    private readonly Image _image = new() { Stretch = Stretch.Uniform };
    private readonly TextBlock _note = new() { Foreground = Brushes.Gray, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(12, 0, 0, 0) };
    private readonly TextBlock _position = new() { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(8, 0, 8, 0), MinWidth = 56, TextAlignment = TextAlignment.Center };
    private readonly TextBlock _tags = new() { TextWrapping = TextWrapping.Wrap, Foreground = Brushes.DimGray, Margin = new Thickness(0, 6, 0, 0), MaxHeight = 60 };
    private readonly string _textLabel;
    private readonly CheckBox _on = new() { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(16, 0, 0, 0) };
    private int _index;
    private bool _loading;

    private ImagePreviewWindow(int count, int start, Func<int, CardPreview> get, Action<int, bool> setOn, string onText, string textLabel)
    {
        _count = count;
        _on.Content = onText;
        _textLabel = textLabel;
        _get = get;
        _setOn = setOn;
        _index = start;

        var area = SystemParameters.WorkArea;
        Width = Math.Round(area.Width * 0.6);
        Height = Math.Round(area.Height * 0.9);
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        ShowInTaskbar = false;

        var prev = MakeButton("◀ 이전", () => Go(-1));
        var next = MakeButton("다음 ▶", () => Go(+1));
        var close = MakeButton("닫기", Close);
        close.IsCancel = true;
        _on.Checked += (_, _) => Toggle(true);
        _on.Unchecked += (_, _) => Toggle(false);

        var bar = new DockPanel { LastChildFill = false };
        var left = new StackPanel { Orientation = Orientation.Horizontal };
        left.Children.Add(prev);
        left.Children.Add(_position);
        left.Children.Add(next);
        left.Children.Add(_on);
        left.Children.Add(_note);
        DockPanel.SetDock(close, Dock.Right);
        bar.Children.Add(close);
        bar.Children.Add(left);

        var bottom = new StackPanel { Margin = new Thickness(10, 8, 10, 10) };
        bottom.Children.Add(bar);
        bottom.Children.Add(_tags);

        var root = new DockPanel();
        DockPanel.SetDock(bottom, Dock.Bottom);
        root.Children.Add(bottom);
        root.Children.Add(new Border { Background = ImageBackground, Child = _image, Padding = new Thickness(4) });
        Content = root;

        PreviewKeyDown += OnKey;
        Load();
    }

    /// <summary>창을 띄우고 닫힐 때까지 기다린다. <paramref name="get"/>은 매번 문서에서 새로 읽는다(켜고 끄면 보드가 다시 만들어진다).</summary>
    /// <param name="onText">체크칸 글(무엇을 켜고 끄는지).</param>
    /// <param name="textLabel">그림 아래 글 앞에 붙일 이름표.</param>
    public static void Browse(Window? owner, int count, int start, Func<int, CardPreview> get, Action<int, bool> setOn,
        string onText = "이 장면 켜기 (스페이스)", string textLabel = "태그: ")
    {
        if (count <= 0) return;
        var window = new ImagePreviewWindow(count, Math.Clamp(start, 0, count - 1), get, setOn, onText, textLabel) { Owner = owner ?? Application.Current.MainWindow };
        window.ShowDialog();
    }

    private void OnKey(object sender, KeyEventArgs e)
    {
        switch (e.Key)
        {
            case Key.Left: Go(-1); break;
            case Key.Right: Go(+1); break;
            case Key.Space: _on.IsChecked = _on.IsChecked != true; break;   // 체크칸에 포커스가 있어도 한 번만 바뀌게 여기서 처리한다
            default: return;
        }
        e.Handled = true;
    }

    private void Go(int delta)
    {
        int to = Math.Clamp(_index + delta, 0, _count - 1);
        if (to == _index) return;
        _index = to;
        Load();
    }

    private void Toggle(bool on)
    {
        if (_loading) return;
        _setOn(_index, on);
        Load();   // 실제로 바뀐 상태를 다시 읽는다
    }

    private void Load()
    {
        var card = _get(_index);
        _loading = true;
        try
        {
            Title = card.Title;
            _position.Text = $"{_index + 1} / {_count}";
            _on.IsChecked = card.IsOn;
            _tags.Text = _textLabel + card.Tags;
            _image.Source = card.Path is null ? null : Open(card.Path);
            _note.Text = card.Path is null || _image.Source is null ? "이미지 파일을 찾지 못했습니다."
                : card.FromThumbnail ? "원본 파일을 찾지 못해 작은 썸네일로 보입니다."
                : "";
        }
        finally { _loading = false; }
    }

    /// <summary>화면 높이만큼만 디코딩한다(큰 원본을 통째로 올리지 않게). 파일을 붙잡지 않는다.</summary>
    private static ImageSource? Open(string path)
    {
        try
        {
            var image = new BitmapImage();
            image.BeginInit();
            image.UriSource = new Uri(path);
            image.CacheOption = BitmapCacheOption.OnLoad;
            image.CreateOptions = BitmapCreateOptions.IgnoreImageCache;
            image.DecodePixelHeight = (int)Math.Min(2048, SystemParameters.PrimaryScreenHeight * 1.5);
            image.EndInit();
            image.Freeze();
            return image;
        }
        catch (Exception ex) when (ex is IOException or NotSupportedException or UnauthorizedAccessException or InvalidOperationException or FileFormatException)
        {
            return null;
        }
    }

    private static Button MakeButton(string text, Action click)
    {
        var b = new Button { Content = text, Padding = new Thickness(10, 2, 10, 2), Margin = new Thickness(0, 0, 4, 0) };
        b.Click += (_, _) => click();
        return b;
    }
}
