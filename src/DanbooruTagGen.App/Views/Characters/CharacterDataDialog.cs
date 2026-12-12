using System.IO;
using System.Net.Http;
using System.Windows;
using System.Windows.Controls;
using DanbooruTagGen.App.Services;
using DanbooruTagGen.Core.Characters;
using DanbooruTagGen.Llm;

namespace DanbooruTagGen.App.Views.Characters;

/// <summary>캐릭터 자료가 없을 때: [받기](진행률 · 취소) / [취소]. 받았으면 true. 뜻 비교 모델 창과 같은 모양이다.</summary>
public sealed class CharacterDataDialog : Window
{
    private readonly string _folder;
    private readonly TextBlock _message;
    private readonly ProgressBar _progress;
    private readonly Button _download;
    private CancellationTokenSource? _cts;
    private bool _ready;

    private CharacterDataDialog(string folder)
    {
        _folder = folder;
        Title = "캐릭터 자료";
        Width = 500;
        SizeToContent = SizeToContent.Height;
        ResizeMode = ResizeMode.NoResize;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;

        _message = new TextBlock
        {
            TextWrapping = TextWrapping.Wrap,
            Text = "캐릭터의 머리 · 눈 같은 특징을 찾으려면 자료(약 52 MB)가 필요합니다. 처음 한 번만 내려받고, 그 뒤로는 이 PC에서만 찾습니다 — " +
                   "적은 이름은 밖으로 나가지 않습니다.\n\n받지 않아도 특징을 직접 적거나 [새 인물 만들기]는 쓸 수 있습니다.\n\n" + CharacterDataInstaller.Attribution,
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

    public static bool EnsureReady(Window? owner, string folder)
    {
        if (CharacterData.IsInstalled(folder)) return true;
        var dialog = new CharacterDataDialog(folder) { Owner = owner ?? Application.Current.MainWindow };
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
            await CharacterDataInstaller.InstallAsync(_folder, new Progress<double>(p => _progress.Value = p), _cts.Token);
            _ready = CharacterData.IsInstalled(_folder);
            _cts = null;
            Close();
            return;
        }
        catch (OperationCanceledException)
        {
            _message.Text = "내려받기를 멈췄습니다. 다시 [받기]를 누르면 다 받은 파일은 건너뜁니다.";
        }
        catch (Exception ex) when (ex is HttpRequestException or IOException or UnauthorizedAccessException or InvalidDataException)
        {
            AppLog.Exception("캐릭터 자료 내려받기 실패", ex);
            _message.Text = "내려받지 못했습니다 — " + ex.Message + "\n인터넷 연결과 디스크 공간을 확인하고 다시 [받기]를 누르세요.";
        }
        _cts = null;
        _progress.Visibility = Visibility.Collapsed;
        _download.IsEnabled = true;
    }
}
