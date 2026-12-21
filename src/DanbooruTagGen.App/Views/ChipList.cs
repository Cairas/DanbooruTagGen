using System.Collections;
using System.Collections.ObjectModel;
using System.Collections.Specialized;
using System.Windows;
using System.Windows.Controls;
using DanbooruTagGen.App.Views.Workbench;

namespace DanbooruTagGen.App.Views;

/// <summary>태그 칩 목록: 앞의 몇 개만 만들고 나머지는 [N개 더 보기]로 이어서 보여 준다. 칩은 폭에 맞춰 줄을 바꿔서 줄 단위 가상화를 쓸 수 없고,
/// 후보가 3,000개인 슬롯을 다 만들면 펼치는 데 몇 초씩 멎었다. <c>ItemsSource</c> 대신 <see cref="Source"/>에 잇는다.
/// 접힌 상태에서 새로 넣은 태그는 [더 보기] 뒤에 따로 보여 준다 — 넣었는데 안 보이면 안 들어간 줄 안다.</summary>
public sealed class ChipList : ItemsControl
{
    /// <summary>처음에 보이는 칩 수.</summary>
    internal const int FirstPage = 120;

    /// <summary>[더 보기] 한 번에 늘어나는 칩 수.</summary>
    private const int NextPage = 200;

    public static readonly DependencyProperty SourceProperty =
        DependencyProperty.Register(nameof(Source), typeof(IEnumerable), typeof(ChipList), new PropertyMetadata(null, (d, e) => ((ChipList)d).OnSourceChanged(e)));

    /// <summary>[더 보기]로 늘려 둔 칩 수(0 = 처음 그대로). 목록이 새로 만들어져도 이어서 보이게 할 때만 잇는다.</summary>
    public static readonly DependencyProperty ShownProperty =
        DependencyProperty.Register(nameof(Shown), typeof(int), typeof(ChipList),
            new FrameworkPropertyMetadata(0, FrameworkPropertyMetadataOptions.BindsTwoWayByDefault, (d, _) => ((ChipList)d).OnShownChanged()));

    private readonly Button _more = new() { Margin = new Thickness(0, 0, 4, 2), Padding = new Thickness(6, 0, 6, 0) };
    private int _limit = FirstPage;

    /// <summary>[더 보기] 뒤에 보여 주는, 이 화면에서 끝에 새로 넣은 칩 수.</summary>
    private int _tail;

    public ChipList()
    {
        ItemsPanel = new ItemsPanelTemplate(new FrameworkElementFactory(typeof(WrapPanel)));
        _more.Click += (_, _) => ShowMore();
    }

    public IEnumerable? Source
    {
        get => (IEnumerable?)GetValue(SourceProperty);
        set => SetValue(SourceProperty, value);
    }

    public int Shown
    {
        get => (int)GetValue(ShownProperty);
        set => SetValue(ShownProperty, value);
    }

    private void OnShownChanged()
    {
        if (Shown <= _limit) return;
        _limit = Shown;
        Fill();
    }

    private void OnSourceChanged(DependencyPropertyChangedEventArgs e)
    {
        // 슬롯의 태그 목록은 화면보다 오래 산다 — 약한 구독이라야 닫힌 화면이 남지 않는다.
        if (e.OldValue is INotifyCollectionChanged old) CollectionChangedEventManager.RemoveHandler(old, OnSourceItemsChanged);
        if (e.NewValue is INotifyCollectionChanged now) CollectionChangedEventManager.AddHandler(now, OnSourceItemsChanged);
        _limit = Math.Max(FirstPage, Shown);
        _tail = 0;
        Fill();
    }

    private void OnSourceItemsChanged(object? sender, NotifyCollectionChangedEventArgs e)
    {
        int count = Source is ICollection items ? items.Count : 0;
        if (e is { Action: NotifyCollectionChangedAction.Add, NewItems: { } added } && e.NewStartingIndex + added.Count == count && count > _limit)
            _tail = Math.Min(_tail + added.Count, NextPage);
        else if (e is { Action: NotifyCollectionChangedAction.Remove, OldItems: { } removed } && e.OldStartingIndex >= count + removed.Count - _tail)
            _tail = Math.Max(0, _tail - removed.Count);
        Fill();
    }

    /// <summary>다음 묶음을 [더 보기] 앞에 이어 넣는다. 이미 만든 칩은 그대로 둔다.</summary>
    private void ShowMore()
    {
        var all = Source?.Cast<object>().ToList() ?? new List<object>();
        int count = Math.Min(NextPage, all.Count - _limit - _tail);
        if (ItemsSource is ObservableCollection<object> shown && shown.IndexOf(_more) is var at and >= 0)
            foreach (var item in all.Skip(_limit).Take(count)) shown.Insert(at++, item);
        _limit += NextPage;
        SetCurrentValue(ShownProperty, _limit);
        Fill();
    }

    private void Fill()
    {
        var all = Source?.Cast<object>().ToList() ?? new List<object>();
        var shown = all;
        int hidden = all.Count - _limit - _tail;
        if (hidden > 0)
        {
            _more.Content = $"{hidden:N0}개 더 보기";
            shown = all.Take(_limit).Append(_more).Concat(all.Skip(_limit + hidden)).ToList();
        }
        if (ItemsSource is not ObservableCollection<object> now || !SyncedItems.TrySync(now, shown))
            ItemsSource = new ObservableCollection<object>(shown);
    }
}
