using DanbooruTagGen.Core.Generation;
using DanbooruTagGen.Core.Models;
using DanbooruTagGen.Core.Workbench.Reading;

namespace DanbooruTagGen.Core.Workbench;

/// <summary>옷 · 부가 요소를 컨셉에서 어떻게 쓸지(사용자 지적 2026-12-28 Q — "의상과 부가적인 것이 컨셉의 일원인지, 빼야 할지 넣어야 할지 AI가 보기에 모호하다").
/// 저장 파일에 숫자로 남으므로 값을 바꾸지 않는다.</summary>
public enum PartUse
{
    /// <summary>컨셉 것: 모든 줄에 같게 — 절반 이상의 그림에 나온 태그는 고정, 나머지는 제외. 문장은 고정 태그와 같은 낱말로.</summary>
    Concept = 1,
    /// <summary>그림대로: 그림마다 그 장면 카드에(예전 그대로).</summary>
    Picture = 2,
    /// <summary>빼기: 카드에도 문장에도 넣지 않는다(옷 축 · 캐릭터 쪽에서 정한다). 벗은 정도(<see cref="WorkbenchRules.IsUndressState"/>)는 그림대로 남는다.</summary>
    Leave = 3,
}

public enum ConceptPart
{
    /// <summary>옷 · 장신구(사전 '의상' — 벗은 정도는 빼고).</summary>
    Clothing,
    /// <summary>부가 요소: 소품 · 도구(사전 '소품' · '도구')와 몸 장식(<see cref="WorkbenchRules.IsBodyDecoration"/>).</summary>
    Extras,
}

/// <summary>컨셉 것으로 고른 칸의 고정 태그 낱말(", "로 이음) — 장면 문장 · 전제가 같은 말로 쓰게. 비면 그 칸은 그림대로처럼 묻는다.</summary>
public sealed record ConceptWords(string Clothing, string Extras)
{
    public static ConceptWords None { get; } = new("", "");

    /// <summary>컨셉 핵심(설계 2026-12-30 AN, <see cref="ConceptParts.CoreOf"/>): 장면 문장이 가장 또렷하게 · 가장 많은 낱말로 보여 줄 것. 없으면 빈 글.</summary>
    public string Core { get; init; } = "";
}

/// <summary>옷 · 부가 요소를 어떻게 쓸지. <see cref="SplitSettings.Parts"/>에 남고, 비어 있으면(<c>null</c>) 그때마다 짐작한다(<see cref="Guess"/>).</summary>
public sealed record ConceptParts(PartUse Clothing, PartUse Extras)
{
    /// <summary>예전 그대로(둘 다 그림대로).</summary>
    public static ConceptParts AsPictures { get; } = new(PartUse.Picture, PartUse.Picture);

    /// <summary>그림마다 그 칸 태그 가운데 여러 그림에 같이 나온 것의 몫이 이만큼이면 컨셉 것으로 짐작한다 — 늘 차는 초커 하나만 같고 옷은 다른 그림 모음은 그림대로.</summary>
    internal const double SameShare = 0.7;

    /// <summary>그 칸 태그가 있는 그림이 이만큼은 되어야 컨셉 것으로 짐작한다(벗은 그림이 많으면 고정한 옷이 그 카드의 nude와 부딪힌다).</summary>
    internal const double ShownShare = 0.8;

    /// <summary>컨셉 것: 이만큼 이상의 그림에 나온 태그만 고정, 나머지는 제외.</summary>
    internal const double ConceptRatio = 0.5;

    public PartUse Of(ConceptPart part) => part == ConceptPart.Clothing ? Clothing : Extras;

    /// <summary>빼기로 고른 칸 — 장면 문장 · 고치기 · JoyCaption 질문이 그 칸을 쓰지 않게 한다.</summary>
    public Elsewhere Elsewhere =>
        (Clothing == PartUse.Leave ? Elsewhere.Clothing : Elsewhere.None) | (Extras == PartUse.Leave ? Elsewhere.Props : Elsewhere.None);

    public static string NameOf(ConceptPart part) => part == ConceptPart.Clothing ? "옷" : "부가 요소";

