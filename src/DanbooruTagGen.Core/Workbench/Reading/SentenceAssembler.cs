using System.Collections.ObjectModel;
using System.Globalization;
using DanbooruTagGen.Core.Models;
using DanbooruTagGen.Core.Workbench.Writing;

namespace DanbooruTagGen.Core.Workbench.Reading;

/// <summary>문장 분석이 레시피에 넣은 문장 하나. <see cref="ImageId"/>가 null이면 전제, 아니면 그 이미지의 장면 문장.
/// <see cref="Text"/>는 넣은 문자열 그대로(<c>"(문장:1.7)"</c>) — 다시 돌릴 때 사용자가 고쳤는지를 이것과 같은지로 본다.
/// <see cref="ByUser"/>: 사람이 고치기 도구로 고치거나 넣은 문장 — 분석을 다시 돌려도 덮지 않는다.</summary>
public sealed record AutoSentence(string? ImageId, string Text, string Ko, bool ByUser = false);

/// <summary>넣을 것. <see cref="Premises"/>가 비어 있으면 전제는 건드리지 않는다("전제 빼고 넣기") — <see cref="ClearPremises"/>면 걷어 낸다.
/// <see cref="Lines"/>는 이미지 Id → 장면 문장, <see cref="DisableImageIds"/>는 끌 카드의 이미지(이야기 쪽 · 뺀 그림).</summary>
public sealed record SentencePlan(IReadOnlyList<PremiseCandidate> Premises, IReadOnlyDictionary<string, SceneLine> Lines, IReadOnlySet<string> DisableImageIds)
{
    /// <summary>서로 다른 그림: 전에 자동으로 넣은 전제를 걷어 낸다. 고친 것과 직접 넣은 것은 남긴다.</summary>
    public bool ClearPremises { get; init; }

    /// <summary>다시 켤 카드의 이미지(<see cref="SentenceAssembler.CardsOffAsStory"/>).</summary>
    public IReadOnlySet<string> EnableImageIds { get; init; } = new HashSet<string>();

    /// <summary>장면 문장을 넣을 세기(문장 확인 창에서 고른 것).</summary>
    public double LineWeight { get; init; } = SentenceAssembler.SceneWeight;

    /// <summary>이번 확인 창에서 사람이 고친 그림 — 전에 사람이 고친 것으로 표시된 문장이어도 바꾼다(지금 고친 것이 뜻이다).</summary>
    public IReadOnlySet<string> Overwrite { get; init; } = new HashSet<string>();
}

public sealed record SentenceApplyResult(int PremisesPlaced, int LinesPlaced, int LinesKeptByUser, int CardsDisabled)
{
    public int PremisesRemoved { get; init; }

    /// <summary>전제를 걷어 낸 뒤 남은 것(고친 것 · 직접 넣은 것) — 여전히 모든 줄에 붙는다.</summary>
    public int PremisesLeft { get; init; }

    public int CardsEnabled { get; init; }

    /// <summary>사람이 고친 줄 중 글은 그대로 두고 세기만 고른 값으로 바꾼 수(<see cref="LinesKeptByUser"/>에 든다).</summary>
    public int LinesReweighted { get; init; }
}

/// <summary>전제와 장면 문장을 레시피에 넣는다. 전제가 하나면 첫 고정 슬롯 맨 앞(없으면 고정 슬롯을 만든다),
/// 여럿이면 줄마다 하나를 뽑는 "전제" 칸(고정 슬롯 바로 앞)에. 장면 문장은 그 이미지에 연결된 카드 맨 앞.
/// 다시 돌릴 때 사용자가 고친 문장은 건드리지 않는다. 서로 다른 그림이면 전제 없이 장면 문장만 넣는다.</summary>
public static class SentenceAssembler
{
    public const double PremiseWeight = 1.3;
    public const double SceneWeight = 1.7;
    public const string PremiseLabel = "전제";
    private const string FixedLabel = "고정";

    public static string Weighted(string text, double weight) => $"({text}:{Math.Round(weight, 2).ToString(CultureInfo.InvariantCulture)})";

