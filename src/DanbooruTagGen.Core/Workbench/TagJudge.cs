using DanbooruTagGen.Core.Generation;
using DanbooruTagGen.Core.Models;

namespace DanbooruTagGen.Core.Workbench;

/// <summary><see cref="SceneBound"/> = 나온 이미지의 장면 카드에 두고, 모든 이미지에 나왔을 때만 고정.</summary>
public enum TagKind { Excluded, Variation, SceneBound, ByFrequency }

/// <summary>태그 하나의 분류 결과. 빈도와 무관한 규칙(제외·변주)이 먼저고, 나머지는 빈도로 판단한다.</summary>
public sealed record TagClass(TagKind Kind, string? Group, string? ExcludeReason);

/// <summary>태그 하나를 어느 칸에 둘지와 그 이유. <paramref name="ImageIds"/> = 그 태그가 나온 이미지들(장면 카드를 고를 때).</summary>
public sealed record TagPlacement(string Tag, WorkbenchColumn Column, string? Group, IReadOnlyList<string> ImageIds,
    int Count, int Total, string Reason);

/// <summary>분석 결과를 네 칸으로 나눈다(설계 "판단 규칙" 1~3, 7).</summary>
public static class TagJudge
{
    private const string AppearanceReason = "외모";
    private const string BodyTraitReason = "몸 특징";
    private const string BodyGroup = "신체";
    private const string FormatReason = "형식";
    private const string CensorReason = "검열";
    private const string CharacterReason = "작품·캐릭터 이름";
    private const string InsideViewReason = "몸속 보기";

    /// <summary>몸속을 보이는 태그(설계 2026-12-25). x-ray · cross-section은 프로젝트에서 쓰지 않기로 했다(concept-creation-workflow 2026-08-02):
    /// 자주 뽑히면 그림이 이상해지고, 문장이 몸속을 말하면 몸에 구멍처럼 그려진다. 기본은 제외 칸 — 까닭이 보이고, 옮기면 쓸 수 있다.
    /// internal_cumshot은 단부루 위키가 "cross-sectional or x-ray view"로 정의한다(D 작업 조사, docs/picture-expression-research.md 5절).</summary>
    public static readonly IReadOnlySet<string> InsideViewKeys = new HashSet<string>(StringComparer.Ordinal)
        { "x-ray", "cross-section", "anal_cross-section", "internal_cumshot", "uterus", "ovaries", "cervix", "sperm_cell", "ovum", "fertilization", "impregnation" };
    private const string NoGroupText = "기타";

    public static TagClass Classify(string tag, ITagLookup lookup, IReadOnlySet<string> appearanceKeys)
    {
        var key = TagKey.KeyOf(tag);
        var group = WorkbenchRules.EyeExpressionKeys.Contains(key) ? WorkbenchRules.ExpressionGroup : AxisGroups.GroupOf(tag, lookup);
        if (FormatTags.IsFormat(key)) return new(TagKind.Excluded, group, FormatReason);
        if (FormatTags.IsCensor(key)) return new(TagKind.Excluded, group, CensorReason);
        if (InsideViewKeys.Contains(key)) return new(TagKind.Excluded, group, InsideViewReason);
        // 사전 분류로 걸러지지 않던 생김새 · 캐릭터 표식(설계 2026-12-28 R)
        if (WorkbenchRules.IsHairColour(key) || WorkbenchRules.IsFaceLook(key)) return new(TagKind.Excluded, group, AppearanceReason);
        if (WorkbenchRules.IsCharacterMark(key)) return new(TagKind.Excluded, group, BodyTraitReason);
        if (group is not null && WorkbenchRules.ExcludedGroups.Contains(group))
            return new(TagKind.Excluded, group, group is "머리" or "눈" ? AppearanceReason : group);
        if (appearanceKeys.Contains(key)) return new(TagKind.Excluded, group, AppearanceReason);
        if (group == BodyGroup && WorkbenchRules.IsBodyTrait(key)) return new(TagKind.Excluded, group, BodyTraitReason);
        if (group is not null && WorkbenchRules.VariationGroupsInOrder.Contains(group)) return new(TagKind.Variation, group, null);
        if (group is not null && WorkbenchRules.SceneBoundGroups.Contains(group) || WorkbenchRules.IsClothingState(key)) return new(TagKind.SceneBound, group, null);
        return new(TagKind.ByFrequency, group, null);
    }

