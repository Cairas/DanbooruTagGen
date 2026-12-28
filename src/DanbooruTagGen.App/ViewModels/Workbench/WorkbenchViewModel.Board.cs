using System.IO;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using DanbooruTagGen.App.Services;
using DanbooruTagGen.App.Views.Workbench;
using DanbooruTagGen.Core.Generation;
using DanbooruTagGen.Core.Logging;
using DanbooruTagGen.Core.Models;
using DanbooruTagGen.Core.Persistence;
using DanbooruTagGen.Core.Workbench;
using DanbooruTagGen.Core.Workbench.Writing;

namespace DanbooruTagGen.App.ViewModels.Workbench;

/// <summary>보드(고정 · 장면 · 변주 · 제외)와 오른쪽 위 패널. 편집 메서드는 모두 레시피를 고친 뒤 <see cref="Commit"/>한다.</summary>
public sealed partial class WorkbenchViewModel
{
    private const string HandExcludedReason = "손으로 뺌";
    private const string HandMovedReason = "손으로 옮김";
    private const string ExistingReason = "기존 레시피";
    private const string SceneLabelBase = "장면";
    internal const int MaxSceneWeight = 99;

    /// <summary>장면 묶음이 이보다 많은 카드를 가지면 처음부터 목록 보기로 연다(카드가 화면을 다 덮지 않게).</summary>
    private const int ListViewAbove = 8;

    private readonly Dictionary<int, bool> _listViewBySlot = new();
    /// <summary>원문별 칩 표시 정보. 규칙 객체가 바뀌면(규칙 다시 읽기) 비운다. 사전은 작업대가 열려 있는 동안 바뀌지 않는다.</summary>
    private readonly Dictionary<string, ChipFacts> _chipFacts = new(StringComparer.Ordinal);
    private ConflictRules? _chipFactsRules;
    /// <summary>지난번 다시 그릴 때 쓴 카드 색인 — 카드의 태그 키가 그대로면(<see cref="CardTagIndex.SameCards"/>) 그대로 써서 축 후보마다 맞춰 본 결과를 다시 세지 않는다.</summary>
    private CardTagIndex? _cardIndex;
    private readonly Dictionary<int, bool> _expandedBySlot = new();
    /// <summary>장면 묶음마다 태그 모아 보기를 열었는가, 거기서 고른 태그 키(화면 상태).</summary>
    private readonly Dictionary<int, bool> _tagsOpenBySlot = new();
    private readonly Dictionary<int, string> _bundleTagBySlot = new();
    /// <summary>묶음 안 스크롤 위치(칸 이름별). 편집마다 보드를 다시 만들어도 보던 자리에 머물게.</summary>
    private readonly Dictionary<(int Slot, string Part), double> _scrollBySlot = new();
    /// <summary>읽은 썸네일(경로별). 열린 컨셉 것만 둔다 — 다른 컨셉을 열면 비운다(안 비우면 켜 둔 동안 컨셉마다 수십 MB씩 쌓였다).</summary>
    private readonly Dictionary<string, (DateTime Stamp, ImageSource Image)> _thumbCache = new(StringComparer.OrdinalIgnoreCase);
    /// <summary>보드를 다시 그리는 동안만 쓰는 찾기 표(<see cref="RebuildBoard"/>).</summary>
    private BoardIndex? _boardIndex;
    private (WorkbenchColumn Column, TagLocation? Location, string Raw)? _selected;
    private LocalRecommender? _recommender;

    public IReadOnlyList<FixedRowViewModel> FixedRows { get; private set; } = Array.Empty<FixedRowViewModel>();
    public IReadOnlyList<SceneBundleViewModel> SceneBundles { get; private set; } = Array.Empty<SceneBundleViewModel>();
    public IReadOnlyList<VariationAxisRowViewModel> Axes { get; private set; } = Array.Empty<VariationAxisRowViewModel>();
    public ExcludedTrayViewModel Excluded { get; private set; } = new(Array.Empty<ExcludedGroupViewModel>());
    public IReadOnlyList<BoardWarningViewModel> Warnings { get; private set; } = Array.Empty<BoardWarningViewModel>();
    public bool HasWarnings => Warnings.Count > 0;
    public bool HasNoSceneBundle => SceneBundles.Count == 0;
    public bool HasNoAxis => Axes.Count == 0;
    public TagInspectorViewModel Inspector { get; private set; } = default!;

    /// <summary>[+ 축 추가] 메뉴: 시각 축 분류가 먼저, 그 밖의 분류가 뒤.</summary>
    public IReadOnlyList<string> AxisGroupChoices { get; } =
        WorkbenchRules.VisualAxisGroups.Concat(TagGroupKeywords.All.Except(WorkbenchRules.VisualAxisGroups).Order()).ToList();

    private LocalRecommender Recommender => _recommender ??= new LocalRecommender(_main.Pools, _main.TagDb!, _main.Conflicts);

    /// <summary>다음에 보드를 그릴 때 만들어 둔 줄 · 묶음을 다시 쓰지 않는다(다른 컨셉을 열었거나 슬롯 번호가 밀려 같은 번호가 다른 슬롯일 때).</summary>
    private bool _boardMoved;

    private void ResetViewState()
    {
        _boardMoved = true;
        _listViewBySlot.Clear();
        _expandedBySlot.Clear();
        _tagsOpenBySlot.Clear();
        _bundleTagBySlot.Clear();
        _scrollBySlot.Clear();
        _shownChipsBySlot.Clear();
        _expandedRows.Clear();
        _pickedRows.Clear();
        _strengthOpenBySlot.Clear();
        _pickedForStrength.Clear();
        _selected = null;
        DismissSkippedSame();
        _similar = Array.Empty<SimilarGroup>();   // 알림은 곧이어 화면을 맞출 때 사라진다
    }

    internal void RememberListView(int slotIndex, bool value) => _listViewBySlot[slotIndex] = value;
    internal void RememberExpanded(int slotIndex, bool value) => _expandedBySlot[slotIndex] = value;
    internal void RememberTagsOpen(int slotIndex, bool value) => _tagsOpenBySlot[slotIndex] = value;
    internal void RememberBundleTag(int slotIndex, string? key)
    {
        if (key is null) _bundleTagBySlot.Remove(slotIndex);
        else _bundleTagBySlot[slotIndex] = key;
    }

    internal double ScrollOf(int slotIndex, string part) => _scrollBySlot.TryGetValue((slotIndex, part), out var v) ? v : 0;
    internal void RememberScroll(int slotIndex, string part, double offset) => _scrollBySlot[(slotIndex, part)] = offset;

    /// <summary>[더 보기]로 늘려 둔 칩 수(고정 줄 · 변주 축). 편집으로 줄을 새로 만들어도 다시 접히지 않게.</summary>
    private readonly Dictionary<int, int> _shownChipsBySlot = new();
    internal int ShownChipsOf(int slotIndex) => _shownChipsBySlot.GetValueOrDefault(slotIndex);
    internal void RememberShownChips(int slotIndex, int count) => _shownChipsBySlot[slotIndex] = count;

    /// <summary>보드 다시 그리기가 이보다 오래 걸리면(뷰모델 + 화면 배치) 프로그램 로그에 남긴다 — 장면이 많은 컨셉에서 버벅이는지 보려고.</summary>
    private const long SlowRebuildMs = 300;

    /// <summary>앱이 켜져 있는 동안 가장 느렸던 다시 그리기만 남긴다(고칠 때마다 다시 그리므로).</summary>
    private static readonly SlowRecord SlowRebuilds = new(SlowRebuildMs);

