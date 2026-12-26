using System.ComponentModel;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using DanbooruTagGen.App.Services;
using DanbooruTagGen.App.ViewModels.Fixing;
using DanbooruTagGen.App.Views.Fixing;
using DanbooruTagGen.Core.Fixing;
using DanbooruTagGen.Core.Workbench.Reading;

namespace DanbooruTagGen.App.Views.Workbench;

/// <summary>읽은 내용 창에 줄 것.</summary>
/// <param name="Name">그림 이름(파일 이름).</param>
/// <param name="PicturePath">크게 볼 파일(원본, 없으면 썸네일). 둘 다 없으면 null.</param>
/// <param name="Reading">지금 읽은 내용. 아직 안 읽었으면 null — 창 맨 위에 [이 그림 읽기].</param>
/// <param name="Host">다시 읽기(<see cref="IFixHost.RetryAsync"/>) · 메모 붙여 다시 읽기(<see cref="IFixHost.RefineAsync"/>, 지시 = 메모) · 뜻 받기.
/// 답의 <see cref="FixReply.Payload"/>는 새로 읽은 <see cref="ImageReading"/>.</param>
public sealed record ReadingSetup(string Name, string? PicturePath, ImageReading? Reading, IFixHost Host, FixInstructionsStore Instructions)
{
    /// <summary>다시 읽을 수 없는 이유(원본이 없음 · 모델이 없음). null이면 읽을 수 있다.</summary>
    public string? CannotRead { get; init; }
    /// <summary>원본이 없어 썸네일로 보인다.</summary>
    public bool FromThumbnail { get; init; }
    /// <summary>[저장하고 …] 버튼의 글. null이면 그 버튼이 없다(장면 카드에 이어지지 않은 그림 등).</summary>
    public string? RemakeText { get; init; }
    public FixSession? Session { get; init; }
}

/// <summary>저장한 읽은 내용과, 저장한 뒤 이 그림의 문장을 다시 만들지.</summary>
public sealed record ReadingResult(ImageReading Reading, bool Remake);

/// <summary>그림 하나에서 모델이 읽은 것을 보고 고치는 창(설계 2026-12-22): 장면 설명(문장의 바탕)은 고치기 줄 — 손으로 · [다시 읽기] ·
/// 메모를 붙여 다시 읽기 · ↶. 다시 읽으면 이 쪽의 이야기와 그림 속 글도 새로 채우고, ↶는 그 칸들까지 되돌린다.
/// [저장]해야 그림 기록이 바뀐다(되돌리기 한 번).</summary>
public sealed class ReadingWindow : Window
{
    private const string MemoHint = "메모: 예) 두 사람이 아니라 세 사람 / 침대가 아니라 소파";

    private static readonly Brush Muted = Brushes.Gray;
    private static readonly Brush NoticeBack = Frozen(Color.FromRgb(0xFF, 0xF4, 0xD6));

