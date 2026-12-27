using DanbooruTagGen.Core.Models;

namespace DanbooruTagGen.Core.Generation;

/// <summary>Anima 공식 모델 카드의 안전 태그(<c>safe · sensitive · nsfw · explicit</c>). 카드가 권하는 순서는
/// [품질 · 메타 · 연도 · 안전] [사람 수] [캐릭터] [작품] [작가] [일반]이라, 정렬하면 품질 태그와 같은 맨 앞 자리에 선다.
/// 태거(WD)의 등급 넷(general · sensitive · questionable · explicit)이 이 넷에 차례로 대응한다(설계 2026-12-27 P).
/// 태그 사전 파일에는 없는 낱말이라 사전이 따로 안다(<see cref="Known"/> — 칩이 빨갛게 "모르는 태그"로 뜨지 않게).</summary>
public static class AnimaTags
{
    /// <summary>안전 태그, 옅은 것부터 짙은 것 순.</summary>
    public static IReadOnlyList<string> Safety { get; } = ["safe", "sensitive", "nsfw", "explicit"];

    /// <summary>태거 등급 이름, <see cref="Safety"/>와 같은 순.</summary>
    private static readonly string[] Ratings = ["general", "sensitive", "questionable", "explicit"];

    private static readonly HashSet<string> SafetySet = new(Safety, StringComparer.OrdinalIgnoreCase);

    /// <summary>태그 사전이 아는 안전 태그(메타 분류). 사전 파일에 같은 이름이 있으면 그쪽을 쓴다.</summary>
    public static IReadOnlyList<Tag> Known { get; } =
    [
        new("safe", TagCategory.Meta, 0, ["안전 등급"], "Anima 안전 태그 — 일반(태거 general)"),
        new("sensitive", TagCategory.Meta, 0, ["민감 등급"], "Anima 안전 태그 — 민감(태거 sensitive)"),
        new("nsfw", TagCategory.Meta, 0, ["성인 등급"], "Anima 안전 태그 — 성인(태거 questionable)", IsNsfw: true),
        new("explicit", TagCategory.Meta, 0, ["노골 등급"], "Anima 안전 태그 — 노골(태거 explicit)", IsNsfw: true),
    ];

    /// <summary>태거 등급 점수에서 가장 높은 등급의 안전 태그. 같은 점수면 짙은 쪽. 아는 등급이 하나도 없으면 null.</summary>
    public static string? SafetyOf(IReadOnlyDictionary<string, float> rating)
    {
        int best = -1;
        float top = float.NegativeInfinity;
        for (int i = 0; i < Ratings.Length; i++)
            if (rating.TryGetValue(Ratings[i], out var score) && score >= top) (best, top) = (i, score);
        return best < 0 ? null : Safety[best];
    }

    /// <summary>안전 태그의 짙기(<c>safe</c> 0 … <c>explicit</c> 3). 안전 태그가 아니면 -1.</summary>
    public static int Severity(string key)
    {
        for (int i = 0; i < Safety.Count; i++)
            if (string.Equals(Safety[i], key, StringComparison.OrdinalIgnoreCase)) return i;
        return -1;
    }

    /// <summary>둘 중 짙은 안전 태그(한쪽이 null이면 다른 쪽).</summary>
    public static string? Stronger(string? a, string? b) =>
        a is null ? b : b is null ? a : Severity(b) > Severity(a) ? b : a;

    /// <summary>판정 키 하나가 안전 태그인지.</summary>
    public static bool IsSafety(string key) => SafetySet.Contains(key);

    /// <summary>원문(<c>(explicit:1.1)</c> 같은 가중치 포함)이 안전 태그로만 된 것인지. implies: 조각은 보지 않는다.</summary>
    public static bool IsSafetyRaw(string raw)
    {
        bool any = false;
        foreach (var f in TagKey.Split(raw))
        {
            if (f.IsImplied || f.Key.Length == 0) continue;
            if (!SafetySet.Contains(f.Key)) return false;
            any = true;
        }
        return any;
    }
}
