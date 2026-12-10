using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using DanbooruTagGen.App.Services;

namespace DanbooruTagGen.App.Views;

/// <summary>[뜻 검색 준비]: 태그 색인을 한 번 만든다(진행 · 멈추기). 모달이 아니다 — 만드는 동안 앱을 그대로 쓴다(하나만 연다).
/// 멈추거나 창을 닫으면 만든 데까지 저장하고 다음에 이어서 한다.</summary>
public sealed class MeaningIndexWindow : Window
{
    private static MeaningIndexWindow? _open;

    private readonly MeaningService _meaning;
    private readonly IReadOnlyList<(string Name, string Text)> _docs;
    private readonly string _fingerprint;
    private readonly Action _done;
    private readonly ProgressBar _progress = new() { Height = 14, Minimum = 0, Maximum = 1, Margin = new Thickness(0, 12, 0, 0) };
    private readonly TextBlock _count = new() { Foreground = Brushes.Gray, Margin = new Thickness(0, 4, 0, 0) };
    private readonly TextBlock _status = new() { Foreground = Brushes.Gray, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 2, 0, 0) };
    private readonly Button _stop = new() { Content = "멈추기", Padding = new Thickness(12, 3, 12, 3) };
    private readonly Stopwatch _clock = new();
    private CancellationTokenSource? _cts;
    private double? _base;

    /// <summary>열려 있으면 앞으로 가져온다. 다 만들면 <paramref name="done"/>(검색을 다시 한다).</summary>
    public static void Open(Window? owner, MeaningService meaning, IReadOnlyList<(string Name, string Text)> docs, string fingerprint, Action done)
    {
        if (_open is { } window) { window.Activate(); return; }
        _open = new MeaningIndexWindow(meaning, docs, fingerprint, done) { Owner = owner };
        _open.Closed += (_, _) => _open = null;
        _open.Show();
    }

    private MeaningIndexWindow(MeaningService meaning, IReadOnlyList<(string Name, string Text)> docs, string fingerprint, Action done)
    {
        _meaning = meaning;
        _docs = docs;
        _fingerprint = fingerprint;
        _done = done;
        Title = "뜻 검색 준비";
        Width = 480;
        SizeToContent = SizeToContent.Height;
        ResizeMode = ResizeMode.NoResize;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        ShowInTaskbar = false;

        var message = new TextBlock
        {
            TextWrapping = TextWrapping.Wrap,
            Text = $"한국어 설명이 있는 태그 {docs.Count:N0}개의 뜻을 한 번 정리합니다. 그래픽 메모리를 잠깐(약 2.2GB) 써서 약 4분 걸리고, " +
                   "메모리가 모자라면 CPU로 약 30분 걸립니다. 만드는 동안 앱을 그대로 써도 됩니다. 멈추면 만든 데까지 저장해 다음에 이어서 합니다.",
        };
        _stop.Click += (_, _) =>
        {
            if (_cts is { } running) running.Cancel();
            else Close();
        };
        var row = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 14, 0, 0) };
        row.Children.Add(_stop);
        var panel = new StackPanel { Margin = new Thickness(14) };
        panel.Children.Add(message);
        panel.Children.Add(_progress);
        panel.Children.Add(_count);
        panel.Children.Add(_status);
        panel.Children.Add(row);
        Content = panel;

        Loaded += async (_, _) => await BuildAsync();
        Closing += (_, _) => _cts?.Cancel();   // 닫아도 만든 데까지 저장된다
    }

    private async Task BuildAsync()
    {
        var cts = _cts = new CancellationTokenSource();
        _clock.Start();
        var progress = new Progress<double>(ShowProgress);
        var status = new Progress<string>(s => _status.Text = s);
        try
        {
            await _meaning.BuildTagIndexAsync(_docs, _fingerprint, progress, status, cts.Token);
            _status.Text = "다 만들었습니다. 이제 한글로 검색하면 뜻으로도 찾습니다.";
            _done();
        }
        catch (OperationCanceledException) { _status.Text = "멈췄습니다 — 만든 데까지 저장했고, 다음에 [뜻 검색 준비]를 누르면 이어서 합니다."; }
        catch (Exception ex) when (ex is IOException or InvalidOperationException or UnauthorizedAccessException)
        {
            AppLog.Exception("뜻 검색 색인 만들기 실패", ex);
            _status.Text = "만들지 못했습니다 — " + ex.Message + " (만든 데까지는 저장했습니다)";
        }
        catch (Exception ex)
        {
            // 로드 처리기(async void) 밖으로 새면 앱이 죽는다 — 까닭만 보이고 기록한다
            AppLog.Exception("뜻 검색 색인 만들기 오류", ex);
            _status.Text = "알 수 없는 오류로 멈췄습니다 — " + ex.Message;
        }
        finally
        {
            _cts = null;
            cts.Dispose();
            _stop.Content = "닫기";
        }
    }

    /// <summary>개수와, 조금 지난 뒤부터 남은 시간(지금 속도로).</summary>
    private void ShowProgress(double fraction)
    {
        _base ??= fraction;   // 처음 알림은 이미 된 몫(이어 만들 때) — 속도는 그 뒤로 잰다
        _progress.Value = fraction;
        var text = $"{fraction * _docs.Count:N0} / {_docs.Count:N0}";
        double made = fraction - _base.Value;
        if (made > 0.03 && _clock.Elapsed.TotalSeconds > 10)
        {
            var left = TimeSpan.FromSeconds(_clock.Elapsed.TotalSeconds / made * (1 - fraction));
            text += left.TotalMinutes >= 1 ? $" · 남은 시간 약 {Math.Ceiling(left.TotalMinutes):0}분" : " · 곧 끝납니다";
        }
        _count.Text = text;
    }
}