    /// <summary>보드·오른쪽 패널 VM을 문서에 맞춘다. 안 바뀐 줄 · 카드 · 칩은 만들어 둔 것을 다시 써서 화면도 바뀐 곳만 다시 그린다.</summary>
    public void Rebuild()
    {
        var watch = System.Diagnostics.Stopwatch.StartNew();
        RebuildBoard();
        long buildMs = watch.ElapsedMilliseconds;
        // 뷰모델만 재면 화면 배치(대부분의 시간)가 빠진다. 화면 스레드가 한가해질 때까지 잰다.
        System.Windows.Application.Current?.Dispatcher.BeginInvoke(DispatcherPriority.ContextIdle, () =>
        {
            long totalMs = watch.ElapsedMilliseconds;
            if (!SlowRebuilds.IsNewWorst(totalMs)) return;
            int cards = SceneBundles.Sum(b => b.Cards.Count);
            int chips = FixedRows.Sum(r => r.Chips.Count) + SceneBundles.Sum(b => b.Cards.Sum(c => c.Chips.Count)) + Axes.Sum(a => a.Chips.Count);
            AppLog.Program("작업대 다시 그리기가 느림",
                $"{totalMs} ms(뷰모델 {buildMs} ms + 화면 배치) · 장면 묶음 {SceneBundles.Count}개 · 카드 {cards}장 · 축 {Axes.Count}개 · 태그 {chips}개");
        });
    }

    private void RebuildBoard()
    {
        var recipe = Document.Recipe;
        var meta = Document.Meta;
        _boardIndex = new BoardIndex(recipe, meta);
        try { RebuildBoard(recipe, meta, _boardIndex); }
        finally { _boardIndex = null; }
    }

    /// <summary>칩·카드마다 목록을 처음부터 훑지 않게(자동 배치 기록 · 이미지 연결 · 이미지 이름) 다시 그릴 때 한 번 만드는 표.
    /// 카드 수백 장 × 기록 수천 개에서 편집마다 헛돌았다. 고르는 기준은 예전 그대로 "목록에서 처음 맞는 것".</summary>
    private sealed class BoardIndex
    {
        public BoardIndex(Recipe recipe, WorkbenchMeta meta)
        {
            foreach (var auto in meta.AutoPlaced) Reasons.TryAdd(auto.Tag, auto.Reason);
            foreach (var link in meta.SceneLinks)
                if (SceneLinks.Resolve(recipe, link) is { } card) Links.TryAdd(card, link);
            foreach (var image in meta.Images) ImageNames.TryAdd(image.Id, image.DisplayName);
            Labels = meta.SceneLabels;
        }

        /// <summary>카드 글 → 어긋난 조합 찾기가 읽은 큰 자세 · 장소.</summary>
        public IReadOnlyDictionary<string, SceneLabel> Labels { get; }

        public Dictionary<string, string> Reasons { get; } = new(StringComparer.Ordinal);
        public Dictionary<AlternativeGroup, SceneLink> Links { get; } = new(ReferenceEqualityComparer.Instance);
        public Dictionary<string, string> ImageNames { get; } = new(StringComparer.Ordinal);
    }

    private void RebuildBoard(Recipe recipe, WorkbenchMeta meta, BoardIndex index)
    {
        var ctx = Context;
        var rules = _main.Conflicts;

        if (_boardMoved)
        {
            FixedRows = Array.Empty<FixedRowViewModel>();
            SceneBundles = Array.Empty<SceneBundleViewModel>();
            Axes = Array.Empty<VariationAxisRowViewModel>();
            _boardMoved = false;
        }
        var fixedRows = new List<FixedRowViewModel>();
        var bundles = new List<SceneBundleViewModel>();
        var axes = new List<VariationAxisRowViewModel>();
        // 축 후보가 켜진 카드와 겹치는지 보려고 카드 태그를 한 번만 모아 둔다(축에 후보가 있을 때만).
        var cardIndex = recipe.Slots.Any(s => s is RandomPoolSlot { IsEnabled: true, Tags.Count: > 0 }) ? new CardTagIndex(recipe, rules) : null;
        if (cardIndex is not null && _cardIndex is not null && cardIndex.SameCards(_cardIndex)) cardIndex = _cardIndex;
        _cardIndex = cardIndex;
        int altOrdinal = 0;
        for (int i = 0; i < recipe.Slots.Count; i++)
        {
            switch (recipe.Slots[i])
            {
                case FixedSlot f:
                    fixedRows.Add(BuildFixedRow(i, f, ctx, rules));
                    break;
                case AlternativeSlot a:
                    bundles.Add(BuildBundle(i, altOrdinal++, a, ctx, rules, index));
                    break;
                case RandomPoolSlot r:
                    axes.Add(BuildAxis(i, r, ctx, rules, cardIndex));
                    break;
            }
        }
        if (fixedRows.Count == 0) fixedRows.Add(FixedRows.FirstOrDefault(r => !r.Exists) ?? new FixedRowViewModel(this, -1, "고정", true, Array.Empty<ChipViewModel>()));

        var excludedGroups = meta.Excluded
            .GroupBy(e => e.Reason)
            .Select(g =>
            {
                var old = Excluded.Groups.FirstOrDefault(o => o.Reason == g.Key);
                var chips = Chips(old?.Chips, g.Select(e => e.Tag).ToList(), WorkbenchColumn.Excluded, null, ctx, rules, reason: g.Key);
                return old is not null && ReferenceEquals(old.Chips, chips) ? old : new ExcludedGroupViewModel(g.Key, chips);
            })
            .ToList();

        FixedRows = fixedRows;
        SceneBundles = bundles;
        Axes = axes;
        foreach (var bundle in bundles) bundle.RefreshTargets();
        if (!excludedGroups.SequenceEqual(Excluded.Groups, ReferenceEqualityComparer.Instance)) Excluded = new ExcludedTrayViewModel(excludedGroups);
        Warnings = BuildWarnings(ctx);
        Inspector = BuildInspector(ctx);

        OnPropertyChanged(nameof(FixedRows));
        OnPropertyChanged(nameof(FixedStrength));
        OnPropertyChanged(nameof(SceneBundles));
        OnPropertyChanged(nameof(Axes));
        OnPropertyChanged(nameof(Excluded));
        OnPropertyChanged(nameof(Warnings));
        OnPropertyChanged(nameof(HasWarnings));
        OnPropertyChanged(nameof(HasNoSceneBundle));
        OnPropertyChanged(nameof(HasNoAxis));
        OnPropertyChanged(nameof(Inspector));
        RebuildExtras();
    }

    /// <summary>보드 밖 화면(표·미리보기 — Task 12·13)이 문서를 다시 읽는 자리.</summary>
    partial void RebuildExtras();

    /// <summary>한 칸의 칩들. 앞서 만든 칩(<paramref name="old"/>) 중 내용이 같은 것은 그대로 쓰고, 하나도 안 바뀌었으면 목록까지 그대로 돌려준다.</summary>
    private IReadOnlyList<ChipViewModel> Chips(IReadOnlyList<ChipViewModel>? old, IReadOnlyList<string> raws, WorkbenchColumn column, TagLocation? location,
        WorkbenchContext ctx, ConflictRules rules, string? reason = null, Func<string, string?>? cardNote = null)
    {
        old ??= Array.Empty<ChipViewModel>();
        bool same = old.Count == raws.Count;
        var chips = new List<ChipViewModel>(raws.Count);
        for (int i = 0; i < raws.Count; i++)
        {
            var raw = raws[i];
            var (why, facts, note) = (reason ?? ReasonFor(raw), FactsOf(raw, ctx, rules), cardNote?.Invoke(raw));
            bool Fits(ChipViewModel c) => c.Shows(raw, column, location, why, facts, note);
            var chip = i < old.Count && Fits(old[i]) ? old[i] : old.FirstOrDefault(Fits);
            // 같은 원문이 두 번 든 칸에서 칩 하나를 두 자리에 쓰지 않는다
            if (chip is null || chips.Contains(chip)) chip = new ChipViewModel(this, raw, column, location, why, facts, note);
            chip.IsSelected = _selected is { } s && s.Raw == raw && s.Column == column && s.Location == location;
            same = same && ReferenceEquals(chip, old[i]);
            chips.Add(chip);
        }
        return same ? old : chips;
    }

