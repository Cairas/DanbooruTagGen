using DanbooruTagGen.Core.Models;
using DanbooruTagGen.Core.Workbench.Reading;

namespace DanbooruTagGen.Core.Workbench.Writing;

/// <summary>문장을 넣을 자리. 번호가 아니라 슬롯·카드 자체를 들고 있다 — 넣는 사이 앞에 슬롯이 생겨 번호가 밀려도 엉뚱한 곳에 들어가지 않게.</summary>
public abstract record WriterTarget;
public sealed record WriteToPremise : WriterTarget;
public sealed record WriteToCard(AlternativeGroup Group) : WriterTarget;
/// <summary>새 장면 카드. <see cref="Label"/>이 있고 문장에 방향이 붙어 있으면 카드 이름은 "라벨 · 방향"(이웃 장면).</summary>
public sealed record WriteToNewCard(AlternativeSlot Bundle, string? Label = null) : WriterTarget;
/// <summary>장면 넓히기: 같은 순간의 변형을 그 카드 바로 뒤 형제 카드("침대 · 2")로 넣는다.</summary>
public sealed record SpreadCard(AlternativeSlot Bundle, AlternativeGroup Card) : WriterTarget;

/// <summary>넣을 문장 하나와 그 방향(퍼뜨리기 꼬리표, 없으면 null).</summary>
public sealed record Written(string Text, string? Direction = null);
public sealed record WriteToAxis(RandomPoolSlot Axis) : WriterTarget;
/// <summary>새 변주 축(랜덤 풀 — 줄마다 하나). <see cref="Label"/>이 없거나 쓸 수 없으면 "문장".</summary>
public sealed record WriteToNewAxis(string? Label = null) : WriterTarget;

/// <summary>공용 풀 뒤에 추가한다. 레시피를 바꾸지 않으므로 <see cref="SentenceInsert"/>가 아니라 <see cref="PoolAppend"/>가 넣는다.</summary>
public sealed record WriteToPool(Pool Pool) : WriterTarget;

/// <summary>넣은 문장 수와, 다른 슬롯들 앞에 새 슬롯이 끼어들었으면 그 자리(화면 상태를 같이 밀어야 한다).</summary>
public sealed record InsertResult(int Placed, int? ShiftedFrom);

/// <summary>사람이 고른 문장을 레시피에 넣는다. 기본 세기: 장면 1.7, 전제 1.3, 변주 축 1.3(고를 수 있다, 전제 빼고).
/// 사람이 고른 것이라 자동 문장 기록(<see cref="WorkbenchMeta.AutoSentences"/>)에는 넣지 않고 고정 표시만 한다 —
/// [문장 분석]을 다시 돌려도 지워지지 않는다. 빈 것과 그 자리에 이미 있는 것은 건너뛴다.</summary>
public static class SentenceInsert
{
    public const double AxisWeight = 1.3;
    public const string NewAxisLabel = "문장";
    public const string NewCardLabel = "문장 장면";

    /// <param name="weight">세기. 없으면 자리 기본값(<see cref="SentenceStrength.DefaultFor"/>). 전제는 늘 1.3 — 고정 슬롯의 전제를 그 값으로 알아본다.</param>
    public static InsertResult Apply(Recipe recipe, WorkbenchMeta meta, WriterTarget target, IReadOnlyList<string> sentences, double? weight = null) =>
        Apply(recipe, meta, target, sentences.Select(s => new Written(s)).ToList(), weight);

    public static InsertResult Apply(Recipe recipe, WorkbenchMeta meta, WriterTarget target, IReadOnlyList<Written> sentences, double? weight = null)
    {
        var items = sentences.Select(s => s with { Text = SentenceGuard.Clean(s.Text) }).Where(s => s.Text.Length > 0)
            .DistinctBy(s => s.Text, StringComparer.Ordinal).ToList();
        if (items.Count == 0) return new InsertResult(0, null);
        var texts = items.Select(s => s.Text).ToList();
        double w = weight ?? SentenceStrength.DefaultFor(target);
        var (placed, shifted) = target switch
        {
            WriteToCard card => (IntoCard(card.Group, texts, w), (int?)null),
            WriteToNewCard bundle => (IntoNewCards(bundle.Bundle, bundle.Label, items, w), null),
            SpreadCard spread => (IntoSiblings(recipe, meta, spread, texts, w), null),
            WriteToAxis axis => (Append(axis.Axis.Tags, texts, w), null),
            WriteToNewAxis newAxis => (Append(NewAxis(recipe, newAxis.Label).Tags, texts, w), null),
            WriteToPremise => IntoPremise(recipe, texts),
            _ => throw new ArgumentOutOfRangeException(nameof(target)),
        };
        foreach (var raw in placed) meta.Pin(raw);
        return new InsertResult(placed.Count, shifted);
    }

