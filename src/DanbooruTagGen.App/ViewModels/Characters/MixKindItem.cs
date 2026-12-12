using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using DanbooruTagGen.Core.Characters;

namespace DanbooruTagGen.App.ViewModels.Characters;

public sealed partial class MixValueItem : ObservableObject
{
    private readonly Action _changed;

    public MixValueItem(MixValue value, bool isOn, Action changed)
    {
        Value = value;
        _changed = () => { };
        IsOn = isOn;
        _changed = changed;
    }

    public MixValue Value { get; }
    public string Label => Value.Ko;
    public string Tip => Value.En;
    [ObservableProperty] private bool _isOn;
    partial void OnIsOnChanged(bool value) => _changed();
}

/// <summary>백지부터의 종류 하나. 켠 값이 여럿이면 섞고, 하나면 고정하고, 없으면 뺀다.</summary>
public sealed partial class MixKindItem : ObservableObject
{
    private bool _filling;

    public MixKindItem(TraitKind kind, PersonSex sex)
    {
        Kind = kind;
        Fill(sex, MixValues.MixedByDefault(kind));
    }

    public TraitKind Kind { get; }
    public string Name => TraitKinds.Korean(Kind);
    public ObservableCollection<MixValueItem> Values { get; } = new();
    [ObservableProperty] private string _custom = "";
    [ObservableProperty] private string _summary = "";

    /// <summary>성별에 따라 값이 다른 종류만 다시 채운다. 직접 더한 값과 "뺌"은 지킨다.</summary>
    internal void ChangeSex(PersonSex sex)
    {
        if (!MixValues.For(Kind, PersonSex.Female).SequenceEqual(MixValues.For(Kind, PersonSex.Male))) Fill(sex, Values.Any(v => v.IsOn));
    }

    private void Fill(PersonSex sex, bool on)
    {
        _filling = true;
        var known = MixValues.For(Kind, PersonSex.Female).Concat(MixValues.For(Kind, PersonSex.Male)).ToHashSet();
        var mine = Values.Where(v => !known.Contains(v.Value)).ToList();
        Values.Clear();
        foreach (var v in MixValues.For(Kind, sex)) Values.Add(new MixValueItem(v, on, Refresh));
        foreach (var v in mine) Values.Add(v);
        _filling = false;
        Refresh();
    }

    /// <summary>이 값 하나로 고정한다(주제에 든 특징). 목록에 없는 값이면 더한다.</summary>
    internal void Fix(MixValue value)
    {
        if (Values.All(v => v.Value != value)) Values.Add(new MixValueItem(value, true, Refresh));
        Set(v => v.Value == value);
    }

    internal IReadOnlyList<MixValue> Chosen => Values.Where(v => v.IsOn).Select(v => v.Value).ToList();

    internal void Choose(IReadOnlyCollection<MixValue> values) => Set(v => values.Contains(v.Value));

    [RelayCommand] private void All() => Set(_ => true);
    [RelayCommand] private void None() => Set(_ => false);

    [RelayCommand]
    private void AddCustom()
    {
        foreach (var text in Custom.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
            if (Values.FirstOrDefault(v => v.Value.Ko == text || v.Value.En == text) is { } known) known.IsOn = true;
            else Values.Add(new MixValueItem(new MixValue(text, text), true, Refresh));
        Custom = "";
        Refresh();
    }

    private void Set(Func<MixValueItem, bool> on)
    {
        _filling = true;
        foreach (var v in Values) v.IsOn = on(v);
        _filling = false;
        Refresh();
    }

    private void Refresh()
    {
        if (_filling) return;
        var on = Values.Where(v => v.IsOn).ToList();
        Summary = on.Count switch { 0 => "뺌", 1 => $"고정: {on[0].Label}", _ => $"{on.Count}가지 섞기" };
    }
}