    private ChipFacts FactsOf(string raw, WorkbenchContext ctx, ConflictRules rules)
    {
        if (!ReferenceEquals(_chipFactsRules, rules)) { _chipFacts.Clear(); _chipFactsRules = rules; }
        if (!_chipFacts.TryGetValue(raw, out var facts)) _chipFacts[raw] = facts = ChipFacts.Of(raw, ctx.Lookup, rules);
        return facts;
    }

    private string ReasonFor(string raw)
    {
        var reason = _boardIndex is { } index
            ? index.Reasons.GetValueOrDefault(raw)
            : Document.Meta.AutoPlaced.FirstOrDefault(a => a.Tag == raw)?.Reason;
        if (reason is not null) return reason;
        return Document.Meta.IsPinned(raw) ? HandMovedReason : ExistingReason;
    }

    private FixedRowViewModel BuildFixedRow(int slotIndex, FixedSlot slot, WorkbenchContext ctx, ConflictRules rules)
    {
        var old = FixedRows.FirstOrDefault(r => r.SlotIndex == slotIndex);
        var chips = Chips(old?.Chips, slot.Tags, WorkbenchColumn.Fixed, new TagLocation(slotIndex), ctx, rules);
        return old is not null && old.Shows(slot.Label, slot.IsEnabled, chips) ? old : new FixedRowViewModel(this, slotIndex, slot.Label, slot.IsEnabled, chips);
    }

    private SceneBundleViewModel BuildBundle(int slotIndex, int altOrdinal, AlternativeSlot slot, WorkbenchContext ctx, ConflictRules rules, BoardIndex index)
    {
        bool listView = _listViewBySlot.TryGetValue(slotIndex, out var lv) ? lv : slot.Groups.Count > ListViewAbove;
        bool tagsOpen = _tagsOpenBySlot.TryGetValue(slotIndex, out var to) && to;
        var bundle = SceneBundles.FirstOrDefault(b => b.SlotIndex == slotIndex && b.AltOrdinal == altOrdinal && b.IsListView == listView && b.IsTagsOpen == tagsOpen)
                     ?? new SceneBundleViewModel(this, slotIndex, altOrdinal, listView, tagsOpen);
        int total = slot.Groups.Where(g => g.Weight > 0).Sum(g => g.Weight);
        var cards = new List<SceneCardViewModel>(slot.Groups.Count);
        for (int g = 0; g < slot.Groups.Count; g++)
        {
            var group = slot.Groups[g];
            var card = g < bundle.Cards.Count ? bundle.Cards[g] : new SceneCardViewModel(this, bundle, g);
            card.Update(group, Chips(card.Chips, group.Tags, WorkbenchColumn.Scene, new TagLocation(slotIndex, g), ctx, rules), ImageOf(group, index),
                total > 0 && group.Weight > 0 ? 100.0 * group.Weight / total : 0, LabelNoteOf(group, index));
            if (card.FocusKey == TagAutocompleteBox.PendingFocusKey) card.IsTagInputOpen = true;
            cards.Add(card);
        }
        bundle.Update(slot.Label, slot.IsEnabled, cards.Count == bundle.Cards.Count ? bundle.Cards : cards);
        return bundle;
    }

    /// <summary>이 카드의 지금 글로 읽어 둔 자세 · 장소 한 줄. 글이 바뀌었으면(다른 글로 읽었으면) 없다.</summary>
    private static string? LabelNoteOf(AlternativeGroup group, BoardIndex index) =>
        index.Labels.Count > 0 && index.Labels.TryGetValue(PairText.Card(group), out var label) ? CoherenceCheck.LabelNote(label) : null;

    private VariationAxisRowViewModel BuildAxis(int slotIndex, RandomPoolSlot slot, WorkbenchContext ctx, ConflictRules rules, CardTagIndex? cardIndex)
    {
        var old = Axes.FirstOrDefault(a => a.SlotIndex == slotIndex);
        var chips = Chips(old?.Chips, slot.Tags, WorkbenchColumn.Variation, new TagLocation(slotIndex), ctx, rules,
            cardNote: slot.IsEnabled && cardIndex is not null ? t => CardNoteOf(cardIndex, t) : null);
        var pools = new[] { slot.PoolId }.Concat(slot.ExtraPoolIds)
            .Where(id => !string.IsNullOrEmpty(id))
            .Select(id => ctx.PoolsById.TryGetValue(id, out var p)
                ? new PoolChipViewModel(this, slotIndex, id, p.Name, p.Candidates.Count)
                : new PoolChipViewModel(this, slotIndex, id, "(없는 풀)", 0))
            .ToList();
        var group = AxisGroups.MajorityGroup(AxisGroups.CandidatesOf(slot, ctx.PoolsById), ctx.Lookup)
                    ?? (TagGroupKeywords.All.Contains(slot.Label) ? slot.Label : null);
        Document.Meta.LocalCopyOrigins.TryGetValue(slot.Label, out var origin);
        bool expanded = _expandedBySlot.TryGetValue(slotIndex, out var ex) && ex;
        var axis = new VariationAxisRowViewModel(this, slotIndex, slot, group, chips, pools, origin, expanded, CardOverlapSummary(chips));
        return old is not null && old.Shows(axis) ? old : axis;
    }

    /// <summary>축 후보가 켜진 카드에 이미 있거나(줄 안 중복 제거로 그 줄에선 아무것도 더하지 못한다) 카드 태그와 모순이면 그 알림. 문장 후보는 보지 않는다.</summary>
    private static string? CardNoteOf(CardTagIndex cards, string raw)
    {
        if (BundleTags.IsSentence(raw)) return null;
        var o = cards.Overlap(raw);
        return (o.Same, o.Conflicting) switch
        {
            (0, 0) => null,
            (> 0, 0) => $"켜진 카드 {o.Same}장에 이미 있음 — 그 카드가 뽑힌 줄에서는 이 후보가 뽑혀도 더해지는 게 없습니다",
            (0, > 0) => $"켜진 카드 {o.Conflicting}장의 태그와 모순 — 그 카드와 한 줄에 나오면 모순입니다",
            _ => $"켜진 카드 {o.Same}장에 이미 있고, {o.Conflicting}장의 태그와는 모순입니다",
        };
    }

    private const int OverlapListed = 4;

    /// <summary>축 행 아래 한 줄: 카드와 겹치는 후보 이름 몇 개.</summary>
    private static string? CardOverlapSummary(IReadOnlyList<ChipViewModel> chips)
    {
        var hits = chips.Where(c => c.HasCardNote).ToList();
        if (hits.Count == 0) return null;
        return $"장면 카드와 겹치는 후보 {hits.Count}개: " + string.Join(", ", hits.Take(OverlapListed).Select(c => c.Display))
               + (hits.Count > OverlapListed ? $" 외 {hits.Count - OverlapListed}개" : "")
               + " — ⚠ 칩에 올리면 자세히 보입니다. 장면의 [태그 모아 보기]로 카드 쪽을 한 번에 뺄 수 있습니다.";
    }

