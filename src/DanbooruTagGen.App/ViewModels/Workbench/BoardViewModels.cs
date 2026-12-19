using System.Windows.Media;
using System.Windows.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using DanbooruTagGen.Core.Models;
using DanbooruTagGen.Core.Workbench;

namespace DanbooruTagGen.App.ViewModels.Workbench;

/// <summary>고정 슬롯 하나(③ 고정 띠의 한 줄). 슬롯이 아직 없으면 SlotIndex −1 — 태그를 넣으면 그때 만든다.</summary>
public sealed partial class FixedRowViewModel(WorkbenchViewModel owner, int slotIndex, string label, bool isEnabled, IReadOnlyList<ChipViewModel> chips)
    : ObservableObject, ITagTarget
{
    public int SlotIndex => slotIndex;
    public IReadOnlyList<ChipViewModel> Chips => chips;
    public bool Exists => slotIndex >= 0;
    public string CountText => $"{chips.Count}개";

    public string Label
    {
        get => label;
        set { if (Exists) owner.RenameSlot(slotIndex, value); }
    }

    public bool IsEnabled
    {
        get => isEnabled;
        set { if (Exists) owner.SetSlotEnabled(slotIndex, value); }
    }

    public WorkbenchColumn Column => WorkbenchColumn.Fixed;
    public TagLocation? Location => new TagLocation(slotIndex);
    public string FocusKey => $"f{slotIndex}";
    public string TargetName => Exists ? $"고정 › {label}" : "고정";

    [RelayCommand]
    private void Delete() => owner.DeleteSlot(slotIndex);
}

/// <summary>보드를 다시 만들어도 스크롤 위치를 잃지 않게 칸 이름별로 기억하는 곳(<see cref="Views.Workbench.WorkbenchBehaviors.KeepsScrollProperty"/>).</summary>
public interface IScrollMemory
{
    double GetScroll(string part);
    void SetScroll(string part, double offset);
}

/// <summary>장면 묶음 하나(대안 슬롯). 한 줄마다 카드 하나를 통째로 고른다.</summary>
public sealed partial class SceneBundleViewModel : ObservableObject, IScrollMemory
{
    private readonly WorkbenchViewModel _owner;
    private readonly string _label;
    private readonly bool _isEnabled;

    public SceneBundleViewModel(WorkbenchViewModel owner, int slotIndex, int altOrdinal, string label, bool isEnabled, bool isListView, bool isTagsOpen)
    {
        _owner = owner;
        SlotIndex = slotIndex;
        AltOrdinal = altOrdinal;
        _label = label;
        _isEnabled = isEnabled;
        _isListView = isListView;
        _isTagsOpen = isTagsOpen;
    }

    public int SlotIndex { get; }
    public int AltOrdinal { get; }
    public List<SceneCardViewModel> Cards { get; } = new();

    public string Label
    {
        get => _label;
        set => _owner.RenameSlot(SlotIndex, value);
    }

    public bool IsEnabled
    {
        get => _isEnabled;
        set => _owner.SetSlotEnabled(SlotIndex, value);
    }

    public string SummaryText => $"카드 {Cards.Count}개 · 켜진 것 {Cards.Count(c => c.IsOn)}개";

    /// <summary>카드 보기 / 목록 보기. 화면 상태라 문서에 기록하지 않는다(작업대가 슬롯마다 기억).</summary>
    [ObservableProperty] private bool _isListView;

    partial void OnIsListViewChanged(bool value) => _owner.RememberListView(SlotIndex, value);

    public double GetScroll(string part) => _owner.ScrollOf(SlotIndex, part);
    public void SetScroll(string part, double offset) => _owner.RememberScroll(SlotIndex, part, offset);

    /// <summary>[세기 한 번에] 칸을 열었는가(화면 상태 — 작업대가 슬롯마다 기억).</summary>
    public bool IsStrengthOpen
    {
        get => _owner.IsStrengthOpen(SlotIndex);
        set
        {
            _owner.RememberStrengthOpen(SlotIndex, value);
            OnPropertyChanged();
            OnPropertyChanged(nameof(Strength));
        }
    }

    public StrengthPanelViewModel? Strength => IsStrengthOpen ? _owner.BundleStrength(SlotIndex) : null;

    /// <summary>보이는 카드: 태그 모아 보기에서 태그를 골랐으면 그 태그가 든 카드만.</summary>
    public IReadOnlyList<SceneCardViewModel> VisibleCards =>
        IsTagsOpen && SelectedTag is { } tag ? Cards.Where(c => tag.GroupIndexes.Contains(c.GroupIndex)).ToList() : Cards;