    /// <summary>태그가 어느 칸인가(어느 칸도 아니면 null). 벗은 정도는 어느 칸도 아니다 — 늘 그림대로.</summary>
    public static ConceptPart? PartOf(string tag, string? group)
    {
        var key = TagKey.KeyOf(tag);
        if (WorkbenchRules.IsUndressState(key)) return null;
        return WorkbenchRules.IsBodyDecoration(key) ? ConceptPart.Extras : GroupPart(group);
    }

    /// <summary>사전 분류가 맡는 칸(몸 장식 · 벗은 정도는 낱말로 따로 가른다).</summary>
    private static ConceptPart? GroupPart(string? group) => group switch
    {
        "의상" => ConceptPart.Clothing,
        "소품" or "도구" => ConceptPart.Extras,
        _ => null,
    };

    public static ConceptPart? PartOf(string tag, ITagLookup lookup) => PartOf(tag, AxisGroups.GroupOf(tag, lookup));

    /// <summary>지금 쓸 값: 고른 것, 고른 적이 없으면 짐작.</summary>
    public static ConceptParts For(Recipe recipe, WorkbenchMeta meta, WorkbenchContext ctx) => meta.Settings.Parts ?? Guess(recipe, meta, ctx);

    public static ConceptParts Guess(Recipe recipe, WorkbenchMeta meta, WorkbenchContext ctx)
    {
        var (clothing, extras) = GuessWhy(recipe, meta, ctx);
        return new(clothing.Use, extras.Use);
    }

    /// <summary>두 칸의 짐작과 까닭(<see cref="GuessOf"/>)을 한 번에: 켜진 축과 그림 태그를 한 번만 훑고, 같은 태그는 그림이 몇 장이든 한 번만 가른다 —
    /// 짐작은 [문제 있는 줄 모두 고치기] 등에서 줄마다 화면 스레드에서 돈다(설계 2026-12-28 AE: 칸마다 그림마다 사전을 찾아 그림 300장에서 한 번 17ms).</summary>
    public static ((PartUse Use, string Why) Clothing, (PartUse Use, string Why) Extras) GuessWhy(Recipe recipe, WorkbenchMeta meta, WorkbenchContext ctx)
    {
        var axes = AxisParts(recipe, ctx);
        (List<HashSet<string>> Clothing, List<HashSet<string>> Extras)? sets = null;
        (PartUse Use, string Why) Of(ConceptPart part)
        {
            if (axes.TryGetValue(part, out var label)) return (PartUse.Leave, $"켜진 축 「{label}」이(가) {NameOf(part)}을(를) 줄마다 고르니 빼기로 짐작했습니다");
            sets ??= PictureSets(meta, ctx);
            var (use, why, total, shown) = ByPictures(part, part == ConceptPart.Clothing ? sets.Value.Clothing : sets.Value.Extras);
            if (part != ConceptPart.Clothing) return (use, why);
            return (PartUse.Leave, use == PartUse.Concept
                ? $"그림 {total}장 중 {shown}장에 옷이 있고 대부분 같지만 참고 캐릭터의 옷일 수 있어 빼기로 두었습니다 — 컨셉 옷이면 '컨셉 것'으로 바꾸세요"
                : ClothingLeft);
        }
        return (Of(ConceptPart.Clothing), Of(ConceptPart.Extras));
    }

    /// <summary>한 칸의 짐작과 까닭(첫 창에 보인다). 켜진 축이 그 칸이면 빼기(축이 줄마다 고르니 카드 · 문장의 것과 부딪힌다).
    /// 옷은 그 밖에도 늘 빼기다(설계 2026-12-28 R — 사용자 "캐릭터의 의상을 그리게 되어서 아쉬움": 참고 그림의 옷은 그 캐릭터의 것이기 쉽고, 캐릭터 설정에 복장이 따로 있다) —
    /// 아래 판단이 컨셉 것이면 그렇게 바꾸라는 말만 까닭에 단다. 부가 요소는 그림 대부분(<see cref="ShownShare"/>)에 그 칸이 있고
    /// 그림마다 그 칸 태그의 대부분(<see cref="SameShare"/>)이 절반 이상의 그림에 같이 나오면 컨셉 것, 아니면 그림대로. 두 칸 모두 필요하면 <see cref="GuessWhy"/>.</summary>
    public static (PartUse Use, string Why) GuessOf(ConceptPart part, Recipe recipe, WorkbenchMeta meta, WorkbenchContext ctx)
    {
        var (clothing, extras) = GuessWhy(recipe, meta, ctx);
        return part == ConceptPart.Clothing ? clothing : extras;
    }