    /// <summary>태그 모아 보기 목록(<see cref="SceneBundleViewModel.EnsureTags"/>).</summary>
    internal IReadOnlyList<BundleTagViewModel> BuildBundleTags(SceneBundleViewModel bundle, IReadOnlyList<BundleTagViewModel>? old = null)
    {
        if (bundle.SlotIndex >= Document.Recipe.Slots.Count || Document.Recipe.Slots[bundle.SlotIndex] is not AlternativeSlot slot)
            return Array.Empty<BundleTagViewModel>();
        var ctx = Context;
        var rules = _main.Conflicts;
        _bundleTagBySlot.TryGetValue(bundle.SlotIndex, out var selectedKey);
        var oldByKey = (old ?? Array.Empty<BundleTagViewModel>()).ToDictionary(t => t.Key, StringComparer.Ordinal);
        return BundleTags.Of(slot).Select(tag =>
        {
            var facts = FactsOf(tag.Raw, ctx, rules);
            var names = string.Join(", ", tag.GroupIndexes.Take(MaxTagCardNames).Select(g => slot.Groups[g].Label))
                        + (tag.GroupIndexes.Count > MaxTagCardNames ? $" 외 {tag.GroupIndexes.Count - MaxTagCardNames}장" : "");
            int on = tag.GroupIndexes.Count(g => slot.Groups[g].Weight > 0);
            var fresh = new BundleTagViewModel(bundle, tag.Key, facts.Display, facts.Meaning, tag.GroupIndexes, on, names);
            var shown = oldByKey.TryGetValue(tag.Key, out var known) && known.Shows(fresh) ? known : fresh;
            shown.IsSelected = tag.Key == selectedKey;
            return shown;
        }).ToList();
    }

    /// <summary>태그 설명에 적는 카드 이름 수(카드 수백 장에 든 태그면 이름만으로 화면을 덮는다).</summary>
    private const int MaxTagCardNames = 30;

    /// <summary>카드에 연결된 참고 이미지. 연결이 없으면 null.</summary>
    private CardImage? ImageOf(AlternativeGroup group, BoardIndex index) =>
        index.Links.TryGetValue(group, out var link)
            ? new CardImage(index.ImageNames.GetValueOrDefault(link.ImageId) ?? "(분석 기록 없음)", ThumbFileOf(link.ImageId))
            : null;

    private SceneLink? LinkOf(AlternativeGroup group) =>
        Document.Meta.SceneLinks.FirstOrDefault(l => ReferenceEquals(SceneLinks.Resolve(Document.Recipe, l), group));

    /// <summary>카드 이미지 크게 보기. <paramref name="order"/>(화면에 보이는 카드 — 태그로 걸렀으면 걸러진 것) 중 이미지가 있는 카드끼리
    /// ←/→로 넘기고, 그 자리에서 켜고 끌 수 있다.</summary>
    internal void ShowCardImage(int slotIndex, int groupIndex, IReadOnlyList<int> order)
    {
        if (slotIndex >= Document.Recipe.Slots.Count || Document.Recipe.Slots[slotIndex] is not AlternativeSlot slot) return;
        var withImage = order.Where(g => g >= 0 && g < slot.Groups.Count && LinkOf(slot.Groups[g]) is not null).ToList();
        int start = withImage.IndexOf(groupIndex);
        if (start < 0) return;
        int altOrdinal = Document.Recipe.Slots.Take(slotIndex).OfType<AlternativeSlot>().Count();
        ImagePreviewWindow.Browse(OwnerWindow, withImage.Count, start,
            i => CardPreviewOf(slotIndex, withImage[i]),
            (i, on) => SetGroupsOn(slotIndex, altOrdinal, new[] { withImage[i] }, on));
    }

    /// <summary>미리보기 한 장: 원본 파일(분석할 때 기록한 경로)이 남아 있으면 원본, 아니면 썸네일.</summary>
    private CardPreview CardPreviewOf(int slotIndex, int groupIndex)
    {
        var group = ((AlternativeSlot)Document.Recipe.Slots[slotIndex]).Groups[groupIndex];
        var link = LinkOf(group);
        var image = link is null ? null : Document.Meta.Images.FirstOrDefault(i => i.Id == link.ImageId);
        var (path, fromThumb) = link is null ? (null, false) : ImageFileOf(link.ImageId);
        var ctx = Context;
        var tags = string.Join(", ", group.Tags.Where(t => !BundleTags.IsSentence(t)).Select(t => FactsOf(t, ctx, _main.Conflicts).Display));
        var title = image is null ? group.Label : $"{group.Label} — {image.DisplayName}";
        return new CardPreview(title, path, fromThumb, group.Weight > 0, tags.Length > 0 ? tags : "태그 없음");
    }

    /// <summary>크게 볼 파일: 원본(분석할 때 기록한 경로)이 남아 있으면 원본, 아니면 썸네일. 둘 다 없으면 null.</summary>
    private (string? Path, bool FromThumbnail) ImageFileOf(string imageId)
    {
        if (Document.Meta.Images.FirstOrDefault(i => i.Id == imageId)?.SourcePath is { } source && File.Exists(source)) return (source, false);
        return ThumbFileOf(imageId) is { } thumb ? (thumb.Path, true) : (null, false);
    }

    /// <summary>분석 이미지의 썸네일(없거나 못 읽으면 null). 같은 파일은 다시 읽지 않는다.</summary>
    internal ImageSource? ThumbnailOf(string imageId) => ThumbFileOf(imageId) is { } file ? LoadThumb(file) : null;

    /// <summary>썸네일 파일 경로와 수정 시각(없으면 null). 파일 확인은 한 번에(편집마다 카드 수만큼 부른다).</summary>
    private (string Path, DateTime Stamp)? ThumbFileOf(string imageId)
    {
        string path;
        try { path = WorkbenchStore.ThumbPath(AppPaths.WorkbenchDir, Document.Recipe.Id, imageId); }
        catch (ArgumentException) { return null; }
        var file = new FileInfo(path);
        return file.Exists ? (path, file.LastWriteTimeUtc) : null;
    }

    /// <summary>썸네일 파일을 저장된 크기 그대로 읽는다(긴 변 256 — 카드 이미지 칸 높이 220보다 크다). 바뀌지 않은 파일은 다시 읽지 않는다.</summary>
    internal ImageSource? LoadThumb((string Path, DateTime Stamp) file)
    {
        var (path, stamp) = file;
        if (_thumbCache.TryGetValue(path, out var cached) && cached.Stamp == stamp) return cached.Image;
        try
        {
            var image = new BitmapImage();
            image.BeginInit();
            image.UriSource = new Uri(path);
            image.CacheOption = BitmapCacheOption.OnLoad;   // 파일을 붙잡지 않는다(이미지 바꾸기에서 덮어쓴다)
            image.CreateOptions = BitmapCreateOptions.IgnoreImageCache;
            image.EndInit();
            image.Freeze();
            _thumbCache[path] = (stamp, image);
            return image;
        }
        catch (Exception ex) when (ex is IOException or NotSupportedException or UnauthorizedAccessException or InvalidOperationException)
        {
            return null;
        }
    }

    private IReadOnlyList<BoardWarningViewModel> BuildWarnings(WorkbenchContext ctx)
    {
        var list = new List<BoardWarningViewModel>();
        var none = Array.Empty<FixButtonViewModel>();
        var recipe = Document.Recipe;
        if (WorkbenchWarnings.FixedBandTooLarge(recipe))
        {
            int n = recipe.Slots.OfType<FixedSlot>().Where(s => s.IsEnabled).Sum(s => s.Tags.Count);
            list.Add(new($"고정 태그가 {n}개입니다 — {WorkbenchRules.FixedBandWarnAbove}개를 넘으면 장면·행위가 묻힐 수 있습니다.", none));
        }
        if (WorkbenchWarnings.ExpressionOverlap(recipe, ctx))
            list.Add(new("장면 카드에 표정이 있는데 켜진 표정 축도 있습니다 — 한 줄에 표정이 겹쳐 얼굴이 뭉개질 수 있습니다.", none));
        // 다양성 안내(설계 2026-12-08): 레시피 모양만 보고, 고치기 버튼과 함께
        foreach (var hint in VarietyCheck.Hints(recipe)) list.Add(new(hint.Text, FixButtons(hint), hint.SlotIndex));
        // 그대로면 앞의 목록을 돌려준다 — 줄을 새로 만들면 높이를 다시 재느라 보드 전체 배치가 한 번 더 돈다.
        return list.Count == Warnings.Count && list.Zip(Warnings).All(p => p.First.SameAs(p.Second)) ? Warnings : list;
    }