    public string FilterText => IsTagsOpen && SelectedTag is { } tag
        ? $"'{tag.Display}' 든 카드 {tag.GroupIndexes.Count}장만 보는 중"
        : "";

    // ───── 태그 모아 보기: 카드마다 따로 든 태그를 묶음 전체로 세어 한 번에 빼거나 옮긴다 ─────

    /// <summary>태그 모아 보기를 열었는가(화면 상태 — 작업대가 슬롯마다 기억). 닫으면 카드 거르기도 풀린다(고른 태그는 기억).</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(VisibleCards), nameof(FilterText))]
    private bool _isTagsOpen;

    partial void OnIsTagsOpenChanged(bool value)
    {
        _owner.RememberTagsOpen(SlotIndex, value);
        if (value) EnsureTags();
    }

    private IReadOnlyList<BundleTagViewModel>? _bundleTags;

    /// <summary>많이 든 순의 태그. 열려 있을 때만 센다(편집마다 보드를 다시 만들어서, 닫힌 묶음까지 세면 느려진다).</summary>
    public IReadOnlyList<BundleTagViewModel> BundleTagList => _bundleTags ?? Array.Empty<BundleTagViewModel>();

    /// <summary>태그 목록을 만들고 기억해 둔 선택을 되살린다. 보드를 만들 때(열려 있으면)와 처음 열 때 부른다.</summary>
    internal void EnsureTags()
    {
        if (_bundleTags is not null) return;
        _bundleTags = _owner.BuildBundleTags(this);
        SelectedTag = _bundleTags.FirstOrDefault(t => t.IsSelected);
        OnPropertyChanged(nameof(BundleTagList));
        OnPropertyChanged(nameof(TagsHeader));
    }

    public string TagsHeader => BundleTagList.Count == 0
        ? "카드에 든 태그가 없습니다."
        : $"카드 {Cards.Count}장에 든 태그 {BundleTagList.Count}가지(많이 든 순, 문장은 세지 않음). 하나를 누르면 그 태그가 든 카드만 아래에 보이고, 한 번에 빼거나 옮길 수 있습니다. 다시 누르면 풀립니다.";

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasSelectedTag), nameof(VisibleCards), nameof(FilterText))]
    private BundleTagViewModel? _selectedTag;

    public bool HasSelectedTag => SelectedTag is not null;

    /// <summary>태그를 고르면 그 태그가 든 카드만 보인다. 고른 태그를 다시 누르면 풀린다.</summary>
    internal void Select(BundleTagViewModel tag)
    {
        bool off = ReferenceEquals(SelectedTag, tag);
        foreach (var t in BundleTagList) t.IsSelected = !off && ReferenceEquals(t, tag);
        SelectedTag = off ? null : tag;
        _owner.RememberBundleTag(SlotIndex, off ? null : tag.Key);
    }

    [RelayCommand]
    private void ClearTagFilter()
    {
        if (SelectedTag is { } tag) Select(tag);
    }

    /// <summary>[고정으로 옮기기 ▾]의 자리들(고정 슬롯이 없으면 새로 만들 자리 하나).</summary>
    public IReadOnlyList<MoveTargetOption> FixedTargets => _owner.FixedRows.Select(r => new MoveTargetOption(r.TargetName, r)).ToList();

    /// <summary>[변주로 옮기기 ▾]의 자리들: 지금 있는 축 + 새 축.</summary>
    public IReadOnlyList<MoveTargetOption> AxisTargets => _owner.Axes
        .Select(a => new MoveTargetOption(a.TargetName, a))
        .Append(new MoveTargetOption("새 축 만들기", NewAxisTarget.Instance))
        .ToList();

    [RelayCommand]
    private void RemoveSelectedTag()
    {
        if (SelectedTag is { } tag) _owner.RemoveBundleTag(SlotIndex, tag.Key);
    }

    [RelayCommand]
    private void MoveSelectedTag(MoveTargetOption? option)
    {
        if (SelectedTag is { } tag && option is not null) _owner.MoveBundleTag(SlotIndex, tag.Key, option.Target);
    }

    [RelayCommand]
    private void AddCard() => _owner.AddEmptyScene(SlotIndex);

    [RelayCommand]
    private void Delete() => _owner.DeleteSlot(SlotIndex);
}

