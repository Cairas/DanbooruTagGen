using DanbooruTagGen.Core.Generation;
using DanbooruTagGen.Core.Models;
using DanbooruTagGen.Core.Tags;

namespace DanbooruTagGen.Core.Workbench;

/// <summary>축에 붙일 만한 공용 풀. <paramref name="Overlap"/> = 분석한 태그와 겹치는 후보 수.</summary>
public sealed record PoolSuggestion(Pool Pool, int Overlap, string? MajorityGroup);

/// <summary>추천 공급원. 지금은 로컬(사전·풀·모순 규칙)뿐이고, 온라인 공급원은 나중에 같은 모양으로 더한다.</summary>
public interface IRecommendationSource
{
    IReadOnlyList<PoolSuggestion> SuggestPools(string axisGroup, IReadOnlySet<string> analyzedKeys, bool allowNsfw, int limit = 5);

    IReadOnlyList<Tag> SuggestTags(string group, IReadOnlySet<string> presentKeys, IReadOnlyCollection<string> fixedTags, bool allowNsfw, int limit = 8);
}

/// <summary>로컬 추천. 인터넷을 쓰지 않는다.</summary>
public sealed class LocalRecommender(IReadOnlyList<Pool> pools, TagDatabase tags, ConflictRules conflicts) : IRecommendationSource
{
    /// <summary>후보 거르기 전에 사전에서 넉넉히 꺼내는 배수(그룹 일치·모순 거르기로 많이 빠진다).</summary>
    private const int ScanFactor = 50;

    private readonly Dictionary<string, string?> _poolGroups = new(StringComparer.Ordinal);

    public IReadOnlyList<PoolSuggestion> SuggestPools(string axisGroup, IReadOnlySet<string> analyzedKeys, bool allowNsfw, int limit = 5) =>
        pools
            .Where(p => allowNsfw || !p.Name.Contains(WorkbenchRules.NsfwPoolMarker, StringComparison.Ordinal))
            .Select(p => (Pool: p, Group: GroupOf(p)))
            .Where(x => x.Group == axisGroup)
            .Select(x => new PoolSuggestion(x.Pool, CandidateKeys.Collect(x.Pool.Candidates).Count(analyzedKeys.Contains), x.Group))
            .OrderByDescending(s => s.Overlap)
            .ThenByDescending(s => s.Pool.Candidates.Count)
            .Take(limit)
            .ToList();

    public IReadOnlyList<Tag> SuggestTags(string group, IReadOnlySet<string> presentKeys, IReadOnlyCollection<string> fixedTags, bool allowNsfw, int limit = 8)
    {
        // 고정 띠가 이미 모순이면 모든 태그가 "모순"으로 걸려 추천이 텅 빈다 — 그때는 모순으로 거르지 않는다.
        bool fixedAlreadyConflicts = conflicts.HasConflict(fixedTags);
        return tags
            .TopByPostCount(limit * ScanFactor, t =>
                TagGroupKeywords.FromAliases(t.Aliases) == group
                && !presentKeys.Contains(TagKey.KeyOf(t.Name))
                && (allowNsfw || !t.IsNsfw))
            .Where(t => fixedAlreadyConflicts || !conflicts.HasConflict(fixedTags.Append(t.Name)))
            .Take(limit)
            .ToList();
    }

    /// <summary>레시피·분석 태그에 성인 태그가 하나라도 있으면 성인 풀·태그도 추천한다(일반 컨셉에 성인 추천이 섞이지 않게).</summary>
    public static bool HasNsfw(IEnumerable<string> raws, ITagLookup lookup) =>
        raws.Any(raw => CandidateKeys.Of(raw).Any(k => lookup.Lookup(k) is { IsNsfw: true }));

    private string? GroupOf(Pool pool)
    {
        if (!_poolGroups.TryGetValue(pool.Id, out var group))
            _poolGroups[pool.Id] = group = AxisGroups.MajorityGroup(pool.Candidates, tags);
        return group;
    }
}
