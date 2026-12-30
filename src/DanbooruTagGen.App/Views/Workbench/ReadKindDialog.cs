using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using DanbooruTagGen.Core.Workbench;
using DanbooruTagGen.Core.Workbench.Reading;
using DanbooruTagGen.Llm;

namespace DanbooruTagGen.App.Views.Workbench;

/// <summary>문장 분석을 어떻게 시작할지. <see cref="Reread"/>면 이미 읽은 그림도 다시 읽는다. <see cref="Reopen"/>이면 모델을 돌리지 않고 지난 결과로 창만 연다.
/// <see cref="Mode"/>: 고른 언어 모델과 JoyCaption 켜기. <see cref="RereadDifferent"/>: 다르게 읽은 그림(다른 모델 · 예전 방식)도 다시 읽는다.
/// <see cref="SeePicture"/>: 장면 문장을 쓸 때 그 그림도 모델에 보인다(칸에 고른 그대로 — JoyCaption만이면 쓰지 않을 뿐 고른 것은 남긴다).
/// <see cref="Faithful"/>: 그림대로 보강(<see cref="DanbooruTagGen.App.Services.Settings.FaithfulReading"/>, 칸에 고른 그대로 — 처음 값은 참).
/// <see cref="Check"/>: 다 쓴 뒤 그림과 맞대보기(<see cref="DanbooruTagGen.App.Services.Settings.CheckWithPicture"/>, 칸에 고른 그대로 — 처음 값은 참).
/// <see cref="CaptionTags"/>: JoyCaption에 태그도 주기(<see cref="DanbooruTagGen.App.Services.Settings.CaptionTags"/>, 칸에 고른 그대로 — JoyCaption을 안 쓰면 고른 것만 남는다).
/// <see cref="Length"/>: 장면 문장 길이(<see cref="DanbooruTagGen.App.Services.Settings.SceneLength"/>, 설계 2026-12-27 N — 처음 값은 자세히).
/// <see cref="Parts"/>: 옷 · 부가 요소(설계 2026-12-28 Q — 칸에 고른 그대로, 칸이 없던 창이면 null).</summary>
public sealed record ReadStart(ImagesKind Kind, bool Reread)
{
    public ConceptParts? Parts { get; init; }
    public bool Reopen { get; init; }
    public ReadMode Mode { get; init; } = new(LlmModels.Qwen3Vl8B.Id, Caption: false);
    public bool RereadDifferent { get; init; }
    public bool SeePicture { get; init; }
    public bool Faithful { get; init; } = true;
    /// <summary>자동 다듬기가 고칠 문제 종류(자율 정책 C, 설계 2026-12-25).</summary>
    public IssueKinds Mend { get; init; } = IssueKinds.All | IssueKinds.Unseen | IssueKinds.LeftOut;
    public bool CaptionTags { get; init; } = true;
    public bool Check { get; init; } = true;
    public SceneLength Length { get; init; } = SceneLengths.Default;
}

/// <summary>첫 창의 [옷 · 부가 요소]에 골라 둘 것: 지금 쓰는 값과, 그것이 짐작인지 · 짐작의 까닭(<see cref="ConceptParts.GuessOf"/>).</summary>
public sealed record PartsChoice(ConceptParts Current, bool Guessed, string ClothingWhy = "", string ExtrasWhy = "")
{
    /// <summary>카드가 이 짐작과 다른 값(예전 짐작)으로 나눠져 있다 — [시작]하면 이 값으로 다시 나눈다.</summary>
    public bool Stale { get; init; }
}

/// <summary>첫 창에 보일 수: 새로 읽을 그림, 이미 읽은 그림, 그 가운데 지금 고른 방식과 다르게 읽은 그림(원본이 있어 다시 읽을 수 있는 것).</summary>
public readonly record struct ReadCounts(int ToRead, int AlreadyRead, int Different);

/// <summary>지난 결과(있으면 첫 창에 [지난 결과로 창 열기]): 종류, 장면 문장 수, 받은 때. <see cref="Direct"/>: JoyCaption만으로 받은 것.</summary>
public sealed record LastRun(ImagesKind Kind, int Lines, DateTime At)
{
    public bool Direct { get; init; }
}

