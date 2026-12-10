namespace DanbooruTagGen.Core.Meaning;

/// <summary>뜻 색인에서 질문과 가까운 것 찾기.</summary>
public static class MeaningSearch
{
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