    private TagInspectorViewModel BuildInspector(WorkbenchContext ctx)
    {
        var chip = AllChips().FirstOrDefault(c => c.IsSelected);
        if (chip is null && _selected is { } s)
        {
            // 옮긴 뒤에는 자리가 바뀌었으니 원문으로 다시 찾는다(선택이 칩을 따라가게).
            chip = AllChips().FirstOrDefault(c => c.Raw == s.Raw);
            if (chip is not null)
            {
                chip.IsSelected = true;
                _selected = (chip.Column, chip.Location, chip.Raw);
                (TargetOf(chip) as SceneCardViewModel)?.RefreshShownChips();   // 카드는 이미 맞춘 뒤라, 접힌 뒤쪽 칩을 골랐으면 펼쳐 보이게
            }
        }
        if (chip is null && Inspector is { Chip: null }) return Inspector;
        if (chip is null) return new TagInspectorViewModel(this, null, Array.Empty<TagSuggestionViewModel>(),
            Array.Empty<MoveTargetOption>(), Array.Empty<MoveTargetOption>(), Array.Empty<MoveTargetOption>());

        var suggestions = new List<TagSuggestionViewModel>();
        if (chip.Group is { } group && TargetOf(chip) is { } target && target.Column != WorkbenchColumn.Excluded)
        {
            var raws = AllRecipeRaws(ctx).ToList();
            var present = CandidateKeys.Collect(raws);
            var fixedTags = Document.Recipe.Slots.OfType<FixedSlot>().Where(f => f.IsEnabled).SelectMany(f => f.Tags).ToList();
            foreach (var tag in Recommender.SuggestTags(group, present, fixedTags, AllowNsfw(raws, ctx)))
                suggestions.Add(new TagSuggestionViewModel(this, target, tag));
        }
        return new TagInspectorViewModel(this, chip, suggestions,
            FixedRows.Where(r => !IsSameTarget(r, chip)).Select(r => new MoveTargetOption(r.TargetName, r)).ToList(),
            SceneBundles.SelectMany(b => b.Cards).Where(c => !IsSameTarget(c, chip)).Select(c => new MoveTargetOption(c.TargetName, c)).ToList(),
            Axes.Where(a => !IsSameTarget(a, chip)).Select(a => new MoveTargetOption(a.TargetName, a)).ToList());
    }

    private static bool IsSameTarget(ITagTarget target, ChipViewModel chip) => target.Column == chip.Column && target.Location == chip.Location;

    private IEnumerable<ChipViewModel> AllChips() =>
        FixedRows.SelectMany(r => r.Chips)
            .Concat(SceneBundles.SelectMany(b => b.Cards).SelectMany(c => c.Chips))
            .Concat(Axes.SelectMany(a => a.Chips))
            .Concat(Excluded.Groups.SelectMany(g => g.Chips));

    /// <summary>칩이 들어 있는 칸.</summary>
    internal ITagTarget? TargetOf(ChipViewModel chip) => chip.Column switch
    {
        WorkbenchColumn.Fixed => FixedRows.FirstOrDefault(r => r.Location == chip.Location),
        WorkbenchColumn.Scene => SceneBundles.SelectMany(b => b.Cards).FirstOrDefault(c => c.Location == chip.Location),
        WorkbenchColumn.Variation => Axes.FirstOrDefault(a => a.Location == chip.Location),
        _ => Excluded,
    };

    /// <summary>레시피가 쓰는 모든 후보 문자열(공용 풀 후보 포함).</summary>
    internal IEnumerable<string> AllRecipeRaws(WorkbenchContext ctx)
    {
        foreach (var slot in Document.Recipe.Slots)
        {
            switch (slot)
            {
                case FixedSlot f: foreach (var t in f.Tags) yield return t; break;
                case AlternativeSlot a: foreach (var t in a.Groups.SelectMany(g => g.Tags)) yield return t; break;
                case RandomPoolSlot r: foreach (var t in AxisGroups.CandidatesOf(r, ctx.PoolsById)) yield return t; break;
            }
        }
    }

    /// <summary>성인 태그가 레시피나 분석 결과에 하나라도 있으면 성인 추천도 보인다.</summary>
    internal bool AllowNsfw(IEnumerable<string> recipeRaws, WorkbenchContext ctx)
    {
        return LocalRecommender.HasNsfw(recipeRaws.Concat(ImageTags.Tags), ctx.Lookup);
    }

    // ───────────── 편집 ─────────────

    internal void SelectChip(ChipViewModel chip)
    {
        foreach (var c in AllChips()) c.IsSelected = ReferenceEquals(c, chip);
        _selected = (chip.Column, chip.Location, chip.Raw);
        Inspector = BuildInspector(Context);
        OnPropertyChanged(nameof(Inspector));
    }

    /// <summary>입력칸에서 넣은 태그들. 사용자가 넣은 태그는 다시 나누기에서 건드리지 않게 고정 표시(Pin)한다.</summary>
    internal void AddTags(ITagTarget target, IReadOnlyList<string> raws)
    {
        var recipe = Document.Recipe;
        var meta = Document.Meta;
        int added = 0;
        if (target.Column == WorkbenchColumn.Excluded)
        {
            foreach (var raw in raws.Where(r => !meta.Excluded.Any(e => e.Tag == r)))
            {
                meta.Excluded.Add(new ExcludedTag(raw, HandExcludedReason, 1));
                meta.Pin(raw);
                added++;
            }
        }
        else
        {
            var at = EnsureLocation(target);
            foreach (var raw in raws)
            {
                if (!RecipeEdits.AddTag(recipe, at, raw)) continue;
                meta.Pin(raw);
                added++;
            }
        }
        if (added == 0) { StatusText = "이미 있는 태그라 넣지 않았습니다."; return; }
        StatusText = $"'{target.TargetName}'에 {added}개 넣었습니다.";
        Commit("태그 넣기");
    }

    /// <summary>슬롯이 아직 없는 고정 줄이면 맨 앞에 만든다.</summary>
    private TagLocation EnsureLocation(ITagTarget target)
    {
        var at = target.Location!.Value;
        if (target.Column != WorkbenchColumn.Fixed || at.SlotIndex >= 0) return at;
        Document.Recipe.Slots.Insert(0, new FixedSlot { Label = "고정" });
        ShiftViewState(0, +1);
        return new TagLocation(0);
    }

    internal void RemoveChip(ChipViewModel chip)
    {
        var meta = Document.Meta;
        if (chip.Column == WorkbenchColumn.Excluded)
        {
            meta.Excluded.RemoveAll(e => e.Tag == chip.Raw);
        }
        else
        {
            if (!RecipeEdits.RemoveTag(Document.Recipe, chip.Location!.Value, chip.Raw)) return;
            // 분석이 넣은 태그를 지웠으면 다시 나누기 때 되살아나지 않게 고정 표시한다.
            if (meta.AutoPlaced.RemoveAll(a => a.Tag == chip.Raw) > 0) meta.Pin(chip.Raw);
        }
        if (_selected is { } s && s.Raw == chip.Raw) _selected = null;
        Commit("태그 지우기");
    }

