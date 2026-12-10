using DanbooruTagGen.Core.Meaning;

namespace DanbooruTagGen.Core.Workbench.Writing;

/// <summary>후보와 뜻이 거의 같은 문장 하나. <see cref="Existing"/>: 레시피에 이미 있는 문장(아니면 다른 후보).</summary>
public sealed record WriterClose(string Sentence, double Score, bool Existing);

/// <summary>후보가 이미 있는 문장이나 다른 후보와 뜻이 거의 같은지(설계 2026-12-11). 빼지 않고 표시만 한다 —
/// 뜻 점수는 자세 · 장소 차이를 거의 못 보므로 사용자가 보고 고른다.</summary>
public static class WriterMeaning
{
    /// <summary>보정(2026-12-11, CPU 모델, 같은 뜻 지시문): 바꿔 쓴 짝 10개 0.856~0.966, 같은 요청의 다른 장면 짝 0.70~0.80.
    /// 단 자세만 다른 짝 0.949 · 장소만 다른 짝 0.885 — 어떤 기준도 바꿔 쓴 것만 골라 뺄 수 없어 표시만 한다.</summary>
    public const double CloseAt = 0.85;

    /// <summary>후보마다 <paramref name="existing"/> · <paramref name="shown"/> · 앞선 후보 중 뜻이 가장 가까운 것(기준 이상일 때만, 아니면 null).
    /// 뜻 비교를 못 쓰면 null.</summary>
    public static async Task<IReadOnlyList<WriterClose?>?> CloseAsync(IMeaning meaning, IReadOnlyList<string> candidates,
        IReadOnlyList<string> existing, IReadOnlyList<string> shown, CancellationToken ct)
    {
        if (candidates.Count == 0) return Array.Empty<WriterClose?>();
        var texts = candidates.Concat(existing).Concat(shown).Distinct(StringComparer.Ordinal).ToList();
        var vectors = await meaning.EmbedAsync(texts, MeaningKind.Compare, ct).ConfigureAwait(false);
        if (vectors is null || vectors.Count != texts.Count) return null;

        var of = new Dictionary<string, float[]>(StringComparer.Ordinal);
        for (int i = 0; i < texts.Count; i++) of[texts[i]] = vectors[i];
        var inRecipe = new HashSet<string>(existing, StringComparer.Ordinal);
        var result = new WriterClose?[candidates.Count];
        for (int i = 0; i < candidates.Count; i++)
        {
            var mine = of[candidates[i]];
            WriterClose? best = null;
            foreach (var other in existing.Concat(shown).Concat(candidates.Take(i)))
            {
                if (string.Equals(other, candidates[i], StringComparison.Ordinal)) continue;
                var score = MeaningMath.Cosine(mine, of[other]);
                if (score >= CloseAt && (best is null || score > best.Score)) best = new WriterClose(other, score, inRecipe.Contains(other));
            }
            result[i] = best;
        }
        return result;
    }
}