/// <summary>태그 모아 보기의 태그 하나: 몇 장의 카드에 들었는지와 그 카드 이름들.</summary>
public sealed partial class BundleTagViewModel(SceneBundleViewModel bundle, string key, string display, string meaning,
    IReadOnlyList<int> groupIndexes, int onCount, string cardNames) : ObservableObject
{
    private readonly int count = groupIndexes.Count;

    public string Key => key;
    public IReadOnlyList<int> GroupIndexes => groupIndexes;
    public string Display => display;
    public string Meaning => meaning;
    public string CountText => $"{count}장";

    /// <summary>고른 태그 설명: "smile(웃음) — 카드 12장(켜진 것 9장): 장면 1, 장면 3, …".</summary>
    public string CardsText =>
        $"{display}{(meaning.Length > 0 ? $"({meaning})" : "")} — 카드 {count}장{(onCount != count ? $"(켜진 것 {onCount}장)" : "")}: {cardNames}";

    [ObservableProperty] private bool _isSelected;

    [RelayCommand]
    private void Select() => bundle.Select(this);
}

/// <summary>[변주로 옮기기 ▾]의 "새 축 만들기" 자리. 옮길 때 그 태그의 분류 이름으로 축을 만든다.</summary>
internal sealed class NewAxisTarget : ITagTarget
{
    public static readonly NewAxisTarget Instance = new();
    public WorkbenchColumn Column => WorkbenchColumn.Variation;
    public TagLocation? Location => null;
    public string FocusKey => "";
    public string TargetName => "새 축";
}

/// <summary>장면 카드 하나(대안 그룹).</summary>
public sealed partial class SceneCardViewModel : ObservableObject, ITagTarget
{
    /// <summary>카드 보기에서 처음 보이는 태그 수. 넘으면 [+N개 더]로 접는다(태그가 많은 카드가 다음 카드를 밀어내 보기 어려웠다).</summary>
    internal const int ShownChipLimit = 8;

    private readonly WorkbenchViewModel _owner;
    private readonly SceneBundleViewModel _bundle;
    private readonly string _label;
    private readonly Func<ImageSource?>? _loadThumbnail;
    private ImageSource? _thumbnail;
    private bool _thumbnailLoaded;

    /// <param name="loadThumbnail">썸네일 파일이 있으면 그것을 읽는 함수(없으면 null). 화면에 그려지는 카드만 읽게 늦춘다.</param>
    public SceneCardViewModel(WorkbenchViewModel owner, SceneBundleViewModel bundle, int groupIndex, AlternativeGroup group,
        IReadOnlyList<ChipViewModel> chips, Func<ImageSource?>? loadThumbnail, string? imageName, double percent)
    {
        _owner = owner;
        _bundle = bundle;
        _label = group.Label;
        GroupIndex = groupIndex;
        Weight = group.Weight;
        Chips = chips;
        _loadThumbnail = loadThumbnail;
        ImageName = imageName;
        Percent = percent;
    }

    public int SlotIndex => _bundle.SlotIndex;
    public int AltOrdinal => _bundle.AltOrdinal;
    public int GroupIndex { get; }
    public int Weight { get; }
    public bool IsOn => Weight > 0;
    public IReadOnlyList<ChipViewModel> Chips { get; }

    /// <summary>카드 보기에 보이는 칩: 펼쳤거나 적으면 전부, 아니면 앞의 <see cref="ShownChipLimit"/>개(고른 칩이 뒤에 숨어 있으면 전부).</summary>
    public IReadOnlyList<ChipViewModel> ShownChips =>
        !HasMoreChips || IsRowExpanded || Chips.Skip(ShownChipLimit).Any(c => c.IsSelected) ? Chips : Chips.Take(ShownChipLimit).ToList();

    public bool HasMoreChips => Chips.Count > ShownChipLimit;
    public string MoreChipsText => ShownChips.Count < Chips.Count ? $"+{Chips.Count - ShownChipLimit}개 더 ▾" : "접기 ▴";

    /// <summary>썸네일. 처음 쓸 때 읽는다(카드 수백 장을 다 읽지 않게 — 가상화로 그려지는 카드만 묻는다).</summary>
    public ImageSource? Thumbnail
    {
        get
        {
            if (!_thumbnailLoaded) { _thumbnail = _loadThumbnail?.Invoke(); _thumbnailLoaded = true; }
            return _thumbnail;
        }
    }

