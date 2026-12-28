using System.Windows.Media;
using System.Windows.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using DanbooruTagGen.App.Services;
using DanbooruTagGen.Core.Models;
using DanbooruTagGen.Core.Workbench;

namespace DanbooruTagGen.App.ViewModels.Workbench;

/// <summary>고정 슬롯 하나(③ 고정 띠의 한 줄). 슬롯이 아직 없으면 SlotIndex −1 — 태그를 넣으면 그때 만든다.</summary>
public sealed partial class FixedRowViewModel(WorkbenchViewModel owner, int slotIndex, string label, bool isEnabled, IReadOnlyList<ChipViewModel> chips)
    : ObservableObject, ITagTarget
{
    public int SlotIndex => slotIndex;
    public IReadOnlyList<ChipViewModel> Chips => chips;
    public int ShownChips { get => owner.ShownChipsOf(slotIndex); set => owner.RememberShownChips(slotIndex, value); }
    public bool Exists => slotIndex >= 0;
    public string CountText => $"{chips.Count}개";

    /// <summary>이 내용으로 다시 만들어도 지금 줄과 똑같은가.</summary>
    internal bool Shows(string newLabel, bool enabled, IReadOnlyList<ChipViewModel> newChips) =>
        label == newLabel && isEnabled == enabled && ReferenceEquals(chips, newChips);

    public string Label
    {
        get => label;
        set
        {
            if (Exists) owner.RenameSlot(slotIndex, value);
            OnPropertyChanged();   // 빈 이름처럼 받아들이지 않은 값이면 칸의 글을 되돌린다
        }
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

/// <summary>장면 묶음 하나(대안 슬롯). 한 줄마다 카드 하나를 통째로 고른다.
/// 편집 뒤에도 같은 묶음이면 이 객체를 그대로 두고 <see cref="Update"/>로 내용만 맞춘다 — 새로 만들면 카드가 수백 장일 때 화면을 통째로 다시 그려 편집마다 0.6초 넘게 멎었다.</summary>
public sealed partial class SceneBundleViewModel : ObservableObject, IScrollMemory
{
    private readonly WorkbenchViewModel _owner;
    private string _label = "";
    private bool _isEnabled = true;

    public SceneBundleViewModel(WorkbenchViewModel owner, int slotIndex, int altOrdinal, bool isListView, bool isTagsOpen)
    {
        _owner = owner;
        SlotIndex = slotIndex;
        AltOrdinal = altOrdinal;
        _isListView = isListView;
        _isTagsOpen = isTagsOpen;
    }

    /// <summary>문서의 지금 내용에 맞춘다. 바뀐 것만 화면에 알린다.</summary>
    internal void Update(string label, bool isEnabled, IReadOnlyList<SceneCardViewModel> cards)
    {
        if (_label != label) { _label = label; OnPropertyChanged(nameof(Label)); }
        if (_isEnabled != isEnabled) { _isEnabled = isEnabled; OnPropertyChanged(nameof(IsEnabled)); }
        Cards = cards;
        var oldTags = _bundleTags;
        _bundleTags = null;
        if (IsTagsOpen) EnsureTags(oldTags);
        else SelectedTag = null;
        OnPropertyChanged(nameof(SummaryText));
        OnPropertyChanged(nameof(HasLinks));
        RefreshVisible();
        RefreshPicked();
        if (IsStrengthOpen) OnPropertyChanged(nameof(Strength));
    }

    /// <summary>고정 줄 · 변주 축이 다시 만들어진 뒤: [옮기기 ▾] 메뉴의 자리를 다시 읽게 한다.</summary>
    internal void RefreshTargets()
    {
        if (!IsTagsOpen) return;
        OnPropertyChanged(nameof(FixedTargets));
        OnPropertyChanged(nameof(AxisTargets));
    }

    public int SlotIndex { get; }
    public int AltOrdinal { get; }
    public IReadOnlyList<SceneCardViewModel> Cards { get; private set; } = Array.Empty<SceneCardViewModel>();

    public string Label
    {
        get => _label;
        set
        {
            _owner.RenameSlot(SlotIndex, value);
            OnPropertyChanged();   // 빈 이름처럼 받아들이지 않은 값이면 칸의 글을 되돌린다
        }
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

    /// <summary>연 칸의 [닫기] · [고르기 끝] — 여는 것은 묶음 ⋯ 메뉴(사용자 지적 2026-12-28 Q: 머리줄 버튼이 많았다).</summary>
    [RelayCommand] private void CloseStrength() => IsStrengthOpen = false;
    [RelayCommand] private void CloseTags() => IsTagsOpen = false;
    [RelayCommand] private void EndPicking() => IsPicking = false;

    /// <summary>보이는 카드: 찾기 칸에 맞고, 태그 모아 보기에서 태그를 골랐으면 그 태그가 든 카드만.</summary>
    public IReadOnlyList<SceneCardViewModel> VisibleCards { get; private set; } = Array.Empty<SceneCardViewModel>();

    public string FilterText { get; private set; } = "";

    /// <summary>카드 찾기: 이름 · 태그 · 뜻에 낱말이 모두 든 카드만 보인다("-낱말"은 빼기).</summary>
    [ObservableProperty] private string _searchText = "";

    partial void OnSearchTextChanged(string value) => RefreshVisible();

    /// <summary>거르는 것이 바뀌었거나 카드가 바뀌었을 때 보이는 카드를 다시 고른다.</summary>
    private void RefreshVisible()
    {
        var tag = IsTagsOpen ? SelectedTag : null;
        var terms = new SearchTerms(SearchText);
        IEnumerable<SceneCardViewModel> shown = Cards;
        if (tag is not null)
        {
            var having = tag.GroupIndexes.ToHashSet();
            shown = shown.Where(c => having.Contains(c.GroupIndex));
        }
        if (!terms.IsEmpty) shown = shown.Where(c => terms.Matches(c.SearchBlob));
        VisibleCards = tag is null && terms.IsEmpty ? Cards : shown.ToList();
        FilterText = (tag, terms.IsEmpty) switch
        {
            (null, true) => "",
            (null, false) => $"찾은 카드 {VisibleCards.Count}장만 보는 중",
            (_, true) => $"'{tag.Display}' 든 카드 {VisibleCards.Count}장만 보는 중",
            _ => $"'{tag.Display}' 든 카드 중 찾은 {VisibleCards.Count}장만 보는 중",
        };
        OnPropertyChanged(nameof(VisibleCards));
        OnPropertyChanged(nameof(FilterText));
        OnPropertyChanged(nameof(PickedText));
    }

    /// <summary>보이는 카드를 거르는 것(찾기 · 고른 태그)을 모두 푼다.</summary>
    internal void ShowAll()
    {
        SearchText = "";
        ClearTagFilter();
    }

    // ───── 여러 장 고르기: 고른 카드를 한 번에 켜고 끄고 지운다 ─────

    /// <summary>여러 장 고르기를 켰는가. 켜면 카드마다 고르는 칸이 생긴다. 끄면 고른 것도 푼다.</summary>
    [ObservableProperty] private bool _isPicking;

    partial void OnIsPickingChanged(bool value)
    {
        if (!value) UnpickAll();
    }

    private IReadOnlyList<int> PickedIndexes => Cards.Where(c => c.IsPicked).Select(c => c.GroupIndex).ToList();

    public bool HasPicked => Cards.Any(c => c.IsPicked);

    public string PickedText
    {
        get
        {
            int picked = Cards.Count(c => c.IsPicked), hidden = picked - VisibleCards.Count(c => c.IsPicked);
            return picked == 0 ? "고른 카드가 없습니다" : $"고른 카드 {picked}장" + (hidden > 0 ? $"(그중 {hidden}장은 지금 안 보임)" : "");
        }
    }

    internal void RefreshPicked()
    {
        OnPropertyChanged(nameof(HasPicked));
        OnPropertyChanged(nameof(PickedText));
    }

    [RelayCommand]
    private void PickVisible()
    {
        foreach (var card in VisibleCards) card.IsPicked = true;
    }

    [RelayCommand]
    private void UnpickAll()
    {
        foreach (var card in Cards) card.IsPicked = false;
    }

    [RelayCommand]
    private void TurnOnPicked() => _owner.SetGroupsOn(SlotIndex, AltOrdinal, PickedIndexes, true);

    [RelayCommand]
    private void TurnOffPicked() => _owner.SetGroupsOn(SlotIndex, AltOrdinal, PickedIndexes, false);

    [RelayCommand]
    private void DeletePicked() => _owner.DeleteCards(SlotIndex, AltOrdinal, PickedIndexes);

    /// <summary>고른 카드의 그림을 다시 읽는다(문장은 그대로).</summary>
    [RelayCommand]
    private Task RereadPicked() => _owner.RereadPickedAsync(SlotIndex, PickedIndexes);

    /// <summary>고른 카드의 그림마다 지금 읽은 내용으로 문장을 새로 받아 확인 창에.</summary>
    [RelayCommand]
    private Task RemakePicked() => _owner.RemakePickedAsync(SlotIndex, PickedIndexes);

    /// <summary>[문장 다시 만들기]의 방식 고르기(두 모델일 때만 — 비면 버튼이 바로 <see cref="RemakePickedCommand"/>).</summary>
    internal IReadOnlyList<(WorkbenchViewModel.RewriteWay Way, string Text)> RemakeChoices() => _owner.RemakeChoices();

    /// <summary>고른 방식으로 [문장 다시 만들기].</summary>
    internal Task RemakePickedAsync(WorkbenchViewModel.RewriteWay way) => _owner.RemakePickedAsync(SlotIndex, PickedIndexes, way);

    /// <summary>고른 카드를 저장해 둔 점수로 다시 나눈다(설계 2026-12-26 J — 모델은 돌리지 않음, 되돌리기 한 번).</summary>
    [RelayCommand]
    private void ReanalyzePicked() => _owner.ReanalyzeCards(SlotIndex, PickedIndexes);

    /// <summary>고른 카드에서 이미지를 뗀다(태그는 그대로, 되돌리기 한 번).</summary>
    [RelayCommand]
    private void DetachPicked() => _owner.DetachCardImages(SlotIndex, PickedIndexes);

    /// <summary>고른 카드의 비중을 한 번에 정한다(1~99 — 고른 카드가 모두 같은 비중이면 그 수로 시작).</summary>
    [RelayCommand]
    private void WeighPicked()
    {
        var picked = Cards.Where(c => c.IsPicked).ToList();
        if (picked.Count == 0) return;
        var weights = picked.Where(c => c.Weight > 0).Select(c => c.Weight).Distinct().ToList();
        if (_owner.AskText("고른 카드 비중", $"고른 카드 {picked.Count}장의 비중(1~{WorkbenchViewModel.MaxSceneWeight}, 꺼진 카드는 켤 때의 비중)", weights.Count == 1 ? $"{weights[0]}" : "") is not { } text) return;
        if (WeightOf(text) is not { } weight)
        {
            _owner.StatusText = WeightHint;
            return;
        }
        _owner.SetGroupsWeight(SlotIndex, AltOrdinal, picked.Select(c => c.GroupIndex).ToList(), weight);
    }

    internal static readonly string WeightHint = $"비중은 1~{WorkbenchViewModel.MaxSceneWeight} 사이 숫자로 넣습니다(끄려면 [끄기]).";

    /// <summary>[비중…]에 넣은 글 → 비중(1~<see cref="WorkbenchViewModel.MaxSceneWeight"/>). 숫자가 아니거나 범위 밖이면 null — 0으로 끄지 않는다(끄기는 [끄기]).</summary>
    internal static int? WeightOf(string text) =>
        int.TryParse(text.Trim(), out int weight) && weight is >= 1 and <= WorkbenchViewModel.MaxSceneWeight ? weight : null;

    /// <summary>그림이 이어진 카드가 있다 — [문장 확인 창]을 보인다.</summary>
    public bool HasLinks => Cards.Any(c => c.HasLink);

    /// <summary>[문장 확인 창]: 고른 카드(없으면 보이는 카드)에 지금 든 문장으로 문장 확인 창을 연다.</summary>
    [RelayCommand]
    private Task ReviewSentences() => _owner.ReviewPlacedAsync(SlotIndex, HasPicked ? PickedIndexes : VisibleCards.Select(c => c.GroupIndex).ToList());

    // ───── 태그 모아 보기: 카드마다 따로 든 태그를 묶음 전체로 세어 한 번에 빼거나 옮긴다 ─────

    /// <summary>태그 모아 보기를 열었는가(화면 상태 — 작업대가 슬롯마다 기억). 닫으면 카드 거르기도 풀린다(고른 태그는 기억).</summary>
    [ObservableProperty] private bool _isTagsOpen;

    partial void OnIsTagsOpenChanged(bool value)
    {
        _owner.RememberTagsOpen(SlotIndex, value);
        if (value) EnsureTags();
        RefreshVisible();
    }

    private IReadOnlyList<BundleTagViewModel>? _bundleTags;

    /// <summary>많이 든 순의 태그. 열려 있을 때만 센다(편집마다 보드를 다시 만들어서, 닫힌 묶음까지 세면 느려진다).</summary>
    public IReadOnlyList<BundleTagViewModel> BundleTagList => _bundleTags ?? Array.Empty<BundleTagViewModel>();

    /// <summary>태그 목록을 만들고 기억해 둔 선택을 되살린다. 보드를 만들 때(열려 있으면)와 처음 열 때 부른다.</summary>
    /// <param name="old">앞서 만든 목록. 내용이 같은 태그는 그대로 다시 쓴다(화면도 바뀐 것만 다시 그린다).</param>
    internal void EnsureTags(IReadOnlyList<BundleTagViewModel>? old = null)
    {
        if (_bundleTags is not null) return;
        _bundleTags = _owner.BuildBundleTags(this, old);
        SelectedTag = _bundleTags.FirstOrDefault(t => t.IsSelected);
        OnPropertyChanged(nameof(TagsHeader));
        RefreshShownTags();
    }

    /// <summary>한 번에 보이는 태그 수. 카드 수백 장이면 태그가 천 가지를 넘어, 다 만들면 여는 데 2초씩 걸렸다.</summary>
    private const int TagPage = 150;
    private int _tagLimit = TagPage;

    /// <summary>화면에 보이는 태그: 찾기 칸에 맞는 것 중 앞의 몇 개. 고른 태그는 뒤에 있어도 보인다.</summary>
    public IReadOnlyList<BundleTagViewModel> ShownTags { get; private set; } = Array.Empty<BundleTagViewModel>();

    /// <summary>[N개 더 보기] 글. 남은 것이 없으면 빈 글(버튼도 숨는다).</summary>
    public string MoreTagsText { get; private set; } = "";

    /// <summary>태그 찾기: 이름 · 뜻에 낱말이 모두 든 태그만 보인다("-낱말"은 빼기).</summary>
    [ObservableProperty] private string _tagSearchText = "";

    partial void OnTagSearchTextChanged(string value)
    {
        _tagLimit = TagPage;
        RefreshShownTags();
    }

    [RelayCommand]
    private void ShowMoreTags()
    {
        _tagLimit += TagPage;
        RefreshShownTags();
    }

    private void RefreshShownTags()
    {
        var terms = new SearchTerms(TagSearchText);
        var found = terms.IsEmpty ? BundleTagList : BundleTagList.Where(t => terms.Matches(SearchTerms.Normalize($"{t.Display} {t.Meaning}"))).ToList();
        var shown = found.Take(_tagLimit).ToList();
        if (SelectedTag is { } selected && !shown.Contains(selected)) shown.Add(selected);
        ShownTags = shown;
        MoreTagsText = found.Count > _tagLimit ? $"{found.Count - _tagLimit:N0}가지 더 보기" : "";
        OnPropertyChanged(nameof(ShownTags));
        OnPropertyChanged(nameof(MoreTagsText));
    }

    public string TagsHeader => BundleTagList.Count == 0
        ? "카드에 든 태그가 없습니다."
        : $"카드 {Cards.Count}장에 든 태그 {BundleTagList.Count}가지(많이 든 순, 문장은 세지 않음). 하나를 누르면 그 태그가 든 카드만 아래에 보이고, 한 번에 빼거나 옮길 수 있습니다. 다시 누르면 풀립니다.";

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasSelectedTag))]
    private BundleTagViewModel? _selectedTag;

    partial void OnSelectedTagChanged(BundleTagViewModel? value) => RefreshVisible();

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

    /// <summary>새로 만든 것과 화면 · 동작이 똑같은가.</summary>
    internal bool Shows(BundleTagViewModel fresh) =>
        Display == fresh.Display && Meaning == fresh.Meaning && CardsText == fresh.CardsText && GroupIndexes.SequenceEqual(fresh.GroupIndexes);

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
    private AlternativeGroup? _group;
    private string _label = "";
    private CardImage? _image;
    private ImageSource? _thumbnail;
    private bool _thumbnailLoaded;
    private bool _shownExpanded;
    private string? _searchBlob;

    public SceneCardViewModel(WorkbenchViewModel owner, SceneBundleViewModel bundle, int groupIndex)
    {
        _owner = owner;
        _bundle = bundle;
        GroupIndex = groupIndex;
    }

    /// <summary>이 자리 카드의 지금 내용에 맞춘다. 바뀐 것만 화면에 알린다(카드를 새로 만들지 않아 누르던 버튼 · 커서가 그대로 남는다).</summary>
    internal void Update(AlternativeGroup group, IReadOnlyList<ChipViewModel> chips, CardImage? image, double percent, string? poseNote = null)
    {
        if (_group is not null && !ReferenceEquals(_group, group))
        {
            // 카드를 지워 다음 카드가 이 자리로 왔거나 되돌렸다 — 앞 카드에 열어 둔 입력칸과 고른 표시를 물려주지 않는다.
            IsTagInputOpen = false;
            IsPicked = false;
        }
        _group = group;
        if (_label != group.Label)
        {
            _label = group.Label;
            _searchBlob = null;
            OnPropertyChanged(nameof(Label));
        }
        bool weightChanged = Weight != group.Weight;
        Weight = group.Weight;
        if (weightChanged)
        {
            OnPropertyChanged(nameof(WeightText));
            OnPropertyChanged(nameof(IsOn));
            OnPropertyChanged(nameof(IsOnToggle));
        }
        if (weightChanged || Percent != percent)
        {
            Percent = percent;
            OnPropertyChanged(nameof(PercentText));
        }
        if (_image != image)
        {
            _image = image;
            _thumbnailLoaded = false;
            OnPropertyChanged(nameof(Thumbnail));
            OnPropertyChanged(nameof(HasImage));
            OnPropertyChanged(nameof(ImageName));
            OnPropertyChanged(nameof(HasLink));
        }
        if (!ReferenceEquals(Chips, chips))
        {
            Chips = chips;
            _searchBlob = null;
            OnPropertyChanged(nameof(Chips));
            OnPropertyChanged(nameof(HasMoreChips));
            OnPropertyChanged(nameof(Summary));
            OnPropertyChanged(nameof(SummaryTooltip));
        }
        if (_shownExpanded != IsRowExpanded)
        {
            _shownExpanded = IsRowExpanded;
            OnPropertyChanged(nameof(IsRowExpanded));
        }
        if (PoseNote != poseNote)
        {
            PoseNote = poseNote;
            OnPropertyChanged(nameof(PoseNote));
            OnPropertyChanged(nameof(Summary));
            OnPropertyChanged(nameof(SummaryTooltip));
        }
        RefreshShownChips();
    }

    /// <summary>어긋난 조합 찾기가 이 카드의 지금 글에서 읽은 큰 자세 · 장소(정해진 것만). 읽지 않았거나 글이 바뀌었으면 null.</summary>
    public string? PoseNote { get; private set; }

    /// <summary>자세 · 장소 표시에 올리면 보이는 설명.</summary>
    public const string PoseNoteTip = "어긋난 조합 찾기에서 언어 모델이 이 카드의 글을 읽은 큰 자세 · 장소입니다(틀릴 수 있음). 카드 글을 바꾸면 사라지고, 다음 점검에서 다시 읽습니다.";

    public int SlotIndex => _bundle.SlotIndex;
    public int AltOrdinal => _bundle.AltOrdinal;
    public int GroupIndex { get; }
    public int Weight { get; private set; }
    public bool IsOn => Weight > 0;
    public IReadOnlyList<ChipViewModel> Chips { get; private set; } = Array.Empty<ChipViewModel>();

    /// <summary>비중 칸의 글. 숫자를 바로 넣을 수 있다(0이면 끄기 — 켤 때 원래 비중으로 돌아온다).</summary>
    public string WeightText
    {
        get => Weight.ToString();
        set
        {
            if (int.TryParse(value.Trim(), out int weight) && weight >= 0)
            {
                if (weight == 0) _owner.SetGroupsOn(SlotIndex, AltOrdinal, new[] { GroupIndex }, false);
                else _owner.SetGroupWeight(SlotIndex, GroupIndex, weight);
            }
            OnPropertyChanged();   // 숫자가 아니거나 범위를 넘었으면 칸의 글을 지금 비중으로 되돌린다
        }
    }

    /// <summary>여러 장 고르기에서 골랐는가.</summary>
    [ObservableProperty] private bool _isPicked;

    partial void OnIsPickedChanged(bool value) => _bundle.RefreshPicked();

    /// <summary>카드 찾기가 보는 글: 이름 · 태그 원문 · 뜻.</summary>
    internal string SearchBlob => _searchBlob ??= SearchTerms.Normalize(
        string.Join('\n', Chips.SelectMany(c => new[] { c.Raw, c.Meaning }).Prepend(_label)));

    /// <summary>카드 보기에 보이는 칩: 펼쳤거나 적으면 전부, 아니면 앞의 <see cref="ShownChipLimit"/>개(고른 칩이 뒤에 숨어 있으면 전부).</summary>
    public IReadOnlyList<ChipViewModel> ShownChips { get; private set; } = Array.Empty<ChipViewModel>();

    internal void RefreshShownChips()
    {
        var shown = !HasMoreChips || IsRowExpanded || Chips.Skip(ShownChipLimit).Any(c => c.IsSelected) ? Chips : Chips.Take(ShownChipLimit).ToList();
        if (!shown.SequenceEqual(ShownChips))
        {
            ShownChips = shown;
            OnPropertyChanged(nameof(ShownChips));
        }
        OnPropertyChanged(nameof(MoreChipsText));
    }

    public bool HasMoreChips => Chips.Count > ShownChipLimit;
    public string MoreChipsText => ShownChips.Count < Chips.Count ? $"+{Chips.Count - ShownChipLimit}개 더 ▾" : "접기 ▴";

    /// <summary>썸네일. 처음 쓸 때 읽는다(카드 수백 장을 다 읽지 않게 — 가상화로 그려지는 카드만 묻는다).</summary>
    public ImageSource? Thumbnail
    {
        get
        {
            if (!_thumbnailLoaded) { _thumbnail = _image?.File is { } file ? _owner.LoadThumb(file) : null; _thumbnailLoaded = true; }
            return _thumbnail;
        }
    }

    public bool HasImage => _image?.File is not null;
    public string? ImageName => _image?.Name;
    /// <summary>참고 이미지가 연결된 카드인가(썸네일 파일이 없어도 연결은 있을 수 있다).</summary>
    public bool HasLink => ImageName is not null;
    public double Percent { get; private set; }
    public string PercentText => IsOn ? $"{Percent:0.#}%" : "꺼짐";
    /// <summary>목록 보기 한 줄 요약: 태그 수와 앞의 6개. 나머지는 "외 N개"로 — 접힌 것을 빠진 것으로 오해하지 않게.
    /// 읽어 둔 자세 · 장소(<see cref="PoseNote"/>)가 있으면 앞에 붙인다(줄이 잘려도 보이게).</summary>
    public string Summary => (PoseNote is { } note ? $"[{note}] " : "") + (Chips.Count == 0
        ? "태그 없음"
        : $"태그 {Chips.Count}개 · " + string.Join(", ", Chips.Take(6).Select(c => c.Meaning.Length > 0 ? c.Meaning : c.Display))
          + (Chips.Count > 6 ? $" 외 {Chips.Count - 6}개" : ""));

    /// <summary>요약에 올리면 보이는 전체 태그(읽어 둔 자세 · 장소가 있으면 그 설명도).</summary>
    public string SummaryTooltip => (Chips.Count == 0 ? "태그 없음" : string.Join(", ", Chips.Select(c => c.Display)))
        + (PoseNote is { } note ? $"\n\n{note} — {PoseNoteTip}" : "");

    public string Label
    {
        get => _label;
        set
        {
            _owner.RenameGroup(SlotIndex, AltOrdinal, GroupIndex, value);
            OnPropertyChanged();   // 빈 이름처럼 받아들이지 않은 값이면 칸의 글을 되돌린다
        }
    }

    /// <summary>켜기·끄기(끄기 = 비중 0, 켤 때 원래 비중으로).</summary>
    public bool IsOnToggle
    {
        get => IsOn;
        set => _owner.SetGroupsOn(SlotIndex, AltOrdinal, new[] { GroupIndex }, value);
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
            _shownExpanded = value;
            OnPropertyChanged();
            RefreshShownChips();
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
    private void DetachImage() => _owner.DetachCardImages(SlotIndex, [GroupIndex]);

    [RelayCommand]
    private void Reanalyze() => _owner.ReanalyzeCards(SlotIndex, [GroupIndex]);

    /// <summary>이 카드 그림에서 모델이 읽은 것을 보고 고친다 · 다시 읽는다.</summary>
    [RelayCommand]
    private Task OpenReading() => _owner.OpenCardReadingAsync(SlotIndex, GroupIndex);

    /// <summary>말로 요청해 이 카드에 넣을 문장을 만든다.</summary>
    [RelayCommand]
    private Task WriteSentences() => _owner.WriteSentencesForCard(SlotIndex, GroupIndex);

    /// <summary>같은 순간을 여러 방향으로 바꾼 형제 카드를 만든다.</summary>
    [RelayCommand]
    private Task SpreadScene() => _owner.SpreadCardScene(SlotIndex, GroupIndex);

    [RelayCommand]
    private void Delete() => _owner.DeleteCards(SlotIndex, AltOrdinal, new[] { GroupIndex });
}

/// <summary>카드에 연결된 참고 이미지: 이름과 썸네일 파일(경로 · 고친 때, 파일이 없으면 null). 썸네일은 카드가 그려질 때 읽는다.</summary>
internal sealed record CardImage(string Name, (string Path, DateTime Stamp)? File);

/// <summary>변주 축에 붙은 공용 풀 칩.</summary>
public sealed partial class PoolChipViewModel(WorkbenchViewModel owner, int slotIndex, string poolId, string name, int count) : ObservableObject
{
    public string Name => name;
    public int Count => count;
    public string CountText => $"후보 {count}";
    private string PoolId => poolId;

    internal bool Shows(PoolChipViewModel other) => (PoolId, Name, Count) == (other.PoolId, other.Name, other.Count);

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
        _look = (slot.Label, slot.IsEnabled, slot.MinCount, slot.MaxCount, slot.ChancePercent, GapWarning);
    }

    /// <summary>만들 때 슬롯에 적혀 있던 값(슬롯은 제자리에서 고쳐지므로 따로 적어 둬야 바뀐 줄을 알아본다).</summary>
    private readonly (string Label, bool IsEnabled, int Min, int Max, int Chance, string? Gap) _look;

    /// <summary>새로 만든 것과 화면이 똑같은가. 펼친 표는 레시피 전체에 걸려 있어(추천) 따로 본다(<see cref="WorkbenchViewModel.BuildTable"/>).</summary>
    internal bool Shows(VariationAxisRowViewModel fresh) =>
        IsExpanded == fresh.IsExpanded && ReferenceEquals(_slot, fresh._slot) && _look == fresh._look && AxisGroup == fresh.AxisGroup
        && LocalCopyOrigin == fresh.LocalCopyOrigin && CardOverlap == fresh.CardOverlap && ReferenceEquals(Chips, fresh.Chips)
        && Pools.Count == fresh.Pools.Count && Pools.Zip(fresh.Pools).All(p => p.First.Shows(p.Second));

    public int SlotIndex { get; }
    public string? AxisGroup { get; }
    public string AxisGroupText => AxisGroup is null ? "" : $"({AxisGroup})";
    public IReadOnlyList<ChipViewModel> Chips { get; }
    public int ShownChips { get => _owner.ShownChipsOf(SlotIndex); set => _owner.RememberShownChips(SlotIndex, value); }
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
        set
        {
            _owner.RenameSlot(SlotIndex, value);
            OnPropertyChanged();   // 빈 이름처럼 받아들이지 않은 값이면 칸의 글을 되돌린다
        }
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
public sealed record BoardWarningViewModel(string Text, IReadOnlyList<FixButtonViewModel> Fixes, int SlotIndex = -1)
{
    /// <summary>화면에 보이는 것과 버튼이 하는 일이 같은가(명령 객체는 매번 새것이라 record 비교로는 늘 다르다).</summary>
    public bool SameAs(BoardWarningViewModel other) =>
        Text == other.Text && SlotIndex == other.SlotIndex && Fixes.Select(f => f.Label).SequenceEqual(other.Fixes.Select(f => f.Label));
}