    /// <summary>카드 맨 앞의 문장들 뒤, 태그 앞에 넣는다(장면 문장이 먼저 오게).</summary>
    private static List<string> IntoCard(AlternativeGroup group, List<string> texts, double weight)
    {
        int at = 0;
        while (at < group.Tags.Count && BundleTags.IsSentence(group.Tags[at])) at++;
        var placed = new List<string>();
        foreach (var text in texts)
        {
            if (Holds(group.Tags, text)) continue;
            var raw = SentenceAssembler.Weighted(text, weight);
            group.Tags.Insert(at++, raw);
            placed.Add(raw);
        }
        return placed;
    }

    /// <summary>문장마다 카드 하나(문장만, 비중 1). 끝에 붙인다 — 중간에 넣으면 뒤 카드의 이미지 연결 번호가 밀린다.
    /// 이웃 장면(라벨 + 방향)이면 이름은 "라벨 · 방향", 라벨만 있으면 "라벨"(겹치면 "라벨 2"), 없으면 "문장 장면 N".</summary>
    private static List<string> IntoNewCards(AlternativeSlot bundle, string? label, List<Written> items, double weight)
    {
        var placed = new List<string>();
        foreach (var (text, direction) in items)
        {
            if (bundle.Groups.Any(g => Holds(g.Tags, text))) continue;
            var raw = SentenceAssembler.Weighted(text, weight);
            var used = bundle.Groups.Select(g => g.Label);
            var name = label is not { Length: > 0 } ? UniqueLabel(used, NewCardLabel, numbered: true)
                : direction is { Length: > 0 } ? UniqueLabel(used, $"{label}{FamilySeparator}{direction}", numbered: false)
                : UniqueLabel(used, label, numbered: false);   // 표현 제안의 이름(방향 없이)
            var card = new AlternativeGroup { Label = name, Weight = 1 };
            card.Tags.Add(raw);
            bundle.Groups.Add(card);
            placed.Add(raw);
        }
        return placed;
    }

    private const string FamilySeparator = " · ";

    /// <summary>형제 카드: 원래 카드(와 이미 있는 형제들) 바로 뒤에, 문장 하나 + 원래 카드의 태그(문장 아닌 것), 비중은 원래 카드와 같게.
    /// 이름은 바탕 이름 + " · N". 하나 끼울 때마다 뒤 카드들의 이미지 연결·꺼 둔 비중 번호를 민다.</summary>
    private static List<string> IntoSiblings(Recipe recipe, WorkbenchMeta meta, SpreadCard spread, List<string> texts, double weight)
    {
        var (bundle, card) = (spread.Bundle, spread.Card);
        int altOrdinal = recipe.Slots.OfType<AlternativeSlot>().ToList().IndexOf(bundle);
        var baseLabel = BaseLabel(card.Label);
        int at = bundle.Groups.IndexOf(card) + 1;
        if (at == 0) return new List<string>();
        while (at < bundle.Groups.Count && BaseLabel(bundle.Groups[at].Label) == baseLabel) at++;
        var tags = card.Tags.Where(t => !BundleTags.IsSentence(t)).ToList();

        var placed = new List<string>();
        foreach (var text in texts)
        {
            if (bundle.Groups.Any(g => Holds(g.Tags, text))) continue;
            var raw = SentenceAssembler.Weighted(text, weight);
            var sibling = new AlternativeGroup { Label = NextSibling(bundle, baseLabel), Weight = card.Weight };
            sibling.Tags.Add(raw);
            foreach (var t in tags) sibling.Tags.Add(t);
            bundle.Groups.Insert(at, sibling);
            if (altOrdinal >= 0) SceneLinks.OnGroupInserted(meta, altOrdinal, at);
            at++;
            placed.Add(raw);
        }
        return placed;
    }

    /// <summary>같은 장면의 카드들(바탕 이름이 같은 원래 카드와 형제들).</summary>
    public static IReadOnlyList<AlternativeGroup> FamilyOf(AlternativeSlot bundle, AlternativeGroup card)
    {
        var baseLabel = BaseLabel(card.Label);
        return bundle.Groups.Where(g => BaseLabel(g.Label) == baseLabel).ToList();
    }

    /// <summary>"침대 · 3" → "침대". 끝이 " · 숫자"가 아니면 그대로.</summary>
    public static string BaseLabel(string label)
    {
        label ??= "";
        int at = label.LastIndexOf(FamilySeparator, StringComparison.Ordinal);
        return at > 0 && label.Length > at + FamilySeparator.Length && label[(at + FamilySeparator.Length)..].All(char.IsAsciiDigit)
            ? label[..at] : label;
    }

    private static string NextSibling(AlternativeSlot bundle, string baseLabel)
    {
        var used = bundle.Groups.Select(g => g.Label).ToHashSet(StringComparer.Ordinal);
        for (int n = 2; ; n++)
            if (!used.Contains($"{baseLabel}{FamilySeparator}{n}")) return $"{baseLabel}{FamilySeparator}{n}";
    }

