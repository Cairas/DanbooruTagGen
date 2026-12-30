using System.IO;
using System.Net.Http;
using System.Windows;
using System.Windows.Controls;
using DanbooruTagGen.App.Services;
using DanbooruTagGen.Llm;
using Microsoft.Win32;

namespace DanbooruTagGen.App.Views.Workbench;

/// <summary>문장 분석 언어 모델(고른 모델 또는 그림 묘사 모델)이 없을 때: [받기](진행률 · 취소) / [가진 파일 지정…](처음 모델만) / [취소]. 준비되면 true.
/// 태그 분석 모델 창(<see cref="ModelSetupDialog"/>)과 같은 모양이다.</summary>
public sealed class LlmSetupDialog : Window
{
    private readonly LlmService _llm;
    private readonly LlmModelSpec _spec;
    private readonly TextBlock _message;
    private readonly ProgressBar _progress;
    private readonly Button _download;
    private readonly Button _useExisting;
    private readonly Button _cancel;
    private CancellationTokenSource? _cts;
    private bool _ready;

    private LlmSetupDialog(LlmService llm, LlmModelSpec spec)
    {
        _llm = llm;
        _spec = spec;
        bool original = IsOriginal(spec);
        Title = "문장 분석 언어 모델";
        Width = 520;
        SizeToContent = SizeToContent.Height;
        ResizeMode = ResizeMode.NoResize;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;

        _message = new TextBlock
        {
            TextWrapping = TextWrapping.Wrap,
            Text = $"{Purpose(spec)}({spec.Name}, llama.cpp, {spec.ApproxDownloadText})을 처음 한 번 내려받습니다. " +
                   "받은 파일은 이 PC에만 두고, 이미지는 어디에도 보내지 않습니다." +
                   (original ? "\n이미 가진 파일이 있으면 llama-server.exe · 모델 .gguf · mmproj .gguf를 차례로 지정해도 됩니다(NVIDIA GPU, CUDA 13 빌드)." : ""),
        };
        _progress = new ProgressBar { Height = 14, Minimum = 0, Maximum = 1, Margin = new Thickness(0, 12, 0, 0), Visibility = Visibility.Collapsed };
        _download = MakeButton("받기", isDefault: true);
        _useExisting = MakeButton("가진 파일 지정…");
        _useExisting.Visibility = original ? Visibility.Visible : Visibility.Collapsed;   // 지정한 파일은 처음 모델 자리에만 쓴다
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

    private static bool IsOriginal(LlmModelSpec spec) => spec.Id == LlmModels.Qwen3Vl8B.Id;

    internal static string Purpose(LlmModelSpec spec) =>
        LlmModels.Describers.Contains(spec) ? "그림을 자세히 묘사하는 모델" : "그림을 읽어 전제·장면 문장을 만드는 언어 모델";

    /// <summary>모델마다 무엇이 다른지 한 줄(문장 분석 창의 모델 고르기 · 언어 모델 창). 쓰던 순서가 아니라 성격으로 말한다.</summary>
    internal static string About(LlmModelSpec spec) =>
        spec.Id == LlmModels.Qwen3Vl8B.Id ? "기본: 자세함과 속도의 균형"
        : spec.Id == LlmModels.Qwen35_9B.Id ? "8B의 다음 세대: 조금 더 크고, 이 앱에서는 덜 써 봄"
        : spec.Id == LlmModels.Qwen3Vl4B.Id ? "가볍고 빠름: 게임과 함께 써도 여유, 대신 덜 자세함"
        : spec.Id == LlmModels.Qwen35_9BUncensored.Id ? "거절 없앤 개인 판(공식 아님), 아직 안 써 봄"
        : spec.Id == LlmModels.Qwen3Vl8BUncensored.Id ? "기본 8B의 거절 없앤 개인 판(공식 아님)"
        : spec.Id == LlmModels.JoyCaption.Id ? "그림 묘사만: 길고 자세히 묘사, 대사는 잘 못 읽음"
        : spec.Id == LlmModels.ToriiGate.Id ? "그림 묘사만: 애니 · 성인 그림을 거절 없이, 가볍고 빠름"
        : Purpose(spec);

    /// <summary>모델이 준비됐으면(이미 있었거나 받았거나 지정했으면) true. <paramref name="spec"/>이 없으면 글을 쓰는 모델(<see cref="LlmService.Writer"/>).</summary>
    public static bool EnsureReady(Window? owner, LlmService llm, LlmModelSpec? spec = null)
    {
        spec ??= llm.Writer;
        if (llm.IsReady(spec)) return true;
        var dialog = new LlmSetupDialog(llm, spec) { Owner = owner ?? Application.Current.MainWindow };
        dialog.ShowDialog();
        return dialog._ready;
    }

    /// <summary>문장 분석에 쓸 모델이 모두 준비됐으면 true: 글을 쓰는 모델, 그림 묘사를 켰으면(<paramref name="caption"/>) 고른 묘사 모델(<see cref="LlmService.CaptionModel"/>)도.</summary>
    public static bool EnsureReadyForReading(Window? owner, LlmService llm, bool caption) =>
        EnsureReady(owner, llm) && (!caption || EnsureReady(owner, llm, llm.CaptionModel));

    /// <summary>서버가 켜지지 않았을 때(파일 손상 · 맞지 않는 빌드 · CUDA 오류): 이유(서버 로그 끝)를 보이고 다시 받거나 다른 파일을 지정하게 한다. 고쳤으면 true.
    /// 처음 모델(Qwen3-VL 8B)이 아니면 받기 창 대신 알림만 — 다시 받아도 낫지 않을 때가 많다(서버 판이 그 모델을 모를 수 있다).</summary>
    public static bool Repair(Window? owner, LlmService llm, string reason, LlmModelSpec? spec = null)
    {
        spec ??= llm.Writer;
        if (!IsOriginal(spec))
        {
            ChoiceDialog.Ask(owner ?? Application.Current.MainWindow, "문장 분석 언어 모델", RepairText(spec) + "\n\n서버가 남긴 말: " + reason, 0, "확인");
            return false;
        }
        var dialog = new LlmSetupDialog(llm, spec) { Owner = owner ?? Application.Current.MainWindow };
        dialog._message.Text = $"언어 모델 서버를 켜지 못했습니다 — {reason}\n" +
                               $"[받기]로 빠진 파일을 다시 받거나({spec.ApproxDownloadText} 중 없는 것만), 맞는 파일을 지정하세요. " +
                               "자세한 내용은 로그 폴더의 llama-server.log에 있습니다.";
        dialog.ShowDialog();
        return dialog._ready;
    }

    /// <summary>처음 모델이 아닌 모델을 켜지 못했을 때 알리는 말.</summary>
    internal static string RepairText(LlmModelSpec spec) =>
        $"{spec.Name}을(를) 켜지 못했습니다 — 이 서버 판이 이 모델을 지원하지 않거나 파일이 손상됐을 수 있습니다. " +
        "[문장 분석]에서 다른 모델로 바꿔 보세요. 자세한 내용은 로그 폴더의 llama-server.log에 있습니다.";

    private async Task DownloadAsync()
    {
        _cts = new CancellationTokenSource();
        _download.IsEnabled = _useExisting.IsEnabled = false;
        _progress.Visibility = Visibility.Visible;
        _message.Text = "내려받는 중… (창을 닫거나 [취소]를 누르면 멈춥니다. 다 받은 파일은 다음에 다시 받지 않습니다)";
        try
        {
            await _llm.DownloadAsync(_spec, new Progress<double>(p => _progress.Value = p), _cts.Token);
            _ready = _llm.IsReady(_spec);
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
        _ready = _llm.IsReady(_spec);
        Close();
    }
}
