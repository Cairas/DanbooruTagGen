using System.Collections;
using System.Collections.ObjectModel;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace DanbooruTagGen.App.Views.Workbench;

/// <summary>카드 보기: 카드를 폭에 맞는 줄로 묶어 ItemsControl에 넘긴다. 줄 단위로 가상화하려고 — 카드를 WrapPanel에 다 두면
/// 수백 장짜리 묶음에서 편집·저장마다 카드 전부를 새로 만들어 화면이 십수 초씩 멎었다. 줄의 카드 수는 폭이 바뀔 때만 다시 센다.
/// 카드가 바뀌어도 줄은 그대로 두고 달라진 자리만 갈아 끼운다(<see cref="SyncedItems"/>).</summary>
public static class CardRows
{
    /// <summary>한 줄의 카드들.</summary>
    private sealed class Row(IEnumerable<object> cards) : ObservableCollection<object>(cards);

    /// <summary>줄 수가 이보다 많이 달라지면(찾기로 거르기 등) 하나씩 빼고 넣지 않고 통째로 바꾼다.</summary>
    private const int MaxRowChanges = 10;

    /// <summary>카드 한 장이 차지하는 폭: 카드 260 + 오른쪽 여백 8(SceneBundleView의 CardTemplate과 맞출 것).</summary>
    private const double SlotWidth = 268;

    /// <summary>마지막으로 센 줄당 카드 수. 보드를 다시 만들 때 새 칸이 첫 배치부터 맞는 줄로 시작하게(묶음마다 폭이 같다).</summary>
    private static int _lastColumns = 3;

    public static readonly DependencyProperty SourceProperty =
        DependencyProperty.RegisterAttached("Source", typeof(IEnumerable), typeof(CardRows), new PropertyMetadata(null, OnSourceChanged));

    /// <summary>지금 줄당 카드 수(0 = 아직 안 묶음). 폭이 바뀌어도 이 수가 그대로면 다시 묶지 않는다.</summary>
    private static readonly DependencyProperty ColumnsProperty =
        DependencyProperty.RegisterAttached("Columns", typeof(int), typeof(CardRows), new PropertyMetadata(0));

    public static IEnumerable? GetSource(DependencyObject d) => (IEnumerable?)d.GetValue(SourceProperty);
    public static void SetSource(DependencyObject d, IEnumerable? value) => d.SetValue(SourceProperty, value);

    private static void OnSourceChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (d is not ItemsControl host) return;
        if ((int)host.GetValue(ColumnsProperty) == 0)
            host.SizeChanged += (_, args) =>
            {
                if (args.WidthChanged && ColumnsFor(host) != (int)host.GetValue(ColumnsProperty)) Fill(host);
            };
        Fill(host);
    }

    /// <summary>세로 스크롤바 자리는 늘 뺀다 — 스크롤바가 생기고 없어질 때마다 줄을 다시 묶어 높이가 오락가락하지 않게.</summary>
    private static int ColumnsFor(ItemsControl host) => host.ActualWidth > 0
        ? Math.Max(1, (int)((host.ActualWidth - SystemParameters.VerticalScrollBarWidth) / SlotWidth))
        : _lastColumns;

    private static void Fill(ItemsControl host)
    {
        int columns = ColumnsFor(host);
        _lastColumns = columns;
        host.SetValue(ColumnsProperty, columns);
        var wanted = (GetSource(host)?.Cast<object>() ?? Enumerable.Empty<object>()).Chunk(columns).ToList();
        if (host.ItemsSource is not ObservableCollection<Row> rows || Math.Abs(rows.Count - wanted.Count) > MaxRowChanges)
        {
            host.ItemsSource = new ObservableCollection<Row>(wanted.Select(cards => new Row(cards)));
            return;
        }
        while (rows.Count > wanted.Count) rows.RemoveAt(rows.Count - 1);
        for (int i = 0; i < rows.Count; i++) SyncedItems.TrySync(rows[i], wanted[i]);
        for (int i = rows.Count; i < wanted.Count; i++) rows.Add(new Row(wanted[i]));
    }

    /// <summary>가상화한 칸(카드 보기의 줄 · 목록 보기의 행)에서 아직 안 만든 항목을 만들게 한다. 그 항목을 든 칸이 없으면 false.
    /// 보여 줄 카드로 스크롤할 때 쓴다 — 안 만든 카드는 화면 요소가 없어 찾을 수 없다.</summary>
    internal static bool Realize(DependencyObject root, object item)
    {
        var queue = new Queue<DependencyObject>();
        queue.Enqueue(root);
        while (queue.Count > 0)
        {
            var node = queue.Dequeue();
            if (node is VirtualizingStackPanel panel && ItemsControl.GetItemsOwner(panel) is { } owner && IndexOf(owner, item) is var index and >= 0)
            {
                panel.BringIndexIntoViewPublic(index);
                return true;
            }
            for (int i = 0; i < VisualTreeHelper.GetChildrenCount(node); i++) queue.Enqueue(VisualTreeHelper.GetChild(node, i));
        }
        return false;
    }

    /// <summary>항목 그 자체이거나 그 항목을 든 줄의 번호(없으면 -1).</summary>
    private static int IndexOf(ItemsControl owner, object item)
    {
        for (int i = 0; i < owner.Items.Count; i++)
            if (ReferenceEquals(owner.Items[i], item) || owner.Items[i] is Row row && row.Contains(item)) return i;
        return -1;
    }
}
