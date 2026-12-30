using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Diagnostics;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Data;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using DanbooruTagGen.App.Services;
using DanbooruTagGen.App.ViewModels.Fixing;
using DanbooruTagGen.App.Views.Fixing;
using DanbooruTagGen.Core.Fixing;
using DanbooruTagGen.Core.Workbench.Reading;
using DanbooruTagGen.Core.Workbench.Writing;

namespace DanbooruTagGen.App.Views.Workbench;

/// <summary>확인 창의 한 줄: 그림 하나와 그 문장(고치기 줄). 썸네일은 화면에 보일 때 읽는다.
/// 이어지는 작품의 이야기 쪽(<see cref="IsStory"/>)은 흐리게 두고 넣지 않는다 — 문장을 받거나 쓰면 넣을 줄이 된다.</summary>
public sealed partial class ReviewRow : ObservableObject
{
    private readonly bool _story;
    private readonly Func<string, ImageSource?> _thumbnail;
    private bool _promoted;

    public ReviewRow(string imageId, string name, FixRowViewModel fix, Func<string, ImageSource?> thumbnail, bool story = false)
    {
        (ImageId, Name, Fix, _thumbnail, _story) = (imageId, name, fix, thumbnail, story);
        _use = !story;
        fix.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName != nameof(FixRowViewModel.IsBusy)) return;
            DropManCommand.NotifyCanExecuteChanged();
            FixProblemsCommand.NotifyCanExecuteChanged();
        };
        fix.VersionChanged += _ =>
        {
            if (_story && !IsStory && !_promoted)
            {
                _promoted = true;
                Use = true;   // 이야기 쪽에 문장이 생겼다 — 넣을 줄로
            }
            OnPropertyChanged(nameof(IsStory));
            OnPropertyChanged(nameof(CanUse));
            OnPropertyChanged(nameof(Dimmed));
            Changed?.Invoke(this);
        };
    }

    public string ImageId { get; }
    public string Name { get; }
    public FixRowViewModel Fix { get; }
    public ImageSource? Thumbnail => _thumbnail(ImageId);

    [ObservableProperty, NotifyPropertyChangedFor(nameof(Dimmed))] private bool _use;

    [ObservableProperty, NotifyPropertyChangedFor(nameof(HasDoubts), nameof(DoubtText), nameof(ManFlagged), nameof(HasFixable))]
    private IReadOnlyList<string> _doubts = [];

    public bool HasDoubts => Doubts.Count > 0;
    public string DoubtText => Doubts.Count > 0 ? "⚠ " + string.Join(" · ", Doubts) : "";

    /// <summary>문장에는 남자가 있는데 태거는 없다고 본 줄 — [남자 빼고 고치기]를 보인다. 자동으로 빼지 않는다(태거가 놓친 남자도 있다 — 손만 보이는 그림 등).</summary>
    public bool ManFlagged => Doubts.Contains(PictureLineCheck.ManNotTagged);

    /// <summary>[남자 빼고 고치기]가 글 모델에게 주는 지시(문장이 영어라 영어로).</summary>
    public const string DropManInstruction =
        "There is no man in this picture. Take out the man, his body and hands, and everything only he does; keep her action, pose, clothing, props and the place as they are.";

    /// <summary>[남자 빼고 고치기]: 그 그림의 설명(그림도 보고 받은 줄이면 그림)으로 남자만 뺀다 — <see cref="IDropManHost"/>(설계 2026-12-25 D).
    /// 문장만 보고 다듬으면 짧아지고 표현이 바뀌었다. 맡을 쪽이 없는 줄은 정해진 지시로 말로 고친다(지시 칸 · 최근 말은 그대로). 앞 문장은 ↶로.</summary>
    [RelayCommand(CanExecute = nameof(CanDropMan))]
    private Task DropMan() => Fix.Host is IDropManHost host && host.CanDropMan(Fix)
        ? Fix.RefineFromAsync(ct => host.DropManAsync(Fix, ct))
        : Fix.RefineWithAsync(DropManInstruction);

    private bool CanDropMan() => !Fix.IsBusy && (Fix.CanRefine || Fix.Host is IDropManHost host && host.CanDropMan(Fix));

    /// <summary>⚠ 가운데 [문제 고치기]가 고칠 수 있는 것(설계 2026-12-26 F). 못 만듦 · 너무 짧음 · 똑같음 · 앱이 고친 문장은 아니다.</summary>
    private static readonly HashSet<string> FixableDoubts = new(StringComparer.Ordinal)
    {
        PictureLineCheck.Looks, PictureLineCheck.Clothing, PictureLineCheck.Absent, PictureLineCheck.Vague, PictureLineCheck.Inside,
        PictureLineCheck.ManNotTagged, PictureLineCheck.TooManyHands, PictureLineCheck.TooLong,
    };

    /// <summary>[문제 고치기]를 보일 줄: ⚠에 고칠 수 있는 문제가 있고, 그 줄을 맡는 쪽이 있다.</summary>
    public bool HasFixable => Fix.Host is IProblemFixHost host && host.CanFixProblems(Fix)
        && Doubts.Any(d => FixableDoubts.Contains(d) || d.StartsWith(ViewModels.Workbench.WorkbenchViewModel.UnseenDoubt, StringComparison.Ordinal)
            || d.StartsWith(ViewModels.Workbench.WorkbenchViewModel.LeftOutDoubt, StringComparison.Ordinal));

    /// <summary>[문제 고치기](설계 2026-12-26 F): 그 줄의 ⚠ 문제를 모두 짚어 그 곳만 고친다(<see cref="IProblemFixHost"/>). 앞 문장은 ↶로.</summary>
    [RelayCommand(CanExecute = nameof(CanFixProblems))]
    private Task FixProblems() => Fix.Host is IProblemFixHost host && host.CanFixProblems(Fix)
        ? Fix.RefineFromAsync(ct => host.FixProblemsAsync(Fix, ct))
        : Task.CompletedTask;

    private bool CanFixProblems() => !Fix.IsBusy && Fix.Host is IProblemFixHost host && host.CanFixProblems(Fix);

    /// <summary>이야기 쪽이고 아직 문장이 없다.</summary>
    public bool IsStory => _story && Fix.En.Trim().Length == 0;
    public bool CanUse => !IsStory;
    public bool Dimmed => !Use || IsStory;

    public bool WillInsert => Use && !IsStory && SentenceGuard.Clean(Fix.En).Length > 0;

    /// <summary>처음과 다르다(고쳤거나 넣기/빼기를 바꿨다) — 닫을 때 묻는다.</summary>
    public bool IsChanged => Fix.IsChanged || Use == _story;

    /// <summary>넣을 문장. 사람이 고친 문장이라 가중치 문법을 깨는 글자만 뺀다.</summary>
    public SceneLine Result => new(true, SentenceGuard.Clean(Fix.En), Fix.Current.Ko);

    /// <summary>문장이 바뀌었다(받기 · 고치기 · 손 고침 · ↶).</summary>
    public event Action<ReviewRow>? Changed;
}

/// <summary>전제 후보 한 줄: 체크하면 넣는다(여럿이면 줄마다 하나).</summary>
public sealed partial class PremiseRow(FixRowViewModel fix) : ObservableObject
{
    public FixRowViewModel Fix { get; } = fix;
    [ObservableProperty] private bool _use = true;
}

/// <summary>창에 줄 것. <see cref="Premises"/>가 있으면 이어지는 작품(전제 · 줄거리 · 이야기 쪽), 없으면 서로 다른 그림.</summary>
/// <param name="File">그림 파일(크게 보기).</param>
/// <param name="Doubts">확인해 볼 것(<see cref="PictureLineCheck"/>) — 이야기 쪽을 뺀 줄로 부른다.</param>
public sealed record ReviewSetup(
    IReadOnlyList<ReviewRow> Rows,
    Func<string, (string? Path, bool FromThumbnail)> File,
    Func<IReadOnlyList<ReviewRow>, IReadOnlyDictionary<string, IReadOnlyList<string>>> Doubts)
{
    public IReadOnlyList<PremiseRow>? Premises { get; init; }
    public bool Story => Premises is not null;
    public string StoryKo { get; init; } = "";
    /// <summary>이야기 쪽으로 보이는 켜진 카드 이름(이어지는 작품).</summary>
    public IReadOnlyList<string> StoryCardNames { get; init; } = [];
    /// <summary>장면 문장을 만들 때 맥락으로 준 전제 — 고른 전제가 이것과 다르면 알린다.</summary>
    public string LinesPremise { get; init; } = "";
    /// <summary>전제 후보를 더 받는다(줄거리가 없으면 null).</summary>
    public Func<CancellationToken, Task<WriterCall<IReadOnlyList<PremiseCandidate>>>>? MorePremises { get; init; }
    /// <summary>후보 · 직접 쓴 전제의 줄을 만든다.</summary>
    public Func<PremiseCandidate, PremiseRow>? NewPremise { get; init; }
    /// <summary>서로 다른 그림: 지난번 이야기 쪽으로 꺼진 것으로 보이는 카드 수, 지난번 자동 전제 수.</summary>
    public int StoryCardsOff { get; init; }
    public int OldPremises { get; init; }
    public FixSession? Session { get; init; }
    /// <summary>고른 카드의 문장만 바꾼다([문장 다시 만들기]) — 카드를 켜고 끄는 고르기를 숨긴다.</summary>
    public bool LinesOnly { get; init; }
    /// <summary>창 제목(없으면 종류에 따라).</summary>
    public string? Title { get; init; }
    /// <summary>[넣기]할 장면 문장의 세기 — 처음 값(마지막에 고른 값). <see cref="LinesOnly"/>면 고르지 않는다(있던 세기를 지킨다).</summary>
    public double LineWeight { get; init; } = SentenceAssembler.SceneWeight;
    /// <summary>창을 닫을 때(넣기 · 취소) 지금 글을 받는다 — 모델 없이 다시 열려고.</summary>
    public Action<ReviewState>? Keep { get; init; }
    /// <summary>다시 받을 모델 고르기(둘 이상이면 보인다 — 글 모델과 JoyCaption을 둘 다 받아 둔 때). <see cref="RetryModel"/>은 처음 값.</summary>
    public IReadOnlyList<RetryOption> RetryOptions { get; init; } = [];
    public RetryModel RetryModel { get; init; }
    /// <summary>모델을 바꿨다 — 줄들이 함께 쓰는 쪽에 알리고 기억한다.</summary>
    public Action<RetryModel>? RetryModelChanged { get; init; }
}

/// <summary>창을 닫을 때의 글: 그림마다 지금 문장(이야기 쪽은 거짓 + 빈 문장), 글이 있는 전제, 고치거나 다시 받은 줄, 장면 문장의 맥락이던 전제.</summary>
public sealed record ReviewState(IReadOnlyDictionary<string, SceneLine> Lines, IReadOnlyList<PremiseCandidate> Premises, IReadOnlySet<string> Edited, string LinesPremise);

/// <summary>고른 것: 전제(비면 넣지 않음), 이야기 카드를 끌지, 넣을 문장(이미지 Id → 문장), 카드를 끌 그림(뺀 그림 · 이야기 쪽), 뺀 그림,
/// 꺼진 카드를 다시 켤지, 사람이 고친 줄.</summary>
public sealed record SentenceReviewChoice(IReadOnlyList<PremiseCandidate> Premises, bool DisableStoryCards, IReadOnlyDictionary<string, SceneLine> Lines,
    IReadOnlySet<string> TurnOff, IReadOnlySet<string> LeftOut, bool TurnOnStoryCards)
{
    public IReadOnlySet<string> Edited { get; init; } = new HashSet<string>();
    /// <summary>장면 문장을 넣을 세기.</summary>
    public double LineWeight { get; init; } = SentenceAssembler.SceneWeight;
}

public enum ReviewFilter { Doubts, All, Out, Story }