    /// <summary>옷을 빼기로 둔 까닭(같은 옷 모음이 아닐 때).</summary>
    public const string ClothingLeft = "참고 그림의 옷은 캐릭터 쪽에서 정하도록 빼기로 두었습니다";

    /// <summary>칸 → 그 칸을 고르는 첫 켜진 축의 이름(후보 분류 중 가장 많은 것으로 가른다).</summary>
    private static Dictionary<ConceptPart, string> AxisParts(Recipe recipe, WorkbenchContext ctx)
    {
        var found = new Dictionary<ConceptPart, string>();
        foreach (var slot in recipe.Slots.OfType<RandomPoolSlot>().Where(s => s.IsEnabled))
        {
            if (found.Count == 2) break;
            if (GroupPart(AxisGroups.MajorityGroup(WildcardGenerator.ResolveCandidates(slot, ctx.PoolsById), ctx.Lookup)) is { } part) found.TryAdd(part, slot.Label);
        }
        return found;
    }

    /// <summary>그림마다 칸별 태그(기준을 넘은 것). 나누기(TagJudge)가 빼는 것(생김새 · 형식 등)은 세지 않는다. 같은 태그는 한 번만 가른다.</summary>
    private static (List<HashSet<string>> Clothing, List<HashSet<string>> Extras) PictureSets(WorkbenchMeta meta, WorkbenchContext ctx)
    {
        float threshold = meta.Settings.Threshold;
        var partOf = new Dictionary<string, ConceptPart?>(StringComparer.Ordinal);
        var clothing = new List<HashSet<string>>(meta.Images.Count);
        var extras = new List<HashSet<string>>(meta.Images.Count);
        foreach (var image in meta.Images)
        {
            var c = new HashSet<string>(StringComparer.Ordinal);
            var e = new HashSet<string>(StringComparer.Ordinal);
            foreach (var (tag, score) in image.General)
            {
                if (!(score > threshold)) continue;
                if (!partOf.TryGetValue(tag, out var part))
                    partOf[tag] = part = PartOf(tag, ctx.Lookup) is { } p && TagJudge.Classify(tag, ctx.Lookup, ctx.AppearanceKeys).Kind != TagKind.Excluded ? p : null;
                if (part == ConceptPart.Clothing) c.Add(tag);
                else if (part == ConceptPart.Extras) e.Add(tag);
            }
            clothing.Add(c);
            extras.Add(e);
        }
        return (clothing, extras);
    }

    /// <summary>그림만 보고 한 짐작: 컨셉 것 또는 그림대로와 그 까닭, 그림 수 · 그 칸이 있는 그림 수. <paramref name="sets"/>: 그림마다 그 칸 태그.</summary>
    private static (PartUse Use, string Why, int Total, int Shown) ByPictures(ConceptPart part, List<HashSet<string>> sets)
    {
        string name = NameOf(part);
        int total = sets.Count, shown = sets.Count(s => s.Count > 0);
        if (shown < 2) return (PartUse.Picture, shown == 0 ? $"그림에 {name} 태그가 없어 그림대로로 두었습니다" : $"{name}이(가) 있는 그림이 한 장뿐이라 그림대로로 두었습니다", total, shown);
        int min = WorkbenchRules.FixedMinCount(total, ConceptRatio);
        var common = sets.SelectMany(s => s).GroupBy(t => t, StringComparer.Ordinal).Where(g => g.Count() >= min).Select(g => g.Key).ToHashSet(StringComparer.Ordinal);
        double same = sets.Where(s => s.Count > 0).Average(s => s.Count(common.Contains) / (double)s.Count);
        if (shown >= Math.Ceiling(total * ShownShare) && same >= SameShare)
            return (PartUse.Concept, $"그림 {total}장 중 {shown}장에 {name}이(가) 있고 대부분 같아 컨셉 것으로 짐작했습니다", total, shown);
        return (PartUse.Picture, shown < Math.Ceiling(total * ShownShare)
            ? $"{name}이(가) 있는 그림이 {total}장 중 {shown}장이라 그림대로로 짐작했습니다"
            : $"그림마다 {name}이(가) 달라 그림대로로 짐작했습니다", total, shown);
    }

