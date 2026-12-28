using DanbooruTagGen.Core.Generation;
using DanbooruTagGen.Core.Models;

namespace DanbooruTagGen.Core.Workbench;

/// <summary>판단 결과를 레시피 슬롯에 넣는다. 레시피를 직접 고친다(중간 모델이 없어야 기존 레시피를 열고 닫아도 손실이 없다).
/// 넣은 태그는 meta.AutoPlaced에 남겨, 기준을 바꿔 다시 나눌 때 그것만 걷어 낸다.</summary>
public static class WorkbenchAssembler
{
    private const string FixedLabel = "고정";
    private const string SceneLabel = "장면";
    private const string AppendReasonHead = "이미지 추가";
    private const string CharacterReason = "작품·캐릭터 이름 → 제외";
    private const string NoGroupText = "기타";
    private const string SafetyReason = "그림 등급 → 안전 태그";

    /// <summary>분석으로 태어난 컨셉에 판단 결과를 넣는다.</summary>
    public static void ApplyNew(Recipe recipe, WorkbenchMeta meta, IReadOnlyList<TagPlacement> placements, WorkbenchContext ctx, bool newCards = true)
    {
        var record = new AutoRecorder(meta);
        var fixedTags = placements.Where(p => p.Column == WorkbenchColumn.Fixed && !meta.IsPinned(p.Tag)).ToList();
        if (fixedTags.Count > 0)
        {
            var target = recipe.Slots.OfType<FixedSlot>().FirstOrDefault();
            if (target is null) recipe.Slots.Insert(0, target = new FixedSlot { Label = FixedLabel });
            foreach (var p in fixedTags)
                if (AddIfAbsent(target.Tags, p.Tag)) record.Add(p.Tag, WorkbenchColumn.Fixed, p.Reason);
        }

        var sceneTags = placements.Where(p => p.Column == WorkbenchColumn.Scene && !meta.IsPinned(p.Tag)).ToList();
        Dictionary<string, AlternativeGroup>? cards = null;
        if (sceneTags.Count > 0)
        {
            int altOrdinal = 0;
            if (newCards && !recipe.Slots.OfType<AlternativeSlot>().Any())
                recipe.Slots.Insert(AfterLast<FixedSlot>(recipe), new AlternativeSlot { Label = SceneLabel });
            cards = CardsFor(recipe, meta, meta.Images, altOrdinal, newCards);
            // 카드마다 든 태그의 열쇠를 한 번만 모은다(설계 2026-12-29 AF): 넣을 때마다 그 카드의 태그를 모두 다시 쪼개 견주면 그림 300장에서
            // 넣기 2만 번 × 카드의 태그 수만큼 돌아 다시 나누기 한 번에 화면이 0.15초 멎었다. 견주는 기준은 AddIfAbsent와 같다.
            var cardKeys = new Dictionary<AlternativeGroup, HashSet<string>>(ReferenceEqualityComparer.Instance);
            foreach (var p in sceneTags)
            {
                var wanted = CandidateKeys.Of(p.Tag).ToList();
                foreach (var imageId in p.ImageIds)
                {
                    if (!cards.TryGetValue(imageId, out var card)) continue;
                    if (!cardKeys.TryGetValue(card, out var keys)) cardKeys[card] = keys = CandidateKeys.Collect(card.Tags);
                    if (wanted.Count > 0 && wanted.Any(keys.Contains)) continue;
                    card.Tags.Add(p.Tag);
                    keys.UnionWith(wanted);
                    record.Add(p.Tag, WorkbenchColumn.Scene, p.Reason);
                }
            }
        }
        // 장면 태그가 없으면 등급만 넣으려고 카드를 만들지 않는다 — 이미 이어진 카드에만 넣고, 그것도 없으면 고정에.
        AddSafety(recipe, meta, record, meta.Images, () => cards ?? CardsFor(recipe, meta, meta.Images, 0, newCards: false), fixedWhenNoCards: true);

        AddVariation(recipe, meta, record, placements.Where(p => p.Column == WorkbenchColumn.Variation).Select(p => (p.Tag, p.Group!, p.Reason)), ctx);

        var excluded = meta.Excluded.Where(e => meta.IsPinned(e.Tag)).ToList();
        excluded.AddRange(placements.Where(p => p.Column == WorkbenchColumn.Excluded && !meta.IsPinned(p.Tag))
            .Select(p => new ExcludedTag(p.Tag, p.Reason, p.Count)));
        meta.Excluded = excluded;
    }