/// <summary>문장 분석의 확인 창(두 종류 하나로, 설계 2026-12-22). 수백 장이라도 하나씩 고르지 않게: 처음부터 모두 넣기로 되어 있고, 앱이 고른
/// "확인할 것"만 먼저 보인다. 줄마다 손으로 고치거나 [다시 받기] · 말로 고치기 · ↶, 고른 줄은 한꺼번에(그림 없이 묻는 줄은 여러 줄씩 함께, 멈출 수 있다).
/// 이어지는 작품이면 위에 줄거리와 전제 후보(고치기 줄)를 두고, 전제를 바꾸면 보이는 줄을 다시 받을지 알린다.
/// [넣기]는 돌던 요청을 멈추고 보이는 문장을 넣는다.</summary>
public sealed class SentenceReviewWindow : Window
{
    private static readonly Brush Muted = Brushes.Gray;
    private static readonly Brush Warning = Frozen(Color.FromRgb(0xB2, 0x5E, 0x00));
    private static readonly Brush NoticeBack = Frozen(Color.FromRgb(0xFF, 0xF4, 0xD6));
    private static readonly Brush Canvas = Frozen(Color.FromRgb(0xF2, 0xF2, 0xF2));

    private readonly ReviewSetup _setup;
    private readonly IReadOnlyList<ReviewRow> _rows;
    private readonly ObservableCollection<PremiseRow> _premises = new();
    private readonly ListCollectionView _view;
    private readonly ListBox _list = new()
    {
        SelectionMode = SelectionMode.Extended, HorizontalContentAlignment = HorizontalAlignment.Stretch,
    };
    private readonly TextBlock _summary = new() { TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 0, 0, 8) };
    private readonly RadioButton _showDoubts = Radio(), _showAll = Radio(), _showOut = Radio(), _showStory = Radio();
    private readonly TextBox _search = new() { VerticalContentAlignment = VerticalAlignment.Center,
        ToolTip = "한국어 뜻 · 영어 문장 · 파일 이름에서 찾습니다. 공백으로 나눈 낱말이 전부 든 것만, '-낱말'은 그 낱말이 없는 것만." };
    private readonly TextBlock _empty = new() { Text = "여기에 해당하는 그림이 없습니다.", Foreground = Muted, HorizontalAlignment = HorizontalAlignment.Center,
        VerticalAlignment = VerticalAlignment.Center, IsHitTestVisible = false };
    private readonly Button _insert = new() { Padding = new Thickness(14, 4, 14, 4), MinWidth = 110, FontWeight = FontWeights.SemiBold };
    private readonly ComboBox _lineWeight = new() { MinWidth = 64, ItemStringFormat = "0.##", VerticalContentAlignment = VerticalAlignment.Center };
    private readonly Button _allIn = Plain("보이는 것 모두 넣기"), _allOut = Plain("보이는 것 모두 빼기"), _browse = Plain("크게 보며 넘기기");
    private readonly Button _retryPicked = Plain("고른 줄 다시 받기"), _refinePicked = Plain("고치기"), _stopBulk = Plain("멈추기"), _fixAll = Plain(FixAllLabel(0)),
        _meanAll = Plain(MeanAllLabel(0));
    private readonly Button _undoLast = Plain(UndoLastLabel(0)), _pickWriter = Plain(""), _pickCaption = Plain(""), _dropChoices = Plain(DropChoicesText);
    private readonly DockPanel _afterBar = new() { Margin = new Thickness(0, 4, 0, 0) };
    private readonly StackPanel _choicesBar = new() { Orientation = Orientation.Horizontal };
    /// <summary>마지막 여러 줄 일이 줄에 쌓은 판(설계 2026-12-26 I) — [방금 바뀐 n줄 되돌리기]가 걷는다. 바꾼 줄이 없던 일은 앞 것을 그대로 둔다.</summary>
    private List<Undoable>? _lastChanged;
    private readonly ComboBox _retryPicker = new() { MinWidth = 210, VerticalContentAlignment = VerticalAlignment.Center,
        ToolTip = "줄마다 [다시 받기]와 [고른 줄 다시 받기]가 쓸 모델입니다. 글 모델은 읽은 내용으로(문장 쓸 때 그림도 보고 받았으면 그 그림도 함께), JoyCaption은 원본 그림을 다시 봅니다(이야기 · 전제는 모릅니다). " +
                  "둘 다면 JoyCaption 다음 글 모델 순서로 두 문장을 나란히 받고, 글 모델이 JoyCaption 문장의 뜻도 옮깁니다. [이걸로]로 고릅니다. 고른 값은 기억합니다." };
    private RetryModel _retryModel;
    private readonly TextBox _bulkInstruction = new() { MinWidth = 200, VerticalContentAlignment = VerticalAlignment.Center,
        ToolTip = "고른 줄마다 같은 말로 고칩니다(여러 줄씩 함께)." };
    private readonly TextBlock _bulkText = new() { Foreground = Muted, Margin = new Thickness(0, 4, 0, 0), TextWrapping = TextWrapping.Wrap };
    private readonly CheckBox _offWhenOut = new() { Content = "뺀 그림은 카드도 끄기(다시 켤 수 있음)", Margin = new Thickness(0, 0, 0, 4),
        ToolTip = "끄지 않으면 문장만 빼고, 카드는 지금 상태 그대로 둡니다." };
    private readonly CheckBox _turnOn = new() { IsChecked = true, Margin = new Thickness(0, 0, 0, 4),
        ToolTip = "전에 한 작품으로 읽었을 때 노출이 없다고 꺼진 것으로 보이는 카드입니다. 뺀 그림의 카드는 켜지 않습니다." };
    private readonly CheckBox _disableStory = new() { IsChecked = true, Margin = new Thickness(0, 0, 0, 2) };
    private readonly Border _premiseNotice = new() { Background = NoticeBack, Padding = new Thickness(8, 4, 8, 4), Margin = new Thickness(0, 6, 0, 6), Visibility = Visibility.Collapsed };
    private readonly TextBlock _premiseNote = new() { Foreground = Muted, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 4, 0, 0) };
    private readonly DispatcherTimer _doubtTimer = new() { Interval = TimeSpan.FromMilliseconds(300) };
    private string _linesPremise;
    private CancellationTokenSource? _bulk;
    private CancellationTokenSource? _morePremises;
    private bool _batch;
    private bool _bulkQueued;

    internal SentenceReviewWindow(ReviewSetup setup)
    {
        _setup = setup;
        _rows = setup.Rows;
        _linesPremise = setup.LinesPremise;
        _retryModel = setup.RetryModel;
        Title = setup.Title ?? (setup.Story ? "문장 분석 — 전제와 장면 문장 확인" : "문장 분석 — 그림마다 한 문장");
        Width = 940;
        Height = setup.Story ? 900 : 780;
        MinWidth = 640;
        MinHeight = 460;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        ShowInTaskbar = false;

        _view = new ListCollectionView(_rows.ToList());
        _list.ItemsSource = _view;
        _list.ItemTemplate = RowTemplate();
        _list.ItemContainerStyle = RowStyle();
        ScrollViewer.SetHorizontalScrollBarVisibility(_list, ScrollBarVisibility.Disabled);
        VirtualizingPanel.SetIsVirtualizing(_list, true);
        VirtualizingPanel.SetVirtualizationMode(_list, VirtualizationMode.Recycling);
        VirtualizingPanel.SetScrollUnit(_list, ScrollUnit.Pixel);
        _list.AddHandler(MouseLeftButtonUpEvent, new MouseButtonEventHandler(OnThumbClick), handledEventsToo: true);
        _list.PreviewKeyDown += OnRowsKey;
        _list.SelectionChanged += (_, _) => UpdateBulk();

        foreach (var p in setup.Premises ?? []) AddPremise(p);
        foreach (var row in _rows)
        {
            row.PropertyChanged += OnRowChanged;
            row.Changed += _ => { _doubtTimer.Stop(); _doubtTimer.Start(); };
            row.Fix.PropertyChanged += (_, e) => { if (e.PropertyName is nameof(FixRowViewModel.KoStale) or nameof(FixRowViewModel.HasChoices)) QueueBulk(); };
        }
        _doubtTimer.Tick += (_, _) =>
        {
            _doubtTimer.Stop();
            FindDoubts();
        };
        FindDoubts();

        Content = Layout();
        int doubts = _rows.Count(r => r.HasDoubts && !r.IsStory);
        (doubts > 0 ? _showDoubts : _showAll).IsChecked = true;
        foreach (var r in new[] { _showDoubts, _showAll, _showOut, _showStory }) r.Checked += (_, _) => Filter();
        _search.TextChanged += (_, _) => Filter();
        Filter();
        UpdateCounts();
        UpdateBulk();
        UpdatePremiseNotice();

        PreviewKeyDown += (_, e) =>
        {
            if (e.Key != Key.Enter || Keyboard.Modifiers != ModifierKeys.Control || !_insert.IsEnabled) return;
            e.Handled = true;
            Finish();
        };
        Closing += OnClosing;
        Closed += (_, _) => _setup.Keep?.Invoke(State());
        Closed += (_, _) => _doubtTimer.Stop();
    }

    /// <summary>고른 것, 취소면 null.</summary>
    internal SentenceReviewChoice? Choice { get; private set; }

    /// <summary>지금 목록에 보이는 줄.</summary>
    internal IReadOnlyList<ReviewRow> Shown => _view.Cast<ReviewRow>().ToList();

    internal string InsertText => _insert.Content as string ?? "";

    /// <summary>고른 문장 세기(점검이 바꿀 수 있게 set도).</summary>
    internal double LineWeight
    {
        get => _lineWeight.SelectedItem is double w ? w : _setup.LineWeight;
        set
        {
            var weight = Math.Round(value, 2);
            if (!_lineWeight.Items.Contains(weight)) _lineWeight.Items.Add(weight);
            _lineWeight.SelectedItem = weight;
        }
    }

    internal bool LineWeightShown => !_setup.LinesOnly;

    internal bool RetryModelShown => _setup.RetryOptions.Count > 1;

    /// <summary>다시 받을 모델(점검이 바꿀 수 있게 set도 — 고르기 칸을 바꾼다).</summary>
    internal RetryModel RetryModel
    {
        get => _retryModel;
        set => _retryPicker.SelectedItem = _setup.RetryOptions.FirstOrDefault(o => o.Model == value) ?? _retryPicker.SelectedItem;
    }

    /// <summary>지금 글(<see cref="ReviewSetup.Keep"/>에 넘기는 것).</summary>
    internal ReviewState State() => new(
        _rows.ToDictionary(r => r.ImageId, r => new SceneLine(!r.IsStory, r.Fix.En.Trim(), r.Fix.Current.Ko), StringComparer.Ordinal),
        _premises.Where(p => p.Fix.En.Trim().Length > 0).Select(p => new PremiseCandidate(p.Fix.En.Trim(), p.Fix.Current.Ko)).ToList(),
        _rows.Where(r => r.Fix.IsChanged).Select(r => r.ImageId).ToHashSet(StringComparer.Ordinal),
        _linesPremise);

    /// <summary>고른 전제가 장면 문장을 만들 때의 전제와 다르다(이어지는 작품).</summary>
    internal bool PremiseChanged => _setup.Story && !Same(CurrentPremise, _linesPremise);

    /// <summary>여러 줄을 차례로 할 때마다 진행 글("다시 받는 중 2/5").</summary>
    internal event Action<string>? BulkProgress;

    internal static SentenceReviewChoice? Ask(Window? owner, ReviewSetup setup)
    {
        var window = new SentenceReviewWindow(setup) { Owner = owner ?? Application.Current.MainWindow };
        window.ShowDialog();
        return window.Choice;
    }

    private string CurrentPremise => _premises.FirstOrDefault(p => p.Use && p.Fix.En.Trim().Length > 0)?.Fix.En.Trim() ?? "";

    private UIElement Layout()
    {
        var root = new DockPanel { Margin = new Thickness(12) };
        DockTop(root, _summary);
        if (_setup.Story) DockTop(root, PremisePanel());
        DockTop(root, FilterBar());
        DockBottom(root, Buttons());
        DockBottom(root, Options());
        if (_setup.Session is { } session)
        {
            var model = new TextBlock { Foreground = Muted, FontSize = 11, Margin = new Thickness(0, 6, 0, 0) };
            model.SetBinding(TextBlock.TextProperty, new Binding(nameof(FixSession.StatusText)) { Source = session });
            DockBottom(root, model);
        }
        DockBottom(root, BulkBar());
        var center = new Grid();
        center.Children.Add(_list);
        center.Children.Add(_empty);
        root.Children.Add(center);
        return root;
    }

    private UIElement PremisePanel()
    {
        var panel = new StackPanel();
        panel.Children.Add(Header("줄거리"));
        panel.Children.Add(new ScrollViewer
        {
            MaxHeight = 90, VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
            Content = new TextBlock { Text = _setup.StoryKo.Length > 0 ? _setup.StoryKo : "(줄거리를 정리하지 못했습니다)", TextWrapping = TextWrapping.Wrap },
        });
        var head = new DockPanel { Margin = new Thickness(0, 8, 0, 2) };
        var buttons = new StackPanel { Orientation = Orientation.Horizontal };
        if (_setup.MorePremises is not null && _setup.NewPremise is not null)
        {
            var more = Plain("후보 더 받기");
            more.ToolTip = "같은 줄거리로 전제 후보를 더 받아 목록에 보탭니다(체크해야 들어갑니다).";
            more.Click += async (_, _) => await MorePremisesAsync(more);
            buttons.Children.Add(more);
        }
        if (_setup.NewPremise is not null)
        {
            var write = Plain("+ 직접 쓰기");
            write.Click += (_, _) => AddPremise(_setup.NewPremise(new PremiseCandidate("", "")));
            buttons.Children.Add(write);
        }
        DockPanel.SetDock(buttons, Dock.Right);
        head.Children.Add(buttons);
        head.Children.Add(new TextBlock { Text = "전제 — 체크한 것 중 줄마다 하나가 들어갑니다(가중치 1.3)", FontWeight = FontWeights.SemiBold, VerticalAlignment = VerticalAlignment.Center, TextWrapping = TextWrapping.Wrap });
        panel.Children.Add(head);
        if (_premises.Count == 0 && _setup.NewPremise is not null) AddPremise(_setup.NewPremise(new PremiseCandidate("", "")));
        var items = new ItemsControl { ItemsSource = _premises, ItemTemplate = PremiseTemplate() };
        panel.Children.Add(new ScrollViewer { MaxHeight = 230, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Content = items });
        panel.Children.Add(_premiseNote);
        _premiseNote.Visibility = Visibility.Collapsed;

        var notice = new DockPanel();
        var retry = Plain("보이는 줄 다시 받기");
        retry.ToolTip = "지금 고른 첫 전제를 맥락으로, 목록에 보이는 줄을 다시 받습니다(그림 없이 묻는 줄은 여러 줄씩 함께, 앞 문장은 줄마다 ↶로).";
        retry.Click += async (_, _) => await RetryShown();
        DockPanel.SetDock(retry, Dock.Right);
        notice.Children.Add(retry);
        notice.Children.Add(new TextBlock { Text = "전제가 바뀌었습니다 — 장면 문장은 앞 전제를 맥락으로 만들었습니다.", TextWrapping = TextWrapping.Wrap, VerticalAlignment = VerticalAlignment.Center });
        _premiseNotice.Child = notice;
        panel.Children.Add(_premiseNotice);

        return new Expander { Header = "줄거리 · 전제", IsExpanded = true, Content = panel, Margin = new Thickness(0, 0, 0, 8) };
    }

    private UIElement FilterBar()
    {
        var bar = new DockPanel { Margin = new Thickness(0, 0, 0, 6) };
        var radios = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
        radios.Children.Add(_showDoubts);
        radios.Children.Add(_showAll);
        radios.Children.Add(_showOut);
        if (_setup.Story) radios.Children.Add(_showStory);
        DockPanel.SetDock(radios, Dock.Left);
        bar.Children.Add(radios);
        _browse.ToolTip = "그림을 크게 띄웁니다. ←/→로 넘기고 스페이스로 넣기/빼기를 바꿉니다. 지금 보이는 것만 넘깁니다.";
        _browse.Click += (_, _) => Preview(_list.SelectedItem as ReviewRow);
        DockPanel.SetDock(_browse, Dock.Right);
        bar.Children.Add(_browse);
        var find = new TextBlock { Text = "찾기", VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 4, 0) };
        DockPanel.SetDock(find, Dock.Left);
        bar.Children.Add(find);
        bar.Children.Add(_search);
        return bar;
    }

    /// <summary>여러 줄 넣기 · 빼기 안내(버튼 줄 끝, 자리가 없으면 다음 줄).</summary>
    internal const string BulkHintText = "여러 줄을 골라(Shift · Ctrl) 스페이스를 누르면 넣기/빼기가 한꺼번에 바뀝니다.";

    private UIElement BulkBar()
    {
        var panel = new StackPanel { Margin = new Thickness(0, 6, 0, 0) };
        // 넘치면 다음 줄로(사용자 지적 2026-12-28): 예전에는 버튼(왼쪽)과 다시 받을 모델(오른쪽)이 먼저 자리를 잡고 남은 틈에 안내 글을 꺾어 넣어,
        // 창 폭 940에서 글이 한 글자씩 꺾이고 버튼까지 세로로 길어졌다. 안내 글은 꺾지 않고, 자리가 없으면 통째로 다음 줄에.
        var first = new WrapPanel();
        _allIn.Click += (_, _) => SetUse(Shown.Where(r => r.CanUse).ToList(), true);
        _allOut.Click += (_, _) => SetUse(Shown.Where(r => r.CanUse).ToList(), false);
        first.Children.Add(_allIn);
        first.Children.Add(_allOut);
        _fixAll.ToolTip = "보이는 줄 가운데 [문제 고치기]가 있는 줄을 모두 그것처럼 고칩니다. 원본 그림이 있는 줄은 그림과 함께 하나씩, 없는 줄은 설명만으로 여러 줄씩 함께. " +
                          "[멈추기]로 멈추고, 다시 누르면 남은 줄을 이어서 고칩니다. 줄마다 ↶로 앞 문장.";
        _fixAll.Click += async (_, _) => await FixAllProblems();
        first.Children.Add(_fixAll);
        _meanAll.ToolTip = "보이는 줄 가운데 뜻이 지금 문장과 맞지 않는 줄(손으로 고쳤거나 뜻을 받지 못한 줄)의 뜻을 한 번에 받습니다(글 모델 · 여러 줄씩 함께). " +
                           "받는 동안 손으로 더 고친 줄의 뜻은 버립니다.";
        _meanAll.Click += async (_, _) => await MeanAll();
        first.Children.Add(_meanAll);
        if (RetryModelShown)
        {
            var pick = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(8, 0, 6, 0) };
            pick.Children.Add(new TextBlock { Text = "다시 받을 모델", VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 6, 0), ToolTip = _retryPicker.ToolTip });
            foreach (var option in _setup.RetryOptions) _retryPicker.Items.Add(option);
            _retryPicker.SelectedItem = _setup.RetryOptions.FirstOrDefault(o => o.Model == _retryModel) ?? _setup.RetryOptions[0];
            _retryModel = ((RetryOption)_retryPicker.SelectedItem).Model;
            _retryPicker.SelectionChanged += (_, _) => OnRetryModel();
            pick.Children.Add(_retryPicker);
            first.Children.Add(pick);
        }
        first.Children.Add(new TextBlock { Foreground = Muted, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 3, 0, 3), TextTrimming = TextTrimming.CharacterEllipsis,
            Text = BulkHintText, ToolTip = BulkHintText });
        panel.Children.Add(first);

        var second = new DockPanel { Margin = new Thickness(0, 4, 0, 0) };
        _retryPicked.ToolTip = "고른 줄마다 같은 질문을 다시 해 새 문장을 받습니다. 그림 없이 묻는 줄은 여러 줄씩 함께, 그림을 싣는 줄(JoyCaption · 그림도 보고 받은 줄)은 그 뒤에 하나씩.";
        _retryPicked.Click += async (_, _) => await RetryRows(Picked());
        _refinePicked.ToolTip = "고른 줄마다 왼쪽 말로 고칩니다(여러 줄씩 함께).";
        _refinePicked.Click += async (_, _) => await RefineRows(Picked(), _bulkInstruction.Text);
        _bulkInstruction.TextChanged += (_, _) => UpdateBulk();
        _stopBulk.Click += (_, _) => StopBulk();
        // 칸은 남은 너비를 채우고 글이 길어도 넓어지지 않는다(넘치는 글은 칸 안에서 밀린다). 진행 글은 아래 제 줄에.
        var left = new StackPanel { Orientation = Orientation.Horizontal };
        left.Children.Add(_retryPicked);
        left.Children.Add(new TextBlock { Text = "고른 줄에 같은 말로:", VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(6, 0, 4, 0) });
        DockPanel.SetDock(left, Dock.Left);
        second.Children.Add(left);
        var right = new StackPanel { Orientation = Orientation.Horizontal };
        right.Children.Add(_refinePicked);
        right.Children.Add(_stopBulk);
        DockPanel.SetDock(right, Dock.Right);
        second.Children.Add(right);
        var box = new Grid();
        box.Children.Add(_bulkInstruction);
        var example = new TextBlock { Text = FixRowView.InstructionExample, Foreground = Brushes.Silver, IsHitTestVisible = false, Margin = new Thickness(5, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center };
        _bulkInstruction.TextChanged += (_, _) => example.Visibility = _bulkInstruction.Text.Length == 0 ? Visibility.Visible : Visibility.Collapsed;
        box.Children.Add(example);
        second.Children.Add(box);
        panel.Children.Add(second);

        // 여러 줄 일 뒤: 고를 문장을 한 번에 고르기 · 버리기, 방금 바뀐 줄 되돌리기(설계 2026-12-26 I) — 그럴 줄이 있을 때만
        _choicesBar.Children.Add(new TextBlock { Text = "고를 문장이 있는 줄:", VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 4, 0) });
        _pickWriter.ToolTip = "고를 문장이 있는 보이는 줄마다 이 모델의 문장을 [이걸로] 고릅니다. 이 모델의 문장을 받지 못한 줄은 고를 문장을 그대로 둡니다.";
        _pickCaption.ToolTip = _pickWriter.ToolTip;
        _pickWriter.Click += (_, _) => PickAll(RetryModel.Writer);
        _pickCaption.Click += (_, _) => PickAll(RetryModel.Caption);
        _dropChoices.ToolTip = "고를 문장이 있는 보이는 줄마다 고를 문장을 버립니다(지금 문장 그대로).";
        _dropChoices.Click += (_, _) => DropAllChoices();
        _choicesBar.Children.Add(_pickWriter);
        _choicesBar.Children.Add(_pickCaption);
        _choicesBar.Children.Add(_dropChoices);
        _undoLast.ToolTip = "마지막 여러 줄 일(다시 받기 · 고치기 · 문제 고치기 · 한 번에 고르기)이 바꾼 줄을 한 번에 앞 문장으로 되돌립니다. " +
                            "그 뒤로 손으로 고쳤거나 다시 받은 줄은 그대로 둡니다.";
        _undoLast.Click += (_, _) => UndoLast();
        DockPanel.SetDock(_undoLast, Dock.Right);
        _afterBar.Children.Add(_undoLast);
        _afterBar.Children.Add(_choicesBar);
        panel.Children.Add(_afterBar);

        _bulkText.Visibility = Visibility.Collapsed;
        panel.Children.Add(_bulkText);
        return panel;
    }

    private UIElement Options()
    {
        var panel = new StackPanel { Margin = new Thickness(0, 8, 0, 0) };
        if (_setup.LinesOnly)
        {
            _offWhenOut.IsChecked = false;
            panel.Children.Add(new TextBlock { Text = "넣는 그림의 문장만 바꿉니다. 뺀 그림은 지금 문장 그대로 두고, 카드는 켜고 끄지 않습니다.", Foreground = Muted, TextWrapping = TextWrapping.Wrap });
            return panel;
        }
        panel.Children.Add(_offWhenOut);
        if (_setup.Story)
        {
            panel.Children.Add(_disableStory);
            if (_setup.StoryCardNames.Count > 0)
            {
                const int listed = 15;
                var names = string.Join(", ", _setup.StoryCardNames.Take(listed)) + (_setup.StoryCardNames.Count > listed ? $" 외 {_setup.StoryCardNames.Count - listed}장" : "");
                panel.Children.Add(new TextBlock { Text = names, Foreground = Muted, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(18, 0, 0, 4) });
            }
        }
        else
        {
            _turnOn.Content = $"지난 분석에서 이야기 쪽으로 꺼진 것으로 보이는 카드 {_setup.StoryCardsOff}장 다시 켜기";
            _turnOn.Visibility = _setup.StoryCardsOff > 0 ? Visibility.Visible : Visibility.Collapsed;
            panel.Children.Add(_turnOn);
            if (_setup.OldPremises > 0)
                panel.Children.Add(new TextBlock { Text = $"지난번에 자동으로 넣은 전제 {_setup.OldPremises}개는 뺍니다(직접 고치거나 넣은 전제는 남깁니다).", Foreground = Muted, TextWrapping = TextWrapping.Wrap });
        }
        return panel;
    }

    private UIElement Buttons()
    {
        var row = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 10, 0, 0) };
        _insert.ToolTip = "보이는 문장을 넣습니다(Ctrl+Enter). 받는 중인 줄은 멈추고 지금 문장을 넣습니다.";
        _insert.Click += (_, _) => Finish();
        if (!_setup.LinesOnly)
        {
            // 0.5~2.0을 0.1씩. 기억한 값이 그 사이 값(예: 1.25)이면 그것도 넣는다.
            var weights = Enumerable.Range(5, 16).Select(i => i / 10.0).ToList();
            if (!weights.Contains(_setup.LineWeight)) weights.Add(_setup.LineWeight);
            foreach (var w in weights.Order()) _lineWeight.Items.Add(w);
            _lineWeight.SelectedItem = _setup.LineWeight;
            const string tip = "넣을 장면 문장의 세기입니다. 고른 값은 기억해 다음 분석 · 문장 다시 만들기에도 씁니다.";
            _lineWeight.ToolTip = tip + (_setup.Story ? " 전제의 세기(1.3)는 바뀌지 않습니다." : "");
            row.Children.Add(new TextBlock { Text = "문장 세기", VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 6, 0), ToolTip = _lineWeight.ToolTip });
            _lineWeight.Margin = new Thickness(0, 0, 12, 0);
            row.Children.Add(_lineWeight);
        }
        row.Children.Add(_insert);
        if (_setup.Story)
        {
            var noPremise = Plain("전제 빼고 넣기");
            noPremise.Margin = new Thickness(6, 0, 0, 0);
            noPremise.Click += (_, _) => Finish(withPremises: false);
            row.Children.Add(noPremise);
        }
        var cancel = new Button { Content = "취소", IsCancel = true, Padding = new Thickness(12, 4, 12, 4), Margin = new Thickness(6, 0, 0, 0) };
        row.Children.Add(cancel);
        return row;
    }

    private DataTemplate RowTemplate()
    {
        var dock = new FrameworkElementFactory(typeof(DockPanel));
        dock.SetValue(MarginProperty, new Thickness(0, 4, 0, 4));

        var use = new FrameworkElementFactory(typeof(CheckBox));
        use.SetValue(DockPanel.DockProperty, Dock.Left);
        use.SetValue(VerticalAlignmentProperty, VerticalAlignment.Top);
        use.SetValue(MarginProperty, new Thickness(2, 6, 8, 0));
        use.SetValue(FocusableProperty, false);
        use.SetValue(ToolTipProperty, "체크하면 넣습니다.");
        use.SetBinding(ToggleButton.IsCheckedProperty, new Binding(nameof(ReviewRow.Use)));
        use.SetBinding(IsEnabledProperty, new Binding(nameof(ReviewRow.CanUse)));
        dock.AppendChild(use);

        var thumb = new FrameworkElementFactory(typeof(Border));
        thumb.SetValue(DockPanel.DockProperty, Dock.Left);
        thumb.SetValue(WidthProperty, 96.0);
        thumb.SetValue(HeightProperty, 96.0);
        thumb.SetValue(Border.BackgroundProperty, Canvas);
        thumb.SetValue(MarginProperty, new Thickness(0, 0, 10, 0));
        thumb.SetValue(VerticalAlignmentProperty, VerticalAlignment.Top);
        thumb.SetValue(CursorProperty, Cursors.Hand);
        thumb.SetValue(ToolTipProperty, "눌러서 크게 보기");
        thumb.SetValue(TagProperty, ThumbTag);
        var image = new FrameworkElementFactory(typeof(Image));
        image.SetValue(Image.StretchProperty, Stretch.Uniform);
        image.SetBinding(Image.SourceProperty, new Binding(nameof(ReviewRow.Thumbnail)));
        thumb.AppendChild(image);
        dock.AppendChild(thumb);

        var body = new FrameworkElementFactory(typeof(StackPanel));
        var title = new FrameworkElementFactory(typeof(WrapPanel));
        title.SetValue(MarginProperty, new Thickness(0, 0, 0, 2));
        var name = new FrameworkElementFactory(typeof(TextBlock));
        name.SetValue(TextBlock.FontWeightProperty, FontWeights.SemiBold);
        name.SetValue(MarginProperty, new Thickness(0, 0, 8, 0));
        name.SetBinding(TextBlock.TextProperty, new Binding(nameof(ReviewRow.Name)) { Mode = BindingMode.OneTime });
        title.AppendChild(name);
        var doubt = new FrameworkElementFactory(typeof(TextBlock));
        doubt.SetValue(TextBlock.ForegroundProperty, Warning);
        doubt.SetBinding(TextBlock.TextProperty, new Binding(nameof(ReviewRow.DoubtText)));
        title.AppendChild(doubt);
        var story = new FrameworkElementFactory(typeof(TextBlock));
        story.SetValue(TextBlock.ForegroundProperty, Muted);
        story.SetValue(TextBlock.TextProperty, "이야기 쪽 — 문장을 받거나 쓰면 넣을 줄이 됩니다");
        story.SetBinding(VisibilityProperty, new Binding(nameof(ReviewRow.IsStory)) { Converter = new BooleanToVisibilityConverter() });
        title.AppendChild(story);
        var dropMan = new FrameworkElementFactory(typeof(Button));
        dropMan.SetValue(ContentControl.ContentProperty, "남자 빼고 고치기");
        dropMan.SetValue(Control.PaddingProperty, new Thickness(6, 0, 6, 0));
        dropMan.SetValue(MarginProperty, new Thickness(8, 0, 0, 0));
        dropMan.SetValue(ToolTipProperty, "그림에 남자가 없으면 문장에서 남자를 빼고 고칩니다(앞 문장은 ↶로). 태거가 놓친 남자(손만 보이는 그림 등)면 그대로 두세요.");
        dropMan.SetBinding(ButtonBase.CommandProperty, new Binding(nameof(ReviewRow.DropManCommand)));
        dropMan.SetBinding(VisibilityProperty, new Binding(nameof(ReviewRow.ManFlagged)) { Converter = new BooleanToVisibilityConverter() });
        title.AppendChild(dropMan);
        var fixProblems = new FrameworkElementFactory(typeof(Button));
        fixProblems.SetValue(ContentControl.ContentProperty, FixProblemsText);
        fixProblems.SetValue(Control.PaddingProperty, new Thickness(6, 0, 6, 0));
        fixProblems.SetValue(MarginProperty, new Thickness(8, 0, 0, 0));
        fixProblems.SetValue(ToolTipProperty, "⚠의 문제(생김새 · not/without · 추측 말 · 몸속 보기 · 그림과 다른 곳 · 남자 · 손 개수 · 너무 김)를 모델에게 알려 주고 그 곳만 고칩니다.\n" +
            "그림 설명과 함께, 원본 그림이 있으면 그림도 봅니다. 문제가 줄지 않았거나 다른 문제가 생긴 답은 받지 않습니다.\n" +
            "일부만 고쳐지면 한 번 누름 안에서 이어 고칩니다(많아야 " + SentenceReading.ProblemAsks + "번 물음). 앞 문장은 ↶로 한 번에 돌아갑니다.");
        fixProblems.SetBinding(ButtonBase.CommandProperty, new Binding(nameof(ReviewRow.FixProblemsCommand)));
        fixProblems.SetBinding(VisibilityProperty, new Binding(nameof(ReviewRow.HasFixable)) { Converter = new BooleanToVisibilityConverter() });
        title.AppendChild(fixProblems);
        body.AppendChild(title);
        var fix = new FrameworkElementFactory(typeof(FixRowView));
        fix.SetBinding(DataContextProperty, new Binding(nameof(ReviewRow.Fix)));
        body.AppendChild(fix);
        dock.AppendChild(body);
        return new DataTemplate { VisualTree = dock };
    }

    private static DataTemplate PremiseTemplate()
    {
        var dock = new FrameworkElementFactory(typeof(DockPanel));
        dock.SetValue(MarginProperty, new Thickness(0, 4, 0, 6));
        var use = new FrameworkElementFactory(typeof(CheckBox));
        use.SetValue(DockPanel.DockProperty, Dock.Left);
        use.SetValue(VerticalAlignmentProperty, VerticalAlignment.Top);
        use.SetValue(MarginProperty, new Thickness(0, 6, 8, 0));
        use.SetValue(ToolTipProperty, "체크하면 넣습니다(여럿이면 줄마다 하나).");
        use.SetBinding(ToggleButton.IsCheckedProperty, new Binding(nameof(PremiseRow.Use)));
        dock.AppendChild(use);
        var fix = new FrameworkElementFactory(typeof(FixRowView));
        fix.SetBinding(DataContextProperty, new Binding(nameof(PremiseRow.Fix)));
        dock.AppendChild(fix);
        return new DataTemplate { VisualTree = dock };
    }

    private static Style RowStyle()
    {
        var style = new Style(typeof(ListBoxItem));
        style.Setters.Add(new Setter(HorizontalContentAlignmentProperty, HorizontalAlignment.Stretch));
        var dim = new DataTrigger { Binding = new Binding(nameof(ReviewRow.Dimmed)), Value = true };
        dim.Setters.Add(new Setter(OpacityProperty, 0.55));
        style.Triggers.Add(dim);
        return style;
    }

    private const string ThumbTag = "thumb";

    /// <summary>줄마다의 [문제 고치기] 버튼 글.</summary>
    public const string FixProblemsText = "문제 고치기";

    private void AddPremise(PremiseRow row)
    {
        _premises.Add(row);
        row.PropertyChanged += (_, _) => { UpdatePremiseNotice(); UpdateCounts(); };
        row.Fix.VersionChanged += _ => { UpdatePremiseNotice(); UpdateCounts(); };
    }

    private async Task MorePremisesAsync(Button button)
    {
        if (_setup.MorePremises is not { } more || _setup.NewPremise is not { } make) return;
        _morePremises?.Cancel();
        var cts = new CancellationTokenSource();
        _morePremises = cts;
        button.IsEnabled = false;
        ShowPremiseNote("전제 후보를 받는 중…");
        try
        {
            var call = await more(cts.Token);
            if (call.Value is not { } got)
            {
                ShowPremiseNote(call.Error ?? "후보를 받지 못했습니다.");
                return;
            }
            int added = 0;
            foreach (var candidate in got.Where(c => c.En.Length > 0))
            {
                if (_premises.Any(p => Same(p.Fix.En, candidate.En))) continue;
                var row = make(candidate);
                row.Use = false;
                AddPremise(row);
                added++;
            }
            ShowPremiseNote(added > 0 ? $"후보 {added}개를 더했습니다 — 체크해야 들어갑니다." : "새 후보가 나오지 않았습니다 — 한 번 더 해 보세요.");
        }
        catch (OperationCanceledException) { /* 닫거나 넣었다 */ }
        finally
        {
            if (_morePremises == cts) _morePremises = null;
            cts.Dispose();
            button.IsEnabled = true;
        }
    }

    private void ShowPremiseNote(string text)
    {
        _premiseNote.Text = text;
        _premiseNote.Visibility = text.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
    }

    private void UpdatePremiseNotice()
    {
        _premiseNotice.Visibility = PremiseChanged && _rows.Any(r => !r.IsStory) ? Visibility.Visible : Visibility.Collapsed;
    }

    /// <summary>목록에 보이는 줄을 지금 고른 전제로 다시 받는다 — 전제를 쓰는 것은 글 모델뿐이라 고른 모델과 상관없이 글 모델로. 누르는 순간 알림은 내린다.
    /// 그림 없이 묻는 줄은 여러 줄씩 함께(설계 2026-12-26 H).</summary>
    internal Task RetryShown()
    {
        _linesPremise = CurrentPremise;
        UpdatePremiseNotice();
        return ManyRowsAsync(Shown.Where(r => !r.IsStory && r.Fix.CanRetryWith(RetryModel.Writer)).ToList(), "다시 받는 중", RetryJob(_ => RetryModel.Writer));
    }

    /// <summary>고른 줄을 고른 모델로 — 그림 없이 묻는 줄은 여러 줄씩 함께, 그림을 싣는 줄은 그 뒤에 하나씩(설계 2026-12-26 H). 둘 다면 <see cref="RetryBothAsync"/>.</summary>
    internal Task RetryRows(IReadOnlyList<ReviewRow> rows) =>
        _retryModel == RetryModel.Both && RetryModelShown ? RetryBothAsync(rows.Where(r => r.Fix.CanRetry).ToList())
        : ManyRowsAsync(rows.Where(r => r.Fix.CanRetry).ToList(), "다시 받는 중", RetryJob(SingleModel));

    /// <summary>줄의 [다시 받기]가 쓰는 모델 하나: 맡은 쪽이 JoyCaption을 골랐으면 JoyCaption, 아니면 글 모델(둘 다는 <see cref="RetryBothAsync"/>).</summary>
    private static RetryModel SingleModel(ReviewRow row) => row.Fix.Host is IRetryModelHost { Model: RetryModel.Caption } ? RetryModel.Caption : RetryModel.Writer;

    /// <summary>다시 받기: 받는 동안 바쁜 줄(줄에서 따로 누른 것)은 건너뛴다.</summary>
    private static RowJob RetryJob(Func<ReviewRow, RetryModel> model) => new(
        r => r.Fix.Host is IBatchReviewHost host && host.RetriesTogether(r.Fix, model(r)),
        r => !r.Fix.IsBusy && r.Fix.Host is IBatchReviewHost host ? host.PrepareRetry(r.Fix, model(r)) : null,
        r => r.Fix.IsBusy ? null : r.Fix.RetryAsk(model(r)),
        (r, ask) => r.Fix.RetryFromAsync(ask),
        TextHow: "그림 없는 줄 ", AloneHow: "그림과 함께 하나씩", AlonePhase: LlmPhase.Pages);

    /// <summary>둘 다: 모든 줄을 JoyCaption으로 받은 뒤 모든 줄을 글 모델로, 끝에 올라와 있는 글 모델이 JoyCaption 문장의 뜻을 옮긴다(설계 2026-12-24 —
    /// 모델 바꾸기는 두 번 그대로). 글 모델 차례와 뜻은 그림 없이 묻는 줄이면 여러 줄씩 함께(설계 2026-12-26 H — 글 모델 차례는 그림을 싣는 줄을 먼저 해
    /// 뜻을 옮길 때 글 차림이 올라와 있게). 지금 문장은 그대로 두고 줄마다 고를 문장으로 쌓는다. 그사이 고르거나 닫은 줄은 뒤 차례에서 건너뛴다.</summary>
    private Task RetryBothAsync(IReadOnlyList<ReviewRow> rows)
    {
        var (writer, caption) = (NameOf(RetryModel.Writer), NameOf(RetryModel.Caption));
        var captions = new RowJob(_ => false, _ => null,
            r => r.Fix.IsBusy ? null : r.Fix.RetryAsk(RetryModel.Caption),
            (r, ask) => r.Fix.AddChoiceAsync(RetryModel.Caption, fresh: true, next: writer, ask),
            AloneHow: "그림과 함께 하나씩", AlonePhase: LlmPhase.Caption);
        var writers = new RowJob(
            r => r.Fix.Host is IBatchReviewHost host && host.RetriesTogether(r.Fix, RetryModel.Writer),
            r => r.Fix.HasChoices && !r.Fix.IsBusy && r.Fix.Host is IBatchReviewHost host ? host.PrepareRetry(r.Fix, RetryModel.Writer) : null,
            r => r.Fix.HasChoices && !r.Fix.IsBusy ? r.Fix.RetryAsk(RetryModel.Writer) : null,
            (r, ask) => r.Fix.AddChoiceAsync(RetryModel.Writer, fresh: false, next: null, ask),
            TextHow: "그림 없는 줄 ", AloneHow: "그림과 함께 하나씩", AlonePhase: LlmPhase.Pages);
        var meanings = new RowJob(
            r => r.Fix.Host is IBatchReviewHost,
            r => r.Fix.MeaningWanted is { } en && !r.Fix.IsBusy && r.Fix.Host is IBatchReviewHost host ? host.PrepareKorean(en) : null,
            r => r.Fix.MeaningWanted is { } en && !r.Fix.IsBusy && r.Fix.Host is IRetryModelHost host ? ct => host.KoreanOfAsync(en, ct) : null,
            (r, ask) => r.Fix.MeanChoiceAsync(ask));
        var timing = new Timing(_setup.Session, started: _setup.Session is not null, mixed: true);   // 모델을 적어도 한 번 바꾼다
        string? error = null;
        return BulkAsync(rows.Count, async stop =>
        {
            error = await RunJobAsync(rows, captions, new FixProgress($"다시 받는 중({caption})", rows.Count), stop)
                ?? await RunJobAsync(rows, writers, new FixProgress($"다시 받는 중({writer})", rows.Count), stop, aloneFirst: true)
                ?? await RunJobAsync(rows, meanings, new FixProgress($"뜻 받는 중({caption} 문장)", rows.Count), stop);
        }, stopped => stopped ? $"멈췄습니다 — 받은 문장은 줄마다 [이걸로]로 고릅니다. {timing.Took()}"
            : error is not null ? $"{error} — 받은 문장은 줄마다 [이걸로]로 고릅니다. {timing.Took()}"
            : $"{rows.Count}줄에 두 모델의 문장을 받았습니다 — 줄마다 [이걸로]로 고릅니다(고르지 않은 줄은 지금 문장 그대로). {timing.Took()}");
    }

    private string NameOf(RetryModel model) => _setup.RetryOptions.FirstOrDefault(o => o.Model == model)?.Name ?? model.ToString();

    /// <summary>고르기 칸을 바꿨다: 알리고(기억), 줄마다 [다시 받기]를 다시 맞춘다(그 모델로 받을 수 있는 줄에만).</summary>
    private void OnRetryModel()
    {
        if (_retryPicker.SelectedItem is not RetryOption option || option.Model == _retryModel) return;
        _retryModel = option.Model;
        _setup.RetryModelChanged?.Invoke(option.Model);
        foreach (var row in _rows) row.Fix.Refresh();
        UpdateBulk();
    }

    /// <summary>고른 줄마다 같은 말로 고친다 — 여러 줄씩 함께(설계 2026-12-26 H). 줄마다 지시 칸에 그 말을 둔다(그 줄만 바꿔 다시 고칠 수 있게).
    /// 고친 줄이 있으면 최근 말에 한 번 남긴다(하나씩 고칠 때처럼 — 못 고친 말은 남기지 않는다).</summary>
    internal async Task RefineRows(IReadOnlyList<ReviewRow> rows, string instruction)
    {
        var text = instruction.Trim();
        if (text.Length == 0) return;
        var todo = rows.Where(r => r.Fix.CanRefine && r.Fix.En.Trim().Length > 0).ToList();
        var before = todo.Select(r => r.Fix.Current).ToList();
        foreach (var row in todo) row.Fix.Instruction = text;
        await ManyRowsAsync(todo, "고치는 중", RefineJob(text));
        if (todo.Where((r, i) => !ReferenceEquals(before[i], r.Fix.Current) && r.Fix.Current.Source == FixSource.Refine).FirstOrDefault() is { Fix.RemembersInstructions: true } done)
            done.Fix.Instructions.Used(text);
    }

    private static RowJob RefineJob(string text) => new(
        r => r.Fix.Host is IBatchFixHost,
        r => !r.Fix.IsBusy && r.Fix.En.Trim().Length > 0 && r.Fix.Host is IBatchFixHost host ? host.PrepareRefine(r.Fix, text) : null,
        r => !r.Fix.IsBusy && r.Fix.En.Trim().Length > 0 ? ct => r.Fix.Host.RefineAsync(r.Fix, text, ct) : null,
        (r, ask) => r.Fix.RefineFromAsync(ask));

    /// <summary>[방금 바뀐 n줄 되돌리기]의 글(마지막 여러 줄 일이 바꾼 줄 가운데 그 뒤로 그대로인 줄 수).</summary>
    internal static string UndoLastLabel(int rows) => $"방금 바뀐 {rows}줄 되돌리기";

    /// <summary>[n줄 모두 그 모델 것으로]의 글(고를 문장 가운데 그 모델의 문장이 있는 줄 수).</summary>
    internal static string PickAllLabel(string model, int rows) => $"{rows}줄 모두 {model} 것으로";

    internal const string DropChoicesText = "고를 문장 모두 버리기";

    /// <summary>끝 글의 되돌리는 길(바뀐 줄이 있을 때 — [모두에 요청]도 같은 말).</summary>
    internal const string UndoHint = "[방금 바뀐 줄 되돌리기]로 한 번에, 줄마다 ↶로 앞 문장으로 돌아갑니다.";

    /// <summary>여러 줄 일 하나가 줄에 쌓은 판: 일 앞뒤의 때(<see cref="FixHistory.Mark"/>).</summary>
    private sealed record Undoable(ReviewRow Row, FixMark Before, FixMark After);

    /// <summary>그 줄이 일 앞뒤로 판을 쌓았으면 남긴다.</summary>
    private static void Record(List<Undoable>? changes, ReviewRow row, FixMark before)
    {
        var after = row.Fix.History.Mark();
        if (changes is not null && row.Fix.History.CanUndoTo(before, after)) changes.Add(new Undoable(row, before, after));
    }

    /// <summary>방금 한 여러 줄 일이 바꾼 줄을 기억한다(바꾼 줄이 없으면 앞 일의 것을 그대로).</summary>
    private void Remember(List<Undoable> changes)
    {
        if (changes.Count > 0) _lastChanged = changes;
        UpdateBulk();
    }

    private int UndoableCount() => _lastChanged?.Count(u => u.Row.Fix.History.CanUndoTo(u.Before, u.After)) ?? 0;

    /// <summary>[방금 바뀐 n줄 되돌리기](설계 2026-12-26 I): 마지막 여러 줄 일이 쌓은 판을 줄마다 한 번에 걷는다. 그 뒤로 손으로 고쳤거나 다시 받은 줄 · 바쁜 줄은 그대로.
    /// 되돌린 것은 다시 되돌리지 않는다(↶와 같이).</summary>
    internal void UndoLast()
    {
        if (_lastChanged is not { } last || _bulk is not null) return;
        _lastChanged = null;
        int undone = 0;
        foreach (var u in last)
            if (u.Row.Fix.UndoTo(u.Before, u.After)) undone++;
        UpdateBulk();
        Report(undone == last.Count ? $"방금 바뀐 {undone}줄을 앞 문장으로 되돌렸습니다."
            : $"방금 바뀐 {last.Count}줄 중 {undone}줄을 앞 문장으로 되돌렸습니다 — 그 뒤로 다시 고친 {last.Count - undone}줄은 그대로입니다.");
    }

    /// <summary>그 줄의 고를 문장 가운데 그 모델의 것(받지 못했으면 null).</summary>
    private static FixChoice? ChoiceOf(ReviewRow row, RetryModel model) => row.Fix.Choices.FirstOrDefault(c => c.Model == model && c.CanPick);

    /// <summary>[n줄 모두 그 모델 것으로](설계 2026-12-26 I): 고를 문장이 있는 보이는 줄마다 그 모델의 문장을 [이걸로]. 그 모델의 문장이 없는 줄 · 받는 중인 줄은 그대로.</summary>
    internal void PickAll(RetryModel model)
    {
        if (_bulk is not null) return;
        var rows = Shown.Where(r => r.Fix.HasChoices && !r.Fix.IsBusy).ToList();
        var changes = new List<Undoable>();
        int picked = 0;
        foreach (var row in rows)
        {
            if (ChoiceOf(row, model) is not { } choice) continue;
            var before = row.Fix.History.Mark();
            row.Fix.PickCommand.Execute(choice);
            picked++;
            Record(changes, row, before);
        }
        Remember(changes);
        var name = NameOf(model);
        int left = rows.Count - picked;
        Report($"고를 문장이 있는 {rows.Count}줄 중 {picked}줄에 {name}의 문장을 넣었습니다({changes.Count}줄 바뀜)." +
               (left > 0 ? $" {left}줄은 {name}의 문장이 없어 고를 문장을 그대로 둡니다." : "") + (changes.Count > 0 ? " " + UndoHint : ""));
    }

    /// <summary>[고를 문장 모두 버리기]: 고를 문장이 있는 보이는 줄마다 버린다(지금 문장 그대로). 받는 중인 줄은 그대로.</summary>
    internal void DropAllChoices()
    {
        if (_bulk is not null) return;
        var rows = Shown.Where(r => r.Fix.HasChoices && !r.Fix.IsBusy).ToList();
        foreach (var row in rows) row.Fix.DropChoicesCommand.Execute(null);
        UpdateBulk();
        Report($"{rows.Count}줄의 고를 문장을 버렸습니다(지금 문장 그대로).");
    }

    /// <summary>[뜻 없는 n줄 뜻 받기]의 글(보이는 줄 가운데 뜻이 지금 문장과 맞지 않는 줄 수).</summary>
    internal static string MeanAllLabel(int rows) => $"뜻 없는 {rows}줄 뜻 받기";

    /// <summary>[뜻 없는 n줄 뜻 받기](설계 2026-12-26 H): 보이는 줄 가운데 뜻이 지금 문장과 맞지 않는 줄(손으로 고쳤거나 뜻을 받지 못한 줄)의 뜻을 한 번에 —
    /// 글 모델에게 여러 줄씩 함께. 받는 동안 손으로 더 고친 줄의 뜻은 버린다. [멈추기] · [넣기]면 그 자리에서, 모델을 쓰지 못하면 거기서 멈춘다.</summary>
    internal Task MeanAll()
    {
        var rows = Shown.Where(r => r.Fix.KoStale && !r.Fix.IsBusy).ToList();
        var timing = TimingOf(rows, MeaningJob);
        string? error = null;
        return BulkAsync(rows.Count, async stop => error = await RunJobAsync(rows, MeaningJob, new FixProgress("뜻 받는 중", rows.Count), stop), stopped =>
        {
            var counts = $"뜻 없는 {rows.Count}줄 중 {rows.Count(r => !r.Fix.KoStale)}줄의 뜻을 받았습니다(못 받은 줄은 줄마다 까닭). {timing.Took()}";
            return stopped ? $"멈췄습니다 — {counts}" : error is not null ? $"{error} — {counts}" : counts;
        });
    }

    private static readonly RowJob MeaningJob = new(
        r => r.Fix.Host is IBatchReviewHost,
        r => !r.Fix.IsBusy && r.Fix.KoStale && r.Fix.Host is IBatchReviewHost host ? host.PrepareKorean(r.Fix.En) : null,
        r => !r.Fix.IsBusy && r.Fix.KoStale ? ct => r.Fix.Host.KoreanAsync(r.Fix, ct) : null,
        (r, ask) => r.Fix.KoreanFromAsync(ask));

    /// <summary>여러 줄 일(다시 받기 · 말로 고치기): 그림 없이 묻는 줄은 여러 줄씩 함께, 나머지는 하나씩(<see cref="RunJobAsync"/>). 진행은 "n/m",
    /// [멈추기] · [넣기]면 그 자리에서, 모델을 쓰지 못하면 거기서 멈춘다. 끝 글은 바뀐 줄 수와 걸린 시간.</summary>
    private Task ManyRowsAsync(IReadOnlyList<ReviewRow> rows, string label, RowJob job)
    {
        var before = rows.Select(r => r.Fix.Current).ToList();
        var timing = TimingOf(rows, job);
        var changes = new List<Undoable>();
        string? error = null;
        return BulkAsync(rows.Count, async stop => error = await RunJobAsync(rows, job, new FixProgress(label, rows.Count), stop, changes: changes), stopped =>
        {
            Remember(changes);
            var counts = $"{rows.Count}줄 중 {rows.Where((r, i) => !ReferenceEquals(before[i], r.Fix.Current)).Count()}줄 바뀜. {timing.Took()}";
            var undo = changes.Count > 0 ? " " + UndoHint : "";
            return stopped ? $"멈췄습니다 — {counts}{undo}" : error is not null ? $"{error} — {counts} 답을 못 받은 줄은 그대로입니다.{undo}"
                : $"{counts}{undo}";
        });
    }

    /// <summary>[문제 있는 줄 모두 고치기]의 글(보이는 줄 가운데 [문제 고치기]가 있는 줄 수).</summary>
    internal static string FixAllLabel(int rows) => rows > 0 ? $"문제 있는 {rows}줄 모두 고치기" : "문제 있는 줄 모두 고치기";

    /// <summary>그림 없는 줄을 한 번에 몇 줄씩 맡기나 — 묶음마다 모델을 놓아 그사이 다른 줄의 요청(뜻 받기 등)이 끼어들고, 바쁜 줄도 그만큼만이다.</summary>
    internal const int TogetherChunk = 12;

    /// <summary>그림 없는 줄이 이만큼이면 그림 읽기 차림이 켜져 있어도 글 차림으로 바꿔 켜고 함께 보낸다(바꾸는 수십 초보다 버는 시간이 크다).</summary>
    internal const int SwitchToTextAt = 12;

    /// <summary>[문제 있는 줄 모두 고치기](설계 2026-12-26 G): 보이는 줄 가운데 [문제 고치기]가 있는 줄을 모두 그것처럼 고친다 — 수십 · 수백 장이어도 한 번에.
    /// 원본 그림이 없는 줄은 설명만으로 <see cref="TogetherChunk"/>줄씩 맡겨 함께(<see cref="FixSession.ManyAsync"/>), 그림이 있는 줄은 그 뒤에 그림과 함께 하나씩
    /// (그림 읽기 차림은 함께 받지 못한다). 줄은 제 차례에 바빠진다 — 기다리는 줄은 손으로 고칠 수 있고 그 글로 묻는다(그사이 문제가 없어졌으면 건너뛴다).
    /// [멈추기] · [넣기]면 그 자리에서, 모델을 쓰지 못하면 거기서 멈춘다. 끝에 ⚠를 다시 보고 다 고친 줄 · 일부 고친 줄 · 그대로인 줄을 센다.</summary>
    /// 흐릿한 줄(<see cref="IProblemFixHost.FixesWithCaption"/>)은 먼저 JoyCaption이 그림을 다시 보고, 나머지를 고친 뒤(그림 줄 먼저 — 글 차림으로 끝나게)
    /// 끝에 글 모델이 그 줄들의 뜻을 받는다(2026-12-29 AF — 모델 바꾸기는 [다시 받기]의 둘 다처럼 두 번).</summary>
    internal Task FixAllProblems()
    {
        var rows = Shown.Where(r => r.HasFixable && !r.Fix.IsBusy).ToList();
        var before = rows.Select(r => r.Fix.Current).ToList();
        var captions = rows.Where(r => r.Fix.Host is IProblemFixHost host && host.FixesWithCaption(r.Fix)).ToList();
        var captionSet = captions.ToHashSet();
        var rest = captions.Count == 0 ? rows : rows.Where(r => !captionSet.Contains(r)).ToList();
        var timing = captions.Count > 0 ? new Timing(_setup.Session, started: _setup.Session is not null, mixed: true) : TimingOf(rows, FixAllJob);
        var changes = new List<Undoable>();
        string? error = null;
        return BulkAsync(rows.Count, async stop =>
        {
            var progress = new FixProgress("문제 고치는 중", rows.Count);
            error = await RunJobAsync(captions, CaptionFixJob, progress, stop, changes: changes)
                ?? await RunJobAsync(rest, FixAllJob, progress, stop, aloneFirst: captions.Count > 0, changes: changes);
            if (error is null && !stop.IsCancellationRequested && captions.Where(r => r.Fix.KoStale).ToList() is { Count: > 0 } meanings)
                error = await RunJobAsync(meanings, CaptionMeaningJob, new FixProgress($"뜻 받는 중({NameOf(RetryModel.Caption)} 문장)", meanings.Count), stop);
        }, stopped =>
        {
            Remember(changes);
            _doubtTimer.Stop();
            FindDoubts();
            int changed = rows.Where((r, i) => !ReferenceEquals(before[i], r.Fix.Current)).Count();
            int left = rows.Where((r, i) => !ReferenceEquals(before[i], r.Fix.Current) && r.HasFixable).Count();
            var counts = $"문제 있는 {rows.Count}줄 중 {changed - left}줄을 다 고쳤고 {left}줄은 일부만, {rows.Count - changed}줄은 그대로입니다(까닭은 줄마다). {timing.Took()}";
            return stopped ? $"멈췄습니다 — {counts} 다시 누르면 남은 줄을 이어서 고칩니다."
                : error is not null ? $"{error} — {counts} 다시 누르면 남은 줄을 이어서 고칩니다."
                : changes.Count > 0 ? $"{counts} {UndoHint}" : counts;
        });
    }

    /// <summary>문제 고치기: 그사이 문제가 없어졌거나 바빠진 줄은 건너뛴다.</summary>
    private static readonly RowJob FixAllJob = new(
        r => r.Fix.Host is IProblemFixHost host && !host.FixesWithPicture(r.Fix),
        r => !r.Fix.IsBusy && r.HasFixable && r.Fix.Host is IProblemFixHost host ? host.PrepareFixProblems(r.Fix) : null,
        r => !r.Fix.IsBusy && r.HasFixable && r.Fix.Host is IProblemFixHost host ? ct => host.FixProblemsAsync(r.Fix, ct) : null,
        (r, ask) => r.Fix.RefineFromAsync(ask),
        TextHow: "그림 없는 줄 ", AloneHow: "그림과 함께 하나씩", AlonePhase: LlmPhase.Pages);

    /// <summary>흐릿한 줄: JoyCaption이 그림을 다시 본다(맡는 쪽이 <see cref="IProblemFixHost.FixProblemsAsync"/>에서 고른다) — 하나씩.</summary>
    private static readonly RowJob CaptionFixJob = FixAllJob with
    {
        Together = _ => false, Prepare = _ => null, AloneHow = "흐릿한 줄은 JoyCaption이 그림을 다시 봄", AlonePhase = LlmPhase.Caption,
    };

    /// <summary>JoyCaption이 받은 줄의 뜻: 받으면 그 줄의 알림은 두고 [뜻 받기] 안내만 뺀다.</summary>
    private static readonly RowJob CaptionMeaningJob = MeaningJob with
    {
        Wait = async (r, ask) =>
        {
            var said = r.Fix.Message;
            if (await r.Fix.KoreanFromAsync(ask) && !r.Fix.KoStale) r.Fix.Message = said.Replace(ViewModels.Workbench.WorkbenchViewModel.MeaningLaterNote, "", StringComparison.Ordinal);
        },
    };

    /// <summary>여러 줄 일 하나의 줄마다 할 것(설계 2026-12-26 H). <see cref="Together"/>: 그림 없이 물어 다른 줄과 함께 보낼 줄인가(누를 때 한 번 나눈다).
    /// <see cref="Prepare"/>: 함께 보낼 줄을 보내기 바로 전에 준비한다(그사이 손으로 고친 글로 — 할 것이 없어졌으면 null, 건너뛴다).
    /// <see cref="Ask"/>: 하나씩 물을 것(null이면 건너뛴다). <see cref="Wait"/>: 줄이 그 답을 받는 방식(바쁨 · ↶ · 줄의 멈추기 그대로).
    /// <see cref="TextHow"/> · <see cref="AloneHow"/>: 진행 글. <see cref="AlonePhase"/>: 하나씩 묻는 줄이 쓰는 차림(걸린 시간에 모델 켜기가 드는지).</summary>
    private sealed record RowJob(
        Func<ReviewRow, bool> Together,
        Func<ReviewRow, PreparedFix?> Prepare,
        Func<ReviewRow, Func<CancellationToken, Task<FixReply>>?> Ask,
        Func<ReviewRow, Func<CancellationToken, Task<FixReply>>, Task> Wait,
        string TextHow = "",
        string AloneHow = "하나씩",
        LlmPhase AlonePhase = LlmPhase.Text);

    /// <summary>함께 보낼 줄(모델 세션이 있을 때만)과 하나씩 물을 줄.</summary>
    private (List<ReviewRow> Together, List<ReviewRow> Alone) Split(IReadOnlyList<ReviewRow> rows, RowJob job)
    {
        if (_setup.Session is null) return ([], rows.ToList());
        var together = rows.Where(job.Together).ToList();
        var set = together.ToHashSet();
        return (together, rows.Where(r => !set.Contains(r)).ToList());
    }

    /// <summary>줄들을 그 일로: 함께 보낼 줄은 <see cref="TogetherChunk"/>줄씩 함께(<see cref="TogetherAsync"/>), 나머지는 하나씩(<see cref="OneByOneAsync"/>) —
    /// <paramref name="aloneFirst"/>면 하나씩 먼저(뒤에 글 요청이 이어질 때 글 차림으로 끝나게). 모델을 쓰지 못하면 그 한국어 한 줄을 돌려주고 멈춘다.
    /// [멈추기] · [넣기]면 null. <paramref name="changes"/>: 판을 쌓은 줄을 남길 곳([방금 바뀐 줄 되돌리기]).</summary>
    private async Task<string?> RunJobAsync(IReadOnlyList<ReviewRow> rows, RowJob job, FixProgress progress, CancellationToken stop, bool aloneFirst = false,
        List<Undoable>? changes = null)
    {
        var (together, alone) = Split(rows, job);
        var steps = new List<Func<Task<string?>>>
        {
            () => together.Count == 0 ? Task.FromResult<string?>(null) : TogetherAsync(_setup.Session!, together, job, progress, stop, changes),
            () => alone.Count == 0 ? Task.FromResult<string?>(null) : OneByOneAsync(alone, job, progress, stop, changes),
        };
        if (aloneFirst) steps.Reverse();
        foreach (var step in steps)
        {
            if (stop.IsCancellationRequested) return null;
            if (await step() is { } error) return error;
        }
        return null;
    }

    /// <summary>걸린 시간 문구(<see cref="WriterReport.Took"/>) — 누를 때 모델이 그 일을 바로 받을 수 있었나(<paramref name="started"/>),
    /// 두 차림을 다 쓰나(<paramref name="mixed"/> — 그러면 켜는 시간을 나누지 않는다).</summary>
    private sealed class Timing(FixSession? session, bool started, bool mixed)
    {
        private readonly DateTime _asked = DateTime.UtcNow;
        private readonly Stopwatch _watch = Stopwatch.StartNew();

        public string Took() => WriterReport.Took(_watch.Elapsed, started, mixed ? null : WriterReport.Warm(_asked, session?.ReadyAt));
    }

    private Timing TimingOf(IReadOnlyList<ReviewRow> rows, RowJob job)
    {
        var session = _setup.Session;
        var (together, alone) = Split(rows, job);
        bool started = session is not null && (together.Count > 0 && !session.IsReadyFor(LlmPhase.Text) || alone.Count > 0 && !session.IsReadyFor(job.AlonePhase));
        return new Timing(session, started, together.Count > 0 && alone.Count > 0);
    }

    /// <summary>여러 줄 일의 진행: 끝낸 줄 수(답을 받았거나 건너뛴 줄 — 다른 스레드에서도 센다).</summary>
    private sealed class FixProgress(string label, int total)
    {
        private int _done;
        public int Done => Volatile.Read(ref _done);
        public void Step() => Interlocked.Increment(ref _done);

        /// <summary>함께 보내는 동안은 끝낸 줄 수, 하나씩이면(<paramref name="current"/>) 지금 줄의 차례. 어떻게 보내는지(<paramref name="how"/>)는 모델 세션이 있을 때만.</summary>
        public string Text(string? how, bool current = false)
        {
            int n = current ? Math.Min(Done + 1, total) : Done;
            return how is null ? $"{label} {n}/{total}" : $"{label} {n}/{total} — {how}";
        }
    }

    /// <summary>여러 줄 일이 돌고 있는 동안만 진행 글을 바꾼다(늦게 온 진행이 끝 글을 덮지 않게).</summary>
    private void ReportWhile(CancellationToken stop, string text)
    {
        if (_bulk is { } bulk && bulk.Token == stop && !stop.IsCancellationRequested) Report(text);
    }

    /// <summary>줄마다 차례로(원본 그림을 싣는 줄 — 그림 읽기 차림은 하나씩 받는다 — 이거나 묶을 수 없는 줄). 모델을 쓰지 못하면 그 한국어 한 줄을 돌려주고 멈춘다
    /// (줄마다 다시 켜려 들지 않게, 설계 2026-12-26 G).</summary>
    private async Task<string?> OneByOneAsync(IReadOnlyList<ReviewRow> rows, RowJob job, FixProgress progress, CancellationToken stop, List<Undoable>? changes)
    {
        var how = _setup.Session is null ? null : job.AloneHow;
        foreach (var row in rows)
        {
            if (stop.IsCancellationRequested) return null;
            ReportWhile(stop, progress.Text(how, current: true));
            if (job.Ask(row) is { } ask)
            {
                FixReply? reply = null;
                var before = row.Fix.History.Mark();
                await job.Wait(row, async ct => reply = await ask(ct));
                Record(changes, row, before);
                if (reply is { ModelFailed: true }) return reply.Message ?? "모델을 쓰지 못했습니다.";
            }
            progress.Step();
        }
        return null;
    }

    /// <summary>그림 없이 묻는 줄을 <see cref="TogetherChunk"/>줄씩 함께. 묶음의 줄은 보내기 바로 전에 준비한다(그사이 손으로 고친 글로).
    /// 줄은 평소처럼 기다릴 답을 받는다(바쁨 · ↶ · 줄의 멈추기 그대로) — 줄을 따로 멈추면 그 줄은 보내지 않는다. 모델을 쓰지 못하면 그 한국어 한 줄.</summary>
    private async Task<string?> TogetherAsync(FixSession session, IReadOnlyList<ReviewRow> rows, RowJob job, FixProgress progress, CancellationToken stop,
        List<Undoable>? changes)
    {
        bool switchToText = rows.Count >= SwitchToTextAt;
        int together = ChatParallel.MaxParallel;
        string How() => job.TextHow + ConceptRequestWindow.Together(Volatile.Read(ref together));
        for (int start = 0; start < rows.Count && !stop.IsCancellationRequested; start += TogetherChunk)
        {
            var chunk = new List<(ReviewRow Row, PreparedFix Fix)>();
            foreach (var row in rows.Skip(start).Take(TogetherChunk))
            {
                if (job.Prepare(row) is { } fix) chunk.Add((row, fix));
                else progress.Step();
            }
            if (chunk.Count == 0) continue;
            ReportWhile(stop, progress.Text(How()));
            var replies = chunk.Select(_ => new TaskCompletionSource<FixReply>(TaskCreationOptions.RunContinuationsAsynchronously)).ToArray();
            var befores = chunk.Select(c => c.Row.Fix.History.Mark()).ToArray();
            var waits = chunk.Select((c, i) => job.Wait(c.Row, ct => replies[i].Task.WaitAsync(ct))).ToArray();
            var recorded = chunk.Select((c, i) => RecordAsync(changes, c.Row, befores[i], waits[i])).ToArray();   // 줄마다 답을 받은 그때(그 뒤 손 고침은 빼고)
            var runs = chunk.Select((c, i) => (Func<ILlmChat, CancellationToken, Task<FixReply>>)((chat, token) =>
                waits[i].IsCompleted ? Task.FromResult(FixReply.Failed("")) : c.Fix.Run(chat, token))).ToList();   // 따로 멈춘 줄은 보내지 않는다
            string? error = null;
            try
            {
                error = await session.ManyAsync(runs, ChatParallel.Degree(chunk.Max(c => c.Fix.Cost)), (i, reply) =>
                {
                    replies[i].TrySetResult(reply);
                    progress.Step();
                    Dispatcher.BeginInvoke(() => ReportWhile(stop, progress.Text(How())));
                }, stop, switchToText, most => Volatile.Write(ref together, most));
            }
            catch (OperationCanceledException) when (stop.IsCancellationRequested)
            {
                // [멈추기] · [넣기] — 답 안 온 줄은 아래에서 멈춘다
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                AppLog.Exception("여러 줄 함께 보내기 실패", ex);
                error = "요청이 실패했습니다 — " + ex.Message;
            }
            finally
            {
                for (int i = 0; i < chunk.Count; i++)
                {
                    if (replies[i].Task.IsCompleted) continue;
                    if (error is not null) replies[i].TrySetResult(FixReply.Failed(error));
                    else chunk[i].Row.Fix.Stop();
                }
            }
            await Task.WhenAll(recorded);
            if (error is not null) return error;
        }
        return null;
    }

    /// <summary>줄이 답을 받으면(<paramref name="wait"/>) 판을 쌓았는지 남긴다(<see cref="Record"/>).</summary>
    private static async Task RecordAsync(List<Undoable>? changes, ReviewRow row, FixMark before, Task wait)
    {
        await wait;
        Record(changes, row, before);
    }

    /// <summary>여러 줄 일 하나: 하던 것은 멈추고, [멈추기] · [넣기]면 <paramref name="work"/>가 받는 토큰이 멈춘다. 끝 글은 <paramref name="done"/>(멈췄나).</summary>
    private async Task BulkAsync(int count, Func<CancellationToken, Task> work, Func<bool, string> done)
    {
        if (count == 0) return;
        StopBulk();
        var cts = new CancellationTokenSource();
        _bulk = cts;
        UpdateBulk();
        try { await work(cts.Token); }
        finally
        {
            bool stopped = cts.IsCancellationRequested;
            if (_bulk == cts)
            {
                _bulk = null;
                UpdateBulk();
            }
            cts.Dispose();
            Report(done(stopped));
        }
    }

    private void Report(string text)
    {
        _bulkText.Text = text;
        _bulkText.Visibility = text.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
        BulkProgress?.Invoke(text);
    }

    private void StopBulk()
    {
        var bulk = _bulk;
        if (bulk is null) return;
        _bulk = null;
        bulk.Cancel();
        foreach (var row in _rows.Where(r => r.Fix.IsBusy)) row.Fix.Stop();
        UpdateBulk();
    }

    /// <summary>모든 요청을 멈춘다(넣기 · 닫기). 늦게 온 답은 줄을 바꾸지 않는다.</summary>
    private void StopAll()
    {
        StopBulk();
        _morePremises?.Cancel();
        foreach (var row in _rows) row.Fix.Stop();
        foreach (var premise in _premises) premise.Fix.Stop();
    }

    /// <summary>줄의 뜻이 맞는지가 바뀌었다 — 한 번에 모아 [뜻 없는 n줄 뜻 받기]를 다시 센다(여러 줄 일이 수백 줄을 바꿔도 한 번).</summary>
    private void QueueBulk()
    {
        if (_bulkQueued) return;
        _bulkQueued = true;
        Dispatcher.BeginInvoke(() =>
        {
            _bulkQueued = false;
            UpdateBulk();
        }, DispatcherPriority.Background);
    }

    private List<ReviewRow> Picked() => _list.SelectedItems.Cast<ReviewRow>().ToList();

    private void UpdateBulk()
    {
        bool running = _bulk is not null;
        int picked = _list.SelectedItems.Count;
        var shown = Shown;
        int fixable = shown.Count(r => r.HasFixable);
        _fixAll.IsEnabled = !running && fixable > 0;
        _fixAll.Content = FixAllLabel(fixable);
        int stale = shown.Count(r => r.Fix.KoStale);
        _meanAll.Content = MeanAllLabel(stale);
        _meanAll.IsEnabled = !running && stale > 0;
        _meanAll.Visibility = stale > 0 ? Visibility.Visible : Visibility.Collapsed;   // 드물다 — 있을 때만
        int undoable = UndoableCount();
        _undoLast.Content = UndoLastLabel(undoable);
        _undoLast.IsEnabled = !running && undoable > 0;
        _undoLast.Visibility = undoable > 0 ? Visibility.Visible : Visibility.Collapsed;
        var choosing = shown.Where(r => r.Fix.HasChoices).ToList();
        foreach (var (button, model) in new[] { (_pickWriter, RetryModel.Writer), (_pickCaption, RetryModel.Caption) })
        {
            int can = choosing.Count(r => ChoiceOf(r, model) is not null);
            button.Content = PickAllLabel(NameOf(model), can);
            button.IsEnabled = !running && can > 0;
        }
        _dropChoices.IsEnabled = !running && choosing.Count > 0;
        _choicesBar.Visibility = choosing.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
        _afterBar.Visibility = undoable > 0 || choosing.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
        _retryPicked.IsEnabled = !running && picked > 0;
        _refinePicked.IsEnabled = !running && picked > 0 && _bulkInstruction.Text.Trim().Length > 0;
        _stopBulk.Visibility = running ? Visibility.Visible : Visibility.Collapsed;
        _retryPicked.Content = picked > 0 ? $"고른 줄 {picked}개 다시 받기" : "고른 줄 다시 받기";
    }

    /// <summary>보기와 찾기를 바꿀 때만 다시 거른다 — 체크를 끄는 순간 그 줄이 사라지면 잘못 누른 것을 되돌릴 수 없다.</summary>
    private void Filter()
    {
        var terms = new SearchTerms(_search.Text);
        var filter = Selected();
        var shown = _rows.Where(r => filter switch
            {
                ReviewFilter.Doubts => r.HasDoubts && !r.IsStory,
                ReviewFilter.Out => !r.IsStory && !r.Use,
                ReviewFilter.Story => r.IsStory,
                _ => !r.IsStory,
            } && (terms.IsEmpty || terms.Matches(SearchTerms.Normalize($"{r.Name} {r.Fix.Ko} {r.Fix.En}")))).ToHashSet();
        _view.Filter = o => shown.Contains((ReviewRow)o);
        _empty.Visibility = shown.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
        _browse.IsEnabled = _allIn.IsEnabled = _allOut.IsEnabled = shown.Count > 0;
        UpdateBulk();
    }

    /// <summary>보기를 바꾼다(화면 점검 · 단축).</summary>
    internal void ShowRows(ReviewFilter filter)
    {
        var radio = filter switch { ReviewFilter.Doubts => _showDoubts, ReviewFilter.Out => _showOut, ReviewFilter.Story => _showStory, _ => _showAll };
        if (radio.IsChecked == true) Filter();
        else radio.IsChecked = true;
    }

    private ReviewFilter Selected() =>
        _showDoubts.IsChecked == true ? ReviewFilter.Doubts : _showOut.IsChecked == true ? ReviewFilter.Out : _showStory.IsChecked == true ? ReviewFilter.Story : ReviewFilter.All;

    private void FindDoubts()
    {
        var found = _setup.Doubts(_rows.Where(r => !r.IsStory).ToList());
        foreach (var row in _rows) row.Doubts = row.IsStory ? [] : found.GetValueOrDefault(row.ImageId, []);
        UpdateCounts();
        UpdateBulk();
    }

    private void OnRowChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (!_batch && e.PropertyName is nameof(ReviewRow.Use) or nameof(ReviewRow.IsStory)) UpdateCounts();
    }

    private void UpdateCounts()
    {
        int insert = _rows.Count(r => r.WillInsert);
        int story = _rows.Count(r => r.IsStory);
        int doubts = _rows.Count(r => r.HasDoubts && !r.IsStory);
        bool premises = _setup.Story && _premises.Any(p => p.Use && p.Fix.En.Trim().Length > 0);
        _insert.Content = insert > 0 || !premises ? $"{insert}장 넣기" : "전제만 넣기";
        _insert.IsEnabled = insert > 0 || premises;
        _showDoubts.Content = $"확인할 것 {doubts}";
        _showDoubts.IsEnabled = doubts > 0 || _showDoubts.IsChecked == true;
        _showAll.Content = $"전체 {_rows.Count - story}";
        _showOut.Content = $"뺀 것 {_rows.Count(r => !r.IsStory && !r.Use)}";
        _showStory.Content = $"이야기 쪽 {story}";
        _disableStory.Content = $"이야기 쪽 그림 {story}장의 카드 끄기(비중 0, 다시 켤 수 있음)";
        _disableStory.Visibility = story > 0 ? Visibility.Visible : Visibility.Collapsed;
        _summary.Text = _setup.Story
            ? $"장면 문장 {_rows.Count - story}장 · 이야기 쪽 {story}장입니다. 위에서 전제를 고르고, 문장은 처음부터 모두 넣기로 되어 있으니 뺄 것만 체크를 끄면 됩니다. " + DoubtNote(doubts)
            : $"그림 {_rows.Count}장의 문장입니다. 처음부터 모두 넣기로 되어 있으니 뺄 것만 체크를 끄면 됩니다. " + DoubtNote(doubts);
    }

    private static string DoubtNote(int doubts) =>
        (doubts > 0 ? $"확인해 볼 만한 {doubts}장이 있습니다. " : "따로 확인할 것은 없습니다. ") + "줄마다 손으로 고치거나 [다시 받기] · 말로 고치기를 쓸 수 있습니다.";

    private void SetUse(IReadOnlyList<ReviewRow> rows, bool use)
    {
        _batch = true;
        foreach (var row in rows) row.Use = use;
        _batch = false;
        UpdateCounts();
    }

    private void OnRowsKey(object sender, KeyEventArgs e)
    {
        if (e.Key != Key.Space || e.OriginalSource is TextBox) return;   // 문장을 고치는 중에는 그냥 빈칸
        var selected = Picked().Where(r => r.CanUse).ToList();
        if (selected.Count == 0) return;
        SetUse(selected, !selected.All(r => r.Use));
        e.Handled = true;
    }

    private void OnThumbClick(object sender, MouseButtonEventArgs e)
    {
        for (var o = e.OriginalSource as DependencyObject; o is not null && o != _list; o = VisualTreeHelper.GetParent(o))
            if (o is Border { Tag: ThumbTag, DataContext: ReviewRow row })
            {
                Preview(row);
                return;
            }
    }

    /// <summary>지금 보이는 것만 크게 보며 넘긴다: ←/→, 스페이스로 넣기/빼기.</summary>
    private void Preview(ReviewRow? start)
    {
        var rows = Shown;
        if (rows.Count == 0) return;
        ImagePreviewWindow.Browse(this, rows.Count, start is null ? 0 : Math.Max(0, rows.ToList().IndexOf(start)),
            i =>
            {
                var (path, small) = _setup.File(rows[i].ImageId);
                return new CardPreview($"{rows[i].Name} {rows[i].DoubtText}", path, small, rows[i].Use, $"{rows[i].Fix.Ko}\n{rows[i].Fix.En}");
            },
            (i, on) => { if (rows[i].CanUse) rows[i].Use = on; },
            onText: "이 그림 넣기 (스페이스)", textLabel: "");
    }

    /// <summary>[넣기] · [전제 빼고 넣기]: 돌던 요청을 멈추고 지금 보이는 문장으로.</summary>
    internal void Finish(bool withPremises = true)
    {
        StopAll();
        var leftOut = _rows.Where(r => !r.IsStory && !r.Use).Select(r => r.ImageId).ToHashSet(StringComparer.Ordinal);
        var storyIds = _rows.Where(r => r.IsStory).Select(r => r.ImageId).ToHashSet(StringComparer.Ordinal);
        bool disableStory = _setup.Story && storyIds.Count > 0 && _disableStory.IsChecked == true;
        var premises = new List<PremiseCandidate>();
        if (_setup.Story && withPremises)
            foreach (var p in _premises.Where(p => p.Use))
            {
                // 가중치 문법을 깨는 글자만 뺀다. 사람이 고르고 고친 문장이라 낱말은 거르지 않는다.
                var en = SentenceGuard.Clean(p.Fix.En);
                if (en.Length > 0 && !premises.Any(x => Same(x.En, en))) premises.Add(new PremiseCandidate(en, p.Fix.Current.Ko));
            }
        var turnOff = new HashSet<string>(_offWhenOut.IsChecked == true ? leftOut : [], StringComparer.Ordinal);
        if (disableStory) turnOff.UnionWith(storyIds);
        var lines = _rows.Where(r => r.WillInsert).ToDictionary(r => r.ImageId, r => r.Result, StringComparer.Ordinal);
        Choice = new SentenceReviewChoice(premises, disableStory, lines, turnOff, leftOut,
            !_setup.Story && _setup.StoryCardsOff > 0 && _turnOn.IsChecked == true)
        {
            Edited = _rows.Where(r => r.WillInsert && r.Fix.IsChanged).Select(r => r.ImageId).ToHashSet(StringComparer.Ordinal),
            LineWeight = LineWeight,
        };
        Close();
    }

    /// <summary>고르거나 고친 뒤(둘 다 받기로 받아 둔 고를 문장도) 실수로 닫으면 되돌릴 수 없다 — 그때만 한 번 묻는다. 닫으면 돌던 요청은 멈춘다.</summary>
    private void OnClosing(object? sender, CancelEventArgs e)
    {
        if (Choice is null && (_rows.Any(r => r.IsChanged || r.Fix.HasChoices) || _premises.Any(p => p.Fix.IsChanged)))
            e.Cancel = ChoiceDialog.Ask(this, "문장 분석", "고르거나 고친 것이 사라집니다. 넣지 않고 닫을까요?", cancelIndex: 1, "넣지 않고 닫기", "돌아가기") != 0;
        if (!e.Cancel) StopAll();
    }

    private static bool Same(string a, string b) => string.Equals(a.Trim(), b.Trim(), StringComparison.OrdinalIgnoreCase);

    private static void DockTop(DockPanel root, UIElement child)
    {
        DockPanel.SetDock(child, Dock.Top);
        root.Children.Add(child);
    }

    private static void DockBottom(DockPanel root, UIElement child)
    {
        DockPanel.SetDock(child, Dock.Bottom);
        root.Children.Add(child);
    }

    private static TextBlock Header(string text) => new() { Text = text, FontWeight = FontWeights.SemiBold, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 2, 0, 2) };

    private static RadioButton Radio() => new() { GroupName = "review", Margin = new Thickness(0, 0, 12, 0), VerticalAlignment = VerticalAlignment.Center };

    private static Button Plain(string text) => new() { Content = text, Padding = new Thickness(8, 2, 8, 2), Margin = new Thickness(0, 0, 6, 0) };

    private static Brush Frozen(Color color)
    {
        var brush = new SolidColorBrush(color);
        brush.Freeze();
        return brush;
    }
}
