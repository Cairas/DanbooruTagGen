using DanbooruTagGen.Core.Generation;
using DanbooruTagGen.Core.Models;
using DanbooruTagGen.Core.Workbench.Writing;

namespace DanbooruTagGen.Core.Meaning;

/// <summary>뜻 색인에서 질문과 가까운 것 찾기.</summary>
public static class MeaningSearch
{
    /// <summary>풀 라이브러리 뜻 검색에 넣을 풀 글: <c>"{이름} | {후보 앞 30개, …}"</c>. 후보는 추첨 가중치 · 문장 가중치 · 밑줄을 걷는다.</summary>
    public static string PoolText(Pool pool)
    {
        var candidates = pool.Candidates
            .Select(raw => WriterContexts.TextOf(TagKey.ParsePickWeight(raw).Body).Replace('_', ' ').Trim())
            .Where(t => t.Length > 0).Take(PoolCandidates).ToList();
        return candidates.Count == 0 ? pool.Name.Trim() : pool.Name.Trim() + " | " + string.Join(", ", candidates);
    }

    private const int PoolCandidates = 30;

    /// <summary>풀 뜻 검색의 기준(보정 2026-12-11, CPU 모델, 가짜 풀 14개 · 한국어 질문 10개): 맞는 풀 0.40~0.68, 가장 높은 틀린 풀 최대 0.53.
    /// 고정 기준 하나로는 못 가르고, "0.40 이상 · 1등과 0.08 안"이면 10개 모두 맞는 풀만 남았다.</summary>
    public const double PoolAt = 0.40, PoolMargin = 0.08;
    public const int PoolLimit = 8;

    /// <summary>점수 큰 순으로 <paramref name="at"/> 이상이면서 1등과 <paramref name="margin"/> 안인 것, 많아야 <paramref name="limit"/>개.</summary>
    public static IReadOnlyList<(T Item, double Score)> Pick<T>(IEnumerable<(T Item, double Score)> scored, double at, double margin, int limit)
    {
        var sorted = scored.OrderByDescending(s => s.Score).ToList();
        if (sorted.Count == 0) return Array.Empty<(T, double)>();
        double floor = Math.Max(at, sorted[0].Score - margin);
        return sorted.TakeWhile(s => s.Score >= floor).Take(limit).ToList();
    }

    /// <summary>점수 큰 순 <paramref name="k"/>개. <paramref name="keep"/>이 false인 열쇠는 건너뛴다. 질문 벡터는 색인과 같은 차원으로 정규화해 넘긴다.</summary>
    public static IReadOnlyList<(string Key, double Score)> Top(float[] query, MeaningIndex index, int k, Func<string, bool>? keep = null)
    {
        if (k <= 0) return Array.Empty<(string, double)>();
        var best = new PriorityQueue<(string Key, double Score), double>(k + 1);
        for (int i = 0; i < index.Keys.Count; i++)
        {
            var key = index.Keys[i];
            var score = MeaningMath.Cosine(query, index.Vectors[i]);
            if (best.Count == k && score <= best.Peek().Score) continue;
            if (keep is not null && !keep(key)) continue;
            best.Enqueue((key, score), score);
            if (best.Count > k) best.Dequeue();
        }
        var result = new List<(string Key, double Score)>(best.Count);
        while (best.Count > 0) result.Add(best.Dequeue());
        result.Reverse();
        return result;
    }
}