    /// <summary>분석이 끝난 이미지를 넣는다: 분석으로 태어난 컨셉이면 모든 이미지로 다시 나누고, 연 레시피면 새 이미지만 카드로 더한다.</summary>
    public static void AddAnalyzed(Recipe recipe, WorkbenchMeta meta, IReadOnlyList<AnalyzedImage> images, int altOrdinal, WorkbenchContext ctx)
    {
        meta.Images.AddRange(images);
        if (meta.AnalysisBorn) Resplit(recipe, meta, meta.Settings, ctx);
        else AppendImages(recipe, meta, images, altOrdinal, ctx);
    }

    /// <summary>기존 레시피에 이미지를 더한다. 이미지마다 장면 카드 하나. 이미 있는 고정·축 구성은 다시 나누지 않고,
    /// 고정 슬롯 어디에도 없는 태그만 카드에 넣는다(설계 판단 규칙 8). <paramref name="altOrdinal"/>가 없는 묶음이면 새 묶음을 만든다.</summary>
    public static void AppendImages(Recipe recipe, WorkbenchMeta meta, IReadOnlyList<AnalyzedImage> images, int altOrdinal, WorkbenchContext ctx, bool newCards = true)
    {
        var record = new AutoRecorder(meta);
        float threshold = meta.Settings.Threshold;
        var parts = ConceptParts.For(recipe, meta, ctx);
        var analyzed = images.SelectMany(img => img.General.Where(kv => kv.Value > threshold).Select(kv => (Image: img, kv.Key))).ToList();
        var fixedRaws = recipe.Slots.OfType<FixedSlot>().SelectMany(s => s.Tags).ToList();

        var sceneWork = new List<(AnalyzedImage Image, string Tag, string Reason)>();
        var variation = new List<(string Tag, string Group, string Reason)>();
        var excludedCounts = new Dictionary<string, (string Reason, int Count)>(StringComparer.Ordinal);
        // 가슴 컨셉인지는 이 레시피에 분석해 둔 이미지 전체로 판단한다.
        var breast = new BreastRule(meta.Images.Concat(images.Except(meta.Images)).ToList(), meta.Settings);
        var bestSizes = images.Select(i => breast.BestSizeOf(i.Id)).OfType<string>().ToHashSet(StringComparer.Ordinal);

        foreach (var (img, tag) in analyzed)
        {
            if (meta.IsPinned(tag)) continue;
            var key = TagKey.KeyOf(tag);
            if (BreastRule.Covers(key))
            {
                if (!breast.IsConcept) { Count(excludedCounts, tag, breast.NotConceptReason); continue; }
                if (BreastRule.IsSize(key) && breast.BestSizeOf(img.Id) != tag)
                {
                    // 다른 이미지에서는 가장 확실한 크기라 카드에 들어가면 제외 목록에는 올리지 않는다.
                    if (!bestSizes.Contains(tag)) Count(excludedCounts, tag, BreastRule.NotMostCertainReason);
                    continue;
                }
            }
            var c = TagJudge.Classify(tag, ctx.Lookup, ctx.AppearanceKeys);
            switch (c.Kind)
            {
                case TagKind.Excluded: Count(excludedCounts, tag, $"{c.ExcludeReason} → 제외"); break;
                case TagKind.Variation: variation.Add((tag, c.Group!, $"{c.Group} → 변주")); break;
                default:
                    if (CandidateKeys.Overlaps(fixedRaws, tag)) break;
                    // 옷 · 부가 요소를 컨셉 것 · 빼기로 골랐으면 카드에 넣지 않는다 — 연 레시피의 고정은 사용자 것이라 그리로 옮기지도 않는다
                    if (ConceptParts.PartOf(tag, c.Group) is { } part && parts.Of(part) is var use and not PartUse.Picture)
                        Count(excludedCounts, tag, $"{ConceptParts.NameOf(part)}({(use == PartUse.Leave ? "빼기" : "컨셉 것, 고정에 없음")}) → 제외");
                    else sceneWork.Add((img, tag, $"{AppendReasonHead} · {c.Group ?? NoGroupText} → 장면"));
                    break;
            }
        }
        foreach (var img in images)
            foreach (var (tag, score) in img.Character)
                if (score > WorkbenchRules.CharacterThreshold && !meta.IsPinned(tag)) Count(excludedCounts, tag, CharacterReason);

        if (images.Count > 0)
        {
            if (newCards && (recipe.Slots.OfType<AlternativeSlot>().ElementAtOrDefault(altOrdinal) is null || altOrdinal < 0))
            {
                altOrdinal = recipe.Slots.OfType<AlternativeSlot>().Count();
                int at = altOrdinal > 0 ? AfterLast<AlternativeSlot>(recipe) : AfterLast<FixedSlot>(recipe);
                recipe.Slots.Insert(at, new AlternativeSlot { Label = UniqueSlotLabel(recipe, SceneLabel) });
            }
            var cards = CardsFor(recipe, meta, images, altOrdinal, newCards);
            foreach (var (img, tag, reason) in sceneWork)
                if (cards.TryGetValue(img.Id, out var card) && AddIfAbsent(card.Tags, tag))
                    record.Add(tag, WorkbenchColumn.Scene, reason);
            // 연 레시피의 고정 슬롯은 사용자 것이라, 카드가 없는 그림의 등급을 그리로 옮기지 않는다.
            AddSafety(recipe, meta, record, images, () => cards, fixedWhenNoCards: false);
        }

        AddVariation(recipe, meta, record, variation, ctx);

        foreach (var (tag, (reason, count)) in excludedCounts)
        {
            int i = meta.Excluded.FindIndex(e => e.Tag == tag);
            if (i >= 0) meta.Excluded[i] = meta.Excluded[i] with { Count = meta.Excluded[i].Count + count };
            else meta.Excluded.Add(new ExcludedTag(tag, reason, count));
        }
    }