    public static SentenceApplyResult Apply(Recipe recipe, WorkbenchMeta meta, SentencePlan plan)
    {
        int removed = plan.ClearPremises ? RemoveAutoPremises(recipe, meta) : 0;
        int premises = PlacePremises(recipe, meta, plan.Premises);
        var (placed, kept, reweighted) = PlaceLines(recipe, meta, plan.Lines, plan.LineWeight, plan.Overwrite);
        int disabled = 0;
        foreach (var imageId in plan.DisableImageIds)
            foreach (var (group, key) in Cards(recipe, meta, imageId))
                if (group.Weight > 0)
                {
                    SceneGroups.Disable(group, key, meta);
                    disabled++;
                }
        int enabled = 0;
        foreach (var imageId in plan.EnableImageIds)
            foreach (var (group, key) in Cards(recipe, meta, imageId))
                if (group.Weight == 0)
                {
                    SceneGroups.Enable(group, key, meta);
                    enabled++;
                }
        return new SentenceApplyResult(premises, placed, kept, disabled)
        {
            PremisesRemoved = removed,
            PremisesLeft = plan.ClearPremises ? PremisesIn(recipe) : 0,
            CardsEnabled = enabled,
            LinesReweighted = reweighted,
        };
    }

    /// <summary>한 작품으로 읽었을 때 "이야기 쪽"이라고 꺼진 것으로 보이는 카드의 이미지: 꺼져 있고, 문장 분석을 했는데도 그 그림의 자동 문장이 없다.
    /// 문장이 들어간 뒤 꺼진 카드는 사용자가 끈 것이라 넣지 않는다.</summary>
    public static IReadOnlySet<string> CardsOffAsStory(Recipe recipe, WorkbenchMeta meta)
    {
        if (meta.AutoSentences.Count == 0) return new HashSet<string>();
        var written = meta.AutoSentences.Select(a => a.ImageId).OfType<string>().ToHashSet(StringComparer.Ordinal);
        return meta.SceneLinks.Select(l => l.ImageId).Distinct(StringComparer.Ordinal)
            .Where(id => !written.Contains(id) && Cards(recipe, meta, id).Any(c => c.Group.Weight == 0 && meta.DisabledGroupWeights.ContainsKey(c.Key)))
            .ToHashSet(StringComparer.Ordinal);
    }

    /// <summary>지금 레시피에 있는 전제 수: "전제" 칸의 것 + 고정 칸의 전제 문장(하나뿐이면 고정 칸에 넣는다).</summary>
    private static int PremisesIn(Recipe recipe) =>
        recipe.Slots.OfType<RandomPoolSlot>().Where(s => s.Label == PremiseLabel).Sum(s => s.Tags.Count)
        + recipe.Slots.OfType<FixedSlot>().Sum(s => s.Tags.Count(SentenceInsert.IsPremiseRaw));

    /// <summary>기록해 둔 그대로 남아 있는 자동 전제를 모두 뺀다. 그 때문에 빈 "전제" 칸은 칸째 없앤다. 뺀 수.</summary>
    private static int RemoveAutoPremises(Recipe recipe, WorkbenchMeta meta)
    {
        var old = AutoPremises(meta).Select(a => a.Text).ToHashSet(StringComparer.Ordinal);
        meta.AutoSentences.RemoveAll(a => a is { ImageId: null, ByUser: false });
        int removed = 0;
        foreach (var (slot, tags) in TagLists(recipe).ToList())
        {
            int before = tags.Count;
            for (int i = tags.Count - 1; i >= 0; i--)
                if (old.Contains(tags[i])) tags.RemoveAt(i);
            removed += before - tags.Count;
            if (tags.Count == 0 && before > 0 && slot is RandomPoolSlot { Label: PremiseLabel, PoolId: "", ExtraPoolIds.Count: 0 }) recipe.Slots.Remove(slot);
        }
        return removed;
    }

