using System.Text.RegularExpressions;

namespace DanbooruTagGen.Core.Workbench.Writing;

/// <summary>되풀이된 낱말 하나. <see cref="Asked"/>: 요청한 뜻에 든 낱말 같다(이해한 요청 · 요청에 있음) — 창이 처음엔 피하지 않게 둔다.</summary>
public sealed record WriterRepeat(string Word, bool Asked);

/// <summary>묶음 후보에서 되풀이되는 낱말(사용자 승인 2026-12-09, 창의 [다른 말로]): 실측에서 "황홀하게 녹아내린 표정" 다섯 후보가
/// 모두 surrender를 썼다. 몸 · 얼굴 낱말, 흔한 낱말, 전제 · 주인공 낱말은 되풀이돼도 맞으니 뺀다. 요청 낱말은 빼지 않고 표시만 한다 —
/// 모델이 이해한 요청에 surrendering을 넣어, 그걸로 빼면 정작 되풀이가 안 잡혔다(실측).</summary>
public static partial class WriterRepeats
{
    public const int MaxWords = 4;
    private const int MinCandidates = 3, MinUses = 3;
    private const double MinShare = 0.6;
    /// <summary>이 길이 이상 앞부분이 같으면 같은 낱말로 본다(ecstasy · ecstatic, rapture · rapturous).</summary>
    private const int SharedPrefix = 5;
    private const int MinLength = 4;

    private static readonly string[] Suffixes = { "ingly", "edly", "ing", "ed", "es", "ly", "s" };

    private static readonly HashSet<string> Common = new(StringComparer.Ordinal)
    {
        "with", "from", "into", "onto", "over", "under", "upon", "about", "near", "hers", "they", "them", "their", "this", "that",
        "these", "those", "which", "while", "then", "than", "very", "each", "every", "other", "another", "against", "through",
        "across", "around", "behind", "before", "after", "between", "toward", "towards", "where", "when", "there", "here",
        "woman", "women", "girl", "girls", "body", "face", "eyes", "skin", "lips", "mouth", "cheeks", "hair", "hands", "head",
        "legs", "arms", "chest", "breasts", "thighs",
    };

    [GeneratedRegex("[a-z]+")]
    private static partial Regex Word();

    /// <summary>후보가 셋 이상일 때, 후보의 60% 이상(최소 셋)에 나오는 낱말 — 요청에 없는 것 먼저, 그다음 많이 나온 순(같으면 먼저 나온 순),
    /// 최대 <see cref="MaxWords"/>개. 낱말은 그 줄기에서 가장 자주 쓰인 모양으로 돌려준다.</summary>
    /// <param name="asked">요청 쪽 글(이해한 요청 · 요청) — 여기 든 낱말은 <see cref="WriterRepeat.Asked"/>로 표시.</param>
    /// <param name="banned">피하라고 한 낱말 — 요청 낱말로 치지 않는다(피하라고 한 뒤 모델이 이해한 요청에 그 낱말을 넣고 또 썼다).</param>
    /// <param name="context">전제 · 주인공 — 여기 든 낱말은 보이지 않는다.</param>
    public static IReadOnlyList<WriterRepeat> Find(IReadOnlyList<string> candidates, IEnumerable<string?> asked,
        IReadOnlyCollection<string>? banned = null, IEnumerable<string?>? context = null)
    {
        if (candidates.Count < MinCandidates) return Array.Empty<WriterRepeat>();
        int need = Math.Max(MinUses, (int)Math.Ceiling(MinShare * candidates.Count));
        var bannedStems = (banned ?? Array.Empty<string>()).Select(Stem).ToList();
        var askedStems = StemsOf(asked).Where(s => !bannedStems.Any(b => Matches(s, b))).ToHashSet(StringComparer.Ordinal);
        var contextStems = StemsOf(context ?? Array.Empty<string?>()).ToHashSet(StringComparer.Ordinal);

        var uses = new Dictionary<string, int>(StringComparer.Ordinal);
        var forms = new Dictionary<string, Dictionary<string, int>>(StringComparer.Ordinal);
        var first = new Dictionary<string, int>(StringComparer.Ordinal);
        foreach (var candidate in candidates)
        {
            var seen = new HashSet<string>(StringComparer.Ordinal);
            foreach (var word in Words(candidate).Where(w => w.Length >= MinLength && !Common.Contains(w)))
            {
                var stem = Stem(word);
                if (!forms.TryGetValue(stem, out var f)) { forms[stem] = f = new Dictionary<string, int>(StringComparer.Ordinal); first[stem] = first.Count; }
                f[word] = f.GetValueOrDefault(word) + 1;
                if (seen.Add(stem)) uses[stem] = uses.GetValueOrDefault(stem) + 1;
            }
        }
        return uses.Where(kv => kv.Value >= need && !IsKept(kv.Key, contextStems))
            .Select(kv => (Stem: kv.Key, Uses: kv.Value, Asked: IsKept(kv.Key, askedStems)))
            .OrderBy(w => w.Asked).ThenByDescending(w => w.Uses).ThenBy(w => first[w.Stem])
            .Take(MaxWords)
            .Select(w => new WriterRepeat(forms[w.Stem].OrderByDescending(f => f.Value).First().Key, w.Asked))
            .ToList();
    }