    /// <summary>칩 옮기기(끌어 놓기·오른쪽 패널 버튼). 제외로 가면 레시피에서 빼서 기록만 남기고, 제외에서 오면 되살린다.</summary>
    internal void MoveChip(ChipViewModel chip, ITagTarget target)
    {
        if (target.Column == chip.Column && target.Location == chip.Location) return;
        var recipe = Document.Recipe;
        var meta = Document.Meta;

        if (chip.Column == WorkbenchColumn.Excluded)
        {
            if (target.Column == WorkbenchColumn.Excluded) return;
            meta.Excluded.RemoveAll(e => e.Tag == chip.Raw);
            RecipeEdits.AddTag(recipe, EnsureLocation(target), chip.Raw);
        }
        else if (target.Column == WorkbenchColumn.Excluded)
        {
            if (!RecipeEdits.RemoveTag(recipe, chip.Location!.Value, chip.Raw)) return;
            if (!meta.Excluded.Any(e => e.Tag == chip.Raw)) meta.Excluded.Add(new ExcludedTag(chip.Raw, HandExcludedReason, 1));
        }
        else
        {
            var to = EnsureLocation(target);
            var source = chip.Location!.Value;
            if (target.Location is { SlotIndex: < 0 }) source = source with { SlotIndex = source.SlotIndex + 1 };   // 새 고정 슬롯이 앞에 생김
            if (!RecipeEdits.MoveTag(recipe, source, to, chip.Raw)) return;
        }
        meta.Pin(chip.Raw);
        meta.AutoPlaced.RemoveAll(a => a.Tag == chip.Raw);
        _selected = (target.Column, target.Location, chip.Raw);
        StatusText = $"'{chip.Display}' → {target.TargetName}";
        Commit("태그 옮기기");
    }

    /// <summary>후보 문자열을 그대로 고친다 — 어떤 레시피든 손실 없이 다루는 마지막 수단.</summary>
    internal void EditChipRaw(ChipViewModel chip)
    {
        var edited = Views.NamePromptWindow.Ask("원문 고치기",
            "후보 문자열을 그대로 고칩니다(가중치 괄호 · N:: 자주도 · implies: 포함). 비우면 취소입니다.", chip.Raw, OwnerWindow);
        if (edited is null || edited == chip.Raw) return;
        if (chip.Column == WorkbenchColumn.Excluded)
        {
            int i = Document.Meta.Excluded.FindIndex(e => e.Tag == chip.Raw);
            if (i < 0) return;
            Document.Meta.Excluded[i] = Document.Meta.Excluded[i] with { Tag = edited };
        }
        else
        {
            if (RecipeEdits.TagsAt(Document.Recipe, chip.Location!.Value) is not { } tags) return;
            int i = tags.IndexOf(chip.Raw);
            if (i < 0) return;
            tags[i] = edited;
        }
        Document.Meta.Pin(edited);
        Document.Meta.AutoPlaced.RemoveAll(a => a.Tag == chip.Raw);
        _selected = (chip.Column, chip.Location, edited);
        Commit("원문 고치기");
    }

    /// <summary>문장 칩의 세기를 0.1 올리거나 내린다(원문 고치기와 같은 길 — 되돌리기 하나).</summary>
    internal void StepChipStrength(ChipViewModel chip, int direction)
    {
        if (!chip.CanAdjustStrength || SentenceStrength.Step(chip.Raw, direction) is not { } edited || edited == chip.Raw) return;
        if (RecipeEdits.TagsAt(Document.Recipe, chip.Location!.Value) is not { } tags) return;
        int i = tags.IndexOf(chip.Raw);
        if (i < 0 || tags.Contains(edited)) return;
        tags[i] = edited;
        Document.Meta.Pin(edited);
        Document.Meta.AutoPlaced.RemoveAll(a => a.Tag == chip.Raw);
        _selected = (chip.Column, chip.Location, edited);
        Commit("문장 세기");
        StatusText = $"문장 세기 {chip.StrengthText} → {SentenceStrength.Format(SentenceStrength.Of(edited) ?? 1)}";
    }

    internal void RenameSlot(int slotIndex, string label)
    {
        label = (label ?? "").Trim();
        var slot = Document.Recipe.Slots[slotIndex];
        if (label.Length == 0 || label == slot.Label) return;
        // 전용 사본 기록은 슬롯 라벨로 찾으므로 같이 옮긴다.
        if (Document.Meta.LocalCopyOrigins.Remove(slot.Label, out var origin)) Document.Meta.LocalCopyOrigins[label] = origin;
        slot.Label = label;
        Commit("이름 바꾸기");
    }

    internal void SetSlotEnabled(int slotIndex, bool enabled)
    {
        var slot = Document.Recipe.Slots[slotIndex];
        if (slot.IsEnabled == enabled) return;
        slot.IsEnabled = enabled;
        Commit(enabled ? "슬롯 켜기" : "슬롯 끄기");
    }

    internal void DeleteSlot(int slotIndex)
    {
        var recipe = Document.Recipe;
        if (slotIndex < 0 || slotIndex >= recipe.Slots.Count) return;
        var slot = recipe.Slots[slotIndex];
        var images = slot is AlternativeSlot bundle ? PicturesOf(bundle.Groups) : new HashSet<string>();
        if (slot is AlternativeSlot)
            SceneLinks.OnBundleRemoved(Document.Meta, recipe.Slots.Take(slotIndex).OfType<AlternativeSlot>().Count());
        Document.Meta.LocalCopyOrigins.Remove(slot.Label);
        recipe.Slots.RemoveAt(slotIndex);
        ShiftViewState(slotIndex, -1);
        StatusText = $"'{slot.Label}'을(를)" + ForgetPictures(images);
        Commit("슬롯 지우기");
    }

    /// <summary>슬롯을 넣거나 지워 인덱스가 밀리면 화면 상태(목록 보기·펼침)도 같이 민다.</summary>
    private void ShiftViewState(int fromIndex, int delta)
    {
        _boardMoved = true;
        _expandedRows.Clear();
        _bundleTagBySlot.Clear();
        _scrollBySlot.Clear();
        _shownChipsBySlot.Clear();
        foreach (var map in new[] { _listViewBySlot, _expandedBySlot, _tagsOpenBySlot, _strengthOpenBySlot })
        {
            var moved = map.Where(kv => kv.Key >= fromIndex).ToList();
            foreach (var kv in moved) map.Remove(kv.Key);
            foreach (var kv in moved) if (kv.Key + delta >= 0 && !(delta < 0 && kv.Key == fromIndex)) map[kv.Key + delta] = kv.Value;
        }
    }

    internal void RenameGroup(int slotIndex, int altOrdinal, int groupIndex, string label)
    {
        label = (label ?? "").Trim();
        var group = ((AlternativeSlot)Document.Recipe.Slots[slotIndex]).Groups[groupIndex];
        if (label.Length == 0 || label == group.Label) return;
        group.Label = label;
        SceneLinks.OnGroupRenamed(Document.Meta, altOrdinal, groupIndex, label);
        Commit("장면 이름 바꾸기");
    }

    /// <summary>카드들을 한 번에 켜거나 끈다(되돌리기 한 번). 이미 그런 카드는 건너뛴다.</summary>
    internal void SetGroupsOn(int slotIndex, int altOrdinal, IReadOnlyList<int> groupIndexes, bool on)
    {
        var groups = ((AlternativeSlot)Document.Recipe.Slots[slotIndex]).Groups;
        var targets = groupIndexes.Where(g => (groups[g].Weight > 0) != on).ToList();
        if (targets.Count == 0)
        {
            if (groupIndexes.Count > 1) StatusText = $"고른 카드 {groupIndexes.Count}장은 이미 모두 {(on ? "켜져" : "꺼져")} 있습니다.";
            return;
        }
        foreach (int g in targets)
        {
            var key = SceneGroups.Key(altOrdinal, g);
            if (on) SceneGroups.Enable(groups[g], key, Document.Meta);
            else SceneGroups.Disable(groups[g], key, Document.Meta);
        }
        if (groupIndexes.Count > 1) StatusText = $"카드 {targets.Count}장을 {(on ? "켰습니다" : "껐습니다")}(Ctrl+Z로 되돌릴 수 있습니다).";
        Commit(on ? "장면 켜기" : "장면 끄기");
    }