    /// <summary>사용자가 확인 창에서 직접 고른 전제들이라, 지난번 전제가 기록 그대로 남아 있으면 걷어 내고 그 자리에 넣는다
    /// (고친 것은 기록과 달라 남는다). 여럿이 한 줄에 다 나오면 안 되므로 여럿일 때는 줄마다 하나를 뽑는 칸에만 넣는다.</summary>
    private static int PlacePremises(Recipe recipe, WorkbenchMeta meta, IReadOnlyList<PremiseCandidate> premises)
    {
        var texts = premises.Where(p => p.En.Length > 0)
            .Select(p => new AutoSentence(null, Weighted(p.En, PremiseWeight), p.Ko))
            .DistinctBy(p => p.Text, StringComparer.Ordinal).ToList();
        if (texts.Count == 0) return 0;

        var old = AutoPremises(meta).Select(a => a.Text).ToHashSet(StringComparer.Ordinal);
        var lists = TagLists(recipe).ToList();
        var holder = lists.FirstOrDefault(l => l.Tags.Any(old.Contains));
        int at = holder.Tags is null ? 0 : holder.Tags.ToList().FindIndex(old.Contains);
        foreach (var (_, tags) in lists)
            for (int i = tags.Count - 1; i >= 0; i--)
                if (old.Contains(tags[i])) tags.RemoveAt(i);

        ObservableCollection<string> target;
        if (texts.Count == 1 && holder.Tags is not null) target = holder.Tags;
        else if (texts.Count > 1 && holder.Slot is RandomPoolSlot pool) target = pool.Tags;
        else
        {
            at = 0;
            target = texts.Count > 1 ? PremiseSlot(recipe).Tags : FirstFixed(recipe).Tags;
        }
        foreach (var t in texts)
            if (!lists.Any(l => l.Tags.Contains(t.Text))) target.Insert(Math.Min(at++, target.Count), t.Text);

        meta.AutoSentences.RemoveAll(a => a is { ImageId: null, ByUser: false });
        meta.AutoSentences.AddRange(texts.Where(t => !meta.AutoSentences.Any(a => a.ImageId is null && a.Text == t.Text)));
        return texts.Count;
    }

    /// <summary>분석이 넣고 사람이 고치지 않은 전제 기록.</summary>
    private static IEnumerable<AutoSentence> AutoPremises(WorkbenchMeta meta) => meta.AutoSentences.Where(a => a is { ImageId: null, ByUser: false });

    /// <summary>줄마다 전제 하나를 뽑는 칸. 이미 있으면(이름으로) 그것을, 없으면 첫 고정 슬롯 바로 앞에 만든다 — 프롬프트 맨 앞에 오게.</summary>
    internal static RandomPoolSlot PremiseSlot(Recipe recipe)
    {
        if (recipe.Slots.OfType<RandomPoolSlot>().FirstOrDefault(s => s.Label == PremiseLabel) is { } existing) return existing;
        var slot = new RandomPoolSlot { Label = PremiseLabel, MinCount = 1, MaxCount = 1, ChancePercent = 100 };
        int fixedAt = recipe.Slots.FindIndex(s => s is FixedSlot);
        recipe.Slots.Insert(fixedAt < 0 ? 0 : fixedAt, slot);
        return slot;
    }

    internal static FixedSlot FirstFixed(Recipe recipe)
    {
        if (recipe.Slots.OfType<FixedSlot>().FirstOrDefault() is { } existing) return existing;
        var slot = new FixedSlot { Label = FixedLabel };
        recipe.Slots.Insert(0, slot);
        return slot;
    }