/// <summary>[문장 분석]을 누르면 먼저 묻는다: 이어지는 작품인가, 서로 다른 그림인가. 앱이 짐작하지 않는다 — 잘못 짚으면 몇 장의 특징이
/// 전제가 되어 모든 그림에 붙는다. 그래서 처음에는 아무것도 골라 두지 않고, 한 번 고르면 그 컨셉에서는 그것을 골라 둔다.
/// 언어 모델과 JoyCaption 켜기도 여기서 고른다(앱 전체에 남는다). 종류 · 모델 · 켜기 · 길이가 바뀌면 읽을 그림 수를 다시 센다(다른 길이로 묘사한 그림은 다르게 읽은 것).</summary>
public sealed class ReadKindDialog : Window
{
    private readonly RadioButton _story, _separate;
    private readonly ComboBox _model, _length;
    /// <summary>그림 묘사 모델 고르기(<see cref="LlmModels.Describers"/> 차례, 설계 2026-12-30 AO) — 묘사를 따로 쓸 때만 누를 수 있다.</summary>
    private readonly ComboBox _describer;
    /// <summary>[옷 · 부가 요소]의 두 칸(<see cref="Uses"/> 차례). 첫 창을 부른 쪽이 고를 것을 주지 않았으면 null.</summary>
    private readonly ComboBox? _clothing, _extras;
    private readonly CheckBox _caption, _captionTags, _seePicture, _faithful, _check;
    /// <summary>앱이 바로 고칠 문제 종류(<see cref="MendKinds"/> 차례).</summary>
    private readonly List<(CheckBox Box, IssueKinds Kind)> _mend = new();
    private readonly TextBlock _counts;
    private readonly StackPanel _buttons;
    private readonly Func<ImagesKind, ReadMode, SceneLength, ReadCounts> _count;
    private readonly ImagesKind? _remembered;
    private readonly List<Button> _starts = new();
    private readonly StackPanel _panel;
    private UIElement? _lastPanel;
    private Func<Window, bool>? _clear;
    private ReadStart? _result;