    public bool HasImage => _loadThumbnail is not null;
    public string? ImageName { get; }
    /// <summary>참고 이미지가 연결된 카드인가(썸네일 파일이 없어도 연결은 있을 수 있다).</summary>
    public bool HasLink => ImageName is not null;
    public double Percent { get; }
    public string PercentText => IsOn ? $"{Percent:0.#}%" : "꺼짐";
    /// <summary>목록 보기 한 줄 요약: 태그 수와 앞의 6개. 나머지는 "외 N개"로 — 접힌 것을 빠진 것으로 오해하지 않게.</summary>
    public string Summary => Chips.Count == 0
        ? "태그 없음"
        : $"태그 {Chips.Count}개 · " + string.Join(", ", Chips.Take(6).Select(c => c.Meaning.Length > 0 ? c.Meaning : c.Display))
          + (Chips.Count > 6 ? $" 외 {Chips.Count - 6}개" : "");

    /// <summary>요약에 올리면 보이는 전체 태그.</summary>
    public string SummaryTooltip => Chips.Count == 0 ? "태그 없음" : string.Join(", ", Chips.Select(c => c.Display));

    public string Label
    {
        get => _label;
        set => _owner.RenameGroup(SlotIndex, AltOrdinal, GroupIndex, value);
    }

    /// <summary>켜기·끄기(끄기 = 비중 0, 켤 때 원래 비중으로).</summary>
    public bool IsOnToggle
    {
        get => IsOn;
        set => _owner.SetGroupOn(SlotIndex, AltOrdinal, GroupIndex, value);
    }

    public WorkbenchColumn Column => WorkbenchColumn.Scene;
    public TagLocation? Location => new TagLocation(SlotIndex, GroupIndex);
    public string FocusKey => $"s{SlotIndex}/{GroupIndex}";
    public string TargetName => $"{_bundle.Label} › {_label}";

    [RelayCommand]
    private void IncreaseWeight() => _owner.SetGroupWeight(SlotIndex, GroupIndex, Weight + 1);

    [RelayCommand]
    private void DecreaseWeight() => _owner.SetGroupWeight(SlotIndex, GroupIndex, Weight - 1);

    /// <summary>카드 보기에서 태그 입력칸을 만들었는가. 처음엔 가벼운 [+ 태그] 버튼만 두고 누르면 입력칸을 만든다(입력칸은 무거워서 카드마다 두면
    /// 스크롤이 버벅인다). 방금 태그를 넣은 카드는 보드를 다시 만들어도 열린 채로 시작해 이어서 칠 수 있다.</summary>
    [ObservableProperty] private bool _isTagInputOpen;

    /// <summary>태그를 넣으러 입력칸을 열면 그 카드의 태그를 모두 보인다(새 태그는 끝에 붙어 접힌 쪽에 숨는다).</summary>
    partial void OnIsTagInputOpenChanged(bool value)
    {
        if (value && HasMoreChips && !IsRowExpanded) IsRowExpanded = true;
    }

    /// <summary>이 카드의 칩을 펼쳤는가 — 목록 보기는 칩 칸을 열고, 카드 보기는 접힌 칩까지 다 보인다(화면 상태 — 보드를 다시 만들어도 유지).</summary>
    public bool IsRowExpanded
    {
        get => _owner.IsRowExpanded(SlotIndex, GroupIndex);
        set
        {
            _owner.RememberRowExpanded(SlotIndex, GroupIndex, value);
            OnPropertyChanged();
            OnPropertyChanged(nameof(ShownChips));
            OnPropertyChanged(nameof(MoreChipsText));
        }
    }

    [RelayCommand]
    private void ToggleRow() => IsRowExpanded = !IsRowExpanded;

    /// <summary>목록 보기의 이름 바꾸기(행마다 입력칸을 두면 큰 묶음이 무거워서 창으로 받는다).</summary>
    [RelayCommand]
    private void Rename()
    {
        if (_owner.AskText("장면 이름 바꾸기", "장면 이름", _label) is { } name) Label = name;
    }

    [RelayCommand]
    private void Duplicate() => _owner.DuplicateCard(SlotIndex, GroupIndex);

    /// <summary>참고 이미지를 크게 본다(원본 파일이 있으면 원본, 없으면 썸네일).</summary>
    [RelayCommand]
    private void ShowImage() => _owner.ShowCardImage(SlotIndex, GroupIndex, _bundle.VisibleCards.Select(c => c.GroupIndex).ToList());

    [RelayCommand]
    private Task ReplaceImage() => _owner.ReplaceCardImageAsync(SlotIndex, GroupIndex);

