using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using DanbooruTagGen.App.Services;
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

    // 어긋난 조합 찾기(언어 모델) — 다시 재기와 따로 돈다. 결과는 직전 확인 그대로 남는다.
    private readonly Button _findClashes = new() { Content = FindText, Padding = new Thickness(12, 3, 12, 3), HorizontalAlignment = HorizontalAlignment.Left, Margin = new Thickness(0, 4, 0, 4) };
    private readonly TextBlock _clashStatus = Line("", muted: true);
    private readonly StackPanel _clashBox = new();
    private CancellationTokenSource? _clashCts;
    private const string FindText = "어긋난 조합 찾기";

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
        _findClashes.ToolTip = "장면 카드와 변주 축 문장이 한 그림에서 부딪히는 조합(누운 장면 + 뒤에서 받는 체위 같은 것)을 로컬 언어 모델로 찾습니다. 여러 줄을 한꺼번에 물어 보통 1분 안쪽이고, 모델을 처음 켤 때는 조금 더 걸립니다.";
        _findClashes.Click += async (_, _) => await FindClashesAsync();
        var clashPanel = new StackPanel { Margin = new Thickness(14, 0, 14, 8) };
        clashPanel.Children.Add(Header("어긋난 조합"));
        clashPanel.Children.Add(Line("모순 규칙은 태그 이름만 봐서 문장끼리 부딪히는 것은 못 잡습니다. 지금 구성으로 줄을 뽑아 언어 모델에게 묻습니다.", muted: true));
        clashPanel.Children.Add(_findClashes);
        clashPanel.Children.Add(_clashStatus);
        clashPanel.Children.Add(_clashBox);
        var scroll = new StackPanel();
        scroll.Children.Add(_body);
        scroll.Children.Add(clashPanel);
        root.Children.Add(new ScrollViewer { Content = scroll, VerticalScrollBarVisibility = ScrollBarVisibility.Auto });
        Content = root;

        Loaded += async (_, _) => await MeasureAsync();
        Closed += (_, _) => { _cts?.Cancel(); _clashCts?.Cancel(); };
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

    /// <summary>[어긋난 조합 찾기] — 도는 중에 다시 누르면 멈춘다.</summary>
    private async Task FindClashesAsync()
    {
        if (_clashCts is { } running) { running.Cancel(); return; }
        var cts = _clashCts = new CancellationTokenSource();
        _findClashes.Content = "멈추기";
        _clashBox.Children.Clear();
        var status = new Progress<string>(s => _clashStatus.Text = s);
        try
        {
            var (result, sampled, stopped) = await _vm.CheckCoherenceAsync(status, cts.Token);
            ShowClashes(result, sampled, stopped);
        }
        catch (OperationCanceledException) { _clashStatus.Text = "멈췄습니다."; }
        catch (Exception ex) when (ex is GenerationValidationException or InvalidOperationException)
        {
            _clashStatus.Text = $"확인할 수 없습니다 — {ex.Message}";
        }
        catch (Exception ex)
        {
            // 클릭 처리기(async void) 밖으로 새면 앱이 죽는다 — 까닭만 보이고 기록한다
            AppLog.Exception("어긋난 조합 찾기 오류", ex);
            _clashStatus.Text = "알 수 없는 오류로 멈췄습니다 — " + ex.Message;
        }
        finally
        {
            _clashCts = null;
            _findClashes.Content = FindText;
            cts.Dispose();
        }
    }

    private void ShowClashes(CoherenceResult? result, int sampled, string? stopped)
    {
        _clashBox.Children.Clear();
        if (result is null) { _clashStatus.Text = $"확인하지 못했습니다 — {stopped ?? "결과 없음"}"; return; }
        if (sampled == 0) { _clashStatus.Text = "물어볼 조합이 없습니다(조각이 둘 이상인 줄이 없음)."; return; }
        var unread = result.Unread > 0 ? $" 답을 읽지 못한 것 {result.Unread}개는 빠졌습니다." : "";
        if (result.Clashes.Count == 0)
        {
            _clashStatus.Text = $"{result.Checked}줄을 확인했고 어긋난 조합을 찾지 못했습니다.{unread}";
            return;
        }
        _clashStatus.Text = $"{result.Checked}줄을 확인해 {result.Clashes.Count}가지를 찾았습니다.{unread} 언어 모델의 판단이라 틀릴 수 있습니다.";
        foreach (var clash in result.Clashes)
        {
            _clashBox.Children.Add(Line($"⚠ {clash.A.Where}  ↔  {clash.B.Where} — {clash.Why} ({clash.Lines}줄)", bold: true));
            _clashBox.Children.Add(Line("   " + clash.A.Text, muted: true));
            _clashBox.Children.Add(Line("   " + clash.B.Text, muted: true));
            var go = new WrapPanel { Margin = new Thickness(12, 2, 0, 6) };
            go.Children.Add(GoButton(clash.A));
            go.Children.Add(GoButton(clash.B));
            _clashBox.Children.Add(go);
        }
        _clashBox.Children.Add(Line("고칠 때: 한쪽 문장을 바꾸거나, 체위처럼 겹치는 내용은 장면 카드와 변주 축 중 한곳에만 둡니다.", muted: true));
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

    private void Section(string title) => _body.Children.Add(Header(title));

    /// <summary>[→ 그 자리]: 작업대에서 그 카드 · 축 줄 · 고정 줄로 가서 잠깐 표시한다. 확인한 뒤 고쳐져 못 찾으면 그렇다고 알린다.</summary>
    private Button GoButton(LinePart part)
    {
        var button = new Button
        {
            Content = new TextBlock { Text = "→ " + part.Where, TextTrimming = TextTrimming.CharacterEllipsis, MaxWidth = 220 },
            Padding = new Thickness(8, 1, 8, 1),
            Margin = new Thickness(0, 0, 6, 0),
            ToolTip = "작업대에서 이 자리로 가서 잠깐 테두리를 칠합니다.",
        };
        button.Click += (_, _) =>
        {
            if (_vm.Reveal(part)) { Owner?.Activate(); return; }
            _clashStatus.Text = $"'{part.Where}' 자리를 찾지 못했습니다 — 확인한 뒤 이름이 바뀌었거나 지워졌습니다. [{FindText}]를 다시 눌러 주세요.";
        };
        return button;
    }

    private static TextBlock Header(string title) => new() { Text = title, FontWeight = FontWeights.Bold, FontSize = 14, Margin = new Thickness(0, 12, 0, 4) };

    private static TextBlock Line(string text, bool bold = false, bool muted = false) => new()
    {
        Text = text,
        TextWrapping = TextWrapping.Wrap,
        FontWeight = bold ? FontWeights.SemiBold : FontWeights.Normal,
        Foreground = muted ? Brushes.Gray : SystemColors.ControlTextBrush,
        Margin = new Thickness(0, 1, 0, 1),
    };
}
