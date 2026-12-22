using System.IO;
using System.Net.Http;
using System.Windows;
using System.Windows.Controls;
using DanbooruTagGen.App.Services;
using DanbooruTagGen.Llm;
using Microsoft.Win32;

namespace DanbooruTagGen.App.Views.Workbench;

/// <summary>문장 분석 언어 모델이 없을 때: [받기](진행률 · 취소) / [가진 파일 지정…] / [취소]. 준비되면 true.
/// 태그 분석 모델 창(<see cref="ModelSetupDialog"/>)과 같은 모양이다.</summary>
public sealed class LlmSetupDialog : Window
{
    private readonly LlmService _llm;
    private readonly TextBlock _message;
    private readonly ProgressBar _progress;
    private readonly Button _download;
    private readonly Button _useExisting;
    private readonly Button _cancel;
    private CancellationTokenSource? _cts;
    private bool _ready;

    private LlmSetupDialog(LlmService llm)
    {
        _llm = llm;
        Title = "문장 분석 언어 모델";
        Width = 520;
        SizeToContent = SizeToContent.Height;
        ResizeMode = ResizeMode.NoResize;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;

        _message = new TextBlock
        {
            TextWrapping = TextWrapping.Wrap,
            Text = $"그림을 읽어 전제·장면 문장을 만드는 언어 모델(Qwen3-VL 8B, llama.cpp, {LlmModels.Qwen3Vl8B.ApproxDownloadText})을 처음 한 번 내려받습니다. " +
                   "받은 파일은 이 PC에만 두고, 이미지는 어디에도 보내지 않습니다.\n" +
                   "이미 가진 파일이 있으면 llama-server.exe · 모델 .gguf · mmproj .gguf를 차례로 지정해도 됩니다(NVIDIA GPU, CUDA 13 빌드).",
        };
        _progress = new ProgressBar { Height = 14, Minimum = 0, Maximum = 1, Margin = new Thickness(0, 12, 0, 0), Visibility = Visibility.Collapsed };
        _download = MakeButton("받기", isDefault: true);
        _useExisting = MakeButton("가진 파일 지정…");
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
    public static bool EnsureReady(Window? owner, LlmService llm)
    {
        if (llm.ModelReady) return true;
        var dialog = new LlmSetupDialog(llm) { Owner = owner ?? Application.Current.MainWindow };
        dialog.ShowDialog();
        return dialog._ready;
    }

    /// <summary>서버가 켜지지 않았을 때(파일 손상 · 맞지 않는 빌드 · CUDA 오류): 이유(서버 로그 끝)를 보이고 다시 받거나 다른 파일을 지정하게 한다. 고쳤으면 true.</summary>
    public static bool Repair(Window? owner, LlmService llm, string reason)
    {
        var dialog = new LlmSetupDialog(llm) { Owner = owner ?? Application.Current.MainWindow };
        dialog._message.Text = $"언어 모델 서버를 켜지 못했습니다 — {reason}\n" +
                               $"[받기]로 빠진 파일을 다시 받거나({LlmModels.Qwen3Vl8B.ApproxDownloadText} 중 없는 것만), 맞는 파일을 지정하세요. " +
                               "자세한 내용은 로그 폴더의 llama-server.log에 있습니다.";
        dialog.ShowDialog();
        return dialog._ready;
    }

    private async Task DownloadAsync()
    {
        _cts = new CancellationTokenSource();
        _download.IsEnabled = _useExisting.IsEnabled = false;
        _progress.Visibility = Visibility.Visible;
        _message.Text = "내려받는 중… (창을 닫거나 [취소]를 누르면 멈춥니다. 다 받은 파일은 다음에 다시 받지 않습니다)";
        try
        {
            await _llm.DownloadAsync(new Progress<double>(p => _progress.Value = p), _cts.Token);
            _ready = _llm.ModelReady;
            _cts = null;
            Close();
            return;
        }
        catch (OperationCanceledException)
        {
            _message.Text = "내려받기를 멈췄습니다. 다시 [받기]를 누르면 다 받은 파일은 건너뛰고 이어 받습니다.";
        }
        catch (Exception ex) when (ex is HttpRequestException or IOException or UnauthorizedAccessException or InvalidDataException)
        {
            AppLog.Exception("문장 분석 언어 모델 내려받기 실패", ex);
            _message.Text = "내려받지 못했습니다 — " + ex.Message + "\n인터넷 연결과 디스크 공간을 확인하고 다시 [받기]를 누르거나, 파일을 직접 지정하세요.";
        }
        _cts = null;
        _progress.Visibility = Visibility.Collapsed;
        _download.IsEnabled = _useExisting.IsEnabled = true;
    }

    private void UseExisting()
    {
        var server = new OpenFileDialog { Title = "언어 모델 서버(llama-server.exe) 고르기", Filter = "llama-server.exe|llama-server.exe|실행 파일 (*.exe)|*.exe" };
        if (server.ShowDialog(this) != true) return;
        var model = new OpenFileDialog
        {
            Title = "언어 모델(.gguf, Qwen3-VL 8B) 고르기",
            Filter = "GGUF 모델 (*.gguf)|*.gguf",
            InitialDirectory = Path.GetDirectoryName(server.FileName),
        };
        if (model.ShowDialog(this) != true) return;
        var projector = new OpenFileDialog
        {
            Title = "그림 투영 파일(mmproj .gguf) 고르기",
            Filter = "GGUF 모델 (*.gguf)|*.gguf",
            InitialDirectory = Path.GetDirectoryName(model.FileName),
        };
        if (projector.ShowDialog(this) != true) return;
        _llm.UseExistingFiles(server.FileName, model.FileName, projector.FileName);
        _ready = _llm.ModelReady;
        Close();
    }
}