    /// <summary>장면 문장을 그 그림의 카드에 고른 세기로. 문장은 본문으로 찾는다 — 작업대에서 세기 · 자주도를 바꿨어도 같은 문장이다.
    /// 사람이 고친 줄(<see cref="AutoSentence.ByUser"/>, 이번에 고친 것은 빼고)은 글을 지키고 세기만 고른 값으로 바꾼다(설계 2026-12-23).
    /// 문장을 못 찾으면(사용자가 지우거나 글을 바꿨다) 그대로 둔다.</summary>
    private static (int Placed, int Kept, int Reweighted) PlaceLines(Recipe recipe, WorkbenchMeta meta, IReadOnlyDictionary<string, SceneLine> lines, double weight,
        IReadOnlySet<string> overwrite)
    {
        int placed = 0, kept = 0, reweighted = 0;
        var filled = new HashSet<AlternativeGroup>(ReferenceEqualityComparer.Instance);
        foreach (var (imageId, line) in lines.OrderBy(l => meta.Images.FindIndex(i => i.Id == l.Key)))   // 작업대 순서대로
        {
            if (!line.NudeOrSex || line.En.Length == 0) continue;
            var text = Weighted(line.En, weight);
            var old = meta.AutoSentences.FirstOrDefault(a => a.ImageId == imageId);
            foreach (var (card, _) in Cards(recipe, meta, imageId))
            {
                if (!filled.Add(card)) continue;   // 한 카드에 이미지가 여럿 연결돼 있으면 문장은 하나만(같이 나오므로)
                int at = SentenceAt(card.Tags, old?.Text ?? text);
                if (old is not null && (at < 0 || (old.ByUser && !overwrite.Contains(imageId))))
                {
                    kept++;
                    if (at >= 0 && Reweigh(card.Tags, at, weight) is { } reweigh)
                    {
                        Record(meta, old with { Text = reweigh });
                        reweighted++;
                    }
                    continue;
                }
                string now = text;
                if (at < 0) card.Tags.Insert(0, text);
                else
                {
                    now = SentenceStrength.WithText(card.Tags[at], line.En) is { } body ? SentenceStrength.With(body, weight) ?? text : text;
                    if (card.Tags.IndexOf(now) is var same && same >= 0 && same != at) card.Tags.RemoveAt(at);   // 같은 문장이 이미 있다 — 하나만
                    else card.Tags[at] = now;
                }
                Record(meta, new AutoSentence(imageId, now, line.Ko));
                placed++;
            }
        }
        return (placed, kept, reweighted);
    }

    /// <summary>카드에서 그 문장의 자리: 글이 같은 것, 없으면 세기 · 자주도 · 함께 든 태그를 뺀 본문이 같은 것. 없으면 -1.
    /// 같은 글부터 찾는다 — 본문 비교는 칩마다 글을 쪼개므로 카드가 수백 장이면 느리다.</summary>
    private static int SentenceAt(IList<string> tags, string raw)
    {
        int exact = tags.IndexOf(raw);
        if (exact >= 0) return exact;
        var body = SentenceStrength.TextOf(raw);
        return body is null ? -1 : IndexOf(tags, t => SentenceStrength.TextOf(t) == body);
    }

    /// <summary>그 자리 문장의 세기만 바꾼다. 바꾼 원문, 이미 그 세기거나 바꿀 수 없거나 같은 원문이 이미 있으면 null.</summary>
    private static string? Reweigh(IList<string> tags, int at, double weight)
    {
        if (SentenceStrength.With(tags[at], weight) is not { } now || now == tags[at] || tags.Contains(now)) return null;
        tags[at] = now;
        return now;
    }

    /// <summary>그 그림의 기록을 바꾼다(그림마다 하나).</summary>
    private static void Record(WorkbenchMeta meta, AutoSentence sentence)
    {
        meta.AutoSentences.RemoveAll(a => a.ImageId == sentence.ImageId);
        meta.AutoSentences.Add(sentence);
    }

    /// <summary>확인 창에서 고친 그림의 기록을 사람이 고친 것으로 표시한다(다시 분석해도 글을 덮지 않게) — 그 글 <paramref name="en"/>이
    /// 들어갔을 때만(기록의 본문이 같다. 자주도 · 함께 든 태그는 상관없다). 그런 기록이 없으면 false.</summary>
    public static bool MarkLineByUser(WorkbenchMeta meta, string imageId, string en)
    {
        int at = meta.AutoSentences.FindIndex(a => a.ImageId == imageId
            && (SentenceStrength.TextOf(a.Text) ?? SentenceStrength.Wrapped(a.Text.Trim())?.Text)?.Trim() == en.Trim());
        if (at < 0) return false;
        meta.AutoSentences[at] = meta.AutoSentences[at] with { ByUser = true };
        return true;
    }

