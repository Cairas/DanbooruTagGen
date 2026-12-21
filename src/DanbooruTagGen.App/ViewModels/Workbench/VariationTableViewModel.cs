using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using DanbooruTagGen.Core.Generation;
using DanbooruTagGen.Core.Models;
using DanbooruTagGen.Core.Workbench;
using DanbooruTagGen.Core.Workbench.Writing;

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

    /// <summary>새로 만든 줄과 화면이 똑같은가(확률은 따로 재서 넣으므로 보지 않는다).</summary>
    internal bool Shows(CandidateRowViewModel fresh) =>
        Raw == fresh.Raw && Meaning == fresh.Meaning && Source == fresh.Source && FromPool == fresh.FromPool;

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

/// <summary>추천 풀 하나(누르면 이 축에 붙인다).</summary>
public sealed partial class PoolSuggestionViewModel(VariationTableViewModel table, PoolSuggestion suggestion)
{
    public string Text => suggestion.Overlap > 0 ? $"{suggestion.Pool.Name} · 겹침 {suggestion.Overlap}" : suggestion.Pool.Name;
    public string Tooltip => $"후보 {suggestion.Pool.Candidates.Count}개: {string.Join(", ", suggestion.Pool.Candidates.Take(8))} …\n눌러서 이 축에 붙이기";

    [RelayCommand]
    private void Attach() => table.AttachSuggestedPool(suggestion.Pool.Id);
}

/// <summary>변주 축 하나의 펼친 표(랜덤·다양성 편집). 보드를 다시 만들 때마다 새로 만들어 보고, 달라진 것이 없으면 있던 표를 그대로 둔다
/// — 상태는 문서와 작업대 VM에 있다.</summary>
public sealed partial class VariationTableViewModel : IScrollMemory
{
    private readonly WorkbenchViewModel _owner;

    public VariationTableViewModel(WorkbenchViewModel owner, int slotIndex, RandomPoolSlot slot, string? localCopyBanner)
    {
        _owner = owner;
        SlotIndex = slotIndex;
        Slot = slot;
        LocalCopyBanner = localCopyBanner;
    }

    /// <summary>새로 만든 표와 화면이 똑같은가.</summary>
    internal bool Shows(VariationTableViewModel fresh) =>
        SlotIndex == fresh.SlotIndex && ReferenceEquals(Slot, fresh.Slot) && LocalCopyBanner == fresh.LocalCopyBanner && SuggestionHeader == fresh.SuggestionHeader
        && Same(Rows, fresh.Rows, (a, b) => a.Shows(b)) && Same(TagSuggestions, fresh.TagSuggestions, (a, b) => a.Tooltip == b.Tooltip)
        && Same(PoolSuggestions, fresh.PoolSuggestions, (a, b) => a.Text == b.Text && a.Tooltip == b.Tooltip);

    private static bool Same<T>(IReadOnlyList<T> a, IReadOnlyList<T> b, Func<T, T, bool> same) =>
        a.Count == b.Count && Enumerable.Range(0, a.Count).All(i => same(a[i], b[i]));

    public int SlotIndex { get; }
    internal RandomPoolSlot Slot { get; }

    public IReadOnlyList<CandidateRowViewModel> Rows { get; internal set; } = Array.Empty<CandidateRowViewModel>();
    public bool HasRows => Rows.Count > 0;
    public string RowsHeader => Rows.Count == 0 ? "후보가 없습니다." : $"후보 {Rows.Count}개 · 켜진 것 {Rows.Count(r => r.IsOn)}개";

    /// <summary>공용 풀 후보를 처음 고친 직후에만 보이는 안내(되돌리기 = Ctrl+Z와 같은 일).</summary>
    public string? LocalCopyBanner { get; }
    public bool HasLocalCopyBanner => LocalCopyBanner is not null;

    public IReadOnlyList<TagSuggestionViewModel> TagSuggestions { get; internal set; } = Array.Empty<TagSuggestionViewModel>();
    public IReadOnlyList<PoolSuggestionViewModel> PoolSuggestions { get; internal set; } = Array.Empty<PoolSuggestionViewModel>();
    public string SuggestionHeader { get; internal set; } = "";
    public bool HasSuggestions => TagSuggestions.Count > 0 || PoolSuggestions.Count > 0;

    internal void SetWeight(CandidateRowViewModel row, int weight) => _owner.SetCandidateWeight(SlotIndex, row.Raw, weight);

    public double GetScroll(string part) => _owner.ScrollOf(SlotIndex, part);
    public void SetScroll(string part, double offset) => _owner.RememberScroll(SlotIndex, part, offset);

    /// <summary>앞서 고른 후보(원문으로 기억) 중 지금 표에 있는 줄 번호.</summary>
    internal IReadOnlyList<int> PickedIndices
    {
        get
        {
            var raws = _owner.PickedRowsOf(Slot).ToHashSet(StringComparer.Ordinal);
            return raws.Count == 0 ? Array.Empty<int>() : Enumerable.Range(0, Rows.Count).Where(i => raws.Contains(Rows[i].Raw)).ToList();
        }
    }

    internal void RememberPicked(IReadOnlyList<int> rows) => _owner.RememberPickedRows(Slot, RawsOf(rows));

    internal void ChangeStrength(IReadOnlyList<int>? rows, StrengthChange change, double value) =>
        _owner.ChangeAxisStrength(SlotIndex, rows is null ? null : RawsOf(rows), change, value);

    private List<string> RawsOf(IReadOnlyList<int> rows) => rows.Where(i => i < Rows.Count).Select(i => Rows[i].Raw).ToList();

    internal void AttachSuggestedPool(string poolId) => _owner.AttachPoolById(SlotIndex, poolId);

    /// <summary>백그라운드에서 잰 확률을 줄에 넣는다(후보 원문 → %).</summary>
    internal void ApplyRates(IReadOnlyDictionary<string, double> percentByRaw)
    {
        foreach (var row in Rows) row.Percent = percentByRaw.TryGetValue(row.Raw, out var p) ? p : 0;
    }

    [RelayCommand]
    private void ReplacePool() => _owner.ReplacePool(SlotIndex);

    [RelayCommand]
    private void RollThisAxis() => _owner.RollAxis(SlotIndex);

    [RelayCommand]
    private void UndoLocalCopy() => _owner.UndoCommand.Execute(null);
}
