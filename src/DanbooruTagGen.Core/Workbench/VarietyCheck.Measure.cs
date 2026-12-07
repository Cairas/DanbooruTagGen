using System.Text.RegularExpressions;
using DanbooruTagGen.Core.Generation;
using DanbooruTagGen.Core.Models;
using DanbooruTagGen.Core.Workbench.Reading;
using DanbooruTagGen.Core.Workbench.Writing;

namespace DanbooruTagGen.Core.Workbench;

/// <summary>장면 하나가 표본 줄에 나온 비율(%) — 넓히기 형제 카드는 한 장면으로 합친다.</summary>
public sealed record SceneShare(string Bundle, string Scene, double Percent);

/// <summary>서로 다른 장면(또는 축 후보)의 거의 같은 문장 짝. <see cref="Overlap"/>은 내용 낱말 겹침(0~1).</summary>
public sealed record SimilarPair(string WhereA, string TextA, string WhereB, string TextB, double Overlap);

/// <summary>[다양성 점검] 결과. <see cref="SentenceCombos"/>: 줄마다 든 문장들의 모음이 사실상 몇 가지로 도는가(1/Σp²).</summary>
public sealed record VarietyReport(
    int Lines,
    IReadOnlyList<VarietyHint> Hints,
    IReadOnlyList<SceneShare> Scenes,
    bool HasSentences,
    double SentenceCombos,
    double TopComboPercent,
    VarietyHint? ComboHint,
    IReadOnlyList<SimilarPair> Similar);

public static partial class VarietyCheck
{
    /// <summary>낱말 겹침에서 빼는 흔한 낱말(3글자 미만은 따로 뺀다).</summary>
    private static readonly HashSet<string> StopWords = new(StringComparer.Ordinal)
    {
        "the", "and", "but", "not", "for", "nor", "yet", "with", "from", "into", "onto", "over", "under", "upon", "about", "near",
        "her", "hers", "his", "him", "she", "they", "them", "their", "its", "this", "that", "these", "those", "who", "which", "whose",
        "are", "was", "were", "been", "being", "has", "have", "had", "does", "did", "while", "then", "than", "very", "all", "one",
    };

    [GeneratedRegex("[a-z]+")]
    private static partial Regex Word();

    /// <summary>지금 레시피로 <paramref name="sampleLines"/>줄을 실제 생성기로 뽑아 장면 비율 · 문장 조합 · 비슷한 문장을 잰다.
    /// 중복 회피는 끈다(<see cref="RecipeProfiler"/>와 같은 이유 — 작은 레시피는 조합을 다 쓴 뒤 분포가 뒤틀린다).
    /// 생성 검증에 걸리면 <see cref="GenerationValidationException"/>을 그대로 올린다.</summary>
    public static VarietyReport Measure(Recipe recipe, IReadOnlyDictionary<string, Pool> pools, GenerationOptions options,
        ConflictRules? conflicts, ITagLookup? tagInfo, int sampleLines = SampleLines, CancellationToken ct = default)
    {
        // 카드 객체 → (묶음 순번, 묶음 이름, 장면 이름). 생성기가 알려 주는 것은 뽑힌 카드 객체다.
        var sceneOf = new Dictionary<AlternativeGroup, (int Bundle, string BundleName, string Scene)>(ReferenceEqualityComparer.Instance);
        var bundles = recipe.Slots.OfType<AlternativeSlot>().Where(b => b.IsEnabled).ToList();
        for (int bi = 0; bi < bundles.Count; bi++)
            foreach (var card in bundles[bi].Groups.Where(g => g.Weight > 0))
                sceneOf[card] = (bi, NameOr(bundles[bi].Label, "장면 묶음"), NameOr(SentenceInsert.BaseLabel(card.Label), "이름 없음"));

        var sceneCounts = new Dictionary<(int, string, string), int>();
        foreach (var key in sceneOf.Values.Distinct()) sceneCounts[key] = 0;
        void Observe(LineTrace trace)
        {
            var seen = new HashSet<(int, string, string)>();
            foreach (var pick in trace.Picks)
                if (pick.Group is { } g && sceneOf.TryGetValue(g, out var scene) && seen.Add(scene))
                    sceneCounts[scene] = sceneCounts.GetValueOrDefault(scene) + 1;
        }

        var sample = new WildcardGenerator().GenerateCore(recipe, pools,
            options with { LineCount = sampleLines, AvoidDuplicateLines = false, CaptureOrigins = false, ReservedLineKeys = null, StopWhenExhausted = false },
            conflicts, tagInfo, progress: null, ct, Observe);
        int n = sample.Lines.Count;

        var scenes = sceneCounts
            .OrderBy(kv => kv.Key.Item1).ThenByDescending(kv => kv.Value)
            .Select(kv => new SceneShare(kv.Key.Item2, kv.Key.Item3, n == 0 ? 0 : 100.0 * kv.Value / n))
            .ToList();

        bool hasSentences = HasSentences(recipe);
        double combos = 0, top = 0;
        VarietyHint? comboHint = null;
        IReadOnlyList<SimilarPair> similar = Array.Empty<SimilarPair>();
        if (hasSentences && n > 0)
        {
            var comboCounts = new Dictionary<string, int>(StringComparer.Ordinal);
            foreach (var line in sample.Lines)
            {
                var key = string.Join("\n", TagKey.Split(line).Where(f => BundleTags.IsSentence(f.Text)).Select(f => f.Key)
                    .Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal));
                comboCounts[key] = comboCounts.GetValueOrDefault(key) + 1;
            }
            combos = (double)n * n / comboCounts.Values.Sum(c => (double)c * c);
            top = 100.0 * comboCounts.Values.Max() / n;
            if (combos < TestPackLines)
                comboHint = new($"문장만 보면 사실상 {Math.Round(combos):0}가지 조합으로 돕니다 — {TestPackLines}줄 시험팩에서도 같은 문장 조합이 되풀이됩니다.",
                    new[] { VarietyFix.SpreadFirstCard, VarietyFix.NewAxis });
            similar = SimilarPairs(recipe);
        }

