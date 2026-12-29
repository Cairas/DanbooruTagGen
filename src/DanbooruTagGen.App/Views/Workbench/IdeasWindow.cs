using System.Diagnostics;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using DanbooruTagGen.App.Services;
using DanbooruTagGen.Core.Workbench.Writing;

namespace DanbooruTagGen.App.Views.Workbench;

/// <summary>[표현 제안…](설계 2026-12-25, 부가 표현 — 앱 쪽): 모델이 이 컨셉에 아직 없는 표현을 이름 · 요청 · 자리로 제안하고,
/// 사람이 하나를 고르면 문장 만들기가 그 요청과 자리로 채워진다. 넣는 것은 늘 후보를 보고 고른 문장이다(자율 정책 C).
/// [다시 제안]은 이미 보인 이름을 빼고 새로 받는다 — 새 제안은 위에, 앞서 받은 제안은 아래에 흐리게 남아 그것도 고를 수 있다.
/// 못 읽은 답 · 모델 오류는 한국어 한 줄로 알리고 보인 제안은 그대로 둔다.</summary>
public sealed class IdeasWindow : Window
{
    internal const string AgainText = "다시 제안";
    internal const string AllForeignText = "제안이 한국어가 아닌 말(중국어 등)로 와서 모두 뺐습니다.";
    internal const string UseText = "이걸로";
    internal const string OlderText = "앞서 받은 제안";

    /// <param name="shown">이미 보인 제안 이름 — 다시 받을 때 빼라고 알린다.</param>
    public delegate Task<WriterCall<IdeasResult>> Fetch(IReadOnlyCollection<string> shown, CancellationToken ct);

