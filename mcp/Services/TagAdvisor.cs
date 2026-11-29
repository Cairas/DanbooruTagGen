using DanbooruTagGen.Core.Generation;
using DanbooruTagGen.Core.Models;
using DanbooruTagGen.Core.Tags;

namespace DanbooruTagGen.Mcp.Services;

public enum TagState { Known, Unknown, Phrase, SpacedTag, Marker }

/// <summary>조각 하나의 판정. SpacedTag는 띄어쓴 실존 태그(밑줄로 써야 태그로 읽힌다).</summary>
public sealed record TagVerdict(TagFragment Fragment, TagState State, Tag? Tag);

/// <summary>태그가 실제로 있는지 판정하고 비슷한 실존 태그를 찾는다. 사전에 있는 것만 있다고 말한다.</summary>
public sealed class TagAdvisor(TagDatabase tags)
{
    /// <summary>이보다 드물면 모델이 잘 모를 수 있다.</summary>
    public const int LowCount = 100;

    public IReadOnlyList<TagVerdict> Judge(string raw) => TagKey.Split(raw).Select(f =>
    {
        var tag = tags.Lookup(f.Key);
        var state = f.IsImplied ? tag != null ? TagState.Known : TagState.Marker
            : f.IsPhrase ? tag != null ? TagState.SpacedTag : TagState.Phrase
            : tag != null ? TagState.Known : TagState.Unknown;
        return new TagVerdict(f, state, tag);
    }).ToList();

    /// <summary>비슷한 실존 태그: 별칭이 정확히 맞는 것 → 글자가 한두 개 다른 것 → 낱말이 겹치는 것.</summary>
    public IReadOnlyList<string> Suggest(string tag, int limit = 5)
    {
        var key = TagKey.KeyOf(tag);
        var result = new List<string>();
        void Add(IEnumerable<Tag> found)
        {
            foreach (var t in found)
                if (result.Count < limit && !result.Contains(t.Name)) result.Add(t.Name);
        }

        Add(tags.SearchRanked(key, limit).Where(t => t.Aliases.Any(a => TagKey.Normalize(a) == key)));
        Add(tags.TopByPostCount(int.MaxValue, t => Math.Abs(t.Name.Length - key.Length) <= 2)
            .Select(t => (Tag: t, Distance: Distance(key, t.Name, 2)))
            .Where(x => x.Distance <= Math.Min(2, key.Length / 3))
            .OrderBy(x => x.Distance).ThenByDescending(x => x.Tag.PostCount).Select(x => x.Tag));
        Add(tags.SearchRanked(key, limit));
        foreach (var word in key.Split('_').Where(w => w.Length > 2).OrderByDescending(w => w.Length))
            if (result.Count < limit) Add(tags.SearchRanked(word, limit));
        return result;
    }

    /// <summary>편집 거리(붙은 두 글자가 뒤바뀐 것은 1). max를 넘으면 max+1.</summary>
    private static int Distance(string a, string b, int max)
    {
        int[] before = new int[b.Length + 1], prev = new int[b.Length + 1], cur = new int[b.Length + 1];
        for (int j = 0; j <= b.Length; j++) prev[j] = j;
        for (int i = 1; i <= a.Length; i++)
        {
            cur[0] = i;
            int best = i;
            for (int j = 1; j <= b.Length; j++)
            {
                int cost = a[i - 1] == b[j - 1] ? 0 : 1;
                int d = Math.Min(Math.Min(prev[j] + 1, cur[j - 1] + 1), prev[j - 1] + cost);
                if (i > 1 && j > 1 && a[i - 1] == b[j - 2] && a[i - 2] == b[j - 1]) d = Math.Min(d, before[j - 2] + 1);
                cur[j] = d;
                best = Math.Min(best, d);
            }
            if (best > max) return max + 1;
            (before, prev, cur) = (prev, cur, before);
        }
        return prev[b.Length];
    }
}
