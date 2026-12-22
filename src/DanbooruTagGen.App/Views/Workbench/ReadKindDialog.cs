using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using DanbooruTagGen.Core.Workbench;

namespace DanbooruTagGen.App.Views.Workbench;

/// <summary>문장 분석을 어떻게 시작할지. <see cref="Reread"/>면 이미 읽은 그림도 다시 읽는다. <see cref="Reopen"/>이면 모델을 돌리지 않고 지난 결과로 창만 연다.</summary>
public sealed record ReadStart(ImagesKind Kind, bool Reread)
{
    public bool Reopen { get; init; }
}

/// <summary>지난 결과(있으면 첫 창에 [지난 결과로 창 열기]): 종류, 장면 문장 수, 받은 때.</summary>
public sealed record LastRun(ImagesKind Kind, int Lines, DateTime At);

/// <summary>[문장 분석]을 누르면 먼저 묻는다: 이어지는 작품인가, 서로 다른 그림인가. 앱이 짐작하지 않는다 — 잘못 짚으면 몇 장의 특징이
/// 전제가 되어 모든 그림에 붙는다. 그래서 처음에는 아무것도 골라 두지 않고, 한 번 고르면 그 컨셉에서는 그것을 골라 둔다.</summary>
public sealed class ReadKindDialog : Window
{
    private readonly RadioButton _story, _separate;
    private readonly List<Button> _starts = new();
    private ReadStart? _result;

    private ReadKindDialog(ImagesKind? remembered, int toRead, int alreadyRead, LastRun? last)
    {
        Title = "문장 분석 — 어떤 그림인가요?";
        Width = 520;
        SizeToContent = SizeToContent.Height;
        ResizeMode = ResizeMode.NoResize;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;

        var panel = new StackPanel { Margin = new Thickness(14) };
        if (last is not null) panel.Children.Add(LastPanel(last));
        panel.Children.Add(new TextBlock { Text = $"참고 이미지 {toRead + alreadyRead}장", FontWeight = FontWeights.SemiBold, Margin = new Thickness(0, 0, 0, 8) });
        _story = Option("이어지는 작품", "만화 한 편이나 같은 인물이 이어지는 CG. 전체 줄거리를 정리해 공통 전제를 만들고, 장면마다 문장을 씁니다.", remembered == ImagesKind.Story);
        _separate = Option("서로 다른 그림", "인물도 상황도 제각각인 그림 모음. 줄거리와 전제 없이 그림마다 문장을 하나씩 씁니다.", remembered == ImagesKind.Separate);
        panel.Children.Add(_story);
        panel.Children.Add(_separate);
        panel.Children.Add(Muted(toRead + alreadyRead == 0
            ? "읽을 수 있는 이미지가 없습니다 — 원본 파일이 없거나 이 기능 전에 분석한 이미지입니다. 지난 결과로 창만 열 수 있습니다."
            : toRead == 0
            ? "그림은 이미 다 읽었습니다. 읽은 것으로 문장만 다시 만들면 훨씬 빠릅니다."
            : $"새로 읽을 그림 {toRead}장(한 장에 10초 안팎)" + (alreadyRead > 0 ? $", 이미 읽은 그림 {alreadyRead}장은 다시 읽지 않습니다." : ".")));

        var row = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 14, 0, 0) };
        if (toRead > 0) row.Children.Add(Start("시작", reread: false, isDefault: true));
        else if (alreadyRead > 0)
        {
            row.Children.Add(Start("읽은 것으로 정리만", reread: false, isDefault: true));
            row.Children.Add(Start("다시 읽기", reread: true, isDefault: false));
        }
        row.Children.Add(new Button { Content = "취소", IsCancel = true, Padding = new Thickness(12, 3, 12, 3), Margin = new Thickness(6, 0, 0, 0) });
        panel.Children.Add(row);
        Content = panel;

        _story.Checked += (_, _) => Refresh();
        _separate.Checked += (_, _) => Refresh();
        Refresh();
    }

    /// <summary>고른 것, 취소면 null.</summary>
    public static ReadStart? Ask(Window? owner, ImagesKind? remembered, int toRead, int alreadyRead, LastRun? last = null)
    {
        var dialog = new ReadKindDialog(remembered, toRead, alreadyRead, last) { Owner = owner ?? Application.Current.MainWindow };
        dialog.ShowDialog();
        return dialog._result;
    }

    private void Refresh()
    {
        foreach (var b in _starts) b.IsEnabled = _story.IsChecked == true || _separate.IsChecked == true;
    }

    private Button Start(string text, bool reread, bool isDefault)
    {
        var b = new Button { Content = text, IsDefault = isDefault, Padding = new Thickness(12, 3, 12, 3), Margin = new Thickness(6, 0, 0, 0) };
        b.Click += (_, _) =>
        {
            _result = new ReadStart(_separate.IsChecked == true ? ImagesKind.Separate : ImagesKind.Story, reread);
            Close();
        };
        _starts.Add(b);
        return b;
    }

    /// <summary>지난 결과 칸: 무엇을 언제 받았는지와 [지난 결과로 창 열기](모델을 돌리지 않는다).</summary>
    private UIElement LastPanel(LastRun last)
    {
        var open = new Button { Content = "지난 결과로 창 열기", Padding = new Thickness(12, 3, 12, 3), VerticalAlignment = VerticalAlignment.Center,
            ToolTip = "모델을 돌리지 않고 지난 확인 창을 엽니다(고친 글 · 다시 받은 글 그대로). [다시 받기] · 말로 고치기를 누를 때만 모델을 켭니다." };
        open.Click += (_, _) =>
        {
            _result = new ReadStart(last.Kind, Reread: false) { Reopen = true };
            Close();
        };
        var dock = new DockPanel();
        DockPanel.SetDock(open, Dock.Right);
        dock.Children.Add(open);
        var about = new StackPanel { Margin = new Thickness(0, 0, 10, 0) };
        about.Children.Add(new TextBlock { Text = "지난 결과가 있습니다", FontWeight = FontWeights.SemiBold });
        about.Children.Add(Muted($"{(last.Kind == ImagesKind.Separate ? "서로 다른 그림" : "이어지는 작품")} · 장면 문장 {last.Lines}장 · {last.At:M월 d일 HH:mm}"));
        dock.Children.Add(about);
        return new Border
        {
            Child = dock, Padding = new Thickness(10, 8, 10, 8), Margin = new Thickness(0, 0, 0, 12),
            Background = new SolidColorBrush(Color.FromRgb(0xF2, 0xF6, 0xFC)), BorderBrush = new SolidColorBrush(Color.FromRgb(0xC9, 0xD8, 0xEE)), BorderThickness = new Thickness(1),
        };
    }

    private static RadioButton Option(string title, string about, bool isChecked)
    {
        var body = new StackPanel();
        body.Children.Add(new TextBlock { Text = title, FontWeight = FontWeights.SemiBold });
        body.Children.Add(Muted(about));
        return new RadioButton { Content = body, IsChecked = isChecked, GroupName = "kind", Margin = new Thickness(0, 4, 0, 8) };
    }

    private static TextBlock Muted(string text) => new() { Text = text, TextWrapping = TextWrapping.Wrap, Foreground = Brushes.Gray, Margin = new Thickness(0, 2, 0, 0) };
}