    /// <summary>캐릭터 쪽에서 정할 생김새(머리 · 눈 · 머리 모양 · 몸 특징)인가. 레시피에 넣지 않고, 그림 읽기에 줄 참고 태그에서도 뺀다.</summary>
    public static bool IsCharacterLook(string tag, ITagLookup lookup, IReadOnlySet<string> appearanceKeys) =>
        Classify(tag, lookup, appearanceKeys) is { Kind: TagKind.Excluded, ExcludeReason: AppearanceReason or BodyTraitReason };

    /// <param name="parts">옷 · 부가 요소를 어떻게 쓸지(설계 2026-12-28 Q). 빼면 <see cref="SplitSettings.Parts"/>, 그것도 없으면 둘 다 그림대로(예전 그대로) —
    /// 짐작은 레시피(켜진 축)를 아는 쪽(<see cref="WorkbenchAssembler.Resplit"/>)이 한다.</param>
    public static IReadOnlyList<TagPlacement> Judge(IReadOnlyList<AnalyzedImage> images, SplitSettings settings, ITagLookup lookup,
        IReadOnlySet<string> appearanceKeys, ConceptParts? parts = null)
    {
        parts ??= settings.Parts ?? ConceptParts.AsPictures;
        int total = images.Count;
        int fixedMin = WorkbenchRules.FixedMinCount(total, settings.FixedRatio);
        int conceptMin = WorkbenchRules.FixedMinCount(total, ConceptParts.ConceptRatio);
        var general = CollectAbove(images, img => img.General, settings.Threshold);
        var character = CollectAbove(images, img => img.Character, WorkbenchRules.CharacterThreshold);
        var breast = new BreastRule(images, settings);

        var result = new List<TagPlacement>();
        foreach (var (tag, ids) in general)
        {
            if (BreastRule.Covers(TagKey.KeyOf(tag)) && JudgeBreast(tag, ids, total, breast, lookup) is { } placed)
            {
                result.Add(placed);
                continue;
            }
            var c = Classify(tag, lookup, appearanceKeys);
            int k = ids.Count;
            if (c.Kind is TagKind.SceneBound or TagKind.ByFrequency && ConceptParts.PartOf(tag, c.Group) is { } part && parts.Of(part) is var use and not PartUse.Picture)
            {
                result.Add(PartPlacement(tag, c.Group, ids, total, part, use, conceptMin));
                continue;
            }
            result.Add(c.Kind switch
            {
                TagKind.Excluded => new(tag, WorkbenchColumn.Excluded, c.Group, ids, k, total, $"{c.ExcludeReason} → 제외"),
                TagKind.Variation => new(tag, WorkbenchColumn.Variation, c.Group, ids, k, total, $"{c.Group} → 변주"),
                TagKind.SceneBound when k >= total => new(tag, WorkbenchColumn.Fixed, c.Group, ids, k, total, FrequencyReason(total, k, c.Group, "고정")),
                TagKind.SceneBound => new(tag, WorkbenchColumn.Scene, c.Group, ids, k, total, FrequencyReason(total, k, c.Group, "장면")),
                _ when k >= fixedMin => new(tag, WorkbenchColumn.Fixed, c.Group, ids, k, total, FrequencyReason(total, k, c.Group, "고정")),
                _ => new(tag, WorkbenchColumn.Scene, c.Group, ids, k, total, FrequencyReason(total, k, c.Group, "장면")),
            });
        }
        foreach (var (tag, ids) in character)
            if (!general.ContainsKey(tag))
                result.Add(new(tag, WorkbenchColumn.Excluded, null, ids, ids.Count, total, $"{CharacterReason} → 제외"));

        return result
            .OrderBy(p => p.Column)
            .ThenByDescending(p => p.Count)
            .ThenBy(p => p.Tag, StringComparer.Ordinal)
            .ToList();
    }