    /// <summary>많이 받기의 다음 묶음에 알릴 낱말: 받은 후보 여덟에 하나꼴 이상(최소 셋) 나온 것, 많이 나온 순.
    /// <see cref="Find"/>와 달리 요청 낱말도 넣는다 — 권하기만 하므로 요청을 해치지 않고, 되풀이는 대개 요청을 옮긴 낱말에서 났다.
    /// 실측(2026-12-13, 표정 · 빛 100개씩): 알리지 않으면 서로 다른 첫머리 30 · 95가지에 문장 겹침 0.54 · 0.43, 이렇게 알리면 90 · 93가지에 0.40 · 0.28.
    /// 받은 후보를 통째로 보이는 것은 작은 모델이 베껴 더 나빴다(0.70 · 0.59).</summary>
    public static IReadOnlyList<string> Overused(IReadOnlyList<string> candidates)
    {
        int need = Math.Max(MinUses, (int)Math.Ceiling(OverusedShare * candidates.Count));
        return candidates.SelectMany(c => Words(c).Where(w => w.Length >= MinLength && !Common.Contains(w)).DistinctBy(Stem))
            .GroupBy(Stem).Where(g => g.Count() >= need).OrderByDescending(g => g.Count()).Take(MaxOverused)
            .Select(g => g.GroupBy(w => w).OrderByDescending(w => w.Count()).First().Key).ToList();
    }

    private const int MaxOverused = 20;
    private const double OverusedShare = 0.12;

    private static IEnumerable<string> StemsOf(IEnumerable<string?> texts) =>
        texts.Where(t => !string.IsNullOrWhiteSpace(t)).SelectMany(t => Words(t!)).Select(Stem);

    /// <summary>문장이 피할 낱말(의 다른 모양)을 쓰는가. 줄기가 같거나, 앞부분이 피할 낱말 줄기 길이 − 1(최소 다섯) 이상 같으면
    /// 같은 낱말로 본다 — rapture → rapturous는 잡고 pleasure → please는 놓아 준다.
    /// 여러 낱말 항목(give in)은 첫 낱말의 앞부분 + 아무 꼬리 + 나머지 낱말이 이어서 나올 때만 — gives in · giving in은 잡고 gives him은 놓는다.</summary>
    public static bool Uses(string sentence, IReadOnlyCollection<string> banned)
    {
        var singles = banned.Where(b => !b.Trim().Contains(' ')).Select(Stem).ToList();
        if (singles.Count > 0 && Words(sentence).Select(Stem).Any(s => singles.Any(b => Matches(s, b)))) return true;
        var lower = sentence.ToLowerInvariant();
        return banned.Where(b => b.Trim().Contains(' ')).Any(phrase => PhrasePattern(phrase).IsMatch(lower));
    }

    private static Regex PhrasePattern(string phrase)
    {
        var words = phrase.Trim().ToLowerInvariant().Split(' ', StringSplitOptions.RemoveEmptyEntries);
        var head = Stem(words[0]);
        if (head.Length > 3 && head.EndsWith('e')) head = head[..^1];   // give → giv(ing)
        return new Regex(@"\b" + Regex.Escape(head) + @"[a-z]*" + string.Concat(words.Skip(1).Select(w => @"\s+" + Regex.Escape(w))) + @"\b");
    }

    /// <summary>질문에 함께 적을 흔한 모양: 그대로 · 줄기 · -s · -ing · -ed(겹치면 한 번). 작은 모델은 "어떤 모양으로도"만으로는 못 알아들었다.</summary>
    public static IReadOnlyList<string> FormsOf(string word)
    {
        var w = word.Trim().ToLowerInvariant();
        if (w.Contains(' ')) return new[] { string.Join(' ', w.Split(' ', StringSplitOptions.RemoveEmptyEntries)) };   // 구는 그대로
        var stem = Stem(w);
        return new[] { w, stem, stem + "s", stem + "ing", stem + "ed" }.Distinct(StringComparer.Ordinal).ToList();
    }

    private static bool Matches(string stem, string bannedStem) =>
        stem == bannedStem || SharedLength(stem, bannedStem) >= Math.Max(SharedPrefix, bannedStem.Length - 1);

    /// <summary>거친 줄기: 흔한 꼬리 하나를 뗀다(남는 길이가 넷 이상일 때만). melts · melted → melt.</summary>
    public static string Stem(string word)
    {
        var w = word.ToLowerInvariant();
        foreach (var suffix in Suffixes)
            if (w.Length - suffix.Length >= MinLength && w.EndsWith(suffix, StringComparison.Ordinal)) return w[..^suffix.Length];
        return w;
    }

    private static IEnumerable<string> Words(string text) => Word().Matches(text.ToLowerInvariant()).Select(m => m.Value);

    private static bool IsKept(string stem, HashSet<string> kept) =>
        kept.Contains(stem) || kept.Any(k => SharedLength(k, stem) >= SharedPrefix);

    private static int SharedLength(string a, string b)
    {
        int n = 0;
        while (n < a.Length && n < b.Length && a[n] == b[n]) n++;
        return n;
    }
}
