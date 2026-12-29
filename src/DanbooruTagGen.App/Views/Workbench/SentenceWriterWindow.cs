using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using DanbooruTagGen.App.Services;
using DanbooruTagGen.App.Views.Fixing;
using DanbooruTagGen.Core.Workbench.Reading;
using DanbooruTagGen.Core.Workbench.Writing;

namespace DanbooruTagGen.App.Views.Workbench;

/// <summary>넣을 자리 하나(목록에 보일 글 + 자리). 자리가 null이면 "공용 풀에 추가…" — 고르면 풀을 찾는 창을 연다.</summary>
public sealed record WriterTargetOption(string Text, WriterTarget? Target);

/// <summary>넣은 결과: 상태 문구, 다음에 고를 자리(새 축에 넣었으면 만든 그 축), 공용 풀에 넣었으면 방금 넣은 것을 빼는 일(뺀 뒤의 문구를 준다).</summary>
public sealed record WriterInserted(string Status, WriterTarget Next, Func<string>? TakeBack = null);

/// <summary>모델 호출 하나의 결과. 실패면 <see cref="Error"/>에 한국어 한 줄 — 창은 받아 둔 후보와 체크를 그대로 둔다.</summary>
public sealed record WriterCall<T>(T? Value, string? Error) where T : class;

/// <summary>창이 작업대에 맡기는 일. 맥락은 부를 때마다 지금 레시피에서 만든다(넣으면 바뀐다).</summary>
public interface ISentenceWriterHost
{
    IReadOnlyList<WriterTargetOption> Targets();
    bool IsModelOn { get; }

    /// <summary>모델이 마지막으로 켜진 때(UTC) — 걸린 시간에서 켜는 시간을 나눈다(설계 2026-12-26 E). 모르면 null.</summary>
    DateTime? ModelReadyAt => null;
    /// <summary><paramref name="showConcept"/>가 false면 모델에게 컨셉을 보이지 않는다(요청한 표현만 쓰게).</summary>
    /// <param name="onBatch">많이 받을 때 나눠 받은 묶음마다 부른다(한 번에 받으면 한 번).</param>
    Task<WriterBulkResult> CandidatesAsync(string request, WriterTarget target, bool showConcept, bool spread, IReadOnlyList<string> shown, int count,
        IReadOnlyList<string> banned, Action<WriterBatch> onBatch, CancellationToken ct);
    Task<WriterCall<RefineResult>> RefineAsync(WriterCandidate original, string instruction, string request, WriterTarget target, bool showConcept, CancellationToken ct);

    /// <summary>[다른 말로]: 피할 낱말과 같은 뜻의 다른 말(<paramref name="sentences"/>는 그 낱말이 되풀이된 지금 후보).</summary>
    Task<WriterCall<IReadOnlyList<string>>> SynonymsAsync(IReadOnlyList<string> words, IReadOnlyList<string> sentences, CancellationToken ct);

    WriterInserted Insert(WriterTarget target, IReadOnlyList<Written> sentences, double weight);

    /// <summary>"공용 풀에 추가…": 풀을 골라 그 자리를 돌려준다(그 뒤로 <see cref="Targets"/>에도 든다). 그만두면 null.</summary>
    WriterTarget? ChoosePool();

    /// <summary>자리 설명 중 작업대만 아는 것(풀을 쓰는 레시피 수). 없으면 빈 문자열.</summary>
    string PoolNote(WriteToPool pool);

    /// <summary>[표현 제안…]: 이 컨셉에 더할 표현(<see cref="ExpressionIdeas"/>). <paramref name="ask"/>는 이미 보인 제안(번호 포함 — 빼라고 알린다)과
    /// 의견 칸 글(설계 2026-12-30 AI).</summary>
    Task<WriterCall<IdeasResult>> IdeasAsync(IdeaAsk ask, CancellationToken ct);

    /// <summary>[여러 방향으로]의 방향과 컨셉 바탕 때문에 뺀 방향(설계 2026-12-29 AG). 기본: 빼지 않는다.</summary>
    WriterDirectionPlan DirectionsFor(WriterTarget target) => new(WriterDirections.For(target), []);

    /// <summary>후보 옆 표시(설계 2026-12-29 AH B): 후보마다 장면 카드 · 켜진 자세 축과 부딪히는 자세 · 장소 한 줄(<see cref="CandidateClash"/>).
    /// 견줄 것이 없으면 Value도 Error도 null(창은 아무 말도 하지 않는다). 기본: 보지 않는다.</summary>
    Task<WriterCall<ClashNotes>> ClashNotesAsync(WriterTarget target, IReadOnlyList<string> candidates, IProgress<string>? status, CancellationToken ct) =>
        Task.FromResult(new WriterCall<ClashNotes>(null, null));
}

/// <summary>말로 문장 만들기(설계: 후보 여러 개 + 한 줄 다듬기). 요청 한 줄 → 후보(영어 + 한국어 뜻) → 덜 맞는 것은 [다듬기],
/// [더 만들기]로 더 받기 → 체크한 것만 [넣기]. 넣은 뒤에도 창은 열려 있고, 넣은 후보는 목록에서 빠진다.
/// 모델 쪽 실패는 그 요청만 실패로 끝낸다. 창을 닫으면 하던 요청을 멈춘다(모델은 여는 쪽이 내린다 — <see cref="Pending"/>).</summary>
public sealed class SentenceWriterWindow : Window
{
    private const string ModelOnText = "모델: 켜짐 — 창을 닫으면 모델이 내려갑니다";
    private const string ModelOffText = "모델: 꺼짐 — [만들기]를 누르면 켭니다(처음엔 수십 초)";

