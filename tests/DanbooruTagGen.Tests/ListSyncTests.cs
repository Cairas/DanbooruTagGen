using System.Collections.ObjectModel;
using System.Collections.Specialized;
using DanbooruTagGen.Core.Output;

namespace DanbooruTagGen.Tests;

public class ListSyncTests
{
    private sealed record Row(string Text, int Tokens);

    private static (ObservableCollection<Row> List, List<NotifyCollectionChangedEventArgs> Events) Watched(params Row[] rows)
    {
        var list = new ObservableCollection<Row>(rows);
        var events = new List<NotifyCollectionChangedEventArgs>();
        list.CollectionChanged += (_, e) => events.Add(e);
        return (list, events);
    }

    [Fact]
    public void Apply_SameRows_SendsNothing()
    {
        var (list, events) = Watched(new("a", 1), new("b", 2));
        ListSync.Apply(list, [new("a", 1), new("b", 2)]);
        Assert.Empty(events);
        Assert.Equal(new Row[] { new("a", 1), new("b", 2) }, list);
    }

    [Fact]
    public void Apply_OneRowChanged_ReplacesOnlyThatRow()
    {
        var (list, events) = Watched(new("a", 1), new("b", 2), new("c", 3));
        var kept = list[0];
        ListSync.Apply(list, [new("a", 1), new("B", 2), new("c", 3)]);
        var e = Assert.Single(events);
        Assert.Equal(NotifyCollectionChangedAction.Replace, e.Action);
        Assert.Equal(1, e.NewStartingIndex);
        Assert.Same(kept, list[0]);
        Assert.Equal(new Row[] { new("a", 1), new("B", 2), new("c", 3) }, list);
    }

    [Fact]
    public void Apply_Longer_AddsTheTail()
    {
        var (list, events) = Watched(new Row("a", 1));
        ListSync.Apply(list, [new("a", 1), new("b", 2), new("c", 3)]);
        Assert.Equal(2, events.Count);
        Assert.All(events, e => Assert.Equal(NotifyCollectionChangedAction.Add, e.Action));
        Assert.Equal(new Row[] { new("a", 1), new("b", 2), new("c", 3) }, list);
    }

    [Fact]
    public void Apply_Shorter_RemovesTheTail()
    {
        var (list, events) = Watched(new("a", 1), new("b", 2), new("c", 3));
        ListSync.Apply(list, [new("x", 1)]);
        Assert.Equal(3, events.Count);
        Assert.Equal(NotifyCollectionChangedAction.Replace, events[0].Action);
        Assert.All(events.Skip(1), e => Assert.Equal(NotifyCollectionChangedAction.Remove, e.Action));
        Assert.Equal(new Row[] { new("x", 1) }, list);
    }

    [Fact]
    public void Apply_ToEmpty_ClearsOnce()
    {
        var (list, events) = Watched(new("a", 1), new("b", 2), new("c", 3));
        ListSync.Apply(list, []);
        var e = Assert.Single(events);
        Assert.Equal(NotifyCollectionChangedAction.Reset, e.Action);
        Assert.Empty(list);
    }

    [Fact]
    public void Apply_ThousandsOfRows_OneChanged_SendsOne()
    {
        var rows = Enumerable.Range(0, 3000).Select(i => new Row($"line {i}", i)).ToArray();
        var (list, events) = Watched(rows);
        var next = rows.ToArray();
        next[1500] = new("hand-fixed", 7);
        ListSync.Apply(list, next);
        Assert.Single(events);
        Assert.Equal(next, list);
    }
}
