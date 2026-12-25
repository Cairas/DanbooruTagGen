using System.ComponentModel;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Data;
using System.Windows.Input;
using System.Windows.Media;
using DanbooruTagGen.App.Services;
using DanbooruTagGen.App.ViewModels.Workbench;
using DanbooruTagGen.App.Views.Fixing;
using DanbooruTagGen.Core.Workbench.Writing;

namespace DanbooruTagGen.App.Views.Workbench;

/// <summary>[모두에 요청…](설계 2026-12-25): 컨셉의 문장을 자리별로 보이고, 위의 말 하나를 체크한 줄에 차례로 보낸다(모델은 하나씩 받는다).
/// 줄마다 손으로 고치기 · [다시 받기] · 말로 고치기 · ↶는 칩의 [고치기…]와 같다. [넣기]면 바뀌고 체크한 줄만, 닫거나 [취소]면 아무것도 넣지 않는다.</summary>
public sealed class ConceptRequestWindow : Window
{
    /// <summary>범위 고르기 한 줄. <see cref="Places"/>가 null이면 모든 문장.</summary>
    internal sealed record Scope(string Name, ConceptPlace[]? Places)
    {
        public override string ToString() => Name;
    }

    internal static readonly IReadOnlyList<Scope> Scopes =
    [
        new("모든 문장", null), new("장면 카드", [ConceptPlace.Card]), new("변주 축", [ConceptPlace.Axis]), new("전제 · 고정 줄", [ConceptPlace.Premise, ConceptPlace.Fixed]),
    ];

    internal const string SendText = "체크한 줄에 보내기";

    private readonly IReadOnlyList<ConceptRequestRow> _rows;
    private readonly ICollectionView _view;
    private readonly ComboBox _scope = new() { ItemsSource = Scopes, SelectedIndex = 0, MinWidth = 140, Margin = new Thickness(0, 0, 8, 0) };
    private readonly TextBox _request = new() { MaxLength = WriterPrompts.MaxRequest, MinWidth = 320, TextWrapping = TextWrapping.Wrap,
        ToolTip = "예: 더 노골적으로 / 온몸이 땀에 젖게 / 카메라를 보게 (한국어로). 체크한 줄마다 이 말로 고칩니다." };
    private readonly Button _send = new() { Content = SendText, Padding = new Thickness(10, 2, 10, 2), Margin = new Thickness(6, 0, 0, 0) };
    private readonly Button _stop = new() { Content = "멈추기", Padding = new Thickness(10, 2, 10, 2), Margin = new Thickness(6, 0, 0, 0), Visibility = Visibility.Collapsed };
    private readonly TextBlock _progress = new() { Foreground = Brushes.Gray, Margin = new Thickness(0, 6, 0, 0), TextWrapping = TextWrapping.Wrap };
    private CancellationTokenSource? _bulk;
    private Task _pending = Task.CompletedTask;