    /// <summary>그림을 그 장면 카드째 빼고, 남은 그림으로 다시 나눈다. 여러 장을 한꺼번에 뺀다. 남는 그림과 함께 쓰는 카드는 그대로 두고,
    /// 카드가 없던 그림에 카드를 새로 만들지 않는다 — 빼라고 했는데 카드가 늘면 안 된다.</summary>
    public static void RemoveImages(Recipe recipe, WorkbenchMeta meta, IReadOnlySet<string> imageIds, WorkbenchContext ctx)
    {
        var links = meta.SceneLinks.Select(l => (Link: l, Card: SceneLinks.Resolve(recipe, l))).Where(x => x.Card is not null).ToList();
        var staying = links.Where(x => !imageIds.Contains(x.Link.ImageId)).Select(x => x.Card!).ToHashSet(ReferenceEqualityComparer.Instance);
        var leaving = links.Where(x => imageIds.Contains(x.Link.ImageId) && !staying.Contains(x.Card!)).Select(x => x.Card!).ToHashSet(ReferenceEqualityComparer.Instance);
        int altOrdinal = 0;
        foreach (var bundle in recipe.Slots.OfType<AlternativeSlot>())
        {
            for (int g = bundle.Groups.Count - 1; g >= 0; g--)
            {
                if (!leaving.Contains(bundle.Groups[g])) continue;
                bundle.Groups.RemoveAt(g);
                SceneLinks.OnGroupRemoved(meta, altOrdinal, g);
            }
            altOrdinal++;
        }
        ForgetImages(recipe, meta, imageIds, ctx);
    }