        return new VarietyReport(n, Hints(recipe), scenes, hasSentences, combos, top, comboHint, similar);
    }

    /// <summary>내용 낱말(소문자 영어 낱말에서 3글자 미만과 흔한 낱말을 뺀 것) 집합의 자카드 겹침.</summary>
    public static double Overlap(string a, string b)
    {
        var x = ContentWords(a);
        var y = ContentWords(b);
        if (x.Count == 0 || y.Count == 0) return 0;
        int shared = x.Count(y.Contains);
        return (double)shared / (x.Count + y.Count - shared);
    }

    /// <summary>켜진 장면 카드(비중 &gt; 0)와 전제 축을 뺀 켜진 변주 축의 문장 중 거의 같은 짝(겹침 큰 순, 최대 <see cref="MaxPairs"/>).
    /// 같은 장면(넓히기 형제 포함)끼리는 비교하지 않는다 — 일부러 비슷하게 만든 것이다. 축 후보는 하나하나가 따로다.</summary>
    public static IReadOnlyList<SimilarPair> SimilarPairs(Recipe recipe)
    {
        var items = new List<(string Where, string Text, string Family)>();
        var bundles = recipe.Slots.OfType<AlternativeSlot>().Where(b => b.IsEnabled).ToList();
        for (int bi = 0; bi < bundles.Count; bi++)
            foreach (var card in bundles[bi].Groups.Where(g => g.Weight > 0))
                foreach (var raw in card.Tags.Where(BundleTags.IsSentence))
                    items.Add(($"{NameOr(bundles[bi].Label, "장면 묶음")} › {NameOr(card.Label, "이름 없음")}", WriterContexts.TextOf(raw),
                               $"b{bi}:{SentenceInsert.BaseLabel(card.Label).Trim()}"));
        for (int si = 0; si < recipe.Slots.Count; si++)
            if (recipe.Slots[si] is RandomPoolSlot { IsEnabled: true } axis && axis.Label != SentenceAssembler.PremiseLabel)
                for (int ti = 0; ti < axis.Tags.Count; ti++)
                    if (BundleTags.IsSentence(axis.Tags[ti]))
                        items.Add(($"축 '{NameOr(axis.Label, "이름 없음")}'", WriterContexts.TextOf(axis.Tags[ti]), $"a{si}:{ti}"));

        var pairs = new List<SimilarPair>();
        for (int i = 0; i < items.Count; i++)
            for (int j = i + 1; j < items.Count; j++)
            {
                if (items[i].Family == items[j].Family) continue;
                double overlap = Overlap(items[i].Text, items[j].Text);
                if (overlap >= SimilarAt) pairs.Add(new(items[i].Where, items[i].Text, items[j].Where, items[j].Text, overlap));
            }
        return pairs.OrderByDescending(p => p.Overlap).Take(MaxPairs).ToList();
    }

    private static HashSet<string> ContentWords(string text) =>
        Word().Matches(text.ToLowerInvariant()).Select(m => m.Value).Where(w => w.Length >= 3 && !StopWords.Contains(w)).ToHashSet(StringComparer.Ordinal);
}
