namespace DanbooruTagGen.Mcp.Services;

/// <summary>표식 이름이 규칙 쪽 이름과 어긋났는지 짐작한다(예: b_mouth_open ↔ b_open, m_cumx ↔ m_cum) — 지우기 전에 사람이 보게.</summary>
public static class MarkerNames
{
    /// <summary>비슷하다고 볼 닮음(공통 부분 수열 2배 ÷ 두 길이의 합)의 최소.</summary>
    public const double MinLikeness = 0.6;

    /// <summary><paramref name="marker"/>와 첫 마디(첫 '_' 앞)가 같고 닮음이 <see cref="MinLikeness"/> 이상인 이름, 닮은 차례로 둘까지.</summary>
    public static IReadOnlyList<string> Similar(string marker, IReadOnlyList<string> names)
    {
        int bar = marker.IndexOf('_');
        if (bar <= 0) return [];
        var head = marker[..(bar + 1)];
        return names.Where(n => n != marker && n.StartsWith(head, StringComparison.Ordinal))
            .Select(n => (Name: n, Like: Likeness(marker, n)))
            .Where(x => x.Like >= MinLikeness)
            .OrderByDescending(x => x.Like).ThenBy(x => x.Name, StringComparer.Ordinal)
            .Take(2).Select(x => x.Name).ToList();
    }

    /// <summary>공통 부분 수열 길이의 2배 ÷ 두 길이의 합(0~1).</summary>
    public static double Likeness(string a, string b)
    {
        if (a.Length + b.Length == 0) return 1;
        var row = new int[b.Length + 1];
        for (int i = 1; i <= a.Length; i++)
        {
            int diagonal = 0;
            for (int j = 1; j <= b.Length; j++)
            {
                int above = row[j];
                row[j] = a[i - 1] == b[j - 1] ? diagonal + 1 : Math.Max(row[j], row[j - 1]);
                diagonal = above;
            }
        }
        return 2.0 * row[b.Length] / (a.Length + b.Length);
    }
}