    /// <summary>이어진 카드가 모두 <paramref name="cards"/> 안에 있는 그림(설계 2026-12-29 AF — 카드를 지우면 그 카드에만 이어진 그림도 뺀다).
    /// 남는 카드와 함께 쓰는 그림, 어느 카드에도 이어지지 않은 그림은 넣지 않는다.</summary>
    public static IReadOnlySet<string> ImagesOnlyOn(Recipe recipe, WorkbenchMeta meta, IReadOnlyCollection<AlternativeGroup> cards)
    {
        var leaving = cards.ToHashSet(ReferenceEqualityComparer.Instance);
        var on = new HashSet<string>(StringComparer.Ordinal);
        var elsewhere = new HashSet<string>(StringComparer.Ordinal);
        if (leaving.Count == 0) return on;
        foreach (var link in meta.SceneLinks)
        {
            if (SceneLinks.Resolve(recipe, link) is not { } card) continue;
            (leaving.Contains(card) ? on : elsewhere).Add(link.ImageId);
        }
        on.ExceptWith(elsewhere);
        return on;
    }

    /// <summary>그림을 분석 기록에서 빼고(이어짐 · 자동 문장 · 함께 두기 포함) 남은 그림으로 다시 나눈다. 카드는 건드리지 않고, 새 카드도 만들지 않는다.
    /// 뺄 그림이 없으면 아무것도 하지 않는다(다시 나누지 않는다).</summary>
    public static void ForgetImages(Recipe recipe, WorkbenchMeta meta, IReadOnlySet<string> imageIds, WorkbenchContext ctx)
    {
        if (imageIds.Count == 0) return;
        meta.SceneLinks.RemoveAll(l => imageIds.Contains(l.ImageId));
        meta.Images.RemoveAll(i => imageIds.Contains(i.Id));
        meta.AutoSentences.RemoveAll(s => s.ImageId is { } id && imageIds.Contains(id));
        foreach (var id in imageIds) meta.KeptTogether.Remove(id);
        Resplit(recipe, meta, meta.Settings, ctx, newCards: false);
    }