    private readonly ReadingSetup _setup;
    private readonly ImageReading? _original;
    private readonly TextBox _story = new() { TextWrapping = TextWrapping.Wrap, AcceptsReturn = true, MinHeight = 60, MaxHeight = 160,
        VerticalScrollBarVisibility = ScrollBarVisibility.Auto, ToolTip = "전제를 고를 때 보이는 이 쪽의 이야기(한국어). 문장에는 들어가지 않습니다." };
    private readonly TextBox _texts = new() { TextWrapping = TextWrapping.Wrap, AcceptsReturn = true, MinHeight = 60, MaxHeight = 160,
        VerticalScrollBarVisibility = ScrollBarVisibility.Auto, ToolTip = "그림 속 글(대사 · 효과음 · 나레이션), 한 줄에 하나. 이야기를 추리할 때만 쓰고 문장에는 넣지 않습니다." };
    private readonly TextBlock _pageType = new() { Foreground = Muted, Margin = new Thickness(0, 0, 0, 6), TextWrapping = TextWrapping.Wrap };
    private readonly TextBlock _message = new() { Foreground = Frozen(Color.FromRgb(0x8A, 0x5A, 0x00)), TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 6, 0, 0) };
    private readonly Image _picture = new() { Stretch = Stretch.Uniform, StretchDirection = StretchDirection.DownOnly };
    private int _versions;

    internal ReadingWindow(ReadingSetup setup)
    {
        _setup = setup;
        _original = setup.Reading;
        Title = $"읽은 내용 — {setup.Name}";
        Width = 1120;
        Height = 760;
        MinWidth = 760;
        MinHeight = 480;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        ShowInTaskbar = false;

        bool read = _original is not null;
        Scene = new FixRowViewModel(new FixVersion(_original?.Scene ?? "", _original?.SceneKo ?? "", FixSource.First, Copy(_original)), setup.Host, setup.Instructions, setup.Name)
        {
            RetryText = read ? "다시 읽기" : "이 그림 읽기",
            RetryTip = "그림을 다시 읽습니다 — 장면 설명 · 이야기 · 그림 속 글을 모두 새로 받습니다(앞 판은 ↶로).",
            RefineText = "메모 붙여 다시 읽기",
            InstructionHint = MemoHint,
            RemembersInstructions = false,
        };
        _versions = Scene.History.Versions.Count;
        Scene.VersionChanged += OnVersionChanged;
        Fill(_original);

        Content = Layout(read);
        Loaded += (_, _) => _ = LoadPictureAsync();
        Closing += OnClosing;
    }

    /// <summary>장면 설명 줄(화면 점검용으로도 연다).</summary>
    internal FixRowViewModel Scene { get; }

    internal string StoryText { get => _story.Text; set => _story.Text = value; }

    internal string PictureText { get => _texts.Text; set => _texts.Text = value; }

    /// <summary>[저장]으로 닫았으면 그 내용.</summary>
    internal ReadingResult? Result { get; private set; }

    /// <summary>처음과 다르다(장면 설명 · 이야기 · 그림 속 글).</summary>
    internal bool IsDirty => Scene.IsChanged || !Same(_story.Text, _original?.StoryKo ?? "") || !Lines(_texts.Text).SequenceEqual(_original?.Text ?? []);

    internal static ReadingResult? Ask(Window? owner, ReadingSetup setup)
    {
        var window = new ReadingWindow(setup) { Owner = owner ?? Application.Current.MainWindow };
        window.ShowDialog();
        return window.Result;
    }

    /// <summary>[저장] · [저장하고 …]: 하던 읽기를 멈추고 보이는 내용으로 닫는다.</summary>
    internal void Save(bool remake)
    {
        Scene.Stop();
        var reading = Built();
        if (_original is null && reading.Scene.Length == 0 && reading.StoryKo.Length == 0 && reading.Text.Count == 0)
        {
            _message.Text = "읽은 내용이 없어 저장할 것이 없습니다 — 먼저 [이 그림 읽기]를 누르거나 직접 쓰세요.";
            return;
        }
        if (remake && reading.Scene.Length == 0)
        {
            _message.Text = "장면 설명이 비어 문장을 만들 수 없습니다 — 저장만 하거나 장면 설명을 채우세요.";
            return;
        }
        Result = new ReadingResult(reading, remake);
        Close();
    }

    /// <summary>보이는 칸으로 만든 읽은 내용. 쪽 종류와 금지어 표시는 그 판을 읽은 답의 것.</summary>
    internal ImageReading Built()
    {
        var basis = Basis() ?? _original;
        return new ImageReading
        {
            Scene = Scene.Current.En.Trim(),
            SceneKo = Scene.Current.Ko,
            StoryKo = _story.Text.Trim(),
            Text = Lines(_texts.Text),
            PageType = basis?.PageType ?? "",
            AdultFixed = basis?.AdultFixed ?? false,
            ReadBy = basis?.ReadBy ?? "",
            DescribedBy = basis?.DescribedBy ?? "",
            DescribedAs = basis?.DescribedAs,
        };
    }

    /// <summary>지금 판까지 중 마지막으로 읽은 답(손 고침 판에는 답이 없다).</summary>
    private ImageReading? Basis() => Scene.History.Versions.LastOrDefault(v => v.Payload is ImageReading)?.Payload as ImageReading;

    private void OnVersionChanged(FixRowViewModel row)
    {
        int count = row.History.Versions.Count;
        bool undone = count < _versions;
        _versions = count;
        // 새로 읽었으면 그 답으로, ↶로 손 고침 판에 돌아왔으면 그 앞에 읽은 답으로 칸을 채운다. 손으로 장면 설명을 칠 때는 칸을 건드리지 않는다.
        if (row.Current.Payload is ImageReading reading) Fill(reading);
        else if (undone) Fill(Basis() ?? _original);
        _message.Text = "";
    }

    private void Fill(ImageReading? reading)
    {
        _story.Text = reading?.StoryKo ?? "";
        _texts.Text = reading is null ? "" : string.Join("\n", reading.Text);
        _pageType.Text = reading is null ? "아직 읽지 않았습니다."
            : $"모델이 고른 쪽 종류: {(reading.PageType.Length > 0 ? reading.PageType : "(없음)")}" + (reading.AdultFixed ? " · 못 쓰는 낱말을 고쳐 넣은 답" : "");
    }

    private UIElement Layout(bool read)
    {
        var right = new StackPanel { Margin = new Thickness(12, 0, 0, 0) };
        right.Children.Add(new TextBlock { Text = _setup.Name, FontWeight = FontWeights.SemiBold, FontSize = 14, TextWrapping = TextWrapping.Wrap });
        right.Children.Add(_pageType);
        if (!read || _setup.CannotRead is not null) right.Children.Add(Notice(read));

        right.Children.Add(Header("장면 설명 — 이 그림의 문장은 이것으로 만듭니다"));
        right.Children.Add(new FixRowView { DataContext = Scene });
        right.Children.Add(Header("이 쪽의 이야기 — 전제를 고를 때 보입니다"));
        right.Children.Add(_story);
        right.Children.Add(Header("그림 속 글 — 한 줄에 하나, 문장에는 넣지 않습니다"));
        right.Children.Add(_texts);
        if (_setup.Session is { } session)
        {
            var model = new TextBlock { Foreground = Muted, FontSize = 11, Margin = new Thickness(0, 8, 0, 0), TextWrapping = TextWrapping.Wrap };
            model.SetBinding(TextBlock.TextProperty, new Binding(nameof(FixSession.StatusText)) { Source = session });
            right.Children.Add(model);
        }
        right.Children.Add(_message);

        var save = Plain("저장", "고친 내용을 그림 기록에 넣습니다(되돌리기 한 번).");
        save.FontWeight = FontWeights.SemiBold;
        save.Click += (_, _) => Save(remake: false);
        var cancel = Plain("취소", null);
        cancel.IsCancel = true;
        var buttons = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 10, 0, 0) };
        buttons.Children.Add(save);
        if (_setup.RemakeText is { } remakeText)
        {
            var remake = Plain(remakeText, "저장한 뒤 새 장면 설명으로 이 그림의 문장을 다시 받습니다.");
            remake.Click += (_, _) => Save(remake: true);
            buttons.Children.Add(remake);
        }
        buttons.Children.Add(cancel);

        var picture = new Grid { Background = Frozen(Color.FromRgb(0x30, 0x30, 0x30)) };
        picture.Children.Add(_picture);
        if (_setup.PicturePath is null || _setup.FromThumbnail)
            picture.Children.Add(new TextBlock
            {
                Text = _setup.PicturePath is null ? "그림 파일을 찾지 못했습니다." : "원본 파일을 찾지 못해 작은 썸네일로 보입니다.",
                Foreground = Brushes.White, Margin = new Thickness(8), VerticalAlignment = VerticalAlignment.Bottom, TextWrapping = TextWrapping.Wrap,
            });

        var grid = new Grid();
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1.15, GridUnitType.Star) });
        var scroll = new ScrollViewer { Content = right, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled };
        Grid.SetColumn(scroll, 1);
        grid.Children.Add(picture);
        grid.Children.Add(scroll);

        var root = new DockPanel { Margin = new Thickness(12) };
        DockPanel.SetDock(buttons, Dock.Bottom);
        root.Children.Add(buttons);
        root.Children.Add(grid);
        return root;
    }

    /// <summary>맨 위 알림: 아직 안 읽었으면 [이 그림 읽기], 다시 읽을 수 없으면 그 이유.</summary>
    private Border Notice(bool read)
    {
        var panel = new StackPanel();
        var text = _setup.CannotRead ?? "아직 읽지 않은 그림입니다 — 모델이 이 그림을 읽어 장면 설명 · 이야기 · 그림 속 글을 채웁니다.";
        panel.Children.Add(new TextBlock { Text = text, TextWrapping = TextWrapping.Wrap });
        if (!read && _setup.CannotRead is null)
        {
            var go = Plain("이 그림 읽기", "모델이 그림을 읽습니다(처음엔 모델을 켜느라 수십 초).");
            go.HorizontalAlignment = HorizontalAlignment.Left;
            go.Margin = new Thickness(0, 6, 0, 0);
            go.Command = Scene.RetryCommand;
            panel.Children.Add(go);
        }
        return new Border { Background = NoticeBack, Padding = new Thickness(8, 6, 8, 6), Margin = new Thickness(0, 0, 0, 8), Child = panel };
    }

    /// <summary>창 크기만큼만 디코딩한다(큰 원본을 통째로 올리지 않게). 파일을 붙잡지 않는다.</summary>
    private async Task LoadPictureAsync()
    {
        if (_setup.PicturePath is not { } path) return;
        int height = (int)Math.Min(1600, SystemParameters.PrimaryScreenHeight * 1.2);
        _picture.Source = await Task.Run(() => Open(path, height));
    }

    private static ImageSource? Open(string path, int height)
    {
        try
        {
            var image = new BitmapImage();
            image.BeginInit();
            image.UriSource = new Uri(path);
            image.CacheOption = BitmapCacheOption.OnLoad;
            image.CreateOptions = BitmapCreateOptions.IgnoreImageCache;
            image.DecodePixelHeight = height;
            image.EndInit();
            image.Freeze();
            return image;
        }
        catch (Exception ex) when (ex is IOException or NotSupportedException or UnauthorizedAccessException or InvalidOperationException or FileFormatException)
        {
            return null;
        }
    }

    private void OnClosing(object? sender, CancelEventArgs e)
    {
        if (Result is null && IsDirty)
            e.Cancel = ChoiceDialog.Ask(this, "읽은 내용", "고친 내용이 사라집니다. 저장하지 않고 닫을까요?", cancelIndex: 1, "저장하지 않고 닫기", "돌아가기") != 0;
        if (!e.Cancel) Scene.Stop();
    }

    private static ImageReading? Copy(ImageReading? r) => r is null ? null : new ImageReading
    {
        Scene = r.Scene, SceneKo = r.SceneKo, StoryKo = r.StoryKo, Text = r.Text.ToList(), PageType = r.PageType, AdultFixed = r.AdultFixed,
    };

    private static List<string> Lines(string text) =>
        text.Split('\n').Select(l => l.Trim()).Where(l => l.Length > 0).ToList();

    private static bool Same(string a, string b) => string.Equals(a.Trim(), b.Trim(), StringComparison.Ordinal);

    private static TextBlock Header(string text) => new() { Text = text, FontWeight = FontWeights.SemiBold, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 10, 0, 3) };

    private static Button Plain(string text, string? tip) => new() { Content = text, Padding = new Thickness(12, 3, 12, 3), Margin = new Thickness(0, 0, 6, 0), ToolTip = tip };

    private static Brush Frozen(Color color)
    {
        var brush = new SolidColorBrush(color);
        brush.Freeze();
        return brush;
    }
}