    /// <param name="clear">[읽은 내용 지우기…]가 할 일(확인을 받아 지웠으면 참). 지울 것이 없으면 null — 버튼이 없다.</param>
    /// <param name="seePicture">[문장 쓸 때 그림도 보기]에 골라 둘 것(지난번에 고른 것).</param>
    /// <param name="faithful">[그림대로 보강]에 골라 둘 것(지난번에 고른 것, 처음에는 켜짐).</param>
    /// <param name="mend">[앱이 바로 고칠 것]에 골라 둘 종류(지난번에 고른 것, 처음에는 모두).</param>
    /// <param name="captionTags">[묘사 모델에 태그도 주기]에 골라 둘 것(지난번에 고른 것, 처음에는 켜짐).</param>
    /// <param name="check">[다 쓴 뒤 그림과 맞대보기]에 골라 둘 것(지난번에 고른 것, 처음에는 켜짐).</param>
    /// <param name="length">[장면 문장 길이]에 골라 둘 것(지난번에 고른 것, 처음에는 자세히).</param>
    internal ReadKindDialog(ImagesKind? remembered, Func<ImagesKind, ReadMode, SceneLength, ReadCounts> counts, ReadMode mode, LastRun? last, Func<Window, bool>? clear = null,
        bool seePicture = false, bool faithful = true, IssueKinds mend = IssueKinds.All | IssueKinds.Unseen | IssueKinds.LeftOut, bool captionTags = true, bool check = true,
        SceneLength length = SceneLengths.Default, PartsChoice? parts = null)
    {
        _count = counts;
        _remembered = remembered;
        _clear = clear;
        Title = "문장 분석 — 어떤 그림인가요?";
        Width = 520;
        SizeToContent = SizeToContent.Height;
        ResizeMode = ResizeMode.NoResize;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;

        var first = counts(remembered ?? ImagesKind.Story, mode, SceneLengths.Known(length));
        var panel = _panel = new StackPanel { Margin = new Thickness(14) };
        if (last is not null) panel.Children.Add(_lastPanel = LastPanel(last));
        panel.Children.Add(new TextBlock { Text = $"참고 이미지 {first.ToRead + first.AlreadyRead}장", FontWeight = FontWeights.SemiBold, Margin = new Thickness(0, 0, 0, 8) });
        _story = Option("이어지는 작품", "만화 한 편이나 같은 인물이 이어지는 CG. 전체 줄거리를 정리해 공통 전제를 만들고, 장면마다 문장을 씁니다.", remembered == ImagesKind.Story);
        _separate = Option("서로 다른 그림", "인물도 상황도 제각각인 그림 모음. 줄거리와 전제 없이 그림마다 문장을 하나씩 씁니다.", remembered == ImagesKind.Separate);
        panel.Children.Add(_story);
        panel.Children.Add(_separate);
        if (parts is not null) panel.Children.Add(PartsRow(parts, out _clothing, out _extras));

        panel.Children.Add(new TextBlock { Text = "언어 모델", FontWeight = FontWeights.SemiBold, Margin = new Thickness(0, 8, 0, 4) });
        _model = new ComboBox { Margin = new Thickness(0, 0, 0, 6) };
        foreach (var writer in LlmModels.Writers) _model.Items.Add(ModelText(writer));
        _model.Items.Add(DirectText);
        _model.SelectedIndex = mode.Direct ? LlmModels.Writers.Count : Math.Max(0, LlmModels.Writers.ToList().FindIndex(w => w.Id == mode.Model));
        panel.Children.Add(_model);
        _caption = new CheckBox
        {
            IsChecked = mode.Caption,
            Margin = new Thickness(0, 2, 0, 4),
            Content = new TextBlock { Text = CaptionText, TextWrapping = TextWrapping.Wrap },
        };
        panel.Children.Add(_caption);
        _describer = new ComboBox { Margin = new Thickness(18, 0, 0, 4), ToolTip = DescriberTip };
        foreach (var describer in LlmModels.Describers) _describer.Items.Add(ModelText(describer));
        _describer.SelectedIndex = Math.Max(0, LlmModels.Describers.ToList().FindIndex(d => d.Id == mode.CaptionModel));
        panel.Children.Add(_describer);
        _captionTags = new CheckBox
        {
            IsChecked = captionTags,
            Margin = new Thickness(18, 0, 0, 4),
            Content = new TextBlock { Text = CaptionTagsText, TextWrapping = TextWrapping.Wrap },
            ToolTip = "묘사 요청에 그 그림의 태거 태그(사람 수 · 생김새 · 몸속 보기 · 메타는 빼고 점수 높은 30개)를 함께 줍니다.\n" +
                      "JoyCaption에는 헷갈리는 낱말(gaping 등)의 뜻도 주고 그림과 맞는 것만 쓰라고 합니다 — 배운 공식 질문 틀을 찾지 못해 앱이 정한 글입니다.\n" +
                      "ToriiGate에는 배운 태그 칸에 그대로 줍니다. 끄면 태그 없이(견주기용).",
        };
        panel.Children.Add(_captionTags);
        panel.Children.Add(LengthRow(_length = new ComboBox { MinWidth = 300 }, length));
        _seePicture = new CheckBox
        {
            IsChecked = seePicture,
            Margin = new Thickness(0, 0, 0, 4),
            Content = new TextBlock { Text = SeePictureText, TextWrapping = TextWrapping.Wrap },
            ToolTip = "장면 문장을 쓸 때 묘사와 함께 그 그림을 모델에 보여 줍니다. 묘사가 틀린 곳(그림에 없는 사람 · 다른 손 위치 등)을 그림대로 쓰기 쉽습니다.\n" +
                      "문장을 하나씩 받아 느리고, 이어지는 작품은 줄거리 정리 뒤 모델을 한 번 더 켭니다. 확인 창의 [다시 받기](글 모델)도 그 그림을 함께 봅니다.",
        };
        panel.Children.Add(_seePicture);
        _faithful = new CheckBox
        {
            IsChecked = faithful,
            Margin = new Thickness(0, 0, 0, 4),
            Content = new TextBlock { Text = FaithfulText, TextWrapping = TextWrapping.Wrap },
            ToolTip = "켜면 세 가지가 바뀝니다.\n· Qwen에 그림을 글보다 먼저 보여 줍니다(JoyCaption은 원래 그렇습니다).\n" +
                      "· Qwen이 낱말을 고르는 후보 폭을 Qwen 권장값으로 좁힙니다(온도는 그대로).\n" +
                      "· 그림 묘사 요청(Qwen만으로 읽을 때 · JoyCaption 긴 묘사)에 \"확실히 보이는 것만, 애매하면 빼라\"를, 태그 힌트에 \"그림과 안 맞는 태그는 빼라\"를 더합니다.\n" +
                      "이미 읽은 그림의 묘사는 그대로라, 견주려면 [모두 다시 읽기]로 다시 읽으세요.",
        };
        panel.Children.Add(_faithful);
        _check = new CheckBox
        {
            IsChecked = check,
            Margin = new Thickness(0, 0, 0, 4),
            Content = new TextBlock { Text = CheckText, TextWrapping = TextWrapping.Wrap },
            ToolTip = "장면 문장을 다 쓴 뒤 그림을 싣는 모델이 줄마다 그 그림을 다시 보고, 문장 가운데 그림에 없거나 다르게 있는 곳을 짚습니다.\n" +
                      "짚은 곳은 확인 창에 '그림과 다른 곳'으로 보입니다(모델도 틀릴 수 있습니다). 아래 '그림에 없는 것'을 고르면 그 곳만 그림을 보며 고칩니다.\n" +
                      "그림 모델을 한 번 더 켜고 줄마다 그림을 보내 느립니다. JoyCaption만이면 글 모델을 받아 두었을 때 짚기만 합니다.",
        };
        panel.Children.Add(_check);
        panel.Children.Add(MendRow(mend));

        _counts = Muted("");
        panel.Children.Add(_counts);
        _buttons = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 14, 0, 0) };
        panel.Children.Add(_buttons);
        // 칸이 늘어 창이 화면보다 길어지면(1280×720 등) 아래 버튼이 잘린다 — 화면 높이까지만 크고 넘치면 스크롤
        MaxHeight = SystemParameters.WorkArea.Height;
        Content = new ScrollViewer { VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Content = panel };

        _story.Checked += (_, _) => Recount();
        _separate.Checked += (_, _) => Recount();
        _model.SelectionChanged += (_, _) => Recount();
        _describer.SelectionChanged += (_, _) => Recount();
        _length.SelectionChanged += (_, _) => Recount();
        _caption.Checked += (_, _) => Recount();
        _caption.Unchecked += (_, _) => Recount();
        _check.Checked += (_, _) => Recount();
        _check.Unchecked += (_, _) => Recount();
        Recount();
    }

    internal const string PartsLabel = "옷 · 부가 요소";

    /// <summary>카드가 예전 짐작으로 나눠져 있을 때의 안내.</summary>
    internal const string StaleText = "지금 카드는 다른 값(예전 짐작 · 예전 방식)으로 나눠져 있어 [시작]하면 이 값으로 다시 나눕니다(Ctrl+Z로 되돌림).";
    internal const string ClothingLabel = "옷 · 장신구";
    internal const string ExtrasLabel = "부가 요소";

    /// <summary>[옷 · 부가 요소] 제목 옆의 풀이 — 칸 이름은 짧게 두어 고르는 칸이 넓다.</summary>
    internal const string PartsAbout = " — 부가 요소: 소품 · 성인 도구 · 문신 · 화장 · 몸에 쓴 글씨";

    /// <summary>[옷 · 부가 요소] 칸의 차례(<see cref="PartUse"/>).</summary>
    internal static readonly IReadOnlyList<PartUse> Uses = [PartUse.Concept, PartUse.Picture, PartUse.Leave];

    internal static string UseText(ConceptPart part, PartUse use) => use switch
    {
        PartUse.Concept => part == ConceptPart.Clothing ? "컨셉 것 — 모든 줄에 같은 옷(고정 · 문장도 같은 낱말)" : "컨셉 것 — 모든 줄에 같게(고정 · 문장도 같은 낱말)",
        PartUse.Leave => part == ConceptPart.Clothing ? "빼기 — 카드 · 문장에 옷을 쓰지 않음(벗은 정도는 남음)" : "빼기 — 카드 · 문장에 쓰지 않음",
        _ => "그림대로 — 그림마다 그 장면 카드에",
    };

    /// <summary>[옷 · 부가 요소](사용자 지적 2026-12-28 Q — 옷과 부가적인 것이 컨셉의 일부인지 그림에만 있는지 모호했다): 칸마다 컨셉 것 · 그림대로 · 빼기.
    /// 고른 적이 없으면 짐작을 골라 두고 까닭을 보인다. 바꾸면 이 컨셉에 남고, 시작할 때 저장해 둔 점수로 태그를 다시 나눈다.</summary>
    private static StackPanel PartsRow(PartsChoice parts, out ComboBox clothing, out ComboBox extras)
    {
        var row = new StackPanel { Margin = new Thickness(0, 0, 0, 4),
            ToolTip = "옷 · 장신구와 부가 요소(소품 · 성인 도구 · 문신 · 화장 · 몸에 쓴 글씨)를 컨셉에서 어떻게 쓸지.\n" +
                      "· 컨셉 것: 절반 이상의 그림에 나온 태그를 고정(모든 줄)에 두고, 나머지는 제외 칸으로. 장면 문장 · 전제도 그 태그와 같은 낱말로 씁니다.\n" +
                      "· 그림대로: 그림마다 그 장면 카드에 둡니다(예전 그대로).\n" +
                      "· 빼기: 카드에도 문장에도 넣지 않습니다 — 옷 축이나 캐릭터 쪽에서 정할 때. 옷을 빼도 벗은 정도(nude · 들춘 옷 등)는 그림대로 남습니다.\n" +
                      "바꾸면 [시작]할 때 저장해 둔 분석 점수로 태그를 다시 나눕니다(손으로 옮기거나 넣은 태그는 그대로, Ctrl+Z로 되돌림)." };
        var title = new TextBlock { TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 4, 0, 4) };
        title.Inlines.Add(new System.Windows.Documents.Run(PartsLabel) { FontWeight = FontWeights.SemiBold });
        title.Inlines.Add(new System.Windows.Documents.Run(PartsAbout) { Foreground = Brushes.Gray });
        row.Children.Add(title);
        var grid = new Grid();
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        ComboBox Line(int at, string label, ConceptPart part, PartUse chosen)
        {
            grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            var name = new TextBlock { Text = label, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 8, 4) };
            var box = new ComboBox { Margin = new Thickness(0, 0, 0, 4) };
            foreach (var use in Uses) box.Items.Add(UseText(part, use));
            box.SelectedIndex = Math.Max(0, Uses.ToList().IndexOf(chosen));
            Grid.SetRow(name, at);
            Grid.SetRow(box, at);
            Grid.SetColumn(box, 1);
            grid.Children.Add(name);
            grid.Children.Add(box);
            return box;
        }
        clothing = Line(0, ClothingLabel, ConceptPart.Clothing, parts.Current.Clothing);
        extras = Line(1, ExtrasLabel, ConceptPart.Extras, parts.Current.Extras);
        row.Children.Add(grid);
        row.Children.Add(Muted(parts.Guessed
            ? $"짐작 — 옷: {parts.ClothingWhy} · 부가 요소: {parts.ExtrasWhy}. " + (parts.Stale
                ? StaleText : "바꾸면 이 컨셉에 남고 태그를 다시 나눕니다.")
            : "이 컨셉에서 고른 것입니다. 바꾸면 [시작]할 때 태그를 다시 나눕니다(Ctrl+Z로 되돌림)."));
        return row;
    }

    /// <summary>지금 고른 옷 · 부가 요소(칸이 없으면 null).</summary>
    private ConceptParts? Parts => _clothing is null || _extras is null ? null
        : new(Uses[Math.Clamp(_clothing.SelectedIndex, 0, Uses.Count - 1)], Uses[Math.Clamp(_extras.SelectedIndex, 0, Uses.Count - 1)]);

    private const string DirectText = "JoyCaption만 — 그림을 보고 바로 문장(대사 · 줄거리 · 카드 태그는 쓰지 않음)";

    internal const string CaptionText = "그림 묘사 모델 따로 쓰기 — 더 자세히, 그림마다 한 번 더 읽어 느림";

    internal const string DescriberTip = "장면 묘사를 맡길 모델입니다. 고른 모델이 없으면 [시작]할 때 받을지 묻습니다.\n" +
        "JoyCaption: 길고 자세한 묘사, 앱이 정한 질문(컨셉 핵심 · 사람 수 · 생김새 빼기까지).\n" +
        "ToriiGate: 애니 · 성인 그림을 거절 없이, 만든 이가 정한 틀 그대로(생김새 · 옷은 문장을 쓸 때 앱이 덜어 냅니다). 가볍고 빠릅니다.\n" +
        "바꾸면 전에 묘사한 그림은 '다르게 읽은 그림'으로 셉니다.";

    internal const string CaptionTagsText = "묘사 모델에 태그도 주기 — 태거 태그를 함께(JoyCaption은 헷갈리는 낱말의 뜻도, 틀린 태그는 그림대로 고르게)";

    internal const string SeePictureText = "문장 쓸 때 그림도 보기 — 그림대로 쓰기 쉽지만 문장마다 그림을 다시 봐서 느림";

    internal const string FaithfulText = "그림대로 보강 — 확실히 보이는 것만 쓰게 묻기(끄면 예전 방식, 비교용)";

    internal const string CheckText = "다 쓴 뒤 그림과 맞대보기 — 그림에 없는 곳을 짚어 확인 창에 보임(그림을 한 번 더 봐서 느림)";

    internal const string MendText = "앱이 바로 고칠 것:";

    internal const string LengthLabel = "장면 문장 길이:";

    /// <summary>[장면 문장 길이]의 칸 차례(<see cref="SceneLength"/> 값 차례와 같다).</summary>
    internal static readonly IReadOnlyList<SceneLength> Lengths = [SceneLength.Short, SceneLength.Detailed, SceneLength.Full];

    /// <summary>길이 칸의 글: 문장 수와 낱말 수는 실제로 묻는 값(<see cref="SceneLengths"/>)에서 — 서로 다른 그림 기준, 이어지는 작품은 10낱말 적게.</summary>
    internal static string LengthText(SceneLength size) => SceneLengths.Known(size) switch
    {
        SceneLength.Short => $"짧게 — {Korean(size)} · {size.Words(story: false)}낱말까지(예전 방식)",
        SceneLength.Full => $"아주 자세히 — {Korean(size)} · {size.Words(story: false)}낱말까지(프롬프트가 더 길어짐)",
        _ => $"자세히 — {Korean(size)} · {size.Words(story: false)}낱말까지, 구도부터 · 자세는 부위마다(권장)",
    };

    private static string Korean(SceneLength size) => size.Sentences().Replace(" or ", "~").Replace(" to ", "~") + "문장";

    /// <summary>[장면 문장 길이]: 고르는 칸과 이름. 자세히부터는 묻는 차례도 바뀐다(구도 → 자세를 부위마다 → 다른 사람 → 손 → 옷 → 곳).</summary>
    private static DockPanel LengthRow(ComboBox box, SceneLength chosen)
    {
        foreach (var size in Lengths) box.Items.Add(LengthText(size));
        box.SelectedIndex = Math.Max(0, Lengths.ToList().IndexOf(SceneLengths.Known(chosen)));
        var row = new DockPanel { Margin = new Thickness(0, 2, 0, 6),
            ToolTip = "장면 문장을 얼마나 자세히 쓸지. 자세히부터는 구도(프레임이 몸을 자르는 곳 · 카메라 각도와 높이 · 그림 속 자리)를 먼저,\n" +
                      "자세는 부위마다(몸 전체 · 가슴과 골반 방향 · 기울임 · 머리와 시선 · 팔 · 다리와 무게) 쓰게 묻고, 그림 묘사(Qwen · JoyCaption)도 그만큼 자세히 묻습니다.\n" +
                      "켜진 축(시점 · 자세 · 체위 · 표정)이 고르는 칸은 쓰지 않게 합니다.\n" +
                      "[문제 고치기] · 다듬기 · 다시 받기도 이 길이를 지킵니다(고친 글이 줄어들면 다시 묻습니다).\n" +
                      "다른 길이로 묘사한 그림은 '다르게 읽은 그림'으로 세어 [다르게 읽은 것도 다시 읽기]로 다시 묘사합니다. 길수록 Anima 프롬프트가 길어집니다." };
        var label = new TextBlock { Text = LengthLabel, Margin = new Thickness(0, 0, 6, 0), VerticalAlignment = VerticalAlignment.Center };
        DockPanel.SetDock(label, Dock.Left);
        row.Children.Add(label);
        row.Children.Add(box);
        return row;
    }

    /// <summary>지금 고른 길이.</summary>
    private SceneLength Length => Lengths[Math.Clamp(_length.SelectedIndex, 0, Lengths.Count - 1)];

    /// <summary>[앱이 바로 고칠 것]의 칸: 종류와 이름(자율 정책 C, 설계 2026-12-25).</summary>
    internal static readonly IReadOnlyList<(IssueKinds Kind, string Name)> MendKinds =
    [
        (IssueKinds.Looks, "남은 생김새"), (IssueKinds.Absent, "없는 것(not · without)"), (IssueKinds.Vague, "애매한 말 · 돌려 말하기"), (IssueKinds.Inside, "몸속 보기(x-ray 등)"),
        (IssueKinds.Unseen, "그림에 없는 것"), (IssueKinds.LeftOut, "글에 빠진 것(더하기)"),
    ];

    /// <summary>문장을 다 쓴 뒤 앱이 같은 모델로 고칠 문제 종류. 끈 종류는 고치지 않고 확인 창의 "확인할 것"으로만 보인다.</summary>
    private WrapPanel MendRow(IssueKinds chosen)
    {
        var row = new WrapPanel { Margin = new Thickness(0, 0, 0, 4),
            ToolTip = "문장을 다 쓴 뒤 이 문제가 남은 줄만 같은 모델이 그 낱말을 고칩니다(고친 줄은 확인 창에 '앱이 고친 문장'으로 보이고 ↶로 돌아갑니다).\n" +
                      "끈 것은 고치지 않고 확인 창에 '확인할 것'으로만 보입니다 — 직접 보고 [다시 받기] · 말로 고치기를 쓰세요.\n" +
                      "'남은 생김새'에는 가슴 컨셉이 아니면 가슴 크기, 옷이 빼기면 옷 이름도 듭니다(캐릭터 쪽에서 정함).\n" +
                      "'그림에 없는 것' · '글에 빠진 것'은 그림과 맞대보기를 켰을 때만 — 글에 빠진 것은 그림에 있는데 글이 말하지 않은 하는 일 · 몸 놓임 · 손 · 닿는 곳 · 구도를 더합니다." };
        row.Children.Add(new TextBlock { Text = MendText, Margin = new Thickness(0, 0, 6, 0), VerticalAlignment = VerticalAlignment.Center });
        foreach (var (kind, name) in MendKinds)
        {
            var box = new CheckBox { Content = name, IsChecked = chosen.HasFlag(kind), Margin = new Thickness(0, 0, 10, 0), VerticalAlignment = VerticalAlignment.Center };
            _mend.Add((box, kind));
            row.Children.Add(box);
        }
        return row;
    }

    /// <summary>지금 고른 종류.</summary>
    private IssueKinds Mend => _mend.Where(m => m.Box.IsChecked == true).Aggregate(IssueKinds.None, (all, m) => all | m.Kind);

    private static string ModelText(LlmModelSpec spec) => $"{spec.Name} — {LlmSetupDialog.About(spec)} ({spec.ApproxDownloadText})";

    /// <summary>고른 것, 취소면 null. <paramref name="counts"/>: 종류 · 방식으로 읽을 그림 수를 센다(고를 때마다 부른다).</summary>
    public static ReadStart? Ask(Window? owner, ImagesKind? remembered, Func<ImagesKind, ReadMode, SceneLength, ReadCounts> counts, ReadMode mode, LastRun? last = null,
        Func<Window, bool>? clear = null, bool seePicture = false, bool faithful = true, IssueKinds mend = IssueKinds.All | IssueKinds.Unseen | IssueKinds.LeftOut, bool captionTags = true,
        bool check = true, SceneLength length = SceneLengths.Default, PartsChoice? parts = null)
    {
        var dialog = new ReadKindDialog(remembered, counts, mode, last, clear, seePicture, faithful, mend, captionTags, check, length, parts) { Owner = owner ?? Application.Current.MainWindow };
        dialog.ShowDialog();
        return dialog._result;
    }

    /// <summary>고른 것(화면 점검이 모달 없이 연 창에서 읽는다). 아직 고르지 않았거나 취소면 null.</summary>
    internal ReadStart? Result => _result;

    private ImagesKind Kind => _separate.IsChecked == true ? ImagesKind.Separate : _story.IsChecked == true ? ImagesKind.Story : _remembered ?? ImagesKind.Story;

    private ReadMode Mode => _model.SelectedIndex == LlmModels.Writers.Count
        ? ReadMode.JoyCaptionOnly
        : new(LlmModels.Writers[Math.Max(0, _model.SelectedIndex)].Id, _caption.IsChecked == true) { CaptionModel = Describer.Id };

    /// <summary>고른 그림 묘사 모델.</summary>
    private LlmModelSpec Describer => LlmModels.Describers[Math.Clamp(_describer.SelectedIndex, 0, LlmModels.Describers.Count - 1)];

    /// <summary>수 문구와 버튼을 지금 고른 것으로 다시 만든다.</summary>
    private void Recount()
    {
        var mode = Mode;
        var c = _count(Kind, mode, Length);
        _caption.IsEnabled = !mode.Direct;
        _describer.IsEnabled = mode.Caption && !mode.Direct;    // 묘사를 따로 쓸 때만 — JoyCaption만은 늘 JoyCaption(고른 것은 남는다)
        _captionTags.IsEnabled = mode.Direct || mode.Caption;   // 묘사 모델을 쓸 때만(고른 것은 남는다)
        _seePicture.IsEnabled = !mode.Direct;   // JoyCaption만은 그림을 보고 바로 쓴다
        _faithful.IsEnabled = !mode.Direct;     // JoyCaption만은 고른 것을 남길 뿐(뜻 옮기기의 후보 폭만 바뀐다)
        // JoyCaption만은 다듬기 단계가 없다 · 그림에 없는 것은 맞대볼 때만 고친다(고른 것은 남는다)
        foreach (var (box, kind) in _mend) box.IsEnabled = !mode.Direct && (kind is not (IssueKinds.Unseen or IssueKinds.LeftOut) || _check.IsChecked == true);
        _buttons.Children.Clear();
        _starts.Clear();
        if (_clear is not null) _buttons.Children.Add(ClearButton());
        if (mode.Direct)
        {
            // JoyCaption만: 읽은 내용을 쓰지 않으니 이미 읽은 수 · 다시 읽기는 없다. 그림 종류와 상관없이 그림마다 한 문장
            _counts.Text = c.ToRead > 0
                ? $"JoyCaption이 그림을 보고 문장을 쓸 그림 {c.ToRead}장(카드에 이어진 것). 대사 · 줄거리 · 카드 태그는 쓰지 않습니다."
                : "카드에 이어진 그림 중 원본이 있는 것이 없습니다 — JoyCaption만으로는 쓸 그림이 없습니다.";
            if (c.ToRead > 0) _buttons.Children.Add(Start("시작", isDefault: true, s => s));
            _buttons.Children.Add(new Button { Content = "취소", IsCancel = true, Padding = new Thickness(12, 3, 12, 3), Margin = new Thickness(6, 0, 0, 0) });
            return;
        }
        var lines = new List<string>();
        if (c.ToRead + c.AlreadyRead == 0)
            lines.Add("읽을 수 있는 이미지가 없습니다 — 원본 파일이 없거나 이 기능 전에 분석한 이미지입니다. 지난 결과로 창만 열 수 있습니다.");
        if (c.ToRead > 0) lines.Add($"새로 읽을 그림 {c.ToRead}장(한 장에 10초 안팎{(Mode.Caption ? ", 그림 묘사까지 하면 더" : "")})");
        if (c.AlreadyRead > 0) lines.Add($"이미 읽은 그림 {c.AlreadyRead}장" + (c.ToRead > 0 ? "은 다시 읽지 않습니다" : ""));
        if (c.Different > 0) lines.Add($"다르게(다른 모델 · 예전 방식 · 다른 묘사 길이로) 읽은 그림 {c.Different}장 — 다시 읽지 않으면 그때 읽은 내용으로 문장을 씁니다");
        if (c.ToRead == 0 && c.AlreadyRead > 0 && c.Different == 0) lines.Add("그림은 이미 다 읽었습니다. 읽은 것으로 문장만 다시 만들면 훨씬 빠릅니다.");
        _counts.Text = string.Join("\n", lines);

        if (c.ToRead > 0) _buttons.Children.Add(Start("시작", isDefault: true, s => s));
        if (c.Different > 0) _buttons.Children.Add(Start("다르게 읽은 것도 다시 읽기", isDefault: false, s => s with { RereadDifferent = true }));
        if (c.ToRead == 0 && c.AlreadyRead > 0)
        {
            _buttons.Children.Add(Start("읽은 것으로 정리만", isDefault: c.Different == 0, s => s));
            _buttons.Children.Add(Start("모두 다시 읽기", isDefault: false, s => s with { Reread = true }));
        }
        _buttons.Children.Add(new Button { Content = "취소", IsCancel = true, Padding = new Thickness(12, 3, 12, 3), Margin = new Thickness(6, 0, 0, 0) });
        foreach (var b in _starts) b.IsEnabled = _story.IsChecked == true || _separate.IsChecked == true;
    }

    /// <summary>[읽은 내용 지우기…]: 지웠으면 지난 결과 칸과 이 버튼을 없애고 수를 다시 센다(다음 [시작]은 처음부터).</summary>
    private Button ClearButton()
    {
        var b = new Button { Content = "읽은 내용 지우기…", Padding = new Thickness(12, 3, 12, 3), Margin = new Thickness(0, 0, 18, 0),
            ToolTip = "그림마다 읽은 내용과 지난 결과를 지우고 처음부터 다시 읽습니다. 카드에 넣은 문장은 그대로입니다." };
        b.Click += (_, _) =>
        {
            if (_clear?.Invoke(this) != true) return;
            _clear = null;
            if (_lastPanel is not null)
            {
                _panel.Children.Remove(_lastPanel);
                _lastPanel = null;
            }
            Recount();
        };
        return b;
    }

    private Button Start(string text, bool isDefault, Func<ReadStart, ReadStart> shape)
    {
        var b = new Button { Content = text, IsDefault = isDefault, Padding = new Thickness(12, 3, 12, 3), Margin = new Thickness(6, 0, 0, 0) };
        b.Click += (_, _) =>
        {
            _result = shape(new ReadStart(Kind, Reread: false) { Mode = Mode, SeePicture = _seePicture.IsChecked == true, Faithful = _faithful.IsChecked == true, Mend = Mend,
                CaptionTags = _captionTags.IsChecked == true, Check = _check.IsChecked == true, Length = Length, Parts = Parts });
            Close();
        };
        _starts.Add(b);
        return b;
    }

    /// <summary>지난 결과 칸: 무엇을 언제 받았는지와 [지난 결과로 창 열기](모델을 돌리지 않는다).</summary>
    private UIElement LastPanel(LastRun last)
    {
        var open = new Button { Content = "지난 결과로 창 열기", Padding = new Thickness(12, 3, 12, 3), VerticalAlignment = VerticalAlignment.Center,
            ToolTip = "모델을 돌리지 않고 지난 확인 창을 엽니다(고친 글 · 다시 받은 글 그대로). [다시 받기] · 말로 고치기를 누를 때만 모델을 켭니다." };
        open.Click += (_, _) =>
        {
            _result = new ReadStart(last.Kind, Reread: false) { Reopen = true };
            Close();
        };
        var dock = new DockPanel();
        DockPanel.SetDock(open, Dock.Right);
        dock.Children.Add(open);
        var about = new StackPanel { Margin = new Thickness(0, 0, 10, 0) };
        about.Children.Add(new TextBlock { Text = "지난 결과가 있습니다", FontWeight = FontWeights.SemiBold });
        about.Children.Add(Muted($"{(last.Direct ? "JoyCaption만" : last.Kind == ImagesKind.Separate ? "서로 다른 그림" : "이어지는 작품")} · 장면 문장 {last.Lines}장 · {last.At:M월 d일 HH:mm}"));
        dock.Children.Add(about);
        return new Border
        {
            Child = dock, Padding = new Thickness(10, 8, 10, 8), Margin = new Thickness(0, 0, 0, 12),
            Background = new SolidColorBrush(Color.FromRgb(0xF2, 0xF6, 0xFC)), BorderBrush = new SolidColorBrush(Color.FromRgb(0xC9, 0xD8, 0xEE)), BorderThickness = new Thickness(1),
        };
    }

    private static RadioButton Option(string title, string about, bool isChecked)
    {
        var body = new StackPanel();
        body.Children.Add(new TextBlock { Text = title, FontWeight = FontWeights.SemiBold });
        body.Children.Add(Muted(about));
        return new RadioButton { Content = body, IsChecked = isChecked, GroupName = "kind", Margin = new Thickness(0, 4, 0, 8) };
    }

    private static TextBlock Muted(string text) => new() { Text = text, TextWrapping = TextWrapping.Wrap, Foreground = Brushes.Gray, Margin = new Thickness(0, 2, 0, 0) };
}