    /// <summary>기준을 바꿔 저장해 둔 점수로 다시 나눈다. 분석이 넣은 태그만 걷어 내고 다시 넣는다 —
    /// 사용자가 옮기거나 넣은 태그는 그대로다. 비게 된 슬롯은 지우지 않는다(사용자가 만든 슬롯일 수 있다).</summary>
    /// <param name="newCards">카드에 연결되지 않은 그림에 카드를 만들어 줄지.</param>
    public static void Resplit(Recipe recipe, WorkbenchMeta meta, SplitSettings settings, WorkbenchContext ctx, bool newCards = true)
    {
        var linked = meta.SceneLinks.Select(l => SceneLinks.Resolve(recipe, l)).OfType<AlternativeGroup>().Distinct().ToList();
        // 분석이 넣은 (고정되지 않은) 태그마다, 기록된 수만큼 각 목록에서 앞에서부터 하나씩 걷는다 — 사용자가 같은 태그를 또 넣었으면 그건 남는다.
        // (기록을 하나씩 돌며 목록마다 지우면 이미지 수백 장에서 기록 × 카드 × 태그만큼 돌아 화면이 멎었다.)
        // 넣은 칸에서만 걷는다(고정은 고정 슬롯, 장면은 이어진 카드, 변주는 축) — 칸을 가리지 않으면 사용자가 만든 축의 후보나 고정에 둔 같은 태그까지 지웠다
        // (설계 2026-12-28 Q: 옷 축 후보가 카드에 들어간 옷과 같으면 다시 나눌 때 축에서 사라져 짐작이 도로 바뀌었다).
        var autoCounts = new Dictionary<WorkbenchColumn, Dictionary<string, int>>();
        foreach (var auto in meta.AutoPlaced)
        {
            if (meta.IsPinned(auto.Tag)) continue;
            if (!autoCounts.TryGetValue(auto.Column, out var counts)) autoCounts[auto.Column] = counts = new(StringComparer.Ordinal);
            counts[auto.Tag] = counts.GetValueOrDefault(auto.Tag) + 1;
        }
        if (autoCounts.TryGetValue(WorkbenchColumn.Fixed, out var fixedCounts))
            foreach (var s in recipe.Slots.OfType<FixedSlot>()) RemoveAuto(s.Tags, fixedCounts);
        if (autoCounts.TryGetValue(WorkbenchColumn.Scene, out var sceneCounts))
            foreach (var g in linked) RemoveAuto(g.Tags, sceneCounts);
        if (autoCounts.TryGetValue(WorkbenchColumn.Variation, out var variationCounts))
            foreach (var s in recipe.Slots.OfType<RandomPoolSlot>()) RemoveAuto(s.Tags, variationCounts);
        meta.AutoPlaced.Clear();
        meta.Settings = settings;

        // 옷 · 부가 요소: 고른 것, 없으면 짐작(분석이 넣은 태그를 걷어 낸 뒤 — 켜진 축 · 그림으로). 쓴 값을 남겨 짐작이 바뀌면 알 수 있게
        var parts = meta.SplitParts = ConceptParts.For(recipe, meta, ctx);
        if (meta.AnalysisBorn)
            ApplyNew(recipe, meta, TagJudge.Judge(meta.Images, settings, ctx.Lookup, ctx.AppearanceKeys, parts), ctx, newCards);
        else
        {
            meta.Excluded = meta.Excluded.Where(e => meta.IsPinned(e.Tag)).ToList();
            AppendImages(recipe, meta, meta.Images, 0, ctx, newCards);
        }
    }

    /// <summary>각 태그를 <paramref name="counts"/>에 적힌 수만큼 앞에서부터 지운다(<see cref="List{T}.Remove"/>를 그만큼 부른 것과 같다).</summary>
    private static void RemoveAuto(IList<string> tags, IReadOnlyDictionary<string, int> counts)
    {
        Dictionary<string, int>? removed = null;
        for (int i = 0; i < tags.Count;)
        {
            var tag = tags[i];
            int done = removed?.GetValueOrDefault(tag) ?? 0;
            if (counts.TryGetValue(tag, out int limit) && done < limit)
            {
                (removed ??= new Dictionary<string, int>(StringComparer.Ordinal))[tag] = done + 1;
                tags.RemoveAt(i);
            }
            else i++;
        }
    }

    /// <summary>이미지 Id → 그 이미지의 카드. 연결이 있으면 그 카드(다른 묶음이어도), 연결이 없으면 대상 묶음에 새 카드를 만든다.
    /// 연결이 있는데 못 찾으면(다른 곳에서 이름을 바꿈 등) 새로 만들지 않는다 — 카드가 겹치지 않게 "연결 없음"으로 남겨 사용자가 붙인다.</summary>
    private static Dictionary<string, AlternativeGroup> CardsFor(Recipe recipe, WorkbenchMeta meta, IEnumerable<AnalyzedImage> images, int altOrdinal, bool newCards)
    {
        var alt = newCards ? recipe.Slots.OfType<AlternativeSlot>().ElementAt(altOrdinal) : null;
        var cards = new Dictionary<string, AlternativeGroup>(StringComparer.Ordinal);
        foreach (var img in images)
        {
            var links = meta.SceneLinks.Where(l => l.ImageId == img.Id).ToList();
            if (links.Count > 0)
            {
                if (links.Select(l => SceneLinks.Resolve(recipe, l)).FirstOrDefault(g => g is not null) is { } found) cards[img.Id] = found;
                continue;
            }
            if (alt is null) continue;
            var card = new AlternativeGroup { Label = img.DisplayName, Weight = 1 };
            alt.Groups.Add(card);
            meta.SceneLinks.Add(new SceneLink(altOrdinal, alt.Groups.Count - 1, card.Label, img.Id));
            cards[img.Id] = card;
        }
        return cards;
    }