    [RelayCommand]
    private void DetachImage() => _owner.DetachCardImage(SlotIndex, AltOrdinal, GroupIndex);

    [RelayCommand]
    private void Reanalyze() => _owner.ReanalyzeCard(SlotIndex, AltOrdinal, GroupIndex);

    /// <summary>말로 요청해 이 카드에 넣을 문장을 만든다.</summary>
    [RelayCommand]
    private Task WriteSentences() => _owner.WriteSentencesForCard(SlotIndex, GroupIndex);

    /// <summary>같은 순간을 여러 방향으로 바꾼 형제 카드를 만든다.</summary>
    [RelayCommand]
    private Task SpreadScene() => _owner.SpreadCardScene(SlotIndex, GroupIndex);

    [RelayCommand]
    private void Delete() => _owner.DeleteCard(SlotIndex, AltOrdinal, GroupIndex);
}

/// <summary>변주 축에 붙은 공용 풀 칩.</summary>
public sealed partial class PoolChipViewModel(WorkbenchViewModel owner, int slotIndex, string poolId, string name, int count) : ObservableObject
{
    public string Name => name;
    public int Count => count;
    public string CountText => $"후보 {count}";

    [RelayCommand]
    private void Remove() => owner.DetachPool(slotIndex, poolId);
}

/// <summary>변주 축 하나(랜덤 슬롯). 행을 펼치면 랜덤·다양성 표가 열린다.</summary>
public sealed partial class VariationAxisRowViewModel : ObservableObject, ITagTarget
{
    private readonly WorkbenchViewModel _owner;
    private readonly RandomPoolSlot _slot;

    public VariationAxisRowViewModel(WorkbenchViewModel owner, int slotIndex, RandomPoolSlot slot, string? axisGroup,
        IReadOnlyList<ChipViewModel> chips, IReadOnlyList<PoolChipViewModel> pools, string? localCopyOrigin, bool isExpanded, string? cardOverlap)
    {
        _owner = owner;
        _slot = slot;
        SlotIndex = slotIndex;
        AxisGroup = axisGroup;
        Chips = chips;
        Pools = pools;
        LocalCopyOrigin = localCopyOrigin;
        _isExpanded = isExpanded;
        CardOverlap = cardOverlap;
    }

    public int SlotIndex { get; }
    public string? AxisGroup { get; }
    public string AxisGroupText => AxisGroup is null ? "" : $"({AxisGroup})";
    public IReadOnlyList<ChipViewModel> Chips { get; }
    public IReadOnlyList<PoolChipViewModel> Pools { get; }
    public string? LocalCopyOrigin { get; }
    public string LocalCopyText => LocalCopyOrigin is null ? "" : $"「{LocalCopyOrigin}」에서 만든 전용 사본";
    /// <summary>한 줄에 몇 개: 프리셋은 바로 바꾸고, [직접…]은 칸을 되돌린 뒤 입력 창을 연다(선택이 바뀌는 도중에 모달을 띄우지 않게 한 박자 늦게).</summary>
    public IReadOnlyList<string> CountChoices => AxisRowChoices.CountChoices(_slot.MinCount, _slot.MaxCount);

    public string CountChoice
    {
        get => AxisRowChoices.CountText(_slot.MinCount, _slot.MaxCount);
        set
        {
            if (AxisRowChoices.CountRange(value ?? "") is var (min, max)) { _owner.SetAxisCount(SlotIndex, min, max); return; }
            if (value != AxisRowChoices.Custom) return;
            OnPropertyChanged();
            Dispatcher.CurrentDispatcher.BeginInvoke(() => { _owner.PromptAxisCount(SlotIndex); OnPropertyChanged(nameof(CountChoice)); });
        }
    }

    /// <summary>발동 %: 이 축이 한 줄에 들어갈 확률. [직접…]은 개수 칸과 같은 방식.</summary>
    public IReadOnlyList<string> ChanceChoices => AxisRowChoices.ChanceChoices(_slot.ChancePercent);

    public string ChanceChoice
    {
        get => AxisRowChoices.ChanceText(_slot.ChancePercent);
        set
        {
            if (AxisRowChoices.ChanceOf(value ?? "") is { } percent) { _owner.SetAxisChance(SlotIndex, percent); return; }
            if (value != AxisRowChoices.Custom) return;
            OnPropertyChanged();
            Dispatcher.CurrentDispatcher.BeginInvoke(() => { _owner.PromptAxisChance(SlotIndex); OnPropertyChanged(nameof(ChanceChoice)); });
        }
    }
    public string? GapWarning => WorkbenchWarnings.GapWarning(_slot, AxisGroup);

