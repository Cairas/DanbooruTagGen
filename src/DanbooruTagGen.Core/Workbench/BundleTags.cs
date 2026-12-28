using DanbooruTagGen.Core.Generation;
using DanbooruTagGen.Core.Models;

namespace DanbooruTagGen.Core.Workbench;

/// <summary>장면 묶음 안 카드들에 흩어진 태그 하나. <see cref="Raw"/>는 카드에 가장 많이 쓰인 모양(옮길 때 이 모양으로 넣는다),
/// <see cref="GroupIndexes"/>는 그 태그가 있는 카드 번호(오름차순).</summary>
public sealed record BundleTag(string Key, string Raw, IReadOnlyList<int> GroupIndexes);

/// <summary>변주 축 후보 하나가 켜진 카드들과 겹치는 정도. Same: 이미 그 태그가 있는 카드 수, Conflicting: 그 태그가 들어가면 모순이 되는 카드 수.</summary>
public sealed record AxisCardOverlap(int Same, int Conflicting)
{
    public bool Any => Same > 0 || Conflicting > 0;
}

/// <summary>"태그 모아 보기": 카드마다 따로 든 태그를 묶음 전체로 세고, 한 번에 빼거나 옮긴다.
/// "(smile:1.2)", "2::smile", "smile"은 같은 태그로 센다(<see cref="CandidateKeys"/>). 장면·전제 문장은 카드마다 하나뿐이라 세지 않는다.</summary>
public static class BundleTags
{
    /// <summary>이만큼 이상 낱말이 이어지면 태그가 아니라 문장으로 본다. 여러 낱말 태그도 대개 4낱말 안쪽이다.</summary>
    private const int SentenceWords = 6;

    /// <summary>모아 볼 때의 키. 조각이 하나면 그 태그 키, "maid, apron"처럼 여럿이면 문자열 통째의 정규화.</summary>
    public static string KeyOf(string raw)
    {
        var keys = CandidateKeys.Of(raw).ToList();
        return keys.Count == 1 ? keys[0] : TagKey.Normalize(raw);
    }

    /// <summary>문장(장면·전제 문장, 괄호 없는 자연어)인가.</summary>
    public static bool IsSentence(string raw) =>
        TagKey.Split(raw).Any(f => f.Key.Count(c => c == '_') + 1 >= SentenceWords && f.Text.Any(char.IsWhiteSpace));

    /// <summary>묶음의 태그를 많이 든 순으로(같으면 키 순). 문장은 뺀다.</summary>
    public static IReadOnlyList<BundleTag> Of(AlternativeSlot slot)
    {
        var byKey = new Dictionary<string, (List<int> Groups, Dictionary<string, int> Raws, List<string> RawOrder)>(StringComparer.Ordinal);
        var keyOfRaw = new Dictionary<string, string>(StringComparer.Ordinal);   // 같은 글이 카드마다 되풀이되므로 한 번만 쪼갠다. 세지 않는 것은 빈 글
        for (int g = 0; g < slot.Groups.Count; g++)
            foreach (var raw in slot.Groups[g].Tags)
            {
                if (!keyOfRaw.TryGetValue(raw, out var key))
                    keyOfRaw[raw] = key = string.IsNullOrWhiteSpace(raw) || IsSentence(raw) ? "" : KeyOf(raw);
                if (key.Length == 0) continue;
                if (!byKey.TryGetValue(key, out var entry))
                    byKey[key] = entry = (new List<int>(), new Dictionary<string, int>(StringComparer.Ordinal), new List<string>());
                if (entry.Groups.Count == 0 || entry.Groups[^1] != g) entry.Groups.Add(g);
                if (!entry.Raws.TryAdd(raw, 1)) entry.Raws[raw]++;
                else entry.RawOrder.Add(raw);
            }

        return byKey
            .Select(kv => new BundleTag(kv.Key, MostUsed(kv.Value.Raws, kv.Value.RawOrder), kv.Value.Groups))
            .OrderByDescending(t => t.GroupIndexes.Count)
            .ThenBy(t => t.Key, StringComparer.Ordinal)
            .ToList();
    }