    /// <summary>변주 태그를 분류가 같은 축에 넣는다. 축이 없으면 끝에 새로 만든다(새 축 순서 = <see cref="WorkbenchRules.VariationGroupsInOrder"/>).
    /// 넣을 태그가 없으면 축을 만들지 않는다.</summary>
    private static void AddVariation(Recipe recipe, WorkbenchMeta meta, AutoRecorder record, IEnumerable<(string Tag, string Group, string Reason)> items, WorkbenchContext ctx)
    {
        var byGroup = items.Where(i => !meta.IsPinned(i.Tag)).GroupBy(i => i.Group).ToDictionary(g => g.Key, g => g.ToList());
        var order = WorkbenchRules.VariationGroupsInOrder.Concat(byGroup.Keys.Except(WorkbenchRules.VariationGroupsInOrder));
        foreach (var group in order)
        {
            if (!byGroup.TryGetValue(group, out var list)) continue;
            var axis = FindAxis(recipe, group, ctx);
            var present = axis is null ? new List<string>() : WildcardGenerator.ResolveCandidates(axis, ctx.PoolsById).ToList();
            var toAdd = new List<(string Tag, string Reason)>();
            foreach (var (tag, _, reason) in list)
                if (!CandidateKeys.Overlaps(present, tag) && !toAdd.Any(t => t.Tag == tag)) toAdd.Add((tag, reason));
            if (toAdd.Count == 0) continue;

            if (axis is null) recipe.Slots.Add(axis = new RandomPoolSlot { Label = group, MinCount = 1, MaxCount = 1, ChancePercent = 100 });
            foreach (var (tag, reason) in toAdd)
            {
                axis.Tags.Add(tag);
                record.Add(tag, WorkbenchColumn.Variation, reason);
            }
        }
    }

    /// <summary>분류가 <paramref name="group"/>인 첫 축: 라벨이 그 분류 이름이거나, 후보(공용 풀 포함)의 최빈 분류가 그것.</summary>
    public static RandomPoolSlot? FindAxis(Recipe recipe, string group, WorkbenchContext ctx) =>
        recipe.Slots.OfType<RandomPoolSlot>().FirstOrDefault(s =>
            s.Label == group || AxisGroups.MajorityGroup(WildcardGenerator.ResolveCandidates(s, ctx.PoolsById), ctx.Lookup) == group);