    /// <summary>고른 카드의 비중을 한 번에(설계 2026-12-26 J — 되돌리기 한 번, 1~<see cref="MaxSceneWeight"/>). 꺼진 카드는 꺼진 채로 두고 켤 때의 비중만 바꾼다
    /// (끄기는 사람이 고른 것이라). 이미 그 비중인 카드는 건너뛴다.</summary>
    internal void SetGroupsWeight(int slotIndex, int altOrdinal, IReadOnlyList<int> groupIndexes, int weight)
    {
        weight = Math.Clamp(weight, 1, MaxSceneWeight);
        var groups = ((AlternativeSlot)Document.Recipe.Slots[slotIndex]).Groups;
        var offWeights = Document.Meta.DisabledGroupWeights;
        int on = 0, off = 0;
        foreach (int g in groupIndexes)
        {
            if (groups[g].Weight > 0)
            {
                if (groups[g].Weight == weight) continue;
                groups[g].Weight = weight;
                on++;
            }
            else
            {
                var key = SceneGroups.Key(altOrdinal, g);
                if (offWeights.TryGetValue(key, out int kept) && kept == weight) continue;
                offWeights[key] = weight;
                off++;
            }
        }
        if (on + off == 0)
        {
            StatusText = $"고른 카드 {groupIndexes.Count}장은 이미 모두 비중 {weight}입니다.";
            return;
        }
        StatusText = $"카드 {on + off}장의 비중을 {weight}(으)로 했습니다" + (off > 0 ? $"(꺼진 {off}장은 꺼진 채로 — 켜면 {weight})" : "") + " — Ctrl+Z로 한 번에 되돌립니다.";
        Commit("장면 비중");
    }

    internal void SetGroupWeight(int slotIndex, int groupIndex, int weight)
    {
        var group = ((AlternativeSlot)Document.Recipe.Slots[slotIndex]).Groups[groupIndex];
        weight = Math.Clamp(weight, 0, MaxSceneWeight);
        if (weight == group.Weight) return;
        group.Weight = weight;
        Commit("장면 비중");
    }

    internal void DuplicateCard(int slotIndex, int groupIndex)
    {
        var slot = (AlternativeSlot)Document.Recipe.Slots[slotIndex];
        var source = slot.Groups[groupIndex];
        var copy = new AlternativeGroup { Label = UniqueGroupLabel(slot, source.Label + " 사본"), Weight = Math.Max(1, source.Weight) };
        foreach (var t in source.Tags) copy.Tags.Add(t);
        slot.Groups.Add(copy);   // 끝에 붙인다 — 중간에 넣으면 뒤 카드의 이미지 연결 인덱스가 밀린다
        Commit("장면 복제");
    }

    /// <summary>카드들을 한 번에 지운다(되돌리기 한 번). 뒤 번호부터 지워야 앞 번호가 밀리지 않는다.
    /// 그 카드에만 이어진 그림도 빼고 남은 그림으로 고정 태그를 다시 나눈다(설계 2026-12-29 AF — 그림으로 만든 장면은 그림째 뺀다).</summary>
    internal void DeleteCards(int slotIndex, int altOrdinal, IReadOnlyList<int> groupIndexes)
    {
        if (groupIndexes.Count == 0) return;
        var slot = (AlternativeSlot)Document.Recipe.Slots[slotIndex];
        var what = groupIndexes.Count == 1 ? $"장면 '{slot.Groups[groupIndexes[0]].Label}'을(를)" : $"장면 {groupIndexes.Count}장을";
        var images = PicturesOf(groupIndexes.Select(g => slot.Groups[g]).ToList());
        foreach (int g in groupIndexes.OrderDescending())
        {
            slot.Groups.RemoveAt(g);
            SceneLinks.OnGroupRemoved(Document.Meta, altOrdinal, g);
        }
        _expandedRows.Clear();
        StatusText = what + ForgetPictures(images);
        Commit("장면 지우기");
    }

    /// <summary>지울 카드에만 이어진 그림(분석하는 동안에는 빼지 않는다 — 들어오는 결과가 같은 문서를 다시 나눈다).</summary>
    private IReadOnlySet<string> PicturesOf(IReadOnlyCollection<AlternativeGroup> cards) =>
        WorkbenchAssembler.ImagesOnlyOn(Document.Recipe, Document.Meta, cards);

    internal const string KeptWhileAnalyzing = " 분석 중이라 그림은 연결 없는 이미지로 남겼습니다(분석이 끝난 뒤 [연결 없는 이미지]에서 뺄 수 있습니다).";

    /// <summary>카드를 지운 뒤: 그 카드에만 이어졌던 그림을 빼고 다시 나눈다. 상태 줄의 뒷말(" 지웠습니다 …")을 돌려준다.</summary>
    private string ForgetPictures(IReadOnlySet<string> images)
    {
        if (images.Count == 0) return " 지웠습니다(Ctrl+Z로 되돌릴 수 있습니다).";
        if (IsAnalyzing) return " 지웠습니다(Ctrl+Z로 되돌릴 수 있습니다)." + KeptWhileAnalyzing;
        WorkbenchAssembler.ForgetImages(Document.Recipe, Document.Meta, images, Context);
        return $" 이어진 그림 {images.Count}장과 함께 지웠습니다 — 남은 그림으로 고정 태그를 다시 나눴습니다(Ctrl+Z로 한 번에 되돌리기).";
    }

    /// <summary>[+ 빈 장면]: 고른 묶음(없으면 첫 묶음, 그것도 없으면 새 묶음)에 빈 카드를 더한다.</summary>
    internal void AddEmptyScene(int slotIndex)
    {
        var recipe = Document.Recipe;
        if (slotIndex < 0 || slotIndex >= recipe.Slots.Count || recipe.Slots[slotIndex] is not AlternativeSlot)
            slotIndex = recipe.Slots.FindIndex(s => s is AlternativeSlot);
        if (slotIndex < 0) slotIndex = InsertSceneBundle();
        var slot = (AlternativeSlot)recipe.Slots[slotIndex];
        slot.Groups.Add(new AlternativeGroup { Label = UniqueGroupLabel(slot, $"{SceneLabelBase} {slot.Groups.Count + 1}"), Weight = 1 });
        Commit("빈 장면 더하기");
    }

    [CommunityToolkit.Mvvm.Input.RelayCommand]
    private void AddEmptySceneToFirst() => AddEmptyScene(-1);

    [CommunityToolkit.Mvvm.Input.RelayCommand]
    private void AddSceneBundle()
    {
        InsertSceneBundle();
        Commit("장면 묶음 더하기");
    }

    /// <summary>새 대안 슬롯을 마지막 묶음 뒤(없으면 마지막 고정 뒤)에 넣는다. 다른 묶음 순번이 밀리지 않는 자리다.</summary>
    private int InsertSceneBundle()
    {
        var recipe = Document.Recipe;
        int lastAlt = recipe.Slots.FindLastIndex(s => s is AlternativeSlot);
        int at = lastAlt >= 0 ? lastAlt + 1 : recipe.Slots.FindLastIndex(s => s is FixedSlot) + 1;
        recipe.Slots.Insert(at, new AlternativeSlot { Label = UniqueSlotLabel(SceneLabelBase) });
        ShiftViewState(at, +1);
        return at;
    }

    [CommunityToolkit.Mvvm.Input.RelayCommand]
    private void AddAxis(string? group)
    {
        if (string.IsNullOrWhiteSpace(group)) return;
        var recipe = Document.Recipe;
        // 분석이 만든 축과 같은 모양으로 접힌 채 시작한다(표는 [표 펼치기]로).
        recipe.Slots.Add(new RandomPoolSlot { Label = UniqueSlotLabel(group), MinCount = 1, MaxCount = 1, ChancePercent = 100 });
        Commit("축 더하기");
    }

