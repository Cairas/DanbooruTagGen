using DanbooruTagGen.Core.Generation;

namespace DanbooruTagGen.Core.Workbench;

/// <summary>후보 문자열의 판정 키들. "(maid:1.2)", "2::maid", "maid"를 같은 태그로 본다(<see cref="TagKey.Split"/>와 같은 규칙).
/// "maid, apron"처럼 여러 조각이면 조각마다 키가 있다. implies: 조각은 그림에 안 나가므로 뺀다.</summary>
public static class CandidateKeys
{
    public static IEnumerable<string> Of(string raw)
    {
        foreach (var f in TagKey.Split(raw))
            if (!f.IsImplied && f.Key.Length > 0) yield return f.Key;
    }

    public static HashSet<string> Collect(IEnumerable<string> raws)
    {
        var keys = new HashSet<string>(StringComparer.Ordinal);
        foreach (var raw in raws) keys.UnionWith(Of(raw));
        return keys;
    }

    public static bool Overlaps(IEnumerable<string> raws, string tag)
    {
        var wanted = Of(tag).ToHashSet(StringComparer.Ordinal);
        return wanted.Count > 0 && raws.Any(r => Of(r).Any(wanted.Contains));
    }
}