    /// <summary>컨셉 것으로 고른 칸의 켜진 고정 태그 낱말(<see cref="TagHints.Words"/>). 컨셉 것이 아닌 칸은 빈 글.</summary>
    public static ConceptWords WordsOf(Recipe recipe, ConceptParts parts, ITagLookup lookup)
    {
        if (parts.Clothing != PartUse.Concept && parts.Extras != PartUse.Concept) return ConceptWords.None;
        var fixedTags = recipe.Slots.OfType<FixedSlot>().Where(s => s.IsEnabled).SelectMany(s => s.Tags).Where(t => !BundleTags.IsSentence(t)).ToList();
        string Words(ConceptPart part) => parts.Of(part) != PartUse.Concept ? ""
            : TagHints.Words(fixedTags.Where(t => PartOf(t, lookup) == part), _ => false);
        return new(Words(ConceptPart.Clothing), Words(ConceptPart.Extras));
    }

    /// <summary>컨셉 핵심으로 싣는 낱말의 수 — 많으면 "가장 또렷하게"가 흐려진다.</summary>
    public const int MostCore = 6;

    /// <summary>핵심이 아닌 분류: 사람 수 · 장소(문장 끝에 따로 묻는다) · 형식 · 품질 · 생김새.</summary>
    private static readonly HashSet<string> NotCoreGroups = new(StringComparer.Ordinal) { "인원", "배경", "형식", "품질", "머리", "눈" };

    /// <summary>컨셉 핵심(설계 2026-12-30 AN — 사용자: "그림에 대한 표현으로 컨셉을 더 잘 표현"): 켜진 고정 태그 가운데 장면이 보여 줄 것을 낱말로
    /// (<see cref="TagHints.Words"/>), 레시피 순서로 많아야 <see cref="MostCore"/>개. 빼는 것: 옷 · 부가 요소(칸마다 따로 묻는다) · 벗은 정도 · 사람 수 · 장소 ·
    /// 형식 · 품질 · 생김새 · 몸속 보기(<see cref="TagJudge.Classify"/>가 빼는 것) · 등급, 켜진 축이 고르는 칸(<paramref name="elsewhere"/> — 표정 · 시점 · 포즈 · 체위).
    /// 남는 것이 없으면 빈 글 — 질문은 예전 그대로다.</summary>
    public static string CoreOf(Recipe recipe, WorkbenchContext ctx, Elsewhere elsewhere)
    {
        bool NotCore(string key)
        {
            if (TagHints.IsCount(key) || WorkbenchRules.IsUndressState(key) || WorkbenchRules.IsClothingState(key)) return true;
            var cls = TagJudge.Classify(key, ctx.Lookup, ctx.AppearanceKeys);
            if (cls.Kind == TagKind.Excluded || PartOf(key, cls.Group) is not null) return true;
            return cls.Group switch
            {
                null => false,
                "표정" => elsewhere.HasFlag(Elsewhere.Expression),
                "시점" => elsewhere.HasFlag(Elsewhere.Viewpoint),
                "포즈" => elsewhere.HasFlag(Elsewhere.Pose),
                "체위" => elsewhere.HasFlag(Elsewhere.Position),
                var group => NotCoreGroups.Contains(group),
            };
        }
        var fixedTags = recipe.Slots.OfType<FixedSlot>().Where(s => s.IsEnabled).SelectMany(s => s.Tags);
        return TagHints.Words(fixedTags, NotCore, MostCore);
    }

    /// <summary>빼기로 고른 칸의 태그인가 — 문장에 줄 태그 힌트에서 뺀다(연 레시피의 고정에 남은 옷 등).</summary>
    public bool Leaves(string tag, ITagLookup lookup) => PartOf(tag, lookup) is { } part && Of(part) == PartUse.Leave;
}