    internal static List<string> Append(IList<string> tags, List<string> texts, double weight)
    {
        var placed = new List<string>();
        foreach (var text in texts)
        {
            if (Holds(tags, text)) continue;
            var raw = SentenceAssembler.Weighted(text, weight);
            tags.Add(raw);
            placed.Add(raw);
        }
        return placed;
    }

    /// <summary>같은 글의 문장이 이미 있나(세기는 따지지 않는다 — 세기만 바꿔 다시 넣으면 같은 문장이 둘 생긴다).</summary>
    private static bool Holds(IEnumerable<string> tags, string text) =>
        tags.Any(t => string.Equals(WriterContexts.TextOf(t), text, StringComparison.Ordinal));

    /// <summary>요청으로 지은 축 이름: 공백을 하나로, 길면 앞 15자 + "…". 비었거나 "전제"면(전제 축으로 오해된다) "문장".</summary>
    public static string AxisLabelOf(string request)
    {
        var label = string.Join(' ', (request ?? "").Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));
        if (label.Length == 0 || label == SentenceAssembler.PremiseLabel) return NewAxisLabel;
        return label.Length > MaxAxisLabel ? label[..(MaxAxisLabel - 1)].TrimEnd() + "…" : label;
    }

    private const int MaxAxisLabel = 16;

    private static RandomPoolSlot NewAxis(Recipe recipe, string? label)
    {
        var name = label is { Length: > 0 } && label != SentenceAssembler.PremiseLabel ? label : NewAxisLabel;
        var slot = new RandomPoolSlot
        {
            Label = UniqueLabel(recipe.Slots.Select(s => s.Label), name, numbered: false),
            MinCount = 1, MaxCount = 1, ChancePercent = 100,
        };
        recipe.Slots.Add(slot);
        return slot;
    }

    /// <summary>문장 분석의 전제 자리 규칙: 전제 축이 있으면 거기. 없으면 첫 고정 슬롯의 전제까지 세어 하나면 고정 맨 앞,
    /// 여럿이면 전제 축을 만들고 고정 슬롯의 전제도 그리로 옮긴다(한 줄에 전제가 여럿 나오면 안 된다).</summary>
    private static (List<string> Placed, int? Shifted) IntoPremise(Recipe recipe, List<string> texts)
    {
        var raws = texts.Select(t => SentenceAssembler.Weighted(t, SentenceAssembler.PremiseWeight)).ToList();
        if (recipe.Slots.OfType<RandomPoolSlot>().FirstOrDefault(s => s.Label == SentenceAssembler.PremiseLabel) is { } axis)
            return (Append(axis.Tags, texts, SentenceAssembler.PremiseWeight), null);

        var fixedSlot = recipe.Slots.OfType<FixedSlot>().FirstOrDefault();
        var existing = fixedSlot?.Tags.Where(IsPremiseRaw).ToList() ?? new List<string>();
        var fresh = raws.Where(r => !existing.Contains(r)).ToList();
        if (fresh.Count == 0) return (fresh, null);

        int before = recipe.Slots.Count;
        if (existing.Count + fresh.Count <= 1)
        {
            var target = SentenceAssembler.FirstFixed(recipe);
            target.Tags.Insert(0, fresh[0]);
            return (fresh, ShiftOf(recipe, target, before));
        }
        var premise = SentenceAssembler.PremiseSlot(recipe);
        foreach (var raw in existing)
        {
            fixedSlot!.Tags.Remove(raw);
            premise.Tags.Add(raw);
        }
        foreach (var raw in fresh) premise.Tags.Add(raw);
        return (fresh, ShiftOf(recipe, premise, before));
    }

    /// <summary>새로 생긴 슬롯이 다른 슬롯들 앞에 끼었으면 그 자리.</summary>
    private static int? ShiftOf(Recipe recipe, Slot slot, int countBefore)
    {
        if (recipe.Slots.Count == countBefore) return null;
        int at = recipe.Slots.IndexOf(slot);
        return at < recipe.Slots.Count - 1 ? at : null;
    }

    internal static bool IsPremiseRaw(string raw) =>
        BundleTags.IsSentence(raw) && raw.TrimEnd().EndsWith(":" + SentenceAssembler.PremiseWeight.ToString(System.Globalization.CultureInfo.InvariantCulture) + ")", StringComparison.Ordinal);

    private static string UniqueLabel(IEnumerable<string> used, string baseLabel, bool numbered)
    {
        var set = used.ToHashSet(StringComparer.Ordinal);
        if (!numbered && !set.Contains(baseLabel)) return baseLabel;
        for (int n = numbered ? 1 : 2; ; n++)
            if (!set.Contains($"{baseLabel} {n}")) return $"{baseLabel} {n}";
    }
}