    /// <summary>켜진 장면 카드에 이미 있거나 카드 태그와 모순인 후보들의 한 줄 요약(칩마다 ⚠). 없으면 null.</summary>
    public string? CardOverlap { get; }
    public bool IsEmpty => Chips.Count == 0 && Pools.Count == 0;

    public string Label
    {
        get => _slot.Label;
        set => _owner.RenameSlot(SlotIndex, value);
    }

    public bool IsEnabled
    {
        get => _slot.IsEnabled;
        set => _owner.SetSlotEnabled(SlotIndex, value);
    }

    /// <summary>랜덤·다양성 표 펼침. 화면 상태라 문서에 기록하지 않는다.</summary>
    [ObservableProperty, NotifyPropertyChangedFor(nameof(ShowsStrength))] private bool _isExpanded;

    /// <summary>표를 접었을 때 축 줄에 보이는 세기 조절(후보 전부). 펼치면 표 위의 조절 줄(고른 것만도 된다)이 대신한다.</summary>
    public bool ShowsStrength => !IsExpanded && CandidateCount > 0;
    public int CandidateCount => Chips.Count + Pools.Sum(p => p.Count);
    internal void ChangeStrength(Core.Workbench.Writing.StrengthChange change, double value) => _owner.ChangeAxisStrength(SlotIndex, null, change, value);

    partial void OnIsExpandedChanged(bool value)
    {
        _owner.RememberExpanded(SlotIndex, value);
        if (value && Table is null) _owner.ShowTable(this);
    }

    /// <summary>펼친 표(<see cref="VariationTableViewModel"/>). 접혀 있으면 만들지 않는다.</summary>
    [ObservableProperty] private object? _table;

    public WorkbenchColumn Column => WorkbenchColumn.Variation;
    public TagLocation? Location => new TagLocation(SlotIndex);
    public string FocusKey => $"v{SlotIndex}";
    public string TargetName => $"변주 › {_slot.Label}";

    [RelayCommand]
    private void AttachPool() => _owner.AttachPool(SlotIndex);

    /// <summary>이 축의 후보를 공용 풀로 저장한다(축은 그대로).</summary>
    [RelayCommand]
    private void SaveAsPool() => _owner.SaveAxisAsPool(SlotIndex);

    /// <summary>말로 요청해 이 축의 후보 문장을 만든다.</summary>
    [RelayCommand]
    private Task WriteSentences() => _owner.WriteSentencesForAxis(SlotIndex);

    /// <summary>캐릭터 만들기 탭으로 가서, 만든 인물을 이 축에 넣게 한다.</summary>
    [RelayCommand]
    private void MakePeople() => _owner.MakePeopleFor(_slot.Label);

    [RelayCommand]
    private void Delete() => _owner.DeleteSlot(SlotIndex);
}

public sealed record ExcludedGroupViewModel(string Reason, IReadOnlyList<ChipViewModel> Chips);

/// <summary>⑥ 제외 칸. 칩을 끌어 오면 레시피에서 빠지고, 끌어 내면 되살아난다.</summary>
public sealed class ExcludedTrayViewModel(IReadOnlyList<ExcludedGroupViewModel> groups) : ITagTarget
{
    public IReadOnlyList<ExcludedGroupViewModel> Groups => groups;
    public int Count => groups.Sum(g => g.Chips.Count);
    public string HeaderText => $"제외 {Count}개 — 레시피에 넣지 않은 태그. 칩을 위로 끌어 오면 되살아납니다.";

    public WorkbenchColumn Column => WorkbenchColumn.Excluded;
    public TagLocation? Location => null;
    public string FocusKey => "x";
    public string TargetName => "제외";
}

/// <summary>옮기기 메뉴 항목.</summary>
public sealed record MoveTargetOption(string Text, ITagTarget Target);

/// <summary>경고 줄 항목의 고치기 버튼(다양성 안내 — 가이드와 같은 기능을 연다).</summary>
public sealed record FixButtonViewModel(string Label, IAsyncRelayCommand Command);

/// <summary>보드 경고 줄 한 항목. 기존 경고는 버튼 없이, 다양성 안내는 고치기 버튼과 함께.</summary>
public sealed record BoardWarningViewModel(string Text, IReadOnlyList<FixButtonViewModel> Fixes);
