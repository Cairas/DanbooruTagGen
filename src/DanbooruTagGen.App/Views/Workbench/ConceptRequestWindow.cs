using System.ComponentModel;
using System.Diagnostics;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Data;
using System.Windows.Input;
using System.Windows.Media;
using DanbooruTagGen.App.Services;
using DanbooruTagGen.App.ViewModels.Fixing;
using DanbooruTagGen.App.ViewModels.Workbench;
using DanbooruTagGen.App.Views.Fixing;
using DanbooruTagGen.Core.Fixing;
using DanbooruTagGen.Core.Workbench.Reading;
using DanbooruTagGen.Core.Workbench.Writing;

namespace DanbooruTagGen.App.Views.Workbench;

/// <summary>[모두에 요청…](설계 2026-12-25): 컨셉의 문장을 자리별로 보이고, 위의 말 하나를 체크한 줄에 보낸다.
/// 줄마다 손으로 고치기 · [다시 받기] · 말로 고치기 · ↶는 칩의 [고치기…]와 같다. [넣기]면 바뀌고 체크한 줄만, 닫거나 [취소]면 아무것도 넣지 않는다.
/// 보내기는 세션 한 번 사용 안에서 여러 줄을 동시에(설계 2026-12-25 B — 많아야 <see cref="ChatParallel.MaxParallel"/>줄). 묶을 수 없는 줄이 섞이면 하나씩.</summary>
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

    /// <summary>'줄' 거르기 한 줄: 살펴볼 말(<see cref="LineIssues"/>)의 종류. <see cref="Request"/>: 고르면 비어 있는 요청 칸에 채울 말.</summary>
    internal sealed record Problem(string Name, IssueKinds Kinds, string? Request)
    {
        public override string ToString() => Name;
    }

    // 이름은 [그림대로 보강]의 고칠 종류와 같다(ReadKindDialog).
    internal static readonly IReadOnlyList<Problem> Problems =
    [
        new("모든 줄", IssueKinds.None, null),
        new("살펴볼 말이 든 줄", IssueKinds.All, null),
        new("남은 생김새", IssueKinds.Looks, "여자의 생김새(머리 · 눈 · 피부색 · 체형 · 동물 귀 · 꼬리 등)는 빼고 나머지는 그대로"),
        new("애매한 말 · 돌려 말하기", IssueKinds.Vague, "추측 · 추상 · 돌려 말하기는 빼고, 보이는 몸과 행위를 바로 그 이름으로"),
        new("없는 것(not · without)", IssueKinds.Absent, "없는 것을 말하는 부분은 빼고 보이는 것만"),
        new("몸속 보기(x-ray 등)", IssueKinds.Inside, "몸속 보기(x-ray · 단면)는 빼고 겉에서 보이는 것만"),
    ];

    /// <summary>옷이 빼기인 컨셉(캐릭터 몫, 설계 2026-12-28 R)의 '남은 생김새' 요청 — 그 거르기는 옷 이름이 남은 줄도 보인다.</summary>
    internal const string LooksClothingRequest = "여자의 생김새(머리 · 눈 · 피부색 · 체형 · 동물 귀 · 꼬리 등)와 옷 이름은 빼고(벗은 정도는 그대로) 나머지는 그대로";

    internal const string SendText = "체크한 줄에 보내기";
    internal const string UnchangedText = "보낸 줄 중 안 바뀐 줄만 체크";

    /// <summary>[방금 바뀐 n줄 되돌리기]의 글(설계 2026-12-26 I — 마지막 보내기가 바꾼 줄 가운데 그 뒤로 그대로인 줄 수).</summary>
    internal static string UndoLastLabel(int rows) => $"방금 바뀐 {rows}줄 되돌리기";

    private readonly IReadOnlyList<ConceptRequestRow> _rows;
    /// <summary>옷이 캐릭터 몫인 컨셉 — '남은 생김새'가 옷 이름도 거르고 뺀다.</summary>
    private readonly bool _clothing;
    private readonly FixSession? _session;
    private readonly ICollectionView _view;
    private readonly ComboBox _scope = new() { ItemsSource = Scopes, SelectedIndex = 0, MinWidth = 140, Margin = new Thickness(0, 0, 8, 0) };
    private readonly ComboBox _problem = new() { ItemsSource = Problems, SelectedIndex = 0, MinWidth = 150, Margin = new Thickness(0, 0, 8, 0),
        ToolTip = "생김새 · 애매한 말처럼 살펴볼 말이 든 줄만 보입니다. 고르면 그에 맞는 요청을 채웁니다(직접 쓴 요청은 그대로)." };
    private readonly TextBox _request = new() { MaxLength = WriterPrompts.MaxRequest, MinWidth = 320, TextWrapping = TextWrapping.Wrap,
        ToolTip = "예: 더 노골적으로 / 온몸이 땀에 젖게 / 카메라를 보게 (한국어로). 체크한 줄마다 이 말로 고칩니다(Enter로 보내기)." };
    private readonly Button _send = new() { Content = SendText, Padding = new Thickness(10, 2, 10, 2), Margin = new Thickness(6, 0, 0, 0) };
    private readonly Button _stop = new() { Content = "멈추기", Padding = new Thickness(10, 2, 10, 2), Margin = new Thickness(6, 0, 0, 0), Visibility = Visibility.Collapsed };
    private readonly TextBlock _progress = new() { Foreground = Brushes.Gray, Margin = new Thickness(0, 6, 0, 0), TextWrapping = TextWrapping.Wrap };
    private readonly Button _unchanged;
    private readonly Button _undoLast;
    /// <summary>마지막 보내기가 줄에 쌓은 판(보내기 앞 · 답을 받은 뒤의 때) — [방금 바뀐 n줄 되돌리기]가 걷는다. 바꾼 줄이 없던 보내기는 앞 것을 그대로 둔다.</summary>
    private Dictionary<ConceptRequestRow, (FixMark Before, FixMark After)>? _lastChanged;
    private bool _updateQueued;
    private CancellationTokenSource? _bulk;
    private Task _pending = Task.CompletedTask;
    /// <summary>마지막으로 보낸 줄과 보내기 전 판 — 그 판 그대로인 줄이 '안 바뀐 줄'이다(보낸 뒤 손으로 고친 줄은 빠진다).</summary>
    private Dictionary<ConceptRequestRow, FixVersion>? _sent;

    internal ConceptRequestWindow(IReadOnlyList<ConceptRequestRow> rows, FixSession? session)
    {
        _rows = rows;
        _clothing = rows.Any(r => r.Owned.Clothing);
        _session = session;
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
        var problemLabel = new TextBlock { Text = "줄", VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 6, 0) };
        DockPanel.SetDock(problemLabel, Dock.Left);
        DockPanel.SetDock(_problem, Dock.Left);
        ask.Children.Add(scopeLabel);
        ask.Children.Add(_scope);
        ask.Children.Add(problemLabel);
        ask.Children.Add(_problem);
        ask.Children.Add(_stop);
        ask.Children.Add(_send);
        ask.Children.Add(_request);
        top.Children.Add(ask);
        var picks = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 6, 0, 0) };
        picks.Children.Add(Small("보이는 줄 모두 체크", () => SetUse(true)));
        picks.Children.Add(Small("보이는 줄 모두 끄기", () => SetUse(false)));
        picks.Children.Add(Small("바뀐 줄만 체크", () => { foreach (var r in Visible()) r.Use = r.Changed; }));
        _unchanged = Small(UnchangedText, CheckStayed);
        _unchanged.ToolTip = "마지막에 보낸 줄 가운데 답을 못 받았거나 그대로인 줄만 체크합니다 — 그대로 다시 보내기 좋게. 보낸 적이 없으면 누를 수 없습니다.";
        picks.Children.Add(_unchanged);
        _undoLast = Small(UndoLastLabel(0), UndoLast);
        _undoLast.ToolTip = "마지막에 보내 바뀐 줄을 한 번에 보내기 전 문장으로 되돌립니다. 그 뒤로 손으로 고쳤거나 다시 받은 줄은 그대로 둡니다.";
        _undoLast.Visibility = Visibility.Collapsed;
        picks.Children.Add(_undoLast);
        top.Children.Add(picks);
        top.Children.Add(_progress);

        _view = CollectionViewSource.GetDefaultView(rows);
        _view.Filter = o => o is ConceptRequestRow r && (SelectedScope.Places is not { } places || places.Contains(r.Sentence.Place))
            && (SelectedProblem.Kinds == IssueKinds.None || r.Issues.Only(SelectedProblem.Kinds).Any);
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
        _problem.SelectionChanged += (_, _) => ProblemChanged();
        _request.TextChanged += (_, _) => Update();
        _request.PreviewKeyDown += (_, e) =>
        {
            // 문장 만들기 창과 같이: 요청 칸에서 Enter면 보낸다(Ctrl+Enter는 [넣기])
            if (e.Key != Key.Enter || Keyboard.Modifiers != ModifierKeys.None) return;
            e.Handled = true;
            if (_send.IsEnabled) _ = SendAsync();
        };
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
        {
            row.PropertyChanged += (_, e) => { if (e.PropertyName == nameof(ConceptRequestRow.Use)) Update(); };
            row.Fix.VersionChanged += _ => QueueUpdate();   // 되돌릴 줄 수(수백 줄이 바뀌어도 한 번)
        }
        int issues = rows.Count(r => r.HasNote);
        if (issues > 0) _progress.Text = $"{Problems[1].Name} {issues}개 — 줄: '{Problems[1].Name}'로 모아 보고 한꺼번에 고칠 수 있습니다.";
        Update();
    }

    /// <summary>[넣기]로 닫았으면 넣을 줄(바뀌고 체크한 것). 닫거나 취소면 null.</summary>
    internal IReadOnlyList<ConceptRequestRow>? Chosen { get; private set; }

    /// <summary>하던 보내기(화면 점검이 기다린다).</summary>
    internal Task Pending => _pending;

    private Scope SelectedScope => _scope.SelectedItem as Scope ?? Scopes[0];

    private Problem SelectedProblem => _problem.SelectedItem as Problem ?? Problems[0];

    /// <summary>보이는 줄(화면 점검용).</summary>
    internal IReadOnlyList<ConceptRequestRow> VisibleRows => Visible();

    /// <summary>'줄'을 바꿨다: 다시 거르고, 요청 칸이 비었거나 앞서 채운 말 그대로면 이 종류의 말로 바꾼다. 몇 줄인지 알린다.</summary>
    private void ProblemChanged()
    {
        var problem = SelectedProblem;
        var request = _request.Text.Trim();
        if (request.Length == 0 || request == LooksClothingRequest || Problems.Any(p => p.Request == request)) _request.Text = RequestOf(problem) ?? "";
        _view.Refresh();
        if (_bulk is null)
            _progress.Text = problem.Kinds == IssueKinds.None ? ""
                : $"{problem.Name}: {Visible().Count}줄" + (RequestOf(problem) is not null ? " — 고칠 말을 위 칸에 채웠습니다(고쳐 써도 됩니다)." : ".");
        Update();
    }

    /// <summary>이 종류를 고르면 채울 요청 — 옷이 캐릭터 몫이면 '남은 생김새'는 옷 이름도 빼라고 한다.</summary>
    private string? RequestOf(Problem problem) => problem.Kinds == IssueKinds.Looks && _clothing ? LooksClothingRequest : problem.Request;

    private List<ConceptRequestRow> Visible() => _view.Cast<ConceptRequestRow>().ToList();

    private void SetUse(bool use)
    {
        foreach (var row in Visible()) row.Use = use;
    }

    /// <summary>보이는 줄 가운데 마지막에 보냈고 아직 보내기 전 판 그대로인 줄만 체크한다.</summary>
    private void CheckStayed()
    {
        if (_sent is not { } sent) return;
        foreach (var row in Visible()) row.Use = sent.TryGetValue(row, out var before) && ReferenceEquals(before, row.Fix.Current);
    }

    private void Update()
    {
        bool busy = _bulk is not null;
        _send.IsEnabled = !busy && _request.Text.Trim().Length > 0 && Visible().Any(r => r.Use);
        _send.Visibility = busy ? Visibility.Collapsed : Visibility.Visible;
        _stop.Visibility = busy ? Visibility.Visible : Visibility.Collapsed;
        _scope.IsEnabled = !busy;
        _problem.IsEnabled = !busy;
        _unchanged.IsEnabled = !busy && _sent is not null;
        int undoable = UndoableCount();
        _undoLast.Content = UndoLastLabel(undoable);
        _undoLast.IsEnabled = !busy && undoable > 0;
        _undoLast.Visibility = undoable > 0 ? Visibility.Visible : Visibility.Collapsed;
    }

    private void QueueUpdate()
    {
        if (_updateQueued) return;
        _updateQueued = true;
        Dispatcher.BeginInvoke(() =>
        {
            _updateQueued = false;
            Update();
        }, System.Windows.Threading.DispatcherPriority.Background);
    }

    private int UndoableCount() => _lastChanged?.Count(p => p.Key.Fix.History.CanUndoTo(p.Value.Before, p.Value.After)) ?? 0;

    /// <summary>[방금 바뀐 n줄 되돌리기](설계 2026-12-26 I): 마지막 보내기가 쌓은 판(앱이 마저 덜어 얹은 판까지)을 줄마다 한 번에 걷는다.
    /// 그 뒤로 손으로 고쳤거나 다시 받은 줄 · 바쁜 줄은 그대로. 되돌린 것은 다시 되돌리지 않는다(↶와 같이).</summary>
    internal void UndoLast()
    {
        if (_lastChanged is not { } last || _bulk is not null) return;
        _lastChanged = null;
        int undone = 0;
        foreach (var (row, (before, after)) in last)
            if (row.Fix.UndoTo(before, after)) undone++;
        _progress.Text = undone == last.Count ? $"방금 바뀐 {undone}줄을 보내기 전 문장으로 되돌렸습니다."
            : $"방금 바뀐 {last.Count}줄 중 {undone}줄을 보내기 전 문장으로 되돌렸습니다 — 그 뒤로 다시 고친 {last.Count - undone}줄은 그대로입니다.";
        Update();
    }

    /// <summary>줄이 답을 받았다 — 판을 쌓았으면 남긴다(그 뒤 손 고침은 빼게 그때).</summary>
    private static void Record(Dictionary<ConceptRequestRow, (FixMark Before, FixMark After)> changes, ConceptRequestRow row, FixMark before)
    {
        var after = row.Fix.History.Mark();
        if (row.Fix.History.CanUndoTo(before, after)) changes[row] = (before, after);
    }

    /// <summary>보이고 체크한 줄에 위의 말을 보낸다(묶을 수 있으면 여러 줄 함께). [멈추기] · [넣기] · 닫기면 답이 안 온 줄은 그대로 멈춘다.</summary>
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
        var befores = rows.Select(r => r.Fix.Current).ToList();
        _sent = rows.Select((r, i) => (r, befores[i])).ToDictionary(p => p.r, p => p.Item2);
        var marks = rows.Select(r => r.Fix.History.Mark()).ToList();
        var changes = new Dictionary<ConceptRequestRow, (FixMark Before, FixMark After)>();
        void Answered(int i) => Record(changes, rows[i], marks[i]);
        bool looks = SelectedProblem.Kinds == IssueKinds.Looks;
        bool started = _session?.IsReadyFor(LlmPhase.Text) == false;
        var asked = DateTime.UtcNow;
        var watch = Stopwatch.StartNew();
        int sent = 0;
        string? error = null;
        try
        {
            if (_session is { } session && Prepare(rows, text) is { } prepared) (sent, error) = await TogetherAsync(session, rows, prepared, cts, Answered);
            else sent = await OneByOneAsync(rows, text, cts, Answered);
        }
        catch (OperationCanceledException) when (cts.IsCancellationRequested)
        {
            // [멈추기] · [넣기] · 닫기
        }
        finally
        {
            bool stopped = cts.IsCancellationRequested;
            if (_bulk == cts) _bulk = null;
            cts.Dispose();
            int stripped = looks ? StripLooks(rows.Where((r, i) => !ReferenceEquals(befores[i], r.Fix.Current)), changes) : 0;
            int changed = rows.Where((r, i) => !ReferenceEquals(befores[i], r.Fix.Current)).Count();
            if (changes.Count > 0) _lastChanged = changes;
            var undo = changes.Count > 0 ? " " + SentenceReviewWindow.UndoHint : "";
            var took = WriterReport.Took(watch.Elapsed, started, WriterReport.Warm(asked, _session?.ReadyAt));
            _progress.Text = stopped ? $"멈췄습니다 — {rows.Count}줄 중 {sent}줄의 답을 받았고 {changed}줄이 바뀌었습니다. {took}{undo}"
                : error is not null ? $"{error} — {rows.Count}줄 중 {changed}줄이 바뀌었습니다. 답을 못 받은 줄은 그대로입니다({UnchangedText} → 다시 보내기). {took}{undo}"
                : $"{rows.Count}줄 중 {changed}줄이 바뀌었습니다. {took}{undo} 넣을 줄만 체크하고 [넣기]를 누르세요.";
            if (stripped > 0) _progress.Text += $" 모델이 남긴 {(_clothing ? "생김새 · 옷은" : "생김새는")} {stripped}줄에서 앱이 마저 덜었습니다(↶면 모델의 답).";
            Update();
        }
    }

    /// <summary>'남은 생김새'로 보내 답을 받은 줄에 아직 여자의 생김새(캐릭터 몫 — 옷 · 가슴 크기 포함, <see cref="ConceptRequestRow.Owned"/>)가 남았으면
    /// 앱이 지운 판을 얹는다(↶면 모델의 답 · 캐릭터 몫을 지웠으면 뜻은 비움 — 분석이 넣는 줄과 같은 <see cref="LineFinish"/>). 얹은 줄 수.
    /// 받은 그대로인 줄이면 얹은 판까지 [방금 바뀐 줄 되돌리기]가 걷게 <paramref name="changes"/>를 늘린다.</summary>
    private static int StripLooks(IEnumerable<ConceptRequestRow> answered, Dictionary<ConceptRequestRow, (FixMark Before, FixMark After)> changes)
    {
        int stripped = 0;
        foreach (var row in answered)
        {
            var current = row.Fix.Current;
            if (!LineIssues.Of(current.En, row.Owned).Only(IssueKinds.Looks).Any) continue;
            if (LineFinish.Line(current.En, current.Ko, row.Owned) is not { En: { } en } finished) continue;
            bool clean = changes.TryGetValue(row, out var mark) && row.Fix.History.CanUndoTo(mark.Before, mark.After);
            if (!row.Fix.Offer(new FixVersion(en, finished.Ko, FixSource.Auto))) continue;
            stripped++;
            if (clean) changes[row] = (mark.Before, row.Fix.History.Mark());
        }
        return stripped;
    }

    /// <summary>줄마다 말로 고치기를 준비한다. 하나라도 묶을 수 없으면 null.</summary>
    private static List<PreparedFix>? Prepare(IReadOnlyList<ConceptRequestRow> rows, string text)
    {
        var prepared = new List<PreparedFix>(rows.Count);
        foreach (var row in rows)
        {
            if (row.Fix.Host is not IBatchFixHost host || host.PrepareRefine(row.Fix, text) is not { } one) return null;
            prepared.Add(one);
        }
        return prepared;
    }

    /// <summary>동시에: 줄마다 기다릴 답을 하나씩 두고 줄은 평소처럼 그것을 받는다(바쁨 · ↶ · 줄의 멈추기 그대로). 묶음이 답마다 채운다.
    /// 모델을 못 쓰면 답이 오지 않은 줄에 그 문구를, 멈추면 그 줄들을 멈춘다. (답 받은 줄 수, 실패 문구).</summary>
    private async Task<(int Sent, string? Error)> TogetherAsync(FixSession session, IReadOnlyList<ConceptRequestRow> rows, IReadOnlyList<PreparedFix> prepared,
        CancellationTokenSource cts, Action<int> answered)
    {
        var replies = rows.Select(_ => new TaskCompletionSource<FixReply>(TaskCreationOptions.RunContinuationsAsynchronously)).ToArray();
        var waits = rows.Select(async (r, i) =>
        {
            await r.Fix.RefineFromAsync(ct => replies[i].Task.WaitAsync(ct));
            answered(i);   // 화면 스레드 — 줄마다 답을 받은 그때
        }).ToArray();
        int degree = ChatParallel.Degree(prepared.Max(p => p.Cost), ChatParallel.MaxParallel), got = 0;
        _progress.Text = $"보내는 중 — {rows.Count}줄을 {Together(degree)}";
        string? error = null;
        try
        {
            // 그림 읽기 차림이 받으면 하나씩 — 실제로 함께 보내는 수로 알린다
            error = await session.ManyAsync(prepared.Select(p => p.Run).ToList(), degree, (i, reply) =>
            {
                replies[i].TrySetResult(reply);
                int n = Interlocked.Increment(ref got);
                Dispatcher.BeginInvoke(() => { if (_bulk == cts) _progress.Text = $"보내는 중 {n}/{rows.Count} — {Together(Volatile.Read(ref degree))}"; });
            }, cts.Token, onStart: most =>
            {
                Volatile.Write(ref degree, most);
                Dispatcher.BeginInvoke(() => { if (_bulk == cts) _progress.Text = $"보내는 중 — {rows.Count}줄을 {Together(most)}"; });
            });
        }
        catch (OperationCanceledException) when (cts.IsCancellationRequested)
        {
            // 멈췄다 — 그때까지 받은 줄 수를 그대로 돌려준다(남은 줄은 아래에서 멈춘다)
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            AppLog.Exception("모두에 요청 실패", ex);
            error = "요청이 실패했습니다 — " + ex.Message;
        }
        finally
        {
            for (int i = 0; i < rows.Count; i++)
            {
                if (replies[i].Task.IsCompleted) continue;
                if (error is not null) replies[i].TrySetResult(FixReply.Failed(error));
                else rows[i].Fix.Stop();   // 멈췄다 — 기다리던 줄도
            }
        }
        await Task.WhenAll(waits);
        return (got, error);
    }

    /// <summary>진행 글의 "함께 보내는 수"(그림 읽는 차림이 받거나 요청이 크면 하나씩).</summary>
    internal static string Together(int most) => most > 1 ? $"{most}줄씩 함께" : "하나씩";

    /// <summary>하나씩(묶을 수 없는 줄이 섞였을 때). 답 받은 줄 수.</summary>
    private async Task<int> OneByOneAsync(IReadOnlyList<ConceptRequestRow> rows, string text, CancellationTokenSource cts, Action<int> answered)
    {
        int got = 0;
        for (int i = 0; i < rows.Count && !cts.IsCancellationRequested; i++)
        {
            _progress.Text = $"보내는 중 {i + 1}/{rows.Count} — {rows[i].Where}";
            if (await rows[i].Fix.RefineWithAsync(text)) got++;
            answered(i);
        }
        return got;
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
        var note = new FrameworkElementFactory(typeof(TextBlock));
        note.SetValue(TextBlock.ForegroundProperty, new SolidColorBrush(Color.FromRgb(0xA0, 0x60, 0x00)));
        note.SetValue(TextBlock.FontSizeProperty, 11.0);
        note.SetValue(TextBlock.TextWrappingProperty, TextWrapping.Wrap);
        note.SetValue(MarginProperty, new Thickness(0, 2, 0, 0));
        note.SetBinding(TextBlock.TextProperty, new Binding(nameof(ConceptRequestRow.Note)));
        note.SetBinding(VisibilityProperty, new Binding(nameof(ConceptRequestRow.HasNote)) { Converter = new BooleanToVisibilityConverter() });
        body.AppendChild(note);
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