    /// <summary>[+ 축 추가 ▾ › 풀로 만들기…]: 고른 풀 하나가 붙은 축(이름 = 풀 이름, 1개, 100%, 접힌 채). 고르기를 그만두면 아무것도 안 생긴다.</summary>
    [CommunityToolkit.Mvvm.Input.RelayCommand]
    private void AddAxisFromPool()
    {
        if (PickPool("풀로 축 만들기", "만들기") is not { } pool) return;
        var name = string.IsNullOrWhiteSpace(pool.Name) ? "풀" : pool.Name.Trim();
        Document.Recipe.Slots.Add(new RandomPoolSlot { Label = UniqueSlotLabel(name), PoolId = pool.Id, MinCount = 1, MaxCount = 1, ChancePercent = 100 });
        Commit("풀로 축 더하기");
    }

    // ───────────── 태그 모아 보기 ─────────────

    /// <summary>묶음의 모든 카드에서 그 태그를 뺀다. 분석이 넣은 것이었으면 다시 나누기 때 되살아나지 않게 고정 표시한다(칩 지우기와 같은 규칙).</summary>
    internal void RemoveBundleTag(int slotIndex, string key)
    {
        if (slotIndex >= Document.Recipe.Slots.Count || Document.Recipe.Slots[slotIndex] is not AlternativeSlot slot) return;
        var raws = VariantsIn(slot, key);
        int cards = BundleTags.RemoveFromAll(slot, key);
        if (cards == 0) return;
        var meta = Document.Meta;
        foreach (var raw in raws)
            if (meta.AutoPlaced.RemoveAll(a => a.Tag == raw) > 0) meta.Pin(raw);
        if (_selected is { } s && raws.Contains(s.Raw)) _selected = null;
        _bundleTagBySlot.Remove(slotIndex);
        StatusText = $"'{DisplayOf(raws[0])}'을(를) 카드 {cards}장에서 뺐습니다(Ctrl+Z로 되돌릴 수 있습니다).";
        Commit("태그 모아 빼기");
    }

    /// <summary>묶음의 모든 카드에서 그 태그를 빼고 고정 줄이나 변주 축에 하나로 넣는다(칩 옮기기와 같은 고정 표시).
    /// 받는 자리에 이미 있으면 카드에서만 뺀다. <see cref="NewAxisTarget"/>이면 그 태그의 분류 이름으로 축을 만든다.</summary>
    internal void MoveBundleTag(int slotIndex, string key, ITagTarget target)
    {
        var recipe = Document.Recipe;
        if (slotIndex >= recipe.Slots.Count || recipe.Slots[slotIndex] is not AlternativeSlot slot) return;
        if (BundleTags.Of(slot).FirstOrDefault(t => t.Key == key) is not { } tag) return;
        var raws = VariantsIn(slot, key);

        TagLocation to;
        string targetName;
        if (target is NewAxisTarget)
        {
            var group = AxisGroups.GroupOf(tag.Raw, Context.Lookup) ?? "변주";
            recipe.Slots.Add(new RandomPoolSlot { Label = UniqueSlotLabel(group), MinCount = 1, MaxCount = 1, ChancePercent = 100 });
            to = new TagLocation(recipe.Slots.Count - 1);
            targetName = $"새 축 '{recipe.Slots[^1].Label}'";
        }
        else
        {
            to = EnsureLocation(target);   // 고정 슬롯이 없으면 맨 앞에 만든다 — slot은 참조로 들고 있어 밀려도 괜찮다
            targetName = target.TargetName;
        }
        bool added = RecipeEdits.AddTag(recipe, to, tag.Raw);
        int cards = BundleTags.RemoveFromAll(slot, key);

        var meta = Document.Meta;
        meta.Pin(tag.Raw);
        foreach (var raw in raws) meta.AutoPlaced.RemoveAll(a => a.Tag == raw);
        _bundleTagBySlot.Remove(recipe.Slots.IndexOf(slot));
        _selected = null;
        StatusText = added
            ? $"'{DisplayOf(tag.Raw)}'을(를) 카드 {cards}장에서 빼서 {targetName}에 넣었습니다(Ctrl+Z로 되돌릴 수 있습니다)."
            : $"{targetName}에 이미 있어서 카드 {cards}장에서만 뺐습니다(Ctrl+Z로 되돌릴 수 있습니다).";
        Commit("태그 모아 옮기기");
    }

    /// <summary>묶음 카드들에 든 그 키의 원문 모양들(가중치 다른 것까지).</summary>
    private static List<string> VariantsIn(AlternativeSlot slot, string key) =>
        slot.Groups.SelectMany(g => g.Tags).Where(r => !BundleTags.IsSentence(r) && BundleTags.KeyOf(r) == key).Distinct().ToList();

    private string DisplayOf(string raw) => FactsOf(raw, Context, _main.Conflicts).Display;

    internal void AttachPool(int slotIndex)
    {
        if (Document.Recipe.Slots[slotIndex] is not RandomPoolSlot slot) return;
        if (PickPool($"'{slot.Label}' 축에 풀 붙이기", "붙이기") is { } pool) AttachPoolById(slotIndex, pool.Id);
    }

    /// <summary>축 줄 [⋯ › 풀로 저장…]: 이 축의 자기 후보를 새 공용 풀로 저장한다(축은 그대로, 되돌리기 대상 아님 — 풀 라이브러리에서 지운다).
    /// 이름은 물어보고(기본 = 축 이름), 이미 있는 이름이면 번호를 붙인다.</summary>
    internal void SaveAxisAsPool(int slotIndex)
    {
        if (slotIndex >= Document.Recipe.Slots.Count || Document.Recipe.Slots[slotIndex] is not RandomPoolSlot slot) return;
        if (slot.Tags.Count == 0)
        {
            StatusText = $"'{slot.Label}' 축에는 저장할 자기 후보가 없습니다(붙은 풀은 이미 공용 풀입니다).";
            return;
        }
        var name = DanbooruTagGen.App.Views.NamePromptWindow.Ask("풀로 저장", "새 공용 풀 이름", slot.Label, OwnerWindow);
        if (name is null || AxisToPool.Make(slot, name, _main.Pools) is not { } pool) return;
        _main.Pools.Add(pool);
        _main.PoolLibrary.AddExistingPool(pool);   // 라이브러리 창 목록(검색 필터 포함)과 맞춘다
        _main.SavePools();
        _main.RecipeBuilder?.RefreshPools();
        _recommender = null;                       // 추천이 새 풀도 보게
        StatusText = $"공용 풀 '{pool.Name}'(후보 {pool.Candidates.Count}개)로 저장했습니다 — 다른 컨셉에서 [+ 축 추가 ▾ › 풀로 만들기…]로 씁니다.";
    }

    internal void DetachPool(int slotIndex, string poolId)
    {
        if (Document.Recipe.Slots[slotIndex] is not RandomPoolSlot slot) return;
        if (slot.PoolId == poolId)
        {
            // 첫 추가 풀을 주 풀 자리로 올린다(주 풀이 비면 추가 풀만 남는 모양이 되지 않게).
            slot.PoolId = slot.ExtraPoolIds.FirstOrDefault() ?? "";
            if (slot.ExtraPoolIds.Count > 0) slot.ExtraPoolIds.RemoveAt(0);
        }
        else if (!slot.ExtraPoolIds.Remove(poolId)) return;
        Commit("풀 떼기");
    }

    private string UniqueSlotLabel(string baseLabel)
    {
        var slots = Document.Recipe.Slots;
        if (!slots.Any(s => s.Label == baseLabel)) return baseLabel;
        for (int n = 2; ; n++)
            if (!slots.Any(s => s.Label == $"{baseLabel} {n}")) return $"{baseLabel} {n}";
    }

    private static string UniqueGroupLabel(AlternativeSlot slot, string baseLabel)
    {
        if (!slot.Groups.Any(g => g.Label == baseLabel)) return baseLabel;
        for (int n = 2; ; n++)
            if (!slot.Groups.Any(g => g.Label == $"{baseLabel} {n}")) return $"{baseLabel} {n}";
    }
}
