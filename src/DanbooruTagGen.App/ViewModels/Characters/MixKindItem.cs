using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using DanbooruTagGen.Core.Characters;

namespace DanbooruTagGen.App.ViewModels.Characters;

public sealed partial class MixValueItem : ObservableObject
{
    private readonly MixKindItem _kind;

    public MixValueItem(MixKindItem kind, MixValue value, bool isOn, bool isAdded)
    {
        (_kind, Value, IsAdded) = (kind, value, isAdded);
        _isOn = isOn;
    }

    public MixValue Value { get; }
    public string Label => Value.Ko;
    public string Tip => Value.En;
    /// <summary>사용자가 더한 값(지울 수 있다).</summary>
    public bool IsAdded { get; }
    [ObservableProperty] private bool _isOn;
    /// <summary>검색에 맞는다.</summary>
    [ObservableProperty] private bool _isShown = true;
    partial void OnIsOnChanged(bool value) => _kind.Changed();

    [RelayCommand] private void Remove() => _kind.Remove(this);
}

/// <summary>새 인물의 특징 종류 하나(성별마다 따로 있다). 켠 값이 여럿이면 섞고, 하나면 고정하고, 없으면 뺀다.</summary>
public sealed partial class MixKindItem : ObservableObject
{
    private static readonly double[] Shares = [1, 0.5, 0.3, 0.1];
    private readonly PersonSex _sex;
    private readonly Action _changed;
    private bool _filling = true;

    /// <param name="changed">고른 것이 바뀌었다(저장할 때).</param>
    public MixKindItem(TraitKind kind, PersonSex sex, KindChoice choice, Action changed)
    {
        (Kind, _sex, _changed) = (kind, sex, changed);
        foreach (var (value, on, added) in choice.Apply(kind, MixValues.For(kind, sex)))
            (value.Rare ? Unusual : Usual).Add(new MixValueItem(this, value, on, added));
        int share = Array.IndexOf(Shares, choice.Share ?? MixValues.DefaultShare(kind));
        ShareIndex = share < 0 ? 0 : share;
        HasUnusual = Unusual.Count > 0;
        _filling = false;
        Summarize();
    }

    public TraitKind Kind { get; }
    public string Name => TraitKinds.Korean(Kind);
    /// <summary>흔한 값과 사용자가 더한 값.</summary>
    public ObservableCollection<MixValueItem> Usual { get; } = new();
    /// <summary>튀는 값. 처음에는 꺼져 있다.</summary>
    public ObservableCollection<MixValueItem> Unusual { get; } = new();
    private IEnumerable<MixValueItem> Values => Usual.Concat(Unusual);

    [ObservableProperty] private string _custom = "";
    [ObservableProperty] private string _summary = "";
    [ObservableProperty] private bool _isExpanded;
    [ObservableProperty] private bool _isShown = true;
    [ObservableProperty] private bool _hasUnusual;

    /// <summary>표식 · 종족 · 장신구는 모두에게 붙으면 이상해서 몇 명에게만 붙일지 고른다(<see cref="Shares"/>의 차례).</summary>
    public bool CanSkip => MixValues.CanSkip(Kind);
    /// <summary>값을 직접 더할 수 있다.</summary>
    public bool CanAdd => MixValues.CanAdd(Kind);
    [ObservableProperty] private int _shareIndex;
    partial void OnShareIndexChanged(int value) => Changed();

    internal MixKind? Chosen => Values.Where(v => v.IsOn).Select(v => v.Value).ToList() is { Count: > 0 } on ? new MixKind(Kind, on, CanSkip ? Shares[Math.Max(0, ShareIndex)] : 1) : null;

    internal KindChoice Choice => KindChoice.From(Kind, MixValues.For(Kind, _sex), Values.Select(v => (v.Value, v.IsOn)).ToList(), Shares[Math.Max(0, ShareIndex)]);

    /// <summary>낱말이 든 값만 보인다(종류 이름에 있으면 전부). 빈 글이면 모두.</summary>
    internal void Search(string text)
    {
        bool all = text.Length == 0 || Name.Contains(text, StringComparison.OrdinalIgnoreCase);
        foreach (var v in Values) v.IsShown = all || v.Label.Contains(text, StringComparison.OrdinalIgnoreCase) || v.Tip.Contains(text, StringComparison.OrdinalIgnoreCase);
        IsShown = Values.Any(v => v.IsShown);
        HasUnusual = Unusual.Any(v => v.IsShown);
        IsExpanded = text.Length > 0 && IsShown;
    }

    /// <summary>검색 중이면 보이는 값만 바꾼다.</summary>
    [RelayCommand] private void All() => Set(_ => true);
    [RelayCommand] private void None() => Set(_ => false);
    /// <summary>흔한 값은 켜고 튀는 값은 끈다.</summary>
    [RelayCommand] private void Basics() => Set(v => !v.Value.Rare);

    [RelayCommand]
    private void AddCustom()
    {
        if (!CanAdd) return;
        _filling = true;
        foreach (var text in Custom.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
            if (Values.FirstOrDefault(v => v.Value.Ko == text || v.Value.En == text) is { } known) known.IsOn = true;
            else Usual.Add(new MixValueItem(this, new MixValue(text, text), true, true));
        _filling = false;
        Custom = "";
        Changed();
    }

    internal void Remove(MixValueItem item)
    {
        Usual.Remove(item);
        Changed();
    }

    private void Set(Func<MixValueItem, bool> on)
    {
        _filling = true;
        foreach (var v in Values.Where(v => v.IsShown)) v.IsOn = on(v);
        _filling = false;
        Changed();
    }

    internal void Changed()
    {
        if (_filling) return;
        Summarize();
        _changed();
    }

    private void Summarize()
    {
        var on = Values.Where(v => v.IsOn).ToList();
        Summary = on.Count switch { 0 => "뺌", 1 => $"고정: {on[0].Label}", _ => $"{on.Count}가지 섞기" } +
                  (on.Count > 0 && CanSkip ? ShareIndex switch { 1 => " · 절반에게만", 2 => " · 셋에 하나만", 3 => " · 열에 하나만", _ => "" } : "");
    }
}
