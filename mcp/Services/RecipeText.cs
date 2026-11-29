using System.Text;
using DanbooruTagGen.Core.Generation;
using DanbooruTagGen.Core.Models;

namespace DanbooruTagGen.Mcp.Services;

/// <summary>레시피·슬롯을 짧은 글로 쓰고, 레시피가 쓰는 태그를 모은다.</summary>
public static class RecipeText
{
    /// <summary>슬롯이 참조하는 풀 id(주 풀 + 추가 풀).</summary>
    public static IEnumerable<string> PoolIds(Slot slot) => slot is RandomPoolSlot r
        ? r.ExtraPoolIds.Prepend(r.PoolId).Where(id => !string.IsNullOrEmpty(id)).Distinct()
        : [];

    /// <summary>슬롯에 직접 적힌 문자열(풀 제외).</summary>
    public static IEnumerable<string> Inline(Slot slot) => slot switch
    {
        FixedSlot f => f.Tags,
        RandomPoolSlot r => r.Tags,
        AlternativeSlot a => a.Groups.SelectMany(g => g.Tags),
        _ => [],
    };

    public static IEnumerable<string> PoolTags(Slot slot, IReadOnlyDictionary<string, Pool> pools) =>
        PoolIds(slot).SelectMany(id => pools.TryGetValue(id, out var p) ? p.Candidates : Enumerable.Empty<string>());

    /// <summary>레시피가 낼 수 있는 모든 조각의 판정 키(풀·표식 포함).</summary>
    public static HashSet<string> Keys(Recipe recipe, IReadOnlyDictionary<string, Pool> pools) =>
        TagKey.KeySet(recipe.Slots.SelectMany(s => Inline(s).Concat(PoolTags(s, pools))));

    public static string SlotLine(int index, Slot slot, IReadOnlyDictionary<string, Pool> pools)
    {
        var sb = new StringBuilder($"[{index}] ");
        var off = slot.IsEnabled ? "" : " (꺼짐)";
        switch (slot)
        {
            case FixedSlot f:
                sb.Append($"fixed {f.Label}{off}: {string.Join(", ", f.Tags)}");
                break;
            case RandomPoolSlot r:
                sb.Append($"randomPool {r.Label}{off} {r.MinCount}~{r.MaxCount}개");
                if (r.ChancePercent != 100) sb.Append($" · {r.ChancePercent}%");
                foreach (var id in PoolIds(r)) sb.Append(" · 풀 ").Append(PoolName(id, pools));
                if (r.Tags.Count > 0) sb.Append(": ").Append(string.Join(", ", r.Tags));
                break;
            case AlternativeSlot a:
                sb.Append($"alternative {a.Label}{off} {a.Groups.Count}그룹");
                for (int g = 0; g < a.Groups.Count; g++)
                    sb.Append($"\n    ({g}) {GroupLine(a.Groups[g])}");
                break;
        }
        return sb.ToString();
    }

    public static string GroupLine(AlternativeGroup g) => $"{g.Label} ×{g.Weight}: {string.Join(", ", g.Tags)}";

    public static string PoolName(string id, IReadOnlyDictionary<string, Pool> pools) =>
        pools.TryGetValue(id, out var p) ? $"{p.Name}({id})" : $"⚠ 없는 풀({id})";
}
