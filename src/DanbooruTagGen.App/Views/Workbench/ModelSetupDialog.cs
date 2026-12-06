using System.IO;
using System.Net.Http;
using System.Windows;
using System.Windows.Controls;
using DanbooruTagGen.App.Services;
using DanbooruTagGen.Tagging;
using Microsoft.Win32;

namespace DanbooruTagGen.App.Views.Workbench;

/// <summary>태그 분석 모델이 없을 때: [받기](진행률 · 취소) / [이미 가진 파일 지정] / [취소]. 준비되면 true.</summary>
public sealed class ModelSetupDialog : Window
{
    private readonly TaggerService _tagger;
    private readonly TextBlock _message;
    private readonly ProgressBar _progress;
    private readonly Button _download;
    private readonly Button _useExisting;
    private readonly Button _cancel;
    private CancellationTokenSource? _cts;
    private bool _ready;

    private ModelSetupDialog(TaggerService tagger)
    {
        _tagger = tagger;
        Title = "태그 분석 모델";
        Width = 500;
        SizeToContent = SizeToContent.Height;
        ResizeMode = ResizeMode.NoResize;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;

        _message = new TextBlock
        {
            TextWrapping = TextWrapping.Wrap,
            Text = $"참고 이미지를 분석하는 태그 분석 모델({TaggerModel.FolderName}, {TaggerModel.ApproxDownloadText})을 처음 한 번 내려받습니다.\n" +
                   "받은 파일은 이 PC에만 두고, 이미지는 어디에도 보내지 않습니다. 이미 받아 둔 .onnx · .csv가 있으면 그 파일을 지정해도 됩니다.",
        };
        _progress = new ProgressBar { Height = 14, Minimum = 0, Maximum = 1, Margin = new Thickness(0, 12, 0, 0), Visibility = Visibility.Collapsed };
        _download = MakeButton("받기", isDefault: true);
        _useExisting = MakeButton("이미 가진 파일 지정…");
        _cancel = MakeButton("취소", isCancel: true);
        _download.Click += async (_, _) => await DownloadAsync();
        _useExisting.Click += (_, _) => UseExisting();
        _cancel.Click += (_, _) => { if (_cts is { } c) c.Cancel(); else Close(); };

        var row = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 14, 0, 0) };
        row.Children.Add(_download);
        row.Children.Add(_useExisting);
        row.Children.Add(_cancel);
        var panel = new StackPanel { Margin = new Thickness(14) };
        panel.Children.Add(_message);
        panel.Children.Add(_progress);
        panel.Children.Add(row);
        Content = panel;
        Closing += (_, e) => { if (_cts is not null) { e.Cancel = true; _cts.Cancel(); } };
    }

    private static Button MakeButton(string text, bool isDefault = false, bool isCancel = false) => new()
    {
        Content = text,
        Padding = new Thickness(12, 3, 12, 3),
        Margin = new Thickness(6, 0, 0, 0),
        IsDefault = isDefault,
        IsCancel = isCancel,
    };

    /// <summary>모델이 준비됐으면(이미 있었거나 받았거나 지정했으면) true.</summary>
    public static bool EnsureReady(Window? owner, TaggerService tagger)
    {
        if (tagger.ModelReady) return true;
        var dialog = new ModelSetupDialog(tagger) { Owner = owner ?? Application.Current.MainWindow };
        dialog.ShowDialog();
        return dialog._ready;
    }

    /// <summary>준비된 줄 알았던 모델로 분석하지 못했을 때(잘못 지정한 파일 · 짝이 안 맞는 csv · 손상된 파일):
    /// 이유를 보이고 다시 받거나 다른 파일을 지정하게 한다. 고쳤으면 true.</summary>
    public static bool Repair(Window? owner, TaggerService tagger, string reason)
    {
        var dialog = new ModelSetupDialog(tagger) { Owner = owner ?? Application.Current.MainWindow };
        dialog._message.Text = $"태그 분석 모델로 분석하지 못했습니다 — {reason}\n" +
                               $"[받기]로 다시 받거나({TaggerModel.ApproxDownloadText}), 짝이 맞는 .onnx · selected_tags.csv를 지정하세요. 그다음 이미지를 다시 넣으면 됩니다.";
        dialog.ShowDialog();
        return dialog._ready;
    }

    private async Task DownloadAsync()
    {
        _cts = new CancellationTokenSource();
        _download.IsEnabled = _useExisting.IsEnabled = false;
        _progress.Visibility = Visibility.Visible;
        _message.Text = "내려받는 중… (창을 닫거나 [취소]를 누르면 멈춥니다)";
        try
        {
            await _tagger.DownloadModelAsync(new Progress<double>(p => _progress.Value = p), _cts.Token);
            _ready = _tagger.ModelReady;
            _cts = null;
            Close();
            return;
        }
        catch (OperationCanceledException)
        {
            _message.Text = "내려받기를 멈췄습니다. 다시 [받기]를 누르면 처음부터 받습니다.";
        }
        catch (Exception ex) when (ex is HttpRequestException or IOException or UnauthorizedAccessException or InvalidDataException)
        {
            AppLog.Exception("태그 분석 모델 내려받기 실패", ex);
            _message.Text = "내려받지 못했습니다 — " + ex.Message + "\n인터넷 연결을 확인하고 다시 [받기]를 누르거나, 파일을 직접 지정하세요.";
        }
        _cts = null;
        _progress.Visibility = Visibility.Collapsed;
        _download.IsEnabled = _useExisting.IsEnabled = true;
    }

    private void UseExisting()
    {
        var onnx = new OpenFileDialog { Title = "태그 분석 모델(.onnx) 고르기", Filter = "ONNX 모델 (*.onnx)|*.onnx" };
        if (onnx.ShowDialog(this) != true) return;
        var csv = new OpenFileDialog
        {
            Title = "태그 목록(selected_tags.csv) 고르기",
            Filter = "태그 목록 (*.csv)|*.csv",
            InitialDirectory = Path.GetDirectoryName(onnx.FileName),
        };
        if (csv.ShowDialog(this) != true) return;
        _tagger.UseExistingFiles(onnx.FileName, csv.FileName);
        _ready = _tagger.ModelReady;
        Close();
    }
}
