using System.IO;
using System.Net.Http;
using System.Windows;
using System.Windows.Controls;
using DanbooruTagGen.App.Services;
using DanbooruTagGen.Llm;

namespace DanbooruTagGen.App.Views;

/// <summary>뜻 비교 모델이 없을 때: [받기](진행률 · 취소) / [취소]. 준비되면 true. 문장 분석 모델 창과 같은 모양이다.</summary>
public sealed class MeaningSetupDialog : Window
{
    private readonly MeaningService _meaning;
    private readonly TextBlock _message;
    private readonly ProgressBar _progress;
    private readonly Button _download;
    private CancellationTokenSource? _cts;
    private bool _ready;

    private MeaningSetupDialog(MeaningService meaning, string purpose)
    {
        _meaning = meaning;
        Title = "뜻 비교 모델";
        Width = 500;
        SizeToContent = SizeToContent.Height;
        ResizeMode = ResizeMode.NoResize;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;

        _message = new TextBlock
        {
            TextWrapping = TextWrapping.Wrap,
            Text = $"{purpose}에는 글의 뜻을 비교하는 작은 모델(Qwen3-Embedding 0.6B, {EmbeddingModel.ApproxDownloadText})이 필요합니다. " +
                   "처음 한 번 내려받고, 이 PC의 CPU에서만 돌립니다(그래픽 메모리를 쓰지 않습니다)." +
                   (meaning.NeedsServer ? "\n문장 분석 모델을 받지 않아 실행 파일(약 0.6GB)도 함께 받습니다." : ""),
        };
        _progress = new ProgressBar { Height = 14, Minimum = 0, Maximum = 1, Margin = new Thickness(0, 12, 0, 0), Visibility = Visibility.Collapsed };
        _download = new Button { Content = "받기", Padding = new Thickness(12, 3, 12, 3), IsDefault = true };
        var cancel = new Button { Content = "취소", Padding = new Thickness(12, 3, 12, 3), Margin = new Thickness(6, 0, 0, 0), IsCancel = true };
        _download.Click += async (_, _) => await DownloadAsync();
        cancel.Click += (_, _) => { if (_cts is { } c) c.Cancel(); else Close(); };

        var row = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 14, 0, 0) };
        row.Children.Add(_download);
        row.Children.Add(cancel);
        var panel = new StackPanel { Margin = new Thickness(14) };
        panel.Children.Add(_message);
        panel.Children.Add(_progress);
        panel.Children.Add(row);
        Content = panel;
        Closing += (_, e) => { if (_cts is not null) { e.Cancel = true; _cts.Cancel(); } };
    }

    /// <summary>있으면 true. 없으면 앱을 켠 뒤 처음 한 번만 묻는다(설계: 뜻 기능을 처음 쓸 때 한 번) — 거절하면 이번 실행 동안
    /// 다시 묻지 않고 false(그 기능은 예전처럼). 사용자가 직접 누른 [받기]는 <see cref="EnsureReady"/>로 늘 묻는다.</summary>
    public static bool OfferOnce(Window? owner, MeaningService meaning, string purpose)
    {
        if (meaning.IsReady) return true;
        if (meaning.Offered) return false;
        meaning.Offered = true;
        return EnsureReady(owner, meaning, purpose);
    }

    /// <summary>준비됐으면(이미 있었거나 받았으면) true. <paramref name="purpose"/>: 무엇에 쓰는지("한국어 뜻 검색" 등).</summary>
    public static bool EnsureReady(Window? owner, MeaningService meaning, string purpose)
    {
        if (meaning.IsReady) return true;
        var dialog = new MeaningSetupDialog(meaning, purpose) { Owner = owner ?? Application.Current.MainWindow };
        dialog.ShowDialog();
        return dialog._ready;
    }

    private async Task DownloadAsync()
    {
        _cts = new CancellationTokenSource();
        _download.IsEnabled = false;
        _progress.Visibility = Visibility.Visible;
        _message.Text = "내려받는 중… (창을 닫거나 [취소]를 누르면 멈춥니다)";
        try
        {
            await _meaning.DownloadAsync(new Progress<double>(p => _progress.Value = p), _cts.Token);
            _ready = _meaning.IsReady;
            _cts = null;
            Close();
            return;
        }
        catch (OperationCanceledException)
        {
            _message.Text = "내려받기를 멈췄습니다. 다시 [받기]를 누르면 다 받은 파일은 건너뜁니다.";
        }
        catch (Exception ex) when (ex is HttpRequestException or IOException or UnauthorizedAccessException or InvalidDataException or InvalidOperationException)
        {
            AppLog.Exception("뜻 비교 모델 내려받기 실패", ex);
            _message.Text = "내려받지 못했습니다 — " + ex.Message + "\n인터넷 연결과 디스크 공간을 확인하고 다시 [받기]를 누르세요.";
        }
        _cts = null;
        _progress.Visibility = Visibility.Collapsed;
        _download.IsEnabled = true;
    }
}