    private readonly Fetch _fetch;
    private readonly IReadOnlyList<ExpressionIdea> _earlier;
    private readonly StackPanel _list = new();
    private readonly TextBlock _status = new() { TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 8, 0, 0), MinHeight = 18 };
    private readonly Button _again = new() { Content = AgainText, Padding = new Thickness(12, 2, 12, 2), Margin = new Thickness(0, 0, 6, 0),
        ToolTip = "지금 보이는 제안은 빼고 새로 받습니다. 앞서 받은 제안은 아래에 남습니다." };
    private readonly HashSet<string> _shown = new(StringComparer.Ordinal);
    private readonly TextBlock _olderNote = new() { Text = OlderText + " — 이것도 고를 수 있습니다", Foreground = Brushes.Gray, FontSize = 11,
        Margin = new Thickness(0, 12, 0, 2) };
    private CancellationTokenSource? _cts;

    /// <param name="earlier">앞서 받고 아직 고르지 않은 제안(문장 만들기 창이 기억한다) — 있으면 모델에 묻지 않고 그것부터 보인다.</param>
    public IdeasWindow(Fetch fetch, IReadOnlyList<ExpressionIdea>? earlier = null)
    {
        _fetch = fetch;
        _earlier = earlier ?? [];
        Title = "표현 제안";
        Width = 620;
        Height = 520;
        MinWidth = 460;
        MinHeight = 320;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        ShowInTaskbar = false;

        var intro = new TextBlock
        {
            Text = "이 컨셉에 아직 없는 표현을 모델이 제안합니다. 하나를 고르면 문장 만들기에 그 요청과 자리(새 변주 축 · 새 장면 카드)가 채워집니다 — " +
                   "요청은 고쳐 써도 되고, 넣는 것은 후보를 보고 고른 문장뿐입니다. 여자의 생김새 · 나이 낱말이 든 제안은 보이지 않습니다.",
            TextWrapping = TextWrapping.Wrap, Foreground = Brushes.Gray, Margin = new Thickness(0, 0, 0, 8),
        };
        var close = new Button { Content = "닫기", IsCancel = true, Padding = new Thickness(12, 2, 12, 2) };
        var buttons = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 8, 0, 0) };
        buttons.Children.Add(_again);
        buttons.Children.Add(close);
        var bottom = new StackPanel();
        bottom.Children.Add(_status);
        bottom.Children.Add(buttons);

        var root = new DockPanel { Margin = new Thickness(14) };
        DockPanel.SetDock(intro, Dock.Top);
        DockPanel.SetDock(bottom, Dock.Bottom);
        root.Children.Add(intro);
        root.Children.Add(bottom);
        root.Children.Add(new ScrollViewer { Content = _list, VerticalScrollBarVisibility = ScrollBarVisibility.Auto });
        Content = root;

        _again.Click += (_, _) => Again();
        Loaded += (_, _) =>
        {
            if (_earlier.Count > 0) ShowEarlier();
            else Again();
        };
        Closing += (_, _) => _cts?.Cancel();
    }

    /// <summary>모델이 켜져 있는가(받기 전에 본다 — 꺼져 있었으면 걸린 시간에 켜기 포함이라고 붙인다). 없으면 붙이지 않는다.</summary>
    public Func<bool>? IsModelOn { get; init; }

    /// <summary>모델이 마지막으로 켜진 때(UTC) — 알면 걸린 시간에서 켜는 시간을 나눈다. 없으면 "켜기 포함"만.</summary>
    public Func<DateTime?>? ModelReadyAt { get; init; }

    /// <summary>[이걸로]로 닫았으면 그 제안. 닫았으면 null.</summary>
    public ExpressionIdea? Chosen { get; private set; }

    /// <summary>하던 받기(화면 점검과 문장 만들기 창이 기다린다). 예외를 내지 않는다.</summary>
    public Task Pending { get; private set; } = Task.CompletedTask;

    /// <summary>보이는 제안(화면 점검용).</summary>
    internal IReadOnlyList<ExpressionIdea> Shown => _list.Children.OfType<FrameworkElement>().Select(e => e.Tag).OfType<ExpressionIdea>().ToList();

    internal void Again()
    {
        if (_cts is not null) return;
        Pending = FetchAsync();
    }

    private async Task FetchAsync()
    {
        var cts = new CancellationTokenSource();
        _cts = cts;
        _again.IsEnabled = false;
        _status.Text = "제안 받는 중… (모델이 꺼져 있으면 켜는 데 수십 초)";
        bool started = IsModelOn?.Invoke() == false;
        var asked = DateTime.UtcNow;
        var watch = Stopwatch.StartNew();
        try
        {
            var call = await _fetch(_shown.ToList(), cts.Token);
            if (cts.IsCancellationRequested) return;
            // 무엇을 기준으로 제안했는지(설계 2026-12-29 AG)는 걸린 시간 뒤 제 줄에
            _status.Text = Show(call) + " " + WriterReport.Took(watch.Elapsed, started, WriterReport.Warm(asked, ModelReadyAt?.Invoke()))
                           + (call.Value is { Basis.Length: > 0 } got ? Environment.NewLine + got.Basis : "");
        }
        catch (OperationCanceledException) when (cts.IsCancellationRequested)
        {
            // 창을 닫았다
        }
        catch (Exception ex)
        {
            // 문장 만들기 창과 같이: 기록하고 한 줄로 알린다(보인 제안은 그대로)
            AppLog.Exception("표현 제안 오류", ex);
            WriterLog.Append("ideas error: " + ex);
            if (!cts.IsCancellationRequested) _status.Text = "알 수 없는 오류로 제안을 받지 못했습니다 — " + ex.Message;
        }
        finally
        {
            if (_cts == cts) _cts = null;
            cts.Dispose();
            _again.IsEnabled = true;
        }
    }

    private void ShowEarlier()
    {
        foreach (var idea in _earlier)
        {
            _shown.Add(idea.Label);
            _list.Children.Add(RowOf(idea));
        }
        _status.Text = $"{OlderText} {_earlier.Count}개 — 하나를 고르거나 [다시 제안]으로 새로 받으세요.";
    }

    /// <summary>받은 것을 보이고 상태 줄 글을 돌려준다. 실패면 보인 제안은 그대로 둔다.</summary>
    private string Show(WriterCall<IdeasResult> call)
    {
        if (call.Value is not { } result) return call.Error ?? "제안을 받지 못했습니다.";
        if (result.Failure != WriterFailure.None) return "모델의 답을 읽지 못했습니다 — [다시 제안]을 눌러 보세요.";
        int other = Math.Max(0, result.Dropped - result.NotKorean);
        string dropped = (other > 0 ? $" {other}개는 이미 있는 이름이거나 생김새 · 나이 낱말이 들어 뺐습니다." : "")
            + (result.NotKorean > 0 && result.Ideas.Count > 0 ? $" 한국어가 아닌 말(중국어 등)로 온 {result.NotKorean}개는 뺐습니다." : "");
        if (result.Ideas.Count == 0)
            return (result.NotKorean > 0 ? AllForeignText : "보일 제안이 없습니다.") + dropped + $" [{AgainText}]을 눌러 보세요.";
        var older = _list.Children.OfType<UIElement>().Where(e => !ReferenceEquals(e, _olderNote)).ToList();
        _list.Children.Clear();
        foreach (var idea in result.Ideas)
        {
            _shown.Add(idea.Label);
            _list.Children.Add(RowOf(idea));
        }
        if (older.Count > 0)
        {
            _list.Children.Add(_olderNote);
            foreach (var row in older)
            {
                row.Opacity = 0.7;
                _list.Children.Add(row);
            }
        }
        return $"제안 {result.Ideas.Count}개 — 하나를 고르세요.{dropped}" + (older.Count > 0 ? " 앞서 받은 제안은 아래에 있습니다." : "");
    }

    private Border RowOf(ExpressionIdea idea)
    {
        var use = new Button { Content = UseText, Tag = idea, Padding = new Thickness(10, 2, 10, 2), VerticalAlignment = VerticalAlignment.Center,
            Margin = new Thickness(8, 0, 0, 0), ToolTip = "문장 만들기에 이 요청과 자리를 채웁니다." };
        use.Click += (_, _) => Choose(idea);
        var head = new WrapPanel();
        head.Children.Add(new TextBlock { Text = idea.Label, FontWeight = FontWeights.SemiBold, Margin = new Thickness(0, 0, 10, 0) });
        head.Children.Add(new TextBlock { Text = PlaceText(idea.Place), Foreground = Brushes.Gray, FontSize = 11, VerticalAlignment = VerticalAlignment.Center });
        var body = new StackPanel();
        body.Children.Add(head);
        body.Children.Add(new TextBlock { Text = idea.Request, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 2, 0, 0) });
        // 왜 이 컨셉에 맞는지(설계 2026-12-29 AG) — 없으면 줄을 두지 않는다
        if (idea.Why.Length > 0)
            body.Children.Add(new TextBlock { Text = idea.Why, TextWrapping = TextWrapping.Wrap, Foreground = Brushes.Gray, FontSize = 11, Margin = new Thickness(0, 2, 0, 0) });
        var dock = new DockPanel();
        DockPanel.SetDock(use, Dock.Right);
        dock.Children.Add(use);
        dock.Children.Add(body);
        return new Border
        {
            Tag = idea, Child = dock, Padding = new Thickness(4, 6, 4, 8),
            BorderBrush = new SolidColorBrush(Color.FromRgb(0xE4, 0xE4, 0xE4)), BorderThickness = new Thickness(0, 0, 0, 1),
        };
    }

    internal static string PlaceText(IdeaPlace place) => place == IdeaPlace.Card ? "새 장면 카드" : "새 변주 축";

    internal void Choose(ExpressionIdea idea)
    {
        Chosen = idea;
        _cts?.Cancel();
        Close();
    }
}
