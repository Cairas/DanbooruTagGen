using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using DanbooruTagGen.Core.Generation;
using DanbooruTagGen.Core.Models;
using DanbooruTagGen.Core.Workbench;

namespace DanbooruTagGen.App.ViewModels.Workbench;

/// <summary>변주 축 표의 후보 한 줄: 켜기 · 자주도 · 출처 · 확률 막대.</summary>
public sealed partial class CandidateRowViewModel : ObservableObject
{
    /// <summary>확률 막대 최대 너비(px). 100%일 때 이 너비.</summary>
    private const double BarMaxWidth = 120;

    private readonly VariationTableViewModel _table;

    public CandidateRowViewModel(VariationTableViewModel table, string raw, string meaning, string source, bool fromPool)
    {
        _table = table;
        Raw = raw;
        var output = TagKey.OutputText(raw);
        Display = (output.Length > 0 ? output : raw).Replace('_', ' ');
        Meaning = meaning;
        Source = source;
        FromPool = fromPool;
        Weight = PickWeights.Get(raw);
    }

    public string Raw { get; }
    public string Display { get; }
    public string Meaning { get; }
    public string Source { get; }
    public bool FromPool { get; }
    public int Weight { get; }
    public string WeightText => Weight > 0 ? $"×{Weight}" : "꺼짐";

    /// <summary>켜기 = 자주도 1, 끄기 = 자주도 0(후보는 남는다).</summary>
    public bool IsOn
    {
        get => Weight > 0;
        set { if (value != IsOn) _table.SetWeight(this, value ? 1 : 0); }
    }

    /// <summary>이 축만 따로 굴렸을 때 한 줄에 이 후보가 나올 확률(%). 계산 전에는 null.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(PercentText), nameof(BarWidth))]
    private double? _percent;

    public string PercentText => Percent is { } p ? $"{p:0.#}%" : "…";
    public double BarWidth => Percent is { } p ? Math.Clamp(p, 0, 100) / 100 * BarMaxWidth : 0;

    [RelayCommand]
    private void IncreaseWeight() => _table.SetWeight(this, Math.Min(PickWeights.Max, Weight + 1));

    [RelayCommand]
    private void DecreaseWeight() => _table.SetWeight(this, Math.Max(0, Weight - 1));
}

/// <summary>개수 버튼 하나(1개 · 1~2개 · 2개 · 가끔).</summary>
public sealed record CountOptionViewModel(string Text, CountPreset Preset, bool IsCurrent, IRelayCommand<CountPreset> Command);

/// <summary>추천 풀 하나(누르면 이 축에 붙인다).</summary>
public sealed partial class PoolSuggestionViewModel(VariationTableViewModel table, PoolSuggestion suggestion)
{
    public string Text => suggestion.Overlap > 0 ? $"{suggestion.Pool.Name} · 겹침 {suggestion.Overlap}" : suggestion.Pool.Name;
    public string Tooltip => $"후보 {suggestion.Pool.Candidates.Count}개: {string.Join(", ", suggestion.Pool.Candidates.Take(8))} …\n눌러서 이 축에 붙이기";

    [RelayCommand]
    private void Attach() => table.AttachSuggestedPool(suggestion.Pool.Id);
}

/// <summary>변주 축 하나의 펼친 표(랜덤·다양성 편집). 보드를 다시 만들 때마다 새로 만든다 — 상태는 문서와 작업대 VM에 있다.</summary>
public sealed partial class VariationTableViewModel
{
    private readonly WorkbenchViewModel _owner;

    public VariationTableViewModel(WorkbenchViewModel owner, int slotIndex, RandomPoolSlot slot, string? localCopyBanner)
    {
        _owner = owner;
        SlotIndex = slotIndex;
        Slot = slot;
        LocalCopyBanner = localCopyBanner;
        var current = CountPresets.Of(slot.MinCount, slot.MaxCount);
        CountOptions = new[]
        {
            new CountOptionViewModel("1개", CountPreset.One, current == CountPreset.One, SetCountCommand),
            new CountOptionViewModel("1~2개", CountPreset.OneToTwo, current == CountPreset.OneToTwo, SetCountCommand),
            new CountOptionViewModel("2개", CountPreset.Two, current == CountPreset.Two, SetCountCommand),
            new CountOptionViewModel("가끔(0~1)", CountPreset.Sometimes, current == CountPreset.Sometimes, SetCountCommand),
        };
        IsCustomCount = current == CountPreset.Custom;
    }

    public int SlotIndex { get; }
    internal RandomPoolSlot Slot { get; }

    public IReadOnlyList<CandidateRowViewModel> Rows { get; internal set; } = Array.Empty<CandidateRowViewModel>();
    public bool HasRows => Rows.Count > 0;
    public string RowsHeader => Rows.Count == 0 ? "후보가 없습니다." : $"후보 {Rows.Count}개 · 켜진 것 {Rows.Count(r => r.IsOn)}개";

    public IReadOnlyList<CountOptionViewModel> CountOptions { get; }
    public bool IsCustomCount { get; }
    public string CustomCountText => $"직접: {Slot.MinCount}~{Slot.MaxCount}개";

    /// <summary>발동 확률 고르기. 목록 밖의 값은 직접 쳐서 넣는다(0~100).</summary>
    public IReadOnlyList<string> ChanceChoices { get; } = new[] { "100", "75", "50", "25" };

    public string ChanceText
    {
        get => Slot.ChancePercent.ToString();
        set
        {
            if (int.TryParse((value ?? "").Trim().TrimEnd('%'), out var n)) _owner.SetAxisChance(SlotIndex, Math.Clamp(n, 0, 100));
        }
    }

    /// <summary>공용 풀 후보를 처음 고친 직후에만 보이는 안내(되돌리기 = Ctrl+Z와 같은 일).</summary>
    public string? LocalCopyBanner { get; }
    public bool HasLocalCopyBanner => LocalCopyBanner is not null;

    public IReadOnlyList<TagSuggestionViewModel> TagSuggestions { get; internal set; } = Array.Empty<TagSuggestionViewModel>();
    public IReadOnlyList<PoolSuggestionViewModel> PoolSuggestions { get; internal set; } = Array.Empty<PoolSuggestionViewModel>();
    public string SuggestionHeader { get; internal set; } = "";
    public bool HasSuggestions => TagSuggestions.Count > 0 || PoolSuggestions.Count > 0;

    internal void SetWeight(CandidateRowViewModel row, int weight) => _owner.SetCandidateWeight(SlotIndex, row.Raw, weight);

    internal void AttachSuggestedPool(string poolId) => _owner.AttachPoolById(SlotIndex, poolId);

    /// <summary>백그라운드에서 잰 확률을 줄에 넣는다(후보 원문 → %).</summary>
    internal void ApplyRates(IReadOnlyDictionary<string, double> percentByRaw)
    {
        foreach (var row in Rows) row.Percent = percentByRaw.TryGetValue(row.Raw, out var p) ? p : 0;
    }

    [RelayCommand]
    private void SetCount(CountPreset preset)
    {
        var (min, max) = CountPresets.Range(preset);
        _owner.SetAxisCount(SlotIndex, min, max);
    }

    [RelayCommand]
    private void EditCustomCount() => _owner.PromptAxisCount(SlotIndex);

    [RelayCommand]
    private void ReplacePool() => _owner.ReplacePool(SlotIndex);

    [RelayCommand]
    private void RollThisAxis() => _owner.RollAxis(SlotIndex);

    [RelayCommand]
    private void UndoLocalCopy() => _owner.UndoCommand.Execute(null);
}
