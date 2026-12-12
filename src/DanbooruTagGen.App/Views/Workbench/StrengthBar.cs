using System.Windows;
using System.Windows.Controls;
using DanbooruTagGen.Core.Workbench.Writing;

namespace DanbooruTagGen.App.Views.Workbench;

/// <summary>후보 여럿의 세기를 한 번에 바꾸는 줄(설계 2026-12-12). 변주 축 표와 풀 라이브러리가 같이 쓴다.
/// 대상은 목록에서 고른 것이 있으면 고른 것, 없으면 전체이고, 몇 개에 적용되는지 늘 글로 보인다. 자주도(N::)와 헷갈리지 않게 이름을 길게 쓴다.</summary>
public sealed class StrengthBar : UserControl
{
    private static int s_groups;

    private readonly RadioButton _all, _picked;
    private readonly List<Button> _buttons = new();
    private readonly TextBlock _name;
    private ListBox? _list;
    private Action<IReadOnlyList<int>?, StrengthChange, double>? _change;
    /// <summary>고른 순서와 상관없이 목록 차례대로. 가상화 목록이라 줄(컨테이너)이 아니라 <see cref="ListBox.SelectedItems"/>에서 얻는다.</summary>
    private IReadOnlyList<int> _indices = Array.Empty<int>();

    public StrengthBar()
    {
        var group = $"strength-{++s_groups}";   // 축마다 표가 하나씩 떠서 이름이 같으면 서로의 고르기를 푼다
        _all = new RadioButton { GroupName = group, IsChecked = true, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 8, 0),
            ToolTip = "후보 전부에 적용합니다(누르면 고른 것을 풉니다)." };
        _picked = new RadioButton { GroupName = group, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 8, 0),
            ToolTip = "후보를 누르면 고릅니다. Ctrl · Shift를 누른 채 누르면 여러 개를 고릅니다." };
        var row = new WrapPanel();
        row.Children.Add(_name = new TextBlock
        {
            Text = "세기(그림에 먹히는 정도)", VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 8, 0),
            ToolTip = "강조 가중치입니다. 얼마나 자주 나오나(자주도)와는 다릅니다.\n여러 태그를 묶은 후보와 범위 세기(1.2~1.5)는 하나로 정할 수 없어 건너뜁니다.",
        });
        DataContextChanged += (_, _) => ShowAxis();
        row.Children.Add(_all);
        row.Children.Add(_picked);
        Add(row, "−0.1", "후보마다 지금 세기에서 0.1 내립니다(서로의 차이는 그대로, 0.5까지).", () => Run(StrengthChange.Down));
        Add(row, "+0.1", "후보마다 지금 세기에서 0.1 올립니다(서로의 차이는 그대로, 2.0까지).", () => Run(StrengthChange.Up));
        Add(row, "값으로 맞추기…", "모두 같은 세기로 맞춥니다(0.5~2.0).", AskValue);
        Add(row, "세기 없애기", "세기를 1로 돌립니다. 괄호를 벗기면 태그로 쪼개지는 문장은 (문장:1)로 둡니다.", () => Run(StrengthChange.Clear));
        Content = row;
    }

    /// <summary>세는 말(후보 12개 / 카드 12장).</summary>
    public string Unit { get; set { field = value; ShowTarget(); } } = "개";

    /// <summary>목록 없이 변주 축 줄에 바로 두는 모양: 늘 그 축의 후보 전부에 적용한다.</summary>
    public bool ForWholeAxis { get; set { field = value; ShowAxis(); } }

    private void ShowAxis()
    {
        if (!ForWholeAxis || DataContext is not ViewModels.Workbench.VariationAxisRowViewModel axis) return;
        _all.Visibility = _picked.Visibility = Visibility.Collapsed;
        _name.Text = $"세기 — 후보 {axis.CandidateCount}개 모두";
        _change = (_, change, value) => axis.ChangeStrength(change, value);
    }

    /// <param name="change">바꿀 후보 번호(null이면 전체), 바꾸는 방법, 값.</param>
    public void Attach(ListBox list, Action<IReadOnlyList<int>?, StrengthChange, double> change)
    {
        (_list, _change) = (list, change);
        _all.Click += (_, _) => list.UnselectAll();
        list.SelectionChanged += (_, _) => ShowTarget();
        ((System.Collections.Specialized.INotifyCollectionChanged)list.Items).CollectionChanged += (_, _) => ShowTarget();
        ShowTarget();
    }

    public static IReadOnlyList<int> PickedIndices(ListBox list)
    {
        if (list.SelectedItems.Count == 0) return Array.Empty<int>();
        var picked = new HashSet<object>(list.SelectedItems.Cast<object>(), ReferenceEqualityComparer.Instance);
        return Enumerable.Range(0, list.Items.Count).Where(i => picked.Contains(list.Items[i])).ToList();
    }

    /// <summary>목록을 다시 채운 뒤 같은 번호를 다시 고른다.</summary>
    public static void Pick(ListBox list, IEnumerable<int> indices)
    {
        list.SelectedItems.Clear();
        foreach (int i in indices)
            if (i >= 0 && i < list.Items.Count) list.SelectedItems.Add(list.Items[i]);
    }

    private void ShowTarget()
    {
        if (_list is null) return;
        _indices = PickedIndices(_list);
        _all.Content = $"전체 {_list.Items.Count}{Unit}";
        _picked.Content = $"고른 것 {_indices.Count}{Unit}";
        _picked.IsEnabled = _indices.Count > 0;
        // 고른 것이 있으면 늘 고른 것, 없으면 늘 전체 — 다시 그린 뒤에도 같은 뜻이게. [전체]를 누르면 고른 것을 푼다.
        (_indices.Count == 0 ? _all : _picked).IsChecked = true;
        foreach (var b in _buttons) b.IsEnabled = _list.Items.Count > 0;
    }

    private void Run(StrengthChange change, double value = 1) => _change?.Invoke(_picked.IsChecked == true ? _indices : null, change, value);

    private void AskValue()
    {
        var prompt = "맞출 세기(0.5~2.0)";
        var text = "1.3";
        while (true)
        {
            text = NamePromptWindow.Ask("세기 맞추기", prompt, text, Window.GetWindow(this));
            if (text is null) return;
            if (BulkStrength.Parse(text) is { } value) { Run(StrengthChange.Set, value); return; }
            prompt = "0.5~2.0 사이 숫자로 넣어 주세요(예: 1.3)";
        }
    }

    private void Add(Panel row, string text, string tip, Action click)
    {
        var b = new Button { Content = text, ToolTip = tip, Padding = new Thickness(8, 1, 8, 1), Margin = new Thickness(0, 0, 4, 0) };
        b.Click += (_, _) => click();
        _buttons.Add(b);
        row.Children.Add(b);
    }
}
