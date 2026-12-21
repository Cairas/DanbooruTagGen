using DanbooruTagGen.Core.Generation;

namespace DanbooruTagGen.Core.Workbench;

/// <summary>참고 이미지들의 태그를 뒤집은 찾기 표: 태그 키 → 확신도 기준을 넘은 이미지 번호. 이미지나 기준이 바뀌지 않는 한 다시 쓴다
/// (<see cref="IsFor"/>) — 후보마다 모든 이미지의 태그를 훑던 때는 후보 300개 × 이미지 300장에서 편집마다 1초씩 멎었다.</summary>
public sealed class ImageTagIndex
{
    private readonly AnalyzedImage[] _images;
    private readonly float _threshold;
    private readonly Dictionary<string, List<int>> _byKey = new(StringComparer.Ordinal);
    private readonly HashSet<string> _tags = new(StringComparer.Ordinal);

    public ImageTagIndex(IReadOnlyList<AnalyzedImage> images, float threshold)
    {
        _images = images.ToArray();
        _threshold = threshold;
        for (int i = 0; i < _images.Length; i++)
            foreach (var (tag, score) in _images[i].General)
            {
                if (score <= threshold) continue;
                _tags.Add(tag);
                var key = TagKey.KeyOf(tag);
                if (!_byKey.TryGetValue(key, out var found)) _byKey[key] = found = new List<int>();
                if (found.Count == 0 || found[^1] != i) found.Add(i);
            }
        Keys = _byKey.Keys.ToHashSet(StringComparer.Ordinal);
    }

    /// <summary>기준을 넘은 태그의 판정 키.</summary>
    public IReadOnlySet<string> Keys { get; }

    /// <summary>기준을 넘은 태그 이름(겹치는 것은 한 번만).</summary>
    public IReadOnlyCollection<string> Tags => _tags;

    /// <summary>이 이미지들 · 이 기준으로 만든 표인가. 이미지의 점수는 분석한 뒤 바뀌지 않으므로 같은 이미지인지만 본다.</summary>
    public bool IsFor(IReadOnlyList<AnalyzedImage> images, float threshold)
    {
        if (threshold != _threshold || images.Count != _images.Length) return false;
        for (int i = 0; i < _images.Length; i++)
            if (!ReferenceEquals(images[i], _images[i])) return false;
        return true;
    }

    /// <summary>이 후보(조각이 여럿이면 그중 하나라도)가 나온 이미지 번호(0부터, 오름차순).</summary>
    public IReadOnlyList<int> ImagesWith(string raw)
    {
        var hits = CandidateKeys.Of(raw).Distinct(StringComparer.Ordinal)
            .Select(k => _byKey.GetValueOrDefault(k)).OfType<List<int>>().ToList();
        return hits.Count switch
        {
            0 => Array.Empty<int>(),
            1 => hits[0],
            _ => hits.SelectMany(h => h).Distinct().Order().ToList(),
        };
    }
}