    private static string MostUsed(Dictionary<string, int> counts, List<string> order)
    {
        var best = order[0];
        foreach (var raw in order) if (counts[raw] > counts[best]) best = raw;
        return best;
    }

    /// <summary>묶음의 모든 카드에서 그 키의 태그를 뺀다(가중치 다른 모양도). 바뀐 카드 수.</summary>
    public static int RemoveFromAll(AlternativeSlot slot, string key)
    {
        int changed = 0;
        foreach (var group in slot.Groups)
        {
            var hits = group.Tags.Where(raw => !IsSentence(raw) && KeyOf(raw) == key).ToList();
            foreach (var raw in hits) group.Tags.Remove(raw);
            if (hits.Count > 0) changed++;
        }
        return changed;
    }

    /// <summary>변주 축 후보 하나를 켜진 카드들과 맞춰 본다. 여럿을 볼 때는 <see cref="CardTagIndex"/>를 한 번 만들어 쓴다.</summary>
    public static AxisCardOverlap OverlapWithCards(string raw, Recipe recipe, ConflictRules rules) =>
        new CardTagIndex(recipe, rules).Overlap(raw);
}

/// <summary>켜진 묶음의 켜진 카드(비중 &gt; 0)마다 태그 키를 한 번만 모아 둔다 — 보드를 다시 만들 때마다 축 후보 전부를 맞춰 보기 때문.
/// 맞춰 본 결과는 후보 글마다 기억한다. 카드의 키가 그대로면(<see cref="SameCards"/> — 세기만 바꾼 편집 등) 다시 그릴 때 지난 색인을 그대로 쓴다.</summary>
public sealed class CardTagIndex
{
    private readonly ConflictRules _rules;
    private readonly List<(HashSet<string> Keys, HashSet<string> RuleKeys)> _cards = new();
    private readonly Dictionary<string, AxisCardOverlap> _overlaps = new(StringComparer.Ordinal);

    /// <summary>같은 규칙에 켜진 카드마다 같은 태그 키인가(차례도 같게) — 그러면 <see cref="Overlap"/>의 답이 같다.</summary>
    public bool SameCards(CardTagIndex other)
    {
        if (!ReferenceEquals(_rules, other._rules) || _cards.Count != other._cards.Count) return false;
        for (int i = 0; i < _cards.Count; i++)
            if (!_cards[i].Keys.SetEquals(other._cards[i].Keys) || !_cards[i].RuleKeys.SetEquals(other._cards[i].RuleKeys)) return false;
        return true;
    }

    public CardTagIndex(Recipe recipe, ConflictRules rules)
    {
        _rules = rules;
        foreach (var slot in recipe.Slots.OfType<AlternativeSlot>().Where(s => s.IsEnabled))
            foreach (var group in slot.Groups.Where(g => g.Weight > 0))
                _cards.Add((CandidateKeys.Collect(group.Tags), TagKey.KeySet(group.Tags)));
    }

    /// <summary>이미 그 태그가 든 카드는 Same, 넣으면 새 모순이 생기는 카드는 Conflicting(카드에 원래 있던 모순은 세지 않는다).</summary>
    public AxisCardOverlap Overlap(string raw)
    {
        if (_overlaps.TryGetValue(raw, out var known)) return known;
        return _overlaps[raw] = Count(raw);
    }

    private AxisCardOverlap Count(string raw)
    {
        var wanted = CandidateKeys.Of(raw).ToHashSet(StringComparer.Ordinal);
        if (wanted.Count == 0) return new AxisCardOverlap(0, 0);
        var ruleKeys = TagKey.KeySet(new[] { raw });
        bool canConflict = ruleKeys.Any(_rules.IsMember);
        int same = 0, conflicting = 0;
        foreach (var (keys, cardRuleKeys) in _cards)
        {
            if (keys.Overlaps(wanted)) same++;
            else if (canConflict && _rules.Introduces(cardRuleKeys, ruleKeys)) conflicting++;
        }
        return new AxisCardOverlap(same, conflicting);
    }
}