    /// <summary>고치기 도구로 고친 문장의 기록을 새 글로 바꾸고 사람이 고친 것으로 표시한다(<paramref name="ko"/>가 null이면 뜻은 그대로).
    /// 기록에 없는 글(사람이 넣은 문장)이면 false — 기록할 것이 없다.</summary>
    public static bool MarkByUser(WorkbenchMeta meta, string oldText, string newText, string? ko = null)
    {
        int at = meta.AutoSentences.FindIndex(a => a.Text == oldText);
        if (at < 0) return false;
        meta.AutoSentences[at] = meta.AutoSentences[at] with { Text = newText, Ko = ko ?? meta.AutoSentences[at].Ko, ByUser = true };
        return true;
    }

    /// <summary>사람이 고르거나 고친 그 그림의 문장을 넣는다(문장 다시 만들기 · 문장 확인 창): 카드에서 본문이 <paramref name="current"/>(없으면
    /// 기록 글의 본문)인 문장을 찾아 본문만 바꾼다 — 세기 · 자주도는 그대로([세기 한 번에]로 세기만 바꿨어도 찾는다). 없으면 카드 맨 앞에
    /// <paramref name="weight"/>로. 기록은 사람이 고친 것(<see cref="AutoSentence.ByUser"/>)이 되어 분석이 덮지 않는다. 넣은 카드 수.</summary>
    public static int PlaceUserLine(Recipe recipe, WorkbenchMeta meta, string imageId, string en, string ko, string? current = null, double weight = SceneWeight)
    {
        var text = Weighted(en, weight);
        var old = meta.AutoSentences.FirstOrDefault(a => a.ImageId == imageId);
        var body = current ?? (old is null ? null : SentenceStrength.TextOf(old.Text));
        string? recorded = null;
        int placed = 0;
        var filled = new HashSet<AlternativeGroup>(ReferenceEqualityComparer.Instance);
        foreach (var (card, _) in Cards(recipe, meta, imageId))
        {
            if (!filled.Add(card)) continue;
            int at = IndexOf(card.Tags, t => (current is null && t == old?.Text) || (body is not null && SentenceStrength.TextOf(t) == body));
            string now = text;
            if (at >= 0)
            {
                now = SentenceStrength.WithText(card.Tags[at], en) ?? text;
                if (card.Tags.IndexOf(now) is var same && same >= 0 && same != at) card.Tags.RemoveAt(at);   // 같은 문장이 이미 있다 — 하나만
                else card.Tags[at] = now;
            }
            else if (!card.Tags.Contains(text)) card.Tags.Insert(0, text);
            recorded ??= now;
            placed++;
        }
        if (placed == 0) return 0;
        meta.AutoSentences.RemoveAll(a => a.ImageId == imageId);
        meta.AutoSentences.Add(new AutoSentence(imageId, recorded!, ko, true));
        return placed;
    }

    private static int IndexOf(IList<string> tags, Func<string, bool> match)
    {
        for (int i = 0; i < tags.Count; i++)
            if (match(tags[i])) return i;
        return -1;
    }

    /// <summary>그 그림의 카드에 지금 든 문장의 본문과 뜻(문장 확인 창을 다시 열 때): 기록 글과 본문이 같은 문장(세기를 바꿨어도),
    /// 없으면 문장이 하나뿐인 첫 카드의 그 문장(뜻 없음). 찾지 못하면 null.</summary>
    public static (string En, string Ko)? CurrentLine(Recipe recipe, WorkbenchMeta meta, string imageId)
    {
        var record = meta.AutoSentences.FirstOrDefault(a => a.ImageId == imageId);
        var body = record is null ? null : SentenceStrength.TextOf(record.Text);
        var cards = Cards(recipe, meta, imageId).Select(c => c.Group).ToList();
        if (body is not null && cards.Any(c => c.Tags.Any(t => SentenceStrength.TextOf(t) == body))) return (body, record!.Ko);
        foreach (var card in cards)
        {
            var sentences = card.Tags.Where(BundleTags.IsSentence).ToList();
            if (sentences.Count == 1 && SentenceStrength.TextOf(sentences[0]) is { Length: > 0 } only) return (only, "");
        }
        return null;
    }

