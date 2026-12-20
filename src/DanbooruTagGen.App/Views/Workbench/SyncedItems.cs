using System.Collections;
using System.Collections.ObjectModel;
using System.Windows;
using System.Windows.Controls;

namespace DanbooruTagGen.App.Views.Workbench;

/// <summary>ItemsSource 대신 쓰는 목록 잇기: 목록이 새로 와도 달라진 항목만 갈아 끼운다.
/// ItemsSource를 통째로 바꾸면 WPF가 화면 요소를 전부 새로 만든다 — 작업대는 편집마다 목록을 다시 넘겨서, 카드 하나를 고쳐도 보이는 카드가 모두 다시 그려졌다.
/// 같은 항목인지는 참조로 본다(작업대가 안 바뀐 카드 · 칩의 VM을 그대로 다시 쓴다).</summary>
public static class SyncedItems
{
    /// <summary>하나씩 갈아 끼울 항목 수의 한도. 이보다 많이 다르면 통째로 바꾸는 쪽이 빠르다.</summary>
    private const int MaxChanges = 40;

    public static readonly DependencyProperty SourceProperty =
        DependencyProperty.RegisterAttached("Source", typeof(IEnumerable), typeof(SyncedItems), new PropertyMetadata(null, OnSourceChanged));

    public static IEnumerable? GetSource(DependencyObject d) => (IEnumerable?)d.GetValue(SourceProperty);
    public static void SetSource(DependencyObject d, IEnumerable? value) => d.SetValue(SourceProperty, value);

    private static void OnSourceChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (d is not ItemsControl host) return;
        var items = (e.NewValue as IEnumerable)?.Cast<object>().ToList() ?? new List<object>();
        if (host.ItemsSource is not ObservableCollection<object> shown || !TrySync(shown, items))
            host.ItemsSource = new ObservableCollection<object>(items);
    }

    /// <summary><paramref name="shown"/>을 <paramref name="items"/>와 같게 만든다. 앞뒤로 같은 부분은 건드리지 않는다. 너무 많이 다르면 손대지 않고 false.</summary>
    internal static bool TrySync(ObservableCollection<object> shown, IReadOnlyList<object> items)
    {
        int start = 0, oldEnd = shown.Count, newEnd = items.Count;
        while (start < oldEnd && start < newEnd && ReferenceEquals(shown[start], items[start])) start++;
        while (oldEnd > start && newEnd > start && ReferenceEquals(shown[oldEnd - 1], items[newEnd - 1])) { oldEnd--; newEnd--; }
        if (Math.Max(oldEnd, newEnd) - start > MaxChanges) return false;
        int both = Math.Min(oldEnd, newEnd);
        for (int i = start; i < both; i++)
            if (!ReferenceEquals(shown[i], items[i])) shown[i] = items[i];
        for (int i = oldEnd - 1; i >= both; i--) shown.RemoveAt(i);
        for (int i = both; i < newEnd; i++) shown.Insert(i, items[i]);
        return true;
    }
}
