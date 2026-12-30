using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using DanbooruTagGen.App.Services;
using DanbooruTagGen.Llm;

namespace DanbooruTagGen.App.Views.Workbench;

/// <summary>[도구 ▾] → [언어 모델…](설계 2026-12-22): 받을 수 있는 모델 셋을 보이고, 받은 것은 지우고 안 받은 것은 받는다.
/// 서버 파일은 모델 셋과 뜻 비교가 같이 써서 지우지 않는다. "가진 파일 지정"으로 쓰는 모델은 사용자 파일이라 지우지 않는다.</summary>
public sealed class LlmModelsWindow : Window
{
    private readonly LlmService _llm;
    private readonly StackPanel _rows = new();
    private readonly TextBlock _status;

    internal LlmModelsWindow(LlmService llm)
    {
        _llm = llm;
        Title = "언어 모델";
        Width = 580;
        SizeToContent = SizeToContent.Height;
        ResizeMode = ResizeMode.NoResize;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;

        var panel = new StackPanel { Margin = new Thickness(14) };
        panel.Children.Add(new TextBlock { Text = "받은 언어 모델을 보고, 안 쓰는 것은 지웁니다. 다시 쓰려면 다시 받으면 됩니다.", TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 0, 0, 10) });
        // 모델이 늘어도 작은 화면에서 [닫기]가 밀려나지 않게 — 줄들만 넘치면 굴린다
        panel.Children.Add(new ScrollViewer { Content = _rows, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, MaxHeight = 440 });
        panel.Children.Add(Muted("서버 파일(약 0.6 GB)은 모든 모델과 뜻 비교가 같이 써서 지우지 않습니다."));
        _status = new TextBlock { TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 8, 0, 0) };
        panel.Children.Add(_status);
        var close = new Button { Content = "닫기", IsCancel = true, Padding = new Thickness(12, 3, 12, 3), HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 12, 0, 0) };
        close.Click += (_, _) => Close();
        panel.Children.Add(close);
        Content = panel;
        Refresh();
    }

    public static void Show(Window? owner, LlmService llm)
    {
        var window = new LlmModelsWindow(llm) { Owner = owner ?? Application.Current.MainWindow };
        window.ShowDialog();
    }

    /// <summary>모델마다 한 줄을 지금 상태로 다시 만든다.</summary>
    internal void Refresh()
    {
        _rows.Children.Clear();
        foreach (var spec in LlmModels.All) _rows.Children.Add(Row(spec));
    }

    private UIElement Row(LlmModelSpec spec)
    {
        bool own = _llm.IsOwn(spec);
        long bytes = _llm.InstalledBytes(spec);
        string state = own ? "가진 파일을 씀 — 지우지 않습니다" : bytes > 0 ? $"받음 · {bytes / 1e9:0.0} GB" : "받지 않음";
        if (spec.Id == _llm.Writer.Id) state += " · 지금 고른 글 모델(문장 분석 · 문장 만들기 · 고치기)";
        else if (spec.Id == _llm.CaptionModel.Id && _llm.Caption || spec.Id == LlmModels.JoyCaption.Id && _llm.Direct) state += " · 문장 분석에 켜 둠";

        var dock = new DockPanel { Margin = new Thickness(0, 0, 0, 8) };
        if (!own)
        {
            var button = new Button { Content = bytes > 0 ? "지우기" : "받기…", Padding = new Thickness(12, 3, 12, 3), VerticalAlignment = VerticalAlignment.Center, MinWidth = 72 };
            button.Click += (_, _) =>
            {
                if (bytes > 0) Remove(spec, bytes);
                else LlmSetupDialog.EnsureReady(this, _llm, spec);
                Refresh();
            };
            DockPanel.SetDock(button, Dock.Right);
            dock.Children.Add(button);
        }
        var about = new StackPanel { Margin = new Thickness(0, 0, 10, 0) };
        about.Children.Add(new TextBlock { Text = spec.Name, FontWeight = FontWeights.SemiBold });
        about.Children.Add(Muted(LlmSetupDialog.About(spec)));
        about.Children.Add(Muted(state));
        dock.Children.Add(about);
        return dock;
    }

    private void Remove(LlmModelSpec spec, long bytes)
    {
        var message = $"{spec.Name} 파일({bytes / 1e9:0.0} GB)을 지웁니다. 다시 쓰려면 다시 받아야 합니다({spec.ApproxDownloadText}).";
        if (ChoiceDialog.Ask(this, "언어 모델 지우기", message, 1, "지우기", "취소") != 0) return;
        try { _status.Text = _llm.Remove(spec); }
        catch (Exception ex) when (ex is InvalidOperationException or IOException or UnauthorizedAccessException)
        {
            _status.Text = "지우지 못했습니다 — " + ex.Message;
        }
    }

    private static TextBlock Muted(string text) =>
        new() { Text = text, TextWrapping = TextWrapping.Wrap, Foreground = new SolidColorBrush(Color.FromRgb(0x5F, 0x68, 0x72)) };
}