    /// <summary>가슴 크기·breasts(<see cref="BreastRule"/>). 가슴 컨셉이 아니면 제외, 가슴 컨셉이면 크기는 이미지마다 가장 확실한 것만
    /// 그 장면에(모든 이미지면 고정). null = 일반 규칙으로(가슴 컨셉의 breasts).</summary>
    private static TagPlacement? JudgeBreast(string tag, List<string> ids, int total, BreastRule breast, ITagLookup lookup)
    {
        var group = AxisGroups.GroupOf(tag, lookup);
        if (!breast.IsConcept) return new(tag, WorkbenchColumn.Excluded, group, ids, ids.Count, total, breast.NotConceptReason);
        if (!BreastRule.IsSize(TagKey.KeyOf(tag))) return null;
        var best = ids.Where(id => breast.BestSizeOf(id) == tag).ToList();
        if (best.Count == 0) return new(tag, WorkbenchColumn.Excluded, group, ids, ids.Count, total, BreastRule.NotMostCertainReason);
        int k = best.Count;
        return k >= total
            ? new(tag, WorkbenchColumn.Fixed, group, best, k, total, FrequencyReason(total, k, group, "고정"))
            : new(tag, WorkbenchColumn.Scene, group, best, k, total, FrequencyReason(total, k, group, "장면"));
    }

    /// <summary>옷 · 부가 요소를 컨셉 것 · 빼기로 고른 칸의 태그: 컨셉 것은 절반 이상의 그림에 나왔으면 고정(모든 줄에 같게), 아니면 제외. 빼기는 제외.</summary>
    private static TagPlacement PartPlacement(string tag, string? group, List<string> ids, int total, ConceptPart part, PartUse use, int conceptMin)
    {
        int k = ids.Count;
        string name = ConceptParts.NameOf(part);
        if (use == PartUse.Leave) return new(tag, WorkbenchColumn.Excluded, group, ids, k, total, $"{name}(빼기) → 제외");
        return k >= conceptMin
            ? new(tag, WorkbenchColumn.Fixed, group, ids, k, total, $"{total}장 중 {k}장 · {name}(컨셉 것) → 고정")
            : new(tag, WorkbenchColumn.Excluded, group, ids, k, total, $"{total}장 중 {k}장 · {name}(컨셉 것, 절반 미만) → 제외");
    }

    /// <summary>이름이 <see cref="WorkbenchRules.AppearancePoolNames"/>인 풀 후보의 판정 키 집합.</summary>
    public static IReadOnlySet<string> AppearanceKeys(IEnumerable<Pool> pools)
    {
        var keys = new HashSet<string>(StringComparer.Ordinal);
        foreach (var pool in pools)
        {
            if (!WorkbenchRules.AppearancePoolNames.Contains(pool.Name)) continue;
            keys.UnionWith(CandidateKeys.Collect(pool.Candidates));
        }
        return keys;
    }

    private static string FrequencyReason(int total, int count, string? group, string column) =>
        $"{total}장 중 {count}장 · {group ?? NoGroupText} → {column}";

    /// <summary>태그 → 그 태그가 기준을 넘은 이미지 Id들(이미지 순서). 순서를 지켜야 판단 결과가 매번 같다.</summary>
    private static Dictionary<string, List<string>> CollectAbove(IReadOnlyList<AnalyzedImage> images,
        Func<AnalyzedImage, Dictionary<string, float>> scores, float threshold)
    {
        var map = new Dictionary<string, List<string>>(StringComparer.Ordinal);
        foreach (var img in images)
            foreach (var (tag, score) in scores(img))
            {
                if (score <= threshold) continue;
                if (!map.TryGetValue(tag, out var ids)) map[tag] = ids = new List<string>();
                ids.Add(img.Id);
            }
        return map;
    }
}