    internal ConceptRequestWindow(IReadOnlyList<ConceptRequestRow> rows, FixSession? session)
    {
        _rows = rows;
        Title = $"모두에 요청 — 컨셉의 문장 {rows.Count}개";
        Width = 940;
        Height = 760;
        MinWidth = 640;
        MinHeight = 420;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        ShowInTaskbar = false;

        var top = new StackPanel { Margin = new Thickness(12, 12, 12, 6) };
        top.Children.Add(new TextBlock
        {
            Text = "컨셉에 든 문장에 같은 말을 한꺼번에 보냅니다 — 줄마다 고쳐진 결과를 보고, 넣을 줄만 체크한 채 [넣기]를 누르세요. " +
                   "여자의 생김새 · 못 쓰는 낱말은 칩의 [고치기…]와 같이 거릅니다. 세기는 그대로, Ctrl+Z 한 번에 되돌립니다.",
            TextWrapping = TextWrapping.Wrap, Foreground = Brushes.Gray, Margin = new Thickness(0, 0, 0, 8),
        });
        var ask = new DockPanel();
        var scopeLabel = new TextBlock { Text = "범위", VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 6, 0) };
        DockPanel.SetDock(scopeLabel, Dock.Left);
        DockPanel.SetDock(_scope, Dock.Left);
        DockPanel.SetDock(_stop, Dock.Right);
        DockPanel.SetDock(_send, Dock.Right);
        ask.Children.Add(scopeLabel);
        ask.Children.Add(_scope);
        ask.Children.Add(_stop);
        ask.Children.Add(_send);
        ask.Children.Add(_request);
        top.Children.Add(ask);
        var picks = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 6, 0, 0) };
        picks.Children.Add(Small("보이는 줄 모두 체크", () => SetUse(true)));
        picks.Children.Add(Small("보이는 줄 모두 끄기", () => SetUse(false)));
        picks.Children.Add(Small("바뀐 줄만 체크", () => { foreach (var r in Visible()) r.Use = r.Changed; }));
        top.Children.Add(picks);
        top.Children.Add(_progress);

        _view = CollectionViewSource.GetDefaultView(rows);
        _view.Filter = o => o is ConceptRequestRow r && (SelectedScope.Places is not { } places || places.Contains(r.Sentence.Place));
        var list = new ItemsControl { ItemsSource = _view, ItemTemplate = RowTemplate(), Template = FixRowList.Scrolling(), Margin = new Thickness(12, 0, 12, 0) };
        list.ItemsPanel = new ItemsPanelTemplate(new FrameworkElementFactory(typeof(VirtualizingStackPanel)));
        VirtualizingPanel.SetIsVirtualizing(list, true);
        VirtualizingPanel.SetVirtualizationMode(list, VirtualizationMode.Recycling);
        VirtualizingPanel.SetScrollUnit(list, ScrollUnit.Pixel);

        var bottom = new DockPanel { Margin = new Thickness(12, 8, 12, 12) };
        var ok = new Button { Content = "넣기", Padding = new Thickness(14, 2, 14, 2), Margin = new Thickness(0, 0, 6, 0), ToolTip = "바뀌고 체크한 줄만 그 자리에 넣습니다(Ctrl+Enter). 받는 중이면 멈춥니다." };
        var cancel = new Button { Content = "취소", IsCancel = true, Padding = new Thickness(14, 2, 14, 2) };
        ok.Click += (_, _) => Finish();
        var buttons = new StackPanel { Orientation = Orientation.Horizontal };
        buttons.Children.Add(ok);
        buttons.Children.Add(cancel);
        DockPanel.SetDock(buttons, Dock.Right);
        bottom.Children.Add(buttons);
        if (session is not null)
        {
            var model = new TextBlock { Foreground = Brushes.Gray, FontSize = 11, VerticalAlignment = VerticalAlignment.Center, TextWrapping = TextWrapping.Wrap };
            model.SetBinding(TextBlock.TextProperty, new Binding(nameof(FixSession.StatusText)) { Source = session });
            bottom.Children.Add(model);
        }

        var root = new DockPanel();
        DockPanel.SetDock(top, Dock.Top);
        DockPanel.SetDock(bottom, Dock.Bottom);
        root.Children.Add(top);
        root.Children.Add(bottom);
        root.Children.Add(list);
        Content = root;

        _scope.SelectionChanged += (_, _) => { _view.Refresh(); Update(); };
        _request.TextChanged += (_, _) => Update();
        _send.Click += (_, _) => _ = SendAsync();
        _stop.Click += (_, _) => StopBulk();
        PreviewKeyDown += (_, e) =>
        {
            if (e.Key != Key.Enter || Keyboard.Modifiers != ModifierKeys.Control) return;
            e.Handled = true;
            Finish();
        };
        Closing += (_, _) => StopAll();
        foreach (var row in rows)
            row.PropertyChanged += (_, e) => { if (e.PropertyName == nameof(ConceptRequestRow.Use)) Update(); };
        Update();
    }

    /// <summary>[넣기]로 닫았으면 넣을 줄(바뀌고 체크한 것). 닫거나 취소면 null.</summary>
    internal IReadOnlyList<ConceptRequestRow>? Chosen { get; private set; }

    /// <summary>하던 보내기(화면 점검이 기다린다).</summary>
    internal Task Pending => _pending;

    private Scope SelectedScope => _scope.SelectedItem as Scope ?? Scopes[0];

    private List<ConceptRequestRow> Visible() => _view.Cast<ConceptRequestRow>().ToList();

    private void SetUse(bool use)
    {
        foreach (var row in Visible()) row.Use = use;
    }

    private void Update()
    {
        bool busy = _bulk is not null;
        _send.IsEnabled = !busy && _request.Text.Trim().Length > 0 && Visible().Any(r => r.Use);
        _send.Visibility = busy ? Visibility.Collapsed : Visibility.Visible;
        _stop.Visibility = busy ? Visibility.Visible : Visibility.Collapsed;
        _scope.IsEnabled = !busy;
    }

    /// <summary>보이고 체크한 줄에 위의 말을 차례로 보낸다. [멈추기] · [넣기] · 닫기면 그 줄에서 멈춘다.</summary>
    internal Task SendAsync()
    {
        var text = _request.Text.Trim();
        var rows = Visible().Where(r => r.Use && r.Fix.CanRefine && r.Fix.En.Trim().Length > 0).ToList();
        if (text.Length == 0 || rows.Count == 0 || _bulk is not null) return Task.CompletedTask;
        return _pending = RunAsync(rows, text);
    }

    private async Task RunAsync(IReadOnlyList<ConceptRequestRow> rows, string text)
    {
        var cts = new CancellationTokenSource();
        _bulk = cts;
        Update();
        int changed = 0, i = 0;
        try
        {
            for (; i < rows.Count && !cts.IsCancellationRequested; i++)
            {
                _progress.Text = $"보내는 중 {i + 1}/{rows.Count} — {rows[i].Where}";
                var before = rows[i].Fix.Current;
                await rows[i].Fix.RefineWithAsync(text);
                if (!ReferenceEquals(before, rows[i].Fix.Current)) changed++;
            }
        }
        finally
        {
            bool stopped = cts.IsCancellationRequested;
            if (_bulk == cts) _bulk = null;
            cts.Dispose();
            _progress.Text = stopped
                ? $"멈췄습니다 — {rows.Count}줄 중 {i}줄을 보냈고 {changed}줄이 바뀌었습니다."
                : $"{rows.Count}줄 중 {changed}줄이 바뀌었습니다. 줄마다 ↶로 앞 문장으로 돌아갑니다. 넣을 줄만 체크하고 [넣기]를 누르세요.";
            Update();
        }
    }

    private void StopBulk()
    {
        if (_bulk is not { } bulk) return;
        bulk.Cancel();
        foreach (var row in _rows.Where(r => r.Fix.IsBusy)) row.Fix.Stop();
    }

    private void StopAll()
    {
        StopBulk();
        foreach (var row in _rows) row.Fix.Stop();
    }

    /// <summary>[넣기]: 하던 요청을 멈추고 바뀌고 체크한 줄을 고른다.</summary>
    internal void Finish()
    {
        StopAll();
        Chosen = _rows.Where(r => r.Use && r.Changed && r.Fix.Current.En.Trim().Length > 0).ToList();
        Close();
    }

    private static DataTemplate RowTemplate()
    {
        var border = new FrameworkElementFactory(typeof(Border));
        border.SetValue(Border.PaddingProperty, new Thickness(4, 6, 4, 8));
        border.SetValue(Border.BorderBrushProperty, new SolidColorBrush(Color.FromRgb(0xE4, 0xE4, 0xE4)));
        border.SetValue(Border.BorderThicknessProperty, new Thickness(0, 0, 0, 1));
        var dock = new FrameworkElementFactory(typeof(DockPanel));
        var use = new FrameworkElementFactory(typeof(CheckBox));
        use.SetValue(DockPanel.DockProperty, Dock.Left);
        use.SetValue(VerticalAlignmentProperty, VerticalAlignment.Top);
        use.SetValue(MarginProperty, new Thickness(0, 4, 8, 0));
        use.SetValue(FocusableProperty, false);
        use.SetValue(ToolTipProperty, "체크한 줄에 보내고, 바뀌었으면 넣습니다.");
        use.SetBinding(ToggleButton.IsCheckedProperty, new Binding(nameof(ConceptRequestRow.Use)));
        dock.AppendChild(use);
        var body = new FrameworkElementFactory(typeof(StackPanel));
        var where = new FrameworkElementFactory(typeof(TextBlock));
        where.SetValue(TextBlock.FontWeightProperty, FontWeights.SemiBold);
        where.SetValue(MarginProperty, new Thickness(0, 0, 0, 2));
        where.SetBinding(TextBlock.TextProperty, new Binding(nameof(ConceptRequestRow.Where)));
        body.AppendChild(where);
        var fix = new FrameworkElementFactory(typeof(FixRowView));
        fix.SetBinding(DataContextProperty, new Binding(nameof(ConceptRequestRow.Fix)));
        body.AppendChild(fix);
        dock.AppendChild(body);
        border.AppendChild(dock);
        return new DataTemplate { VisualTree = border };
    }

    private static Button Small(string text, Action click)
    {
        var b = new Button { Content = text, Padding = new Thickness(8, 1, 8, 1), Margin = new Thickness(0, 0, 6, 0) };
        b.Click += (_, _) => click();
        return b;
    }

    /// <summary>창을 띄워 넣을 줄을 받는다. 닫거나 취소면 null.</summary>
    public static IReadOnlyList<ConceptRequestRow>? Ask(Window? owner, IReadOnlyList<ConceptRequestRow> rows, FixSession? session)
    {
        var window = new ConceptRequestWindow(rows, session) { Owner = owner ?? Application.Current.MainWindow };
        window.ShowDialog();
        return window.Chosen;
    }
}