    // ── 그림 문장 세기 한 번에(설계 2026-12-23) ──

    /// <summary>그림 문장들의 지금 세기(카드 하나의 문장은 한 번). 그림 문장: 기록이 있는 그림(전제 빼고)의 카드에서 본문이 기록과 같은 문장 —
    /// 태그 · 전제 · 직접 쓴 문장(기록 없음)은 아니다. 꺼진 카드의 것도 든다.</summary>
    public static IReadOnlyList<double> PictureWeights(Recipe recipe, WorkbenchMeta meta) =>
        PictureSpots(recipe, meta).Select(s => SentenceStrength.Of(s.Tags[s.At])).OfType<double>().ToList();

    /// <summary>그림 문장 모두의 세기를 <paramref name="weight"/>로(<see cref="SentenceStrength.Min"/>~<see cref="SentenceStrength.Max"/>).
    /// 자주도 · 함께 든 태그 · 글은 그대로, 기록 글도 따라간다. 바꾼 새 원문들(이미 그 세기면 빠진다).</summary>
    public static IReadOnlyList<string> SetPictureWeight(Recipe recipe, WorkbenchMeta meta, double weight)
    {
        weight = Math.Clamp(Math.Round(weight, 2), SentenceStrength.Min, SentenceStrength.Max);
        var changed = new List<string>();
        foreach (var (tags, at, records) in PictureSpots(recipe, meta))
        {
            if (Reweigh(tags, at, weight) is not { } now) continue;
            changed.Add(now);
            foreach (int r in records) meta.AutoSentences[r] = meta.AutoSentences[r] with { Text = now };
        }
        return changed;
    }

    /// <summary>그림 문장의 자리와 그 문장을 가리키는 기록들의 순번(그림 둘이 한 카드에 이어져 있으면 한 자리에 기록 둘).</summary>
    private static List<(IList<string> Tags, int At, List<int> Records)> PictureSpots(Recipe recipe, WorkbenchMeta meta)
    {
        var spots = new List<(IList<string> Tags, int At, List<int> Records)>();
        for (int r = 0; r < meta.AutoSentences.Count; r++)
        {
            if (meta.AutoSentences[r] is not { ImageId: { } imageId } record) continue;
            foreach (var (card, _) in Cards(recipe, meta, imageId))
            {
                int at = SentenceAt(card.Tags, record.Text);
                if (at < 0) continue;
                int same = spots.FindIndex(s => ReferenceEquals(s.Tags, card.Tags) && s.At == at);
                if (same < 0) spots.Add((card.Tags, at, [r]));
                else if (!spots[same].Records.Contains(r)) spots[same].Records.Add(r);
            }
        }
        return spots;
    }

    /// <summary>이미지에 연결된 카드와 그 카드의 끄기 키(대안 순번/그룹 인덱스). 연결을 못 찾으면 없다.</summary>
    private static IEnumerable<(AlternativeGroup Group, string Key)> Cards(Recipe recipe, WorkbenchMeta meta, string imageId)
    {
        var alts = recipe.Slots.OfType<AlternativeSlot>().ToList();
        foreach (var link in meta.SceneLinks.Where(l => l.ImageId == imageId))
        {
            if (SceneLinks.Resolve(recipe, link) is not { } group) continue;
            int index = alts[link.AltOrdinal].Groups.IndexOf(group);
            yield return (group, SceneGroups.Key(link.AltOrdinal, index));
        }
    }

    private static IEnumerable<(Slot Slot, ObservableCollection<string> Tags)> TagLists(Recipe recipe)
    {
        foreach (var slot in recipe.Slots)
            switch (slot)
            {
                case FixedSlot f: yield return (f, f.Tags); break;
                case RandomPoolSlot r: yield return (r, r.Tags); break;
                case AlternativeSlot a:
                    foreach (var g in a.Groups) yield return (a, g.Tags);
                    break;
            }
    }
}
