using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using DanbooruTagGen.App.ViewModels.Workbench;
using DanbooruTagGen.Core.Generation;
using DanbooruTagGen.Core.Workbench;

namespace DanbooruTagGen.App.Views.Workbench;

/// <summary>[다양성 점검] 보고서: 천 줄을 뽑아 잰 장면 비율 · 문장 조합 · 거의 같은 문장과, 지금 걸리는 안내(고치기 버튼).
/// 열어 둔 채 고치고 [다시 재기]하는 보조 창(모달 아님, 하나만). 재는 것은 레시피 복사본으로 — 재는 동안 편집해도 된다.</summary>
public sealed class VarietyWindow : Window
{
    private readonly WorkbenchViewModel _vm;
    private readonly StackPanel _body = new() { Margin = new Thickness(14, 4, 14, 4) };
    private readonly TextBlock _status = new() { TextWrapping = TextWrapping.Wrap, Foreground = Brushes.Gray, Margin = new Thickness(14, 12, 14, 6) };
    private readonly Button _again = new() { Content = "다시 재기", Padding = new Thickness(12, 3, 12, 3), Margin = new Thickness(0, 0, 6, 0) };
    private CancellationTokenSource? _cts;

    public VarietyWindow(WorkbenchViewModel vm, Window? owner)
    {
        _vm = vm;
        Title = "다양성 점검";
        Width = 520;
        Height = 640;
        MinWidth = 360;
        MinHeight = 300;
        ShowInTaskbar = false;
        Owner = owner;
        GuideWindow.PlaceBeside(this, owner, shift: 36);

        _again.ToolTip = "지금 레시피로 다시 뽑아 잽니다.";
        _again.Click += async (_, _) => await MeasureAsync();
        var close = new Button { Content = "닫기", Padding = new Thickness(12, 3, 12, 3), IsCancel = true };
        close.Click += (_, _) => Close();
        var buttons = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 6, 14, 12) };
        buttons.Children.Add(_again);
        buttons.Children.Add(close);

        var root = new DockPanel();
        DockPanel.SetDock(_status, Dock.Top);
        DockPanel.SetDock(buttons, Dock.Bottom);
        root.Children.Add(_status);
        root.Children.Add(buttons);
        root.Children.Add(new ScrollViewer { Content = _body, VerticalScrollBarVisibility = ScrollBarVisibility.Auto });
        Content = root;

        Loaded += async (_, _) => await MeasureAsync();
        Closed += (_, _) => _cts?.Cancel();
    }

    /// <summary>지금 레시피로 다시 잰다(하던 것은 멈춘다). 재는 동안 [다시 재기]는 꺼진다.</summary>
    internal async Task MeasureAsync()
    {
        _cts?.Cancel();
        var cts = _cts = new CancellationTokenSource();
        _again.IsEnabled = false;
        _status.Text = $"{VarietyCheck.SampleLines:N0}줄을 뽑아 재는 중…";
        try
        {
            var report = await _vm.MeasureVarietyAsync(cts.Token);
            if (cts.IsCancellationRequested) return;
            ShowReport(report);
            _status.Text = $"{report.Lines:N0}줄을 뽑아 잰 결과 — 고친 뒤 [다시 재기]를 누르세요.";
        }
        catch (OperationCanceledException)
        {
        }
        catch (Exception ex) when (ex is GenerationValidationException or InvalidOperationException)
        {
            if (cts.IsCancellationRequested) return;
            _body.Children.Clear();
            _body.Children.Add(Line($"잴 수 없습니다 — {ex.Message}"));
            _status.Text = "레시피를 고친 뒤 [다시 재기]를 누르세요.";
        }
        finally
        {
            if (_cts == cts) _again.IsEnabled = true;
        }
    }

    private void ShowReport(VarietyReport report)
    {
        _body.Children.Clear();

        if (report.Hints.Count > 0)
        {
            Section("지금 걸리는 것");
            foreach (var hint in report.Hints) AddHint(hint);
        }

        Section("장면별 비율");
        if (report.Scenes.Count == 0) _body.Children.Add(Line("켜진 장면 카드가 없습니다."));
        foreach (var bundle in report.Scenes.GroupBy(s => s.Bundle))
        {
            _body.Children.Add(Line(bundle.Key, bold: true));
            foreach (var scene in bundle) _body.Children.Add(Line($"   {scene.Scene} — {scene.Percent:0.#}%"));
        }

        if (!report.HasSentences)
        {
            Section("문장");
            _body.Children.Add(Line("문장이 없는 레시피입니다."));
            return;
        }

        Section("문장 조합");
        bool allDifferent = report.TopComboPercent * report.Lines / 100 <= 1.0001;
        _body.Children.Add(Line(allDifferent
            ? $"뽑은 {report.Lines:N0}줄의 문장 조합이 모두 다릅니다."
            : $"문장만 보면 사실상 {report.SentenceCombos:N0}가지 · 가장 흔한 조합이 {report.TopComboPercent:0.#}%"));
        if (report.ComboHint is { } combo) AddHint(combo);

        Section("거의 같은 문장");
        if (report.Similar.Count == 0) _body.Children.Add(Line("없음"));
        foreach (var pair in report.Similar)
        {
            _body.Children.Add(Line($"{pair.WhereA}  ↔  {pair.WhereB}  (낱말 겹침 {pair.Overlap:P0})", bold: true));
            _body.Children.Add(Line("   " + pair.TextA, muted: true));
            _body.Children.Add(Line("   " + pair.TextB, muted: true));
        }
    }

    private void AddHint(VarietyHint hint)
    {
        _body.Children.Add(Line("⚠ " + hint.Text));
        var fixes = _vm.FixButtons(hint);
        if (fixes.Count == 0) return;
        var row = new WrapPanel { Margin = new Thickness(0, 2, 0, 6) };
        foreach (var fix in fixes)
            row.Children.Add(new Button { Content = fix.Label, Command = fix.Command, Padding = new Thickness(10, 2, 10, 2), Margin = new Thickness(0, 0, 6, 0) });
        _body.Children.Add(row);
    }

    private void Section(string title) =>
        _body.Children.Add(new TextBlock { Text = title, FontWeight = FontWeights.Bold, FontSize = 14, Margin = new Thickness(0, 12, 0, 4) });

    private static TextBlock Line(string text, bool bold = false, bool muted = false) => new()
    {
        Text = text,
        TextWrapping = TextWrapping.Wrap,
        FontWeight = bold ? FontWeights.SemiBold : FontWeights.Normal,
        Foreground = muted ? Brushes.Gray : SystemColors.ControlTextBrush,
        Margin = new Thickness(0, 1, 0, 1),
    };
}
