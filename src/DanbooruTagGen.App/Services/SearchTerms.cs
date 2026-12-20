namespace DanbooruTagGen.App.Services;

/// <summary>검색어: 공백으로 나눈 낱말이 전부 들어 있으면 맞는 것. "-낱말"은 그 낱말이 없어야 한다. 밑줄과 공백 · 대소문자는 가리지 않는다.</summary>
public sealed class SearchTerms
{
    private readonly List<string> _include, _exclude;

    public SearchTerms(string text)
    {
        var terms = text.Split(' ', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).Select(Normalize).ToList();
        _include = terms.Where(t => !t.StartsWith('-')).ToList();
        _exclude = terms.Where(t => t.StartsWith('-') && t.Length > 1).Select(t => t[1..]).ToList();
    }

    public bool IsEmpty => _include.Count == 0 && _exclude.Count == 0;

    /// <param name="normalized"><see cref="Normalize"/>를 거친 글.</param>
    public bool Matches(string normalized) =>
        _include.All(t => normalized.Contains(t, StringComparison.Ordinal)) && !_exclude.Any(t => normalized.Contains(t, StringComparison.Ordinal));

    public static string Normalize(string s) => s.Replace('_', ' ').ToLowerInvariant();
}