    /// <summary>카드마다 그 카드 그림 중 가장 짙은 태거 등급의 안전 태그(<see cref="AnimaTags"/>)를 카드 맨 앞 문장들 뒤, 태그 맨 앞에 넣는다
    /// (설계 2026-12-27 P — 자동 정렬을 켜면 품질 태그 자리로 간다). 고정 슬롯에 이미 안전 태그가 있으면(사용자가 둔 것) 하나도 넣지 않는다 —
    /// 한 줄에 등급이 둘이 된다. 카드에 이미 안전 태그가 있거나 그 등급을 핀으로 고정했으면 그 카드는 건너뛴다.
    /// 카드가 하나도 없으면 <paramref name="fixedWhenNoCards"/>일 때 모든 그림 중 가장 짙은 것을 고정 슬롯에 넣는다. 등급이 없는 그림(예전 분석)은 보지 않는다.</summary>
    private static void AddSafety(Recipe recipe, WorkbenchMeta meta, AutoRecorder record, IEnumerable<AnalyzedImage> images,
        Func<Dictionary<string, AlternativeGroup>> cardsOf, bool fixedWhenNoCards)
    {
        var rated = images.Select(i => (i.Id, Safety: AnimaTags.SafetyOf(i.Rating))).Where(x => x.Safety is not null).ToList();
        if (rated.Count == 0 || recipe.Slots.OfType<FixedSlot>().Any(f => f.Tags.Any(AnimaTags.IsSafetyRaw))) return;
        var cards = cardsOf();
        if (cards.Count == 0)
        {
            if (!fixedWhenNoCards) return;
            var strongest = rated.Select(x => x.Safety).Aggregate(AnimaTags.Stronger)!;
            if (meta.IsPinned(strongest)) return;
            var target = recipe.Slots.OfType<FixedSlot>().FirstOrDefault();
            if (target is null) recipe.Slots.Insert(0, target = new FixedSlot { Label = FixedLabel });
            target.Tags.Insert(FirstTagAt(target.Tags), strongest);
            record.Add(strongest, WorkbenchColumn.Fixed, SafetyReason);
            return;
        }
        var byCard = new Dictionary<AlternativeGroup, string>(ReferenceEqualityComparer.Instance);
        foreach (var (id, safety) in rated)
            if (cards.TryGetValue(id, out var card)) byCard[card] = AnimaTags.Stronger(byCard.GetValueOrDefault(card), safety)!;
        foreach (var (card, safety) in byCard)
        {
            if (meta.IsPinned(safety) || card.Tags.Any(AnimaTags.IsSafetyRaw)) continue;
            card.Tags.Insert(FirstTagAt(card.Tags), safety);
            record.Add(safety, WorkbenchColumn.Scene, SafetyReason);
        }
    }

    /// <summary>맨 앞 문장들 다음 자리(<see cref="BundleTags.IsSentence"/>) — 문장이 먼저 오는 카드 · 전제 배치를 그대로 둔다.</summary>
    private static int FirstTagAt(IList<string> tags)
    {
        int at = 0;
        while (at < tags.Count && BundleTags.IsSentence(tags[at])) at++;
        return at;
    }

    private static bool AddIfAbsent(IList<string> tags, string tag)
    {
        if (CandidateKeys.Overlaps(tags, tag)) return false;
        tags.Add(tag);
        return true;
    }

    /// <summary>meta.AutoPlaced에 (태그, 칸)이 아직 없을 때만 더한다. 이미 든 것을 집합으로 들고 있다 —
    /// 넣을 때마다 목록을 훑으면 이미지 수백 장에서 태그 수 × 기록 수만큼 돌았다.</summary>
    private sealed class AutoRecorder(WorkbenchMeta meta)
    {
        private readonly HashSet<(string Tag, WorkbenchColumn Column)> _seen = meta.AutoPlaced.Select(a => (a.Tag, a.Column)).ToHashSet();

        public void Add(string tag, WorkbenchColumn column, string reason)
        {
            if (_seen.Add((tag, column))) meta.AutoPlaced.Add(new AutoPlacedTag(tag, column, reason));
        }
    }

    private static void Count(Dictionary<string, (string Reason, int Count)> map, string tag, string reason) =>
        map[tag] = map.TryGetValue(tag, out var e) ? (e.Reason, e.Count + 1) : (reason, 1);

    private static int AfterLast<T>(Recipe recipe) where T : Slot
    {
        int last = recipe.Slots.FindLastIndex(s => s is T);
        return last + 1;
    }

    private static string UniqueSlotLabel(Recipe recipe, string baseLabel)
    {
        if (!recipe.Slots.Any(s => s.Label == baseLabel)) return baseLabel;
        for (int n = 2; ; n++)
            if (!recipe.Slots.Any(s => s.Label == $"{baseLabel} {n}")) return $"{baseLabel} {n}";
    }
}
