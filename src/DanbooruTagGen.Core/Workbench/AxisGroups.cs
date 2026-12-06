using DanbooruTagGen.Core.Generation;

namespace DanbooruTagGen.Core.Workbench;

/// <summary>태그·후보 문자열의 분류(17개 그룹 키워드). 사전의 별칭에서 찾는다.</summary>
public static class AxisGroups
{
    /// <summary>후보 문자열의 분류. 추첨 가중치·강조 괄호를 벗기고, 여러 조각이면 분류가 있는 첫 조각을 쓴다.
    /// 분류가 없으면 null.</summary>
    public static string? GroupOf(string raw, ITagLookup lookup)
    {
        foreach (var f in TagKey.Split(raw))
        {
            if (f.IsImplied) continue;
            if (lookup.Lookup(f.Key) is { } tag && TagGroupKeywords.FromAliases(tag.Aliases) is { } group) return group;
        }
        return null;
    }

    /// <summary>축(랜덤 슬롯)의 후보 전체 — 생성기가 보는 그대로(직접 후보 + 붙은 공용 풀, 중복 제외).
    /// 생성기의 함수는 엔진 내부라 작업대 화면이 같은 결과를 쓰도록 여기서 열어 둔다.</summary>
    public static IReadOnlyList<string> CandidatesOf(Models.RandomPoolSlot slot, IReadOnlyDictionary<string, Models.Pool> pools) =>
        WildcardGenerator.ResolveCandidates(slot, pools);

    /// <summary>후보들의 분류 중 가장 많은 것(분류 없음은 세지 않음). 동률이면 후보 순서상 먼저 나온 분류.
    /// 축(랜덤 슬롯)이 무슨 축인지 라벨 대신 내용으로 알아낼 때 쓴다.</summary>
    public static string? MajorityGroup(IEnumerable<string> candidates, ITagLookup lookup)
    {
        var counts = new Dictionary<string, int>(StringComparer.Ordinal);
        var order = new List<string>();
        foreach (var raw in candidates)
        {
            if (GroupOf(raw, lookup) is not { } g) continue;
            if (counts.TryGetValue(g, out int n)) counts[g] = n + 1;
            else { counts[g] = 1; order.Add(g); }
        }
        string? best = null;
        foreach (var g in order)
            if (best is null || counts[g] > counts[best]) best = g;
        return best;
    }
}