    private readonly ISentenceWriterHost _host;
    private readonly ComboBox _target = new() { MinWidth = 360, DisplayMemberPath = nameof(WriterTargetOption.Text), VerticalAlignment = VerticalAlignment.Center };
    private readonly TextBlock _targetHint = Muted("");
    private readonly TextBlock _model = new() { Foreground = Brushes.Gray, VerticalAlignment = VerticalAlignment.Center, TextWrapping = TextWrapping.Wrap };
    private readonly TextBox _request = new() { MaxLength = WriterPrompts.MaxRequest, TextWrapping = TextWrapping.Wrap, MinHeight = 44, VerticalContentAlignment = VerticalAlignment.Top };
    private readonly CheckBox _concept = new() { Content = "컨셉 내용 섞기", Margin = new Thickness(0, 6, 0, 0),
        ToolTip = "끄면 모델에게 요청만 보여 줍니다 — 상태·표정 같은 표현에 컨셉의 인물·장소·물건이 섞이지 않습니다." + Environment.NewLine +
                  "켜면 컨셉 이름·전제·넣을 자리의 내용도 보여 줍니다(\"이 컨셉에 맞는 장면\" 같은 요청에). 전제는 늘 켜집니다." };
    private readonly TextBlock _conceptHint = Muted("");
    private readonly CheckBox _spread = new() { Content = "여러 방향으로", Margin = new Thickness(0, 6, 16, 0),
        ToolTip = "방향마다 하나씩 받습니다. 새 장면 카드: " + string.Join(" · ", WriterDirections.Neighbors.Select(d => d.Label)) +
                  ". 변주 축 · 장면 넓히기: " + string.Join(" · ", WriterDirections.Moment.Select(d => d.Label)) + ". 끄면 한 방향으로 고른 개수만큼." };
    /// <summary>사용자가 고른 퍼뜨리기 상태(창이 열린 동안, 자리 종류마다 기억 — 키 = 새 장면 카드인가). 처음엔 새 장면 카드만 켬:
    /// 변주 축에서 켜 두면 표정 요청에도 자세 · 카메라 · 주변이 하나씩 끼었다(사용자 시험 2026-12-09). 잠긴 자리에서는 건드리지 않는다.</summary>
    private readonly Dictionary<bool, bool> _spreadChoice = new() { [true] = true, [false] = false };
    /// <summary>후보 개수(앱을 켜 둔 동안 기억, 설계 2026-12-09).</summary>
    private static int s_count = SentenceWriter.DefaultCount;
    private readonly ComboBox _countBox = new() { Margin = new Thickness(4, 4, 0, 0), ToolTip = "한 번에 받을 후보 개수. [직접…]으로 1~100 사이를 넣습니다. 10개가 넘으면 10개씩 나눠 받아 받는 대로 보입니다(100개면 2분쯤)." };
    private readonly TextBlock _spreadCount = new() { Foreground = Brushes.Gray, Margin = new Thickness(4, 6, 0, 0), HorizontalAlignment = HorizontalAlignment.Center,
        ToolTip = "여러 방향으로를 켜면 방향마다 하나씩 받습니다. 끄면 개수를 고를 수 있습니다." };
    private bool _countUpdating;
    private static readonly Brush PickedBrush = Frozen(Color.FromRgb(0xE3, 0xF2, 0xFD));
    /// <summary>[다른 말로](사용자 승인 2026-12-09): 묶음 후보 대부분에 되풀이된 낱말을 체크칸으로 보이고, 누르면 체크한 낱말을 피해 다시 받는다.
    /// 요청한 뜻에 든 것 같은 낱말은 처음엔 체크를 꺼 둔다. 피할 낱말은 같은 요청 · 같은 자리 동안 쌓이고, 요청이나 자리가 바뀌면 비운다.</summary>
    private readonly WrapPanel _repeatWords = new() { VerticalAlignment = VerticalAlignment.Center };
    private readonly DockPanel _repeatBar = new() { Visibility = Visibility.Collapsed, Margin = new Thickness(0, 6, 0, 0) };
    private readonly List<CheckBox> _repeatChecks = new();
    private readonly List<string> _banned = new();
    /// <summary>체크한 낱말과 같은 뜻이라 함께 피하는 말(모델에게 물어 받음, 설계 2026-12-11).</summary>
    private readonly List<string> _alsoAvoid = new();
    private string? _bannedRequest;
    private WriterTarget? _bannedTarget;
    private const string StrengthTip = "세기: 넣은 문장이 그림에 얼마나 세게 먹히나(강조 가중치). 기본은 장면 1.7, 변주 축 1.3입니다." + "\n" +
                                       "자주도(랜덤 풀에서 얼마나 자주 뽑히나)와는 다릅니다. 넣은 뒤에도 문장 칩의 −/+로 고칠 수 있습니다.";
    private readonly ComboBox _strength = new() { Width = 64, VerticalAlignment = VerticalAlignment.Center, ItemStringFormat = "0.0", ToolTip = StrengthTip };
    /// <summary>사용자가 고른 세기(장면 쪽 · 변주 쪽 따로, 창이 열린 동안 기억). 넣은 뒤 자리를 다시 골라도 되돌아가지 않게.</summary>
    private readonly Dictionary<bool, double> _strengthByScene = new();
    /// <summary>사용자가 고른 섞기 상태(창이 열린 동안 기억). 전제를 고르면 잠시 켜 두었다가 다른 자리로 가면 되돌린다.</summary>
    private bool _conceptChoice;
    /// <summary>"새 변주 축"으로 넣어 만든 축(요청별). 같은 요청으로 또 넣으면 새로 만들지 않고 그 축에 더한다.</summary>
    private readonly Dictionary<string, WriterTarget> _axisByRequest = new(StringComparer.Ordinal);
    /// <summary>[표현 제안…]에서 고른 요청과 그 제안 이름 — 그 요청으로 새 축 · 새 카드에 넣으면 이름이 된다(요청을 고쳐 쓰면 요청으로 짓는다).</summary>
    private readonly Dictionary<string, string> _ideaNames = new(StringComparer.Ordinal);
    private List<ExpressionIdea> _keptIdeas = [];
    private string _ideaFeedback = "";
    private int _ideaNext = 1;
    private readonly Button _ideas;
    private readonly TextBlock _count = new() { Foreground = Brushes.Gray, FontSize = 11, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 4, 0, 0) };
    private readonly StackPanel _list = new();
    private readonly TextBlock _empty = Muted("요청을 쓰고 [만들기]를 누르면 후보가 여기에 나옵니다. 후보를 누르거나 Ctrl+번호로 고른 것만 넣습니다.");
    private readonly TextBlock _status = new() { TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 8, 0, 0), MinHeight = 18 };
    private readonly Button _make, _more, _insert, _stop, _selectAll, _selectNone, _selectDistinct, _otherWords, _takeBack;
    /// <summary>마지막으로 공용 풀에 넣은 것을 빼는 일과 그때 목록에서 빠진 후보(빼면 목록으로 돌려놓는다). 다음에 넣으면 바뀐다.</summary>
    private (Func<string> Run, IReadOnlyList<Row> Rows)? _lastPoolInsert;
    private WriterTargetOption? _lastTarget;
    /// <summary>후보 여럿을 한꺼번에 바꾸는 중 — 줄마다 화면을 다시 맞추지 않고 끝에 한 번만.</summary>
    private bool _bulkChange;
    private bool _closed;
    private readonly List<Row> _rows = new();
    private CancellationTokenSource? _cts;
    private bool _busy;

    /// <summary>후보 한 줄. <see cref="Model"/>은 모델이 마지막으로 준 것(뜻을 보이려고), <see cref="Previous"/>는 ↶용.</summary>
    private sealed class Row(string request, WriterCandidate model)
    {
        public string Request { get; } = request;
        /// <summary>퍼뜨리기 꼬리표(다듬어도 그대로).</summary>
        public string? Direction { get; } = model.Direction;
        public WriterCandidate Model { get; set; } = model;
        public Stack<WriterCandidate> Previous { get; } = new();
        public CheckBox Use { get; } = new() { VerticalAlignment = VerticalAlignment.Top, Margin = new Thickness(0, 4, 6, 0) };
        public TextBox En { get; } = new() { TextWrapping = TextWrapping.Wrap, MinHeight = 38 };
        public TextBlock Ko { get; } = Muted("");
        /// <summary>뜻이 거의 같은 문장이 있다는 표시(<see cref="WriterCandidate.Close"/>). 없으면 접는다.</summary>
        public TextBlock CloseNote { get; } = new() { TextWrapping = TextWrapping.Wrap, Foreground = Brushes.SaddleBrown, FontSize = 11,
            Margin = new Thickness(0, 3, 0, 0), Visibility = Visibility.Collapsed };
        /// <summary>덜어 낸 생김새 · 살펴볼 말(<see cref="WriterReport.Note"/>) — 거르지 않고 보여 준다. 없으면 접는다.</summary>
        public TextBlock IssueNote { get; } = new() { TextWrapping = TextWrapping.Wrap, Foreground = Brushes.SaddleBrown, FontSize = 11,
            Margin = new Thickness(0, 3, 0, 0), Visibility = Visibility.Collapsed };
        /// <summary>장면 카드 · 켜진 자세 축과 부딪히는 자세 · 장소(설계 2026-12-29 AH B). 그 글에 매긴 표시만 보인다 — 손으로 고치면 접힌다. 없으면 접는다.</summary>
        public TextBlock ClashNote { get; } = new() { TextWrapping = TextWrapping.Wrap, Foreground = Brushes.SaddleBrown, FontSize = 11,
            Margin = new Thickness(0, 3, 0, 0), Visibility = Visibility.Collapsed };
        /// <summary>글(정리한 것)마다 받은 표시 — ↶로 그 글에 돌아가면 다시 보인다. null = 견주었고 부딪히는 것 없음.</summary>
        public Dictionary<string, string?> Clashes { get; } = new(StringComparer.Ordinal);
        public TextBox Instruction { get; } = new() { MinWidth = 200, ToolTip = "예: 카메라를 보게 / 더 노골적으로 / 배경을 숲으로 (한국어로)" };
        public DockPanel RefineBox { get; } = new() { Visibility = Visibility.Collapsed, Margin = new Thickness(0, 4, 0, 0) };
        public Button Refine { get; } = MakeButton("다듬기");
        public Button Apply { get; } = MakeButton("고치기");
        public Button Drop { get; } = MakeButton("▾");
        public Button Undo { get; } = MakeButton("↶");
        public Grid Root { get; } = new() { Margin = new Thickness(0, 0, 0, 10) };
        /// <summary>후보 칸 바탕에서 눌렀는가 — 놓을 때 이것이 참일 때만 고르기를 바꾼다(글 칸에서 끌어 바탕에서 놓은 것은 빼려고).</summary>
        public bool PressedOnBackground { get; set; }
    }

    public SentenceWriterWindow(ISentenceWriterHost host, WriterTarget? preset)
    {
        _host = host;
        Title = "문장 만들기";
        Width = 800;
        Height = 680;
        MinWidth = 600;
        MinHeight = 440;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        ShowInTaskbar = false;

        _make = MakeButton("만들기", () => Make(keepAll: false));
        _make.ToolTip = "후보를 새로 받습니다(고른 후보는 남기고, 안 고른 후보는 바꿉니다).";
        _more = MakeButton("더 만들기", () => Make(keepAll: true));
        _more.ToolTip = "지금 후보를 모두 두고 같은 요청으로 더 받습니다.";
        _insert = MakeButton("넣기", Insert);
        _insert.ToolTip = "(Ctrl+Enter) 고른 후보를 넣을 자리에 넣습니다(한 번에 되돌리기 하나). 고른 것이 없으면 누를 수 없습니다.";
        _selectAll = MakeButton("모두 선택", () => SetAllPicked(true));
        _selectAll.ToolTip = "(Ctrl+A — 글 칸 밖에서) 후보를 모두 고릅니다.";
        _selectNone = MakeButton("모두 해제", () => SetAllPicked(false));
        _selectDistinct = MakeButton("겹침 표시 빼고 선택", () => SetPicked(r => !IsMarkedClose(r)));
        _selectDistinct.ToolTip = "'뜻이 거의 같음'이 붙은 후보만 빼고 모두 고릅니다.";
        _takeBack = MakeButton("방금 추가한 것 빼기", TakeBack);
        _takeBack.ToolTip = "공용 풀에 방금 추가한 문장을 풀에서 빼고 이 목록으로 돌려놓습니다(그사이 고친 것은 그대로 둡니다). 다음에 넣거나 창을 닫을 때까지 쓸 수 있습니다.";
        _takeBack.Visibility = Visibility.Collapsed;
        _takeBack.VerticalAlignment = VerticalAlignment.Top;
        _takeBack.Margin = new Thickness(8, 8, 0, 0);
        _otherWords = MakeButton("다른 말로", () => Make(keepAll: false, otherWords: true));
        _otherWords.ToolTip = "체크한 낱말을 쓰지 말라고 하고 다시 받습니다(고른 후보는 남깁니다). 그 낱말을 쓴 후보는 받은 뒤 거릅니다. 같은 요청 동안 피할 낱말이 쌓입니다.";
        _ideas = MakeButton("표현 제안…", OpenIdeas);
        _ideas.ToolTip = "이 컨셉에 아직 없는 표현을 모델이 제안합니다. 고르면 요청과 자리(새 변주 축 · 새 장면 카드)가 채워집니다.";
        _ideas.Margin = new Thickness(8, 0, 0, 0);
        _stop = MakeButton("멈추기", () => _cts?.Cancel());
        _stop.Visibility = Visibility.Collapsed;
        var close = MakeButton("닫기", Close);
        close.IsCancel = true;

        var top = new StackPanel { Margin = new Thickness(0, 0, 0, 8) };
        var targetRow = new DockPanel();
        var targetLabel = new TextBlock { Text = "넣을 자리", VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 8, 0) };
        DockPanel.SetDock(targetLabel, Dock.Left);
        DockPanel.SetDock(_target, Dock.Left);
        _model.Margin = new Thickness(12, 0, 0, 0);
        targetRow.Children.Add(targetLabel);
        targetRow.Children.Add(_target);
        targetRow.Children.Add(_model);
        top.Children.Add(targetRow);
        top.Children.Add(_targetHint);
        var requestHead = new DockPanel { Margin = new Thickness(0, 10, 0, 4) };
        DockPanel.SetDock(_ideas, Dock.Right);
        requestHead.Children.Add(_ideas);
        requestHead.Children.Add(new TextBlock { Text = "요청 — 넣고 싶은 표현이나 장면을 말로 쓰세요(한국어로 써도 됩니다)", FontWeight = FontWeights.SemiBold, VerticalAlignment = VerticalAlignment.Center });
        top.Children.Add(requestHead);
        var requestRow = new Grid();
        requestRow.ColumnDefinitions.Add(new ColumnDefinition());
        requestRow.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        var makeBox = new StackPanel { Margin = new Thickness(6, 0, 0, 0) };
        makeBox.Children.Add(_make);
        makeBox.Children.Add(_countBox);
        makeBox.Children.Add(_spreadCount);
        makeBox.Children.Add(_count);
        Grid.SetColumn(makeBox, 1);
        requestRow.Children.Add(_request);
        requestRow.Children.Add(makeBox);
        top.Children.Add(requestRow);
        var options = new StackPanel { Orientation = Orientation.Horizontal };
        options.Children.Add(_spread);
        options.Children.Add(_concept);
        top.Children.Add(options);
        top.Children.Add(_conceptHint);

        var bottom = new StackPanel();
        var statusRow = new DockPanel();
        DockPanel.SetDock(_takeBack, Dock.Right);
        statusRow.Children.Add(_takeBack);
        statusRow.Children.Add(_status);
        bottom.Children.Add(statusRow);
        DockPanel.SetDock(_otherWords, Dock.Right);
        _repeatBar.Children.Add(_otherWords);
        _repeatBar.Children.Add(_repeatWords);
        bottom.Children.Add(_repeatBar);
        var buttons = new DockPanel { Margin = new Thickness(0, 8, 0, 0) };
        var left = new WrapPanel();
        left.Children.Add(_more);
        left.Children.Add(_stop);
        left.Children.Add(_selectAll);
        left.Children.Add(_selectNone);
        left.Children.Add(_selectDistinct);
        var right = new StackPanel { Orientation = Orientation.Horizontal };
        right.Children.Add(new TextBlock { Text = "세기", VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 6, 0), ToolTip = StrengthTip });
        _strength.Margin = new Thickness(0, 0, 8, 0);
        right.Children.Add(_strength);
        right.Children.Add(_insert);
        right.Children.Add(close);
        right.VerticalAlignment = VerticalAlignment.Top;
        DockPanel.SetDock(right, Dock.Right);
        buttons.Children.Add(right);
        buttons.Children.Add(left);
        bottom.Children.Add(buttons);

        _list.Children.Add(_empty);
        _list.Focusable = true;   // 후보를 눌러 고르면 커서가 여기로 온다(Ctrl+A가 후보 모두 고르기로)
        _list.FocusVisualStyle = null;
        var root = new DockPanel { Margin = new Thickness(14) };
        DockPanel.SetDock(top, Dock.Top);
        DockPanel.SetDock(bottom, Dock.Bottom);
        root.Children.Add(top);
        root.Children.Add(bottom);
        root.Children.Add(new ScrollViewer { Content = _list, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Padding = new Thickness(0, 4, 4, 0) });
        Content = root;

        _target.SelectionChanged += (_, _) =>
        {
            if (_target.SelectedItem is WriterTargetOption { Target: null })
            {
                // 선택이 바뀌는 도중에 창을 띄우지 않게, 자리를 되돌린 뒤 한 박자 늦게 연다
                _target.SelectedItem = _lastTarget;
                Dispatcher.BeginInvoke(ChoosePool);
                return;
            }
            if (_target.SelectedItem is WriterTargetOption option) _lastTarget = option;
            ShowTargetHint();
            ShowConceptChoice();
            ShowSpreadChoice();
            ShowStrength();
            Refresh();
        };
        _spread.Checked += (_, _) => OnSpreadChanged();
        _spread.Unchecked += (_, _) => OnSpreadChanged();
        _countBox.SelectionChanged += (_, _) => OnCountChosen();
        ShowCountChoices();
        _strength.ItemsSource = SentenceStrength.Choices;
        _strength.SelectionChanged += (_, _) =>
        {
            if (_strength.IsEnabled && _strength.SelectedItem is double w && SelectedTarget is { } t and not SpreadCard) _strengthByScene[IsScene(t)] = w;
        };
        _concept.Checked += (_, _) => OnConceptChanged();
        _concept.Unchecked += (_, _) => OnConceptChanged();
        _request.TextChanged += (_, _) => Refresh();
        _request.PreviewKeyDown += (_, e) =>
        {
            if (e.Key != Key.Enter || Keyboard.Modifiers != ModifierKeys.None) return;
            e.Handled = true;
            Make(keepAll: false);
        };
        PreviewKeyDown += OnShortcut;
        Closed += (_, _) =>
        {
            _closed = true;
            _cts?.Cancel();
        };
        Loaded += (_, _) =>
        {
            _request.Focus();
            if (SuggestOnOpen) Dispatcher.BeginInvoke(OpenIdeas);
        };

        LoadTargets(preset);
        ShowModel();
        Refresh();
    }

    /// <summary>하던 요청이 끝날 때까지(닫은 뒤 모델을 내리기 전에 기다린다). 예외를 내지 않는다.</summary>
    public Task Pending { get; private set; } = Task.CompletedTask;

    /// <summary>툴바 [표현 제안…]으로 열었다 — 창이 뜨면 바로 제안 창을 연다.</summary>
    public bool SuggestOnOpen { get; init; }

    /// <summary>[표현 제안…]: 제안 창(같은 모델)을 띄우고, 고르면 요청과 자리를 채운다. 받은 제안은 이 창이 기억해 다시 열면 바로 보인다.</summary>
    private void OpenIdeas()
    {
        if (_busy || _closed) return;
        var window = NewIdeasWindow();
        window.Owner = this;
        window.ShowDialog();
        Pending = window.Pending;   // 닫혀도 하던 받기가 멈출 때까지 — 그 뒤에 모델을 내린다
        AfterIdeas(window);
        ShowModel();
        if (!_closed && window.Chosen is { } idea) UseIdea(idea);
    }

    internal IdeasWindow NewIdeasWindow() => new((ask, ct) => _host.IdeasAsync(ask, ct), _keptIdeas, _ideaFeedback, _ideaNext)
        { IsModelOn = () => _host.IsModelOn, ModelReadyAt = () => _host.ModelReadyAt };

    /// <summary>제안 창이 닫힌 뒤: 보인 제안 중 고르지 않은 것(번호째) · 의견 칸 글 · 다음 번호를 기억한다(다음에 열면 모델 없이 바로).</summary>
    internal void AfterIdeas(IdeasWindow window)
    {
        _keptIdeas = window.Shown.Where(i => !Equals(i, window.Chosen)).ToList();
        _ideaFeedback = window.Feedback;
        _ideaNext = window.NextNo;
    }

    /// <summary>기억한 의견 칸 글(화면 점검용).</summary>
    internal string IdeaFeedback => _ideaFeedback;

    /// <summary>기억한 제안(화면 점검용).</summary>
    internal IReadOnlyList<ExpressionIdea> KeptIdeas => _keptIdeas;

    /// <summary>고른 제안을 채운다: 새 장면 카드면 첫 묶음의 새 카드(묶음이 없으면 새 변주 축), 아니면 새 변주 축. 요청은 고쳐 써도 된다.</summary>
    internal void UseIdea(ExpressionIdea idea)
    {
        var options = (_target.ItemsSource as IEnumerable<WriterTargetOption>)?.ToList() ?? new List<WriterTargetOption>();
        var card = idea.Place == IdeaPlace.Card ? options.FirstOrDefault(o => o.Target is WriteToNewCard) : null;
        var option = card ?? options.FirstOrDefault(o => o.Target is WriteToNewAxis);
        if (option is not null) _target.SelectedItem = option;
        _ideaNames[idea.Request] = idea.Label;
        _request.Text = idea.Request;
        _request.CaretIndex = _request.Text.Length;
        var place = option?.Target is WriteToNewCard ? "새 장면 카드" : "새 변주 축";
        _status.Text = $"제안 '{idea.Label}'을 채웠습니다 — 요청을 다듬어도 되고, [만들기]를 누르면 후보가 나옵니다. 넣으면 '{idea.Label}' 이름의 {place}가 됩니다." +
                       (idea.Place == IdeaPlace.Card && card is null ? " (장면 묶음이 없어 새 변주 축에 넣습니다.)" : "");
        _request.Focus();
        Refresh();
    }

    /// <summary>자주 쓰는 말(앱에 하나, 고치기 도구와 같은 목록). 없으면 다듬기 칸에 ▾를 보이지 않는다.</summary>
    public FixInstructionsStore? InstructionStore { get; init; }

    /// <summary>▾를 눌러 연 자주 쓰는 말 목록(화면 점검용). 닫혀 있으면 null.</summary>
    internal Popup? Instructions { get; private set; }

    /// <summary>모델을 켜는 동안의 진행 글(ComfyUI 대기 · 모델 올리는 중).</summary>
    public void ShowModelProgress(string text)
    {
        if (_busy) _model.Text = "모델: " + text;
    }

    private WriterTarget? SelectedTarget => (_target.SelectedItem as WriterTargetOption)?.Target;

    private bool ShowConcept => _concept.IsChecked == true;

    /// <summary>전제는 컨셉 그 자체라 늘 섞는다(체크칸을 켜고 잠근다). 다른 자리는 사용자가 고른 대로.</summary>
    private void ShowConceptChoice()
    {
        if (SelectedTarget is WriteToPremise)
        {
            _concept.IsEnabled = false;
            _concept.IsChecked = true;
        }
        else
        {
            _concept.IsEnabled = true;
            _concept.IsChecked = _conceptChoice;
        }
        ShowConceptHint();
    }

    private void OnConceptChanged()
    {
        if (_concept.IsEnabled) _conceptChoice = _concept.IsChecked == true;
        ShowConceptHint();
    }

    private static bool IsScene(WriterTarget target) => target is WriteToCard or WriteToNewCard or SpreadCard;

    private bool Spread => _spread.IsChecked == true;

    /// <summary>퍼뜨리기: 장면 넓히기는 늘 켬(잠금), 방향 목록이 없는 자리(전제 · 카드에 더하기)는 끔(잠금), 나머지는 자리 종류마다 고른 대로.</summary>
    private void ShowSpreadChoice()
    {
        var target = SelectedTarget;
        bool locked = target is SpreadCard || target is null || WriterDirections.For(target) is null;
        _spread.IsEnabled = false;   // 아래 IsChecked 바꾸기를 사용자 선택으로 기억하지 않게
        _spread.IsChecked = target is SpreadCard || (!locked && _spreadChoice[target is WriteToNewCard]);
        _spread.IsEnabled = !locked;
        ShowCountOrDirections();
    }

    private void OnSpreadChanged()
    {
        if (_spread.IsEnabled && SelectedTarget is { } target) _spreadChoice[target is WriteToNewCard] = Spread;
        ShowCountOrDirections();
    }

    /// <summary>여러 방향으로가 켜져 있으면 방향마다 하나라 개수 칸 대신 "방향 N개"를 보인다. 컨셉 바탕 때문에 뺀 방향이 있으면
    /// 그 수를 함께 적고 마우스를 올리면 무엇을 왜 뺐는지 보인다(설계 2026-12-29 AG).</summary>
    private void ShowCountOrDirections()
    {
        var plan = Spread && SelectedTarget is { } target ? _host.DirectionsFor(target) : null;
        var directions = plan?.Directions;
        _countBox.Visibility = directions is null ? Visibility.Visible : Visibility.Collapsed;
        _spreadCount.Visibility = directions is null ? Visibility.Collapsed : Visibility.Visible;
        _spreadCount.Text = directions is null ? "" : $"방향 {directions.Count}개" + (plan!.Skipped.Count > 0 ? $"(뺀 것 {plan.Skipped.Count}개)" : "");
        _spreadCount.ToolTip = plan is { Skipped.Count: > 0 } ? plan.Note : null;
    }

    /// <summary>개수 칸을 지금 개수로 다시 채운다(목록 밖 값도 보이게).</summary>
    private void ShowCountChoices()
    {
        _countUpdating = true;
        _countBox.ItemsSource = WriterCountChoices.Choices(s_count);
        _countBox.SelectedItem = WriterCountChoices.Text(s_count);
        _countUpdating = false;
    }

    /// <summary>개수를 골랐을 때. [직접…]은 선택이 바뀌는 도중에 모달을 띄우지 않게 한 박자 늦게 입력 창을 연다.</summary>
    private void OnCountChosen()
    {
        if (_countUpdating || _countBox.SelectedItem is not string choice) return;
        if (WriterCountChoices.Of(choice) is { } n)
        {
            s_count = n;
            ShowCountChoices();
            return;
        }
        ShowCountChoices();
        Dispatcher.BeginInvoke(() =>
        {
            var text = NamePromptWindow.Ask("후보 개수", $"한 번에 받을 후보 개수(1~{WriterBulk.MaxCount})", s_count.ToString(), this);
            if (text is null) return;
            if (WriterCountChoices.Parse(text) is { } custom)
            {
                s_count = custom;
                ShowCountChoices();
            }
            else _status.Text = $"개수는 1~{WriterBulk.MaxCount} 사이 숫자로 넣어 주세요.";
        });
    }

    /// <summary>세기: 전제는 1.3으로 잠근다(고정 슬롯의 전제를 그 값으로 알아본다). 다른 자리는 고른 값, 없으면 자리 기본값.</summary>
    private void ShowStrength()
    {
        if (SelectedTarget is not { } target) return;
        bool premise = target is WriteToPremise;
        // 장면 넓히기는 원래 카드의 세기에서 시작한다(기억값을 쓰지 않는다)
        double value = premise ? SentenceInsert.AxisWeight
            : target is not SpreadCard && _strengthByScene.TryGetValue(IsScene(target), out var chosen) ? chosen : SentenceStrength.DefaultFor(target);
        _strength.IsEnabled = false;   // 아래 SelectedItem 바꾸기를 사용자 선택으로 기억하지 않게
        _strength.SelectedItem = SentenceStrength.Choices.OrderBy(c => Math.Abs(c - value)).First();   // 목록에 없는 세기는 가장 가까운 값으로
        _strength.IsEnabled = !premise;
    }

    private double Strength => _strength.SelectedItem is double w ? w : SelectedTarget is { } t ? SentenceStrength.DefaultFor(t) : SentenceInsert.AxisWeight;

    private void ShowConceptHint() => _conceptHint.Text =
        SelectedTarget is WriteToPremise ? "전제는 컨셉을 보고 씁니다."
        : ShowConcept ? "컨셉의 인물·장소·물건이 문장에 들어갈 수 있습니다(요청에 없는 것은 더하지 말라고 합니다)."
        : "요청한 표현만 씁니다 — 모델에게 컨셉(전제·카드 내용)을 보여 주지 않습니다.";

    private void LoadTargets(WriterTarget? select)
    {
        var options = _host.Targets();
        _target.ItemsSource = options;
        _target.SelectedItem = options.FirstOrDefault(o => select is not null && select.Equals(o.Target))
                               ?? options.FirstOrDefault(o => o.Target is WriteToNewAxis)   // 기본은 랜덤 풀(사용자: 장면 카드가 아니라 랜덤 풀처럼)
                               ?? options.FirstOrDefault();
        ShowTargetHint();   // 같은 자리를 다시 고르면 바뀜 알림이 오지 않아, 넣은 뒤의 개수가 옛것으로 남는다
    }

    private void ShowTargetHint() => _targetHint.Text = HintOf(SelectedTarget);

    private void ChoosePool()
    {
        if (!_closed && _host.ChoosePool() is { } pool) LoadTargets(pool);
    }

    private string HintOf(WriterTarget? target) => target switch
    {
        WriteToPremise => "모든 줄에 들어가는 설정 문장(세기 1.3 고정). 전제가 하나면 고정 맨 앞, 여럿이면 줄마다 하나씩 나옵니다.",
        WriteToCard => "이 카드의 맨 앞(이미 있는 문장 뒤)에 넣습니다.",
        WriteToNewCard => "고른 문장마다 새 장면 카드를 하나씩 만듭니다(문장만). 여러 방향으로를 켜면 카드 이름은 \"요청 앞부분 · 방향\"입니다.",
        SpreadCard => "같은 순간을 방향마다 바꾼 문장을 이 카드 바로 뒤의 형제 카드(\"이름 · 2\")로 넣습니다. 카드의 태그는 그대로 복사합니다. " +
                      "요청은 비워도 됩니다(넓힐 쪽을 적으면 그쪽으로).",
        WriteToAxis axis => $"이 축 뒤에 추가합니다(지금 {axis.Axis.Tags.Count}개) — 줄마다 후보 중 하나가 나옵니다. {OnlyAdds}",
        WriteToPool pool => $"이 공용 풀 뒤에 추가하고 바로 저장합니다(지금 {pool.Pool.Candidates.Count}개). {OnlyAdds}{_host.PoolNote(pool)}",
        WriteToNewAxis => "랜덤 풀(새 변주 축)로 넣습니다 — 줄마다 그중 하나가 어느 장면에든 붙습니다. " +
                          "축 이름은 요청 앞부분이고, 같은 요청으로 다시 넣으면 그 축에 더합니다.",
        _ => "",
    };

    private const string OnlyAdds = "있던 것은 지우지 않고, 같은 문장은 건너뜁니다.";

    private void Make(bool keepAll, bool otherWords = false)
    {
        var request = _request.Text.Trim();
        if (_busy || SelectedTarget is not { } target || (request.Length == 0 && target is not SpreadCard)) return;
        bool spread = Spread;
        int count = s_count;
        if (request != _bannedRequest || !Equals(target, _bannedTarget))
        {
            _banned.Clear();
            _alsoAvoid.Clear();
            (_bannedRequest, _bannedTarget) = (request, target);
        }
        var newWords = new List<string>();
        if (otherWords)
            foreach (var word in _repeatChecks.Where(c => c.IsChecked == true).Select(c => (string)c.Tag)
                         .Where(w => !_banned.Contains(w, StringComparer.OrdinalIgnoreCase)).ToList())
            {
                _banned.Add(word);
                newWords.Add(word);
            }
        Run(async ct =>
        {
            bool started = !_host.IsModelOn;
            var asked = DateTime.UtcNow;
            var watch = System.Diagnostics.Stopwatch.StartNew();
            var shown = _rows.Select(r => SentenceGuard.Clean(r.En.Text)).Where(t => t.Length > 0).ToList();
            if (newWords.Count > 0 && !spread)
            {
                // 낱말만 막으면 yield · give in처럼 같은 뜻으로 되풀이된다(실측) — 같은 뜻의 말을 먼저 받아 함께 피한다
                _status.Text = "같은 뜻의 다른 말을 찾는 중…";
                var synonyms = await _host.SynonymsAsync(newWords, shown, ct);
                foreach (var s in synonyms.Value ?? Array.Empty<string>())
                    if (!_banned.Concat(_alsoAvoid).Contains(s, StringComparer.OrdinalIgnoreCase)) _alsoAvoid.Add(s);
            }
            // 퍼뜨리기는 방향마다 달라 되풀이를 따지지 않는다
            IReadOnlyList<string> banned = spread ? Array.Empty<string>() : _banned.Concat(_alsoAvoid).ToList();
            bool many = !spread && count > WriterBulk.ChunkSize;
            _status.Text = many ? $"0/{count} 받는 중…" : "후보를 만드는 중…";
            int got = 0;
            var added = new List<Row>();
            var result = await _host.CandidatesAsync(request, target, ShowConcept, spread, shown, count, banned, part =>
            {
                if (_closed || part.Candidates.Count == 0) return;
                ChangeRows(() =>
                {
                    if (got == 0 && !keepAll)
                    {
                        foreach (var row in _rows.Where(r => r.Use.IsChecked != true).ToList()) RemoveRow(row);
                        ShowRepeats([], [], []);   // 지운 후보에서 나온 낱말이다
                    }
                    foreach (var candidate in part.Candidates) added.Add(AddRow(request, candidate));
                });
                got += part.Candidates.Count;
                if (many) _status.Text = $"{got}/{count} 받는 중… [멈추기]를 눌러도 받은 후보는 남습니다." + Understood(part);
            }, ct);
            if (_closed) return;
            var batch = result.Batch;
            _status.Text = WriterReport.Bulk(result, count) + " " + WriterReport.Took(watch.Elapsed, started, WriterReport.Warm(asked, _host.ModelReadyAt)) + Understood(batch)
                           + (spread && _host.DirectionsFor(target).Note is { Length: > 0 } skipped ? Environment.NewLine + skipped : "");
            if (batch.Candidates.Count == 0 && result.Stop == WriterBulkStop.Failed) return;
            ShowRepeats(spread ? Array.Empty<WriterRepeat>() : batch.Repeats, spread ? Array.Empty<string>() : _banned.ToList(),
                spread ? Array.Empty<string>() : _alsoAvoid.ToList());
            await MarkClashesAsync(target, added, ct);
        });
    }

    /// <summary>후보 옆 표시를 뒤에 채운다(설계 2026-12-29 AH B) — 후보는 이미 보이고, 표시는 보이기만 한다(거르지 않고 넣기를 막지 않는다).
    /// 상태 줄은 앞 줄(받은 수 · 걸린 시간)을 두고 다음 줄에 견주는 중 · 결과를 적는다. 멈추면 표시만 빠진다.</summary>
    private async Task MarkClashesAsync(WriterTarget target, IReadOnlyList<Row> rows, CancellationToken ct)
    {
        rows = rows.Where(_rows.Contains).ToList();
        var texts = rows.Select(r => SentenceGuard.Clean(r.En.Text)).ToList();
        if (_closed || ct.IsCancellationRequested || rows.Count == 0 || texts.All(t => t.Length == 0)) return;   // [멈추기]로 받기를 끊었으면 견주지도 않는다
        var before = _status.Text;
        bool done = false;
        _status.Text = before + Environment.NewLine + "장면과 견주는 중…";
        // 진행 알림은 나중에 도착할 수 있다 — 끝난 뒤에는 결과 줄을 덮지 않게
        var progress = new Progress<string>(s => { if (!done && !_closed) _status.Text = before + Environment.NewLine + s; });
        try
        {
            var call = await _host.ClashNotesAsync(target, texts, progress, ct);
            done = true;
            if (_closed) return;
            if (call.Value is not { } notes)
            {
                _status.Text = call.Error is { } error ? before + Environment.NewLine + "장면과 견주지 못했습니다 — " + error : before;
                return;
            }
            for (int i = 0; i < rows.Count && i < notes.Notes.Count; i++)
            {
                if (texts[i].Length == 0) continue;
                rows[i].Clashes[texts[i]] = notes.Notes[i];
                ShowMeaning(rows[i]);
            }
            _status.Text = before + Environment.NewLine + notes.Summary;
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            done = true;
            if (!_closed) _status.Text = before + Environment.NewLine + "장면과 견주기를 멈췄습니다 — 후보는 그대로 있습니다.";
        }
    }

    /// <summary>모델이 요청을 어떻게 읽었는지 함께 보인다 — "사후"를 죽은 뒤로 읽은 일이 있었다(실측).</summary>
    private static string Understood(WriterBatch batch) => batch.Understood is { } understood ? Environment.NewLine + "모델이 이해한 요청: " + understood : "";

    private void ShowRepeats(IReadOnlyList<WriterRepeat> repeats, IReadOnlyList<string> banned, IReadOnlyList<string> alsoAvoid)
    {
        _repeatWords.Children.Clear();
        _repeatChecks.Clear();
        if (repeats.Count > 0)
        {
            _repeatWords.Children.Add(new TextBlock
            {
                Text = "후보 대부분에 되풀이된 낱말(체크한 것을 피합니다):", Foreground = Brushes.SaddleBrown,
                VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 8, 0),
            });
            foreach (var repeat in repeats)
            {
                var box = new CheckBox
                {
                    Content = repeat.Word, Tag = repeat.Word, IsChecked = !repeat.Asked,
                    VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 10, 0),
                    ToolTip = repeat.Asked
                        ? "요청한 뜻에 든 낱말 같아 체크를 꺼 두었습니다. 그래도 피하려면 체크하세요."
                        : "요청에 없는 낱말입니다. [다른 말로]를 누르면 이 낱말을 피해 다시 받습니다.",
                };
                box.Checked += (_, _) => Refresh();
                box.Unchecked += (_, _) => Refresh();
                _repeatChecks.Add(box);
                _repeatWords.Children.Add(box);
            }
        }
        if (banned.Count > 0)
            _repeatWords.Children.Add(new TextBlock
            {
                Text = "피하는 낱말: " + string.Join(" · ", banned) + (alsoAvoid.Count > 0 ? "   함께 피함(같은 뜻): " + string.Join(" · ", alsoAvoid) : ""),
                Foreground = Brushes.Gray, VerticalAlignment = VerticalAlignment.Center, TextWrapping = TextWrapping.Wrap,
            });
        _repeatBar.Visibility = _repeatWords.Children.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
        _otherWords.Visibility = repeats.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
        Refresh();
    }

    private void RefineRow(Row row)
    {
        var instruction = row.Instruction.Text.Trim();
        var en = SentenceGuard.Clean(row.En.Text);
        if (_busy || instruction.Length == 0 || en.Length == 0 || SelectedTarget is not { } target) return;
        var original = new WriterCandidate(en, en == row.Model.En ? row.Model.Ko : "");
        bool showConcept = ShowConcept;
        Run(async ct =>
        {
            _status.Text = "다듬는 중…";
            var call = await _host.RefineAsync(original, instruction, row.Request, target, showConcept, ct);
            if (call.Value is not { } result)
            {
                _status.Text = call.Error ?? "";
                return;
            }
            bool refined = false;
            if (result is { Outcome: RefineOutcome.Changed, Candidate: { } changed } && _rows.Contains(row))   // 꼬리표는 Row가 들고 있다
            {
                row.Previous.Push(en == row.Model.En ? row.Model : original);   // 그대로였으면 표시(뜻이 같은 문장)도 함께 되돌린다
                Show(row, changed);
                InstructionStore?.Used(instruction);   // 고쳤을 때만 최근 말에
                row.RefineBox.Visibility = Visibility.Collapsed;
                refined = true;
            }
            _status.Text = WriterReport.Refine(result);
            if (refined) await MarkClashesAsync(target, [row], ct);   // 다듬은 그 줄만 다시 견준다
        });
    }

    private void OpenInstructions(Row row)
    {
        if (InstructionStore is not { } store) return;
        var popup = FixInstructionsMenu.Open(row.Drop, store, () => row.Instruction.Text, text =>
        {
            row.Instruction.Text = text;
            row.Instruction.CaretIndex = text.Length;
            row.Instruction.Focus();
        });
        popup.Closed += (_, _) => Instructions = null;
        Instructions = popup;
    }

    private void UndoRow(Row row)
    {
        if (_busy || row.Previous.Count == 0) return;
        Show(row, row.Previous.Pop());
        Refresh();
    }

    private void Insert()
    {
        if (_busy || SelectedTarget is not { } target) return;
        var picked = _rows.Where(r => r.Use.IsChecked == true).ToList();
        // 가중치 문법을 깨는 글자만 뺀다. 사용자가 고르고 고친 문장이라 낱말은 거르지 않는다(문장 분석 확인 창과 같음).
        var texts = picked.Select(r => new Written(SentenceGuard.Clean(r.En.Text), r.Direction)).Where(w => w.Text.Length > 0).ToList();
        if (texts.Count == 0)
        {
            WriterLog.Append($"insert skipped: {(picked.Count == 0 ? "nothing checked" : "checked rows are blank")}");
            _status.Text = picked.Count == 0 ? "넣을 후보를 고르세요(후보를 누르면 골라집니다)." : "고른 후보의 영어 칸이 비어 있습니다.";
            return;
        }
        // 새 변주 축: 요청으로 이름을 짓고, 같은 요청으로 이미 만든 축이 있으면 그 축에 더한다
        string request = picked[0].Request;
        var chosen = target;
        bool toNewAxis = target is WriteToNewAxis;
        // 이웃 장면: 카드 이름을 "요청 앞부분 · 방향"으로. 표현 제안의 요청이면 그 제안 이름으로
        var named = _ideaNames.GetValueOrDefault(request);
        if (target is WriteToNewCard newCard && (named is not null || texts.Any(w => w.Direction is not null)))
            target = newCard with { Label = named ?? SentenceInsert.AxisLabelOf(request) };
        if (toNewAxis)
            target = _axisByRequest.TryGetValue(request, out var made) && _host.Targets().Any(o => made.Equals(o.Target))
                ? made
                : new WriteToNewAxis(named ?? SentenceInsert.AxisLabelOf(request));
        var (status, next, takeBack) = _host.Insert(target, texts, Strength);
        _lastPoolInsert = takeBack is null ? null : (takeBack, picked);
        ChangeRows(() => { foreach (var row in picked) RemoveRow(row); });
        if (toNewAxis)
        {
            if (next is WriteToAxis) _axisByRequest[request] = next;
            LoadTargets(new WriteToNewAxis());   // 다음 요청도 제 축을 갖게 "새 변주 축"을 그대로 둔다
        }
        else LoadTargets(chosen is WriteToNewCard ? chosen : next);
        _status.Text = status;
        Refresh();
    }

    /// <summary>[방금 추가한 것 빼기]: 풀에서 빼고 후보를 목록으로 돌려놓는다.</summary>
    private void TakeBack()
    {
        if (_busy || _lastPoolInsert is not { } last) return;
        _lastPoolInsert = null;
        _status.Text = last.Run();
        ChangeRows(() =>
        {
            foreach (var row in last.Rows) PutRow(row);
        });
        ShowTargetHint();
    }

    /// <summary>모델 호출 하나. 그동안 버튼을 끄고 [멈추기]를 보인다. 예외는 여기서 다 받는다(이벤트 처리기라 밖으로 새면 앱이 죽는다).</summary>
    private void Run(Func<CancellationToken, Task> work)
    {
        var cts = new CancellationTokenSource();
        _cts = cts;
        SetBusy(true);
        Pending = RunCoreAsync(work, cts);
    }

    private async Task RunCoreAsync(Func<CancellationToken, Task> work, CancellationTokenSource cts)
    {
        try
        {
            await work(cts.Token);
        }
        catch (OperationCanceledException) when (cts.IsCancellationRequested)
        {
            _status.Text = "멈췄습니다. 받아 둔 후보는 그대로 있습니다.";
        }
        catch (Exception ex)
        {
            AppLog.Exception("문장 만들기 오류", ex);
            WriterLog.Append("error: " + ex);
            _status.Text = "알 수 없는 오류로 멈췄습니다 — " + ex.Message;
        }
        finally
        {
            _cts = null;
            cts.Dispose();
            SetBusy(false);
            ShowModel();
        }
    }

    private void SetBusy(bool busy)
    {
        _busy = busy;
        _stop.Visibility = busy ? Visibility.Visible : Visibility.Collapsed;
        if (busy) _model.Text = _host.IsModelOn ? ModelOnText : "모델: 켜는 중…";
        Refresh();
    }

    private void ShowModel() => _model.Text = _host.IsModelOn ? ModelOnText : ModelOffText;

    /// <summary>버튼 켜기·끄기와 글자 수.</summary>
    private void Refresh()
    {
        if (_bulkChange) return;
        bool hasRequest = _request.Text.Trim().Length > 0 || SelectedTarget is SpreadCard;   // 장면 넓히기는 요청 없이도
        _make.IsEnabled = !_busy && hasRequest;
        _more.IsEnabled = !_busy && hasRequest && _rows.Count > 0;
        // 체크한 개수를 버튼에 보인다 — 체크 없이 눌러 아무것도 안 들어간 것을 놓치기 쉬웠다(사용자 시험)
        int picked = _rows.Count(r => r.Use.IsChecked == true);
        _insert.Content = picked > 0 ? $"넣기 ({picked}개)" : "넣기";
        _insert.IsEnabled = !_busy && picked > 0;
        _selectAll.IsEnabled = !_busy && _rows.Count > 0 && picked < _rows.Count;
        _selectNone.IsEnabled = !_busy && picked > 0;
        bool anyClose = _rows.Any(IsMarkedClose);
        _selectDistinct.Visibility = anyClose ? Visibility.Visible : Visibility.Collapsed;
        _selectDistinct.IsEnabled = !_busy;
        _takeBack.Visibility = _lastPoolInsert is null ? Visibility.Collapsed : Visibility.Visible;
        _takeBack.IsEnabled = !_busy;
        _otherWords.IsEnabled = !_busy && _repeatChecks.Any(c => c.IsChecked == true);
        _ideas.IsEnabled = !_busy;
        int length = _request.Text.Length;
        _count.Text = length >= WriterPrompts.MaxRequest ? $"{length}/{WriterPrompts.MaxRequest} — 여기까지만 씁니다" : $"{length}/{WriterPrompts.MaxRequest}";
        _count.Foreground = length >= WriterPrompts.MaxRequest ? Brushes.DarkOrange : Brushes.Gray;
        foreach (var row in _rows)
        {
            row.Refine.IsEnabled = !_busy;
            row.Apply.IsEnabled = !_busy && row.Instruction.Text.Trim().Length > 0;
            row.Undo.IsEnabled = !_busy && row.Previous.Count > 0;
            row.Undo.Visibility = row.Previous.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
        }
    }

    private Row AddRow(string request, WriterCandidate candidate)
    {
        var row = new Row(request, candidate);
        Show(row, candidate);
        row.En.TextChanged += (_, _) => ShowMeaning(row);
        row.Use.Checked += (_, _) => ShowPicked(row);
        row.Use.Unchecked += (_, _) => ShowPicked(row);
        // 후보 칸 어디를 눌러도 고르기/풀기(설계 2026-12-09) — 영어 칸 · 다듬기 칸(고치기용)과 버튼 · 체크칸(제 할 일)은 빼고
        row.Root.Background = Brushes.Transparent;
        // 글 칸이 누름을 먼저 처리하므로 바탕의 누름 알림은 바탕에서 누를 때만 온다
        row.Root.MouseLeftButtonDown += (_, e) => row.PressedOnBackground = !IsInsideControl(e.OriginalSource);
        row.Root.MouseLeftButtonUp += (_, e) =>
        {
            bool pressedHere = row.PressedOnBackground;
            row.PressedOnBackground = false;
            if (!pressedHere || IsInsideControl(e.OriginalSource)) return;
            row.Use.IsChecked = row.Use.IsChecked != true;
            _list.Focus();   // 커서를 요청 칸에서 빼야 Ctrl+A가 글자가 아니라 후보를 고른다
        };
        row.Refine.Click += (_, _) =>
        {
            row.RefineBox.Visibility = row.RefineBox.Visibility == Visibility.Visible ? Visibility.Collapsed : Visibility.Visible;
            if (row.RefineBox.Visibility == Visibility.Visible) row.Instruction.Focus();
        };
        row.Apply.Click += (_, _) => RefineRow(row);
        row.Undo.Click += (_, _) => UndoRow(row);
        row.Undo.ToolTip = "다듬기 전 문장으로";
        row.Drop.ToolTip = "자주 쓰는 말: 저장한 말(☆)과 최근에 쓴 말";
        row.Drop.Visibility = InstructionStore is null ? Visibility.Collapsed : Visibility.Visible;
        row.Drop.Click += (_, _) => OpenInstructions(row);
        row.Instruction.TextChanged += (_, _) => Refresh();
        row.Instruction.PreviewKeyDown += (_, e) =>
        {
            if (e.Key != Key.Enter) return;
            e.Handled = true;
            RefineRow(row);
        };

        DockPanel.SetDock(row.Apply, Dock.Right);
        DockPanel.SetDock(row.Drop, Dock.Right);
        row.RefineBox.Children.Add(row.Apply);
        row.RefineBox.Children.Add(row.Drop);
        row.RefineBox.Children.Add(row.Instruction);

        var body = new StackPanel();
        body.Children.Add(row.En);
        body.Children.Add(row.Ko);
        body.Children.Add(row.CloseNote);
        body.Children.Add(row.IssueNote);
        body.Children.Add(row.ClashNote);
        body.Children.Add(row.RefineBox);
        var side = new StackPanel { Margin = new Thickness(6, 0, 0, 0) };
        side.Children.Add(row.Refine);
        side.Children.Add(row.Undo);

        row.Root.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        row.Root.ColumnDefinitions.Add(new ColumnDefinition());
        row.Root.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        Grid.SetColumn(body, 1);
        Grid.SetColumn(side, 2);
        row.Root.Children.Add(row.Use);
        row.Root.Children.Add(body);
        row.Root.Children.Add(side);

        PutRow(row);
        return row;
    }

    private void PutRow(Row row)
    {
        _rows.Add(row);
        Renumber();
        _list.Children.Remove(_empty);
        _list.Children.Add(row.Root);
        Refresh();
    }

    /// <summary>앞의 아홉 후보에 Ctrl+번호용 번호를 붙인다(넣거나 지운 뒤에도 위에서부터 1번).</summary>
    private void Renumber()
    {
        if (_bulkChange) return;
        for (int i = 0; i < _rows.Count; i++) _rows[i].Use.Content = i < 9 ? (i + 1).ToString() : null;
    }

    /// <summary>단축키(사용자 승인 2026-12-09): Ctrl+1~9 = 그 번호 후보 고르기/풀기, Ctrl+Enter = 넣기, Ctrl+A = 모두 선택(글 칸 밖에서만 —
    /// 글 칸 안에서는 글 전체 선택). Ctrl과 함께라 요청 칸에 글을 쓰던 중에도 된다.</summary>
    private void OnShortcut(object sender, KeyEventArgs e)
    {
        if (Keyboard.Modifiers != ModifierKeys.Control) return;
        if (e.Key == Key.Enter)
        {
            e.Handled = true;   // 다듬기 칸의 Enter(고치기)로 새지 않게
            Insert();
            return;
        }
        int n = e.Key is >= Key.D1 and <= Key.D9 ? e.Key - Key.D1 + 1
              : e.Key is >= Key.NumPad1 and <= Key.NumPad9 ? e.Key - Key.NumPad1 + 1
              : 0;
        if (n > 0)
        {
            e.Handled = true;
            if (n <= _rows.Count) _rows[n - 1].Use.IsChecked = _rows[n - 1].Use.IsChecked != true;
            return;
        }
        if (e.Key == Key.A && Keyboard.FocusedElement is not TextBoxBase && _selectAll.IsEnabled)
        {
            e.Handled = true;
            SetAllPicked(true);
        }
    }

    private void ShowPicked(Row row)
    {
        row.Root.Background = row.Use.IsChecked == true ? PickedBrush : Brushes.Transparent;
        Refresh();
    }

    private void SetAllPicked(bool picked) => SetPicked(_ => picked);

    private void SetPicked(Func<Row, bool> pick) => ChangeRows(() => { foreach (var row in _rows) row.Use.IsChecked = pick(row); });

    /// <summary>"뜻이 거의 같음" 표시가 보이는 후보인가(영어를 고치면 표시가 접힌다).</summary>
    private static bool IsMarkedClose(Row row) => row.CloseNote.Visibility == Visibility.Visible;

    private void ChangeRows(Action change)
    {
        _bulkChange = true;
        try { change(); }
        finally { _bulkChange = false; }
        Renumber();
        Refresh();
    }

    /// <summary>눌린 곳이 글 칸 · 버튼(체크칸 포함) 안인가 — 그런 곳은 고르기를 바꾸지 않는다.</summary>
    private static bool IsInsideControl(object source)
    {
        for (var d = source as DependencyObject; d is not null; d = d is Visual ? VisualTreeHelper.GetParent(d) : LogicalTreeHelper.GetParent(d))
            if (d is TextBoxBase or ButtonBase) return true;
        return false;
    }

    private static Brush Frozen(Color color)
    {
        var brush = new SolidColorBrush(color);
        brush.Freeze();
        return brush;
    }

    private void RemoveRow(Row row)
    {
        _rows.Remove(row);
        Renumber();
        _list.Children.Remove(row.Root);
        if (_rows.Count == 0 && !_list.Children.Contains(_empty)) _list.Children.Add(_empty);
        Refresh();
    }

    private static void Show(Row row, WriterCandidate candidate)
    {
        row.Model = candidate;
        row.En.Text = candidate.En;
        ShowMeaning(row);
    }

    /// <summary>뜻 줄. 영어를 손으로 고쳤으면 고치기 전 뜻이라고 밝히고, 뜻이 같은 문장 표시는 접는다(고친 글에는 맞지 않을 수 있다).</summary>
    private static void ShowMeaning(Row row)
    {
        var ko = row.Model.Ko.Length > 0 ? row.Model.Ko : "(뜻 없음)";
        var tag = row.Direction is { } d ? $"[{d}] " : "";
        bool asGiven = SentenceGuard.Clean(row.En.Text) == SentenceGuard.Clean(row.Model.En);
        row.Ko.Text = tag + (asGiven ? ko : "고치기 전 뜻: " + ko);
        var close = asGiven ? row.Model.Close : null;
        row.CloseNote.Text = close is null ? "" : CloseText(close);
        row.CloseNote.Visibility = close is null ? Visibility.Collapsed : Visibility.Visible;
        // 덜어 낸 사실은 모델이 준 그대로일 때만(손으로 고쳤으면 맞지 않을 수 있다), 살펴볼 말은 지금 글에서
        var note = WriterReport.Note(asGiven && row.Model.LooksTrimmed, row.En.Text);
        row.IssueNote.Text = note;
        row.IssueNote.Visibility = note.Length == 0 ? Visibility.Collapsed : Visibility.Visible;
        // 부딪힘 표시는 그 글에 매긴 것만(손으로 고친 글에는 맞지 않을 수 있다)
        var clash = row.Clashes.Count > 0 ? row.Clashes.GetValueOrDefault(SentenceGuard.Clean(row.En.Text)) : null;
        row.ClashNote.Text = clash ?? "";
        row.ClashNote.Visibility = clash is null ? Visibility.Collapsed : Visibility.Visible;
    }

    private static string CloseText(WriterClose close) =>
        $"{(close.Existing ? "이미 있는 문장과" : "다른 후보와")} 뜻이 거의 같음({close.Score:0.00}): \u201C{close.Sentence}\u201D — 자세·장소가 다르면 괜찮습니다";

    private static TextBlock Muted(string text) => new() { Text = text, TextWrapping = TextWrapping.Wrap, Foreground = Brushes.Gray, Margin = new Thickness(0, 3, 0, 0) };

    private static Button MakeButton(string text) => new() { Content = text, Padding = new Thickness(10, 2, 10, 2), Margin = new Thickness(0, 0, 4, 4), MinWidth = 36 };

    private static Button MakeButton(string text, Action click)
    {
        var b = MakeButton(text);
        b.Margin = new Thickness(4, 0, 0, 0);
        b.Click += (_, _) => click();
        return b;
    }
}
