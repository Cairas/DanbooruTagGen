using System.Text;
using System.Text.RegularExpressions;

namespace DanbooruTagGen.Core.Workbench.Reading;

/// <summary>모델이 쓴 문장을 넣기 전에 거른다. 어린 쪽 낱말과 나이 강조(사용자 규칙: 나이 강조 금지)는 들어가면 안 된다.
/// girl/boy처럼 바꿔 쓰면 되는 것은 고치고, 그 밖의 것이 남으면 그 문장은 버린다.</summary>
public static partial class SentenceGuard
{
    [GeneratedRegex(@"\b(?:girls?|boys?|child(?:ren)?|kids?|teens?|teenage|teenagers?|loli|shota|minors?|schoolgirls?|schoolboys?|school uniforms?|students?|\d+-year-old|adults?|mature|young(?:er|est)?)\b", RegexOptions.IgnoreCase)]
    private static partial Regex English();

    [GeneratedRegex("소녀|소년|어린이|미성년|교복|학생|성숙|어린")]
    private static partial Regex Korean();

    [GeneratedRegex(@"\b(girl|boy)(s?)\b", RegexOptions.IgnoreCase)]
    private static partial Regex Swappable();

    [GeneratedRegex(@"\s+")]
    private static partial Regex Spaces();

    // 소년(받침 있음)→남자(받침 없음)는 조사가 바뀐다. 조사 뒤가 낱말의 끝일 때만 바꾼다("소년이다" 같은 서술은 그대로 둔다).
    private static readonly (Regex Pattern, string Replacement)[] KoreanSwaps =
    {
        (new Regex("소년으로"), "남자로"),
        (new Regex("소년은(?![가-힣])"), "남자는"),
        (new Regex("소년이(?![가-힣])"), "남자가"),
        (new Regex("소년을(?![가-힣])"), "남자를"),
        (new Regex("소년과(?![가-힣])"), "남자와"),
        (new Regex("소년"), "남자"),
        (new Regex("소녀"), "여자"),
    };

    /// <summary>금지어를 원문 그대로(대소문자 포함) 나온 순서로 돌려준다. 없으면 빈 목록.</summary>
    public static IReadOnlyList<string> FindBanned(string text) =>
        English().Matches(text).Concat(Korean().Matches(text))
            .OrderBy(m => m.Index).Select(m => m.Value).Distinct(StringComparer.Ordinal).ToList();

    /// <summary>girl(s)→woman/women, boy(s)→man/men(대소문자 유지), 소녀→여자, 소년→남자로 고친다.
    /// 고친 뒤에도 금지어가 남으면 null — 그 문장은 쓰지 않는다.</summary>
    public static string? Repair(string text)
    {
        var fixedText = Swap(text);
        return FindBanned(fixedText).Count == 0 ? fixedText : null;
    }

    /// <summary>고쳐도 남는 금지어(<see cref="Repair"/>가 그 글을 버리게 하는 낱말) — 버린 답을 다시 물을 때 모델에게 짚어 준다(설계 2026-12-27). 없으면 빈 목록.</summary>
    public static IReadOnlyList<string> Blocking(string text) => FindBanned(Swap(text));

    private static string Swap(string text)
    {
        var fixedText = Swappable().Replace(text, m =>
        {
            bool girl = m.Groups[1].Value.Equals("girl", StringComparison.OrdinalIgnoreCase);
            string word = (girl ? "wom" : "m") + (m.Groups[2].Value.Length > 0 ? "en" : "an");
            return MatchCase(m.Value, word);
        });
        foreach (var (pattern, replacement) in KoreanSwaps) fixedText = pattern.Replace(fixedText, replacement);
        return fixedText;
    }

    /// <summary>긴 묘사용 <see cref="Repair"/>: 문장마다 고치고, 고쳐도 금지어가 남는 문장만 뺀다 — 낱말 하나로 묘사 전체를 버리지 않는다.
    /// 남은 문장이 없으면 빈 글.</summary>
    public static string RepairLong(string text) =>
        string.Join(' ', SentenceEnd().Split(text.Trim()).Select(s => Repair(s.Trim())).Where(s => !string.IsNullOrEmpty(s)));

    [GeneratedRegex(@"(?<=[.!?])\s+")]
    private static partial Regex SentenceEnd();

    /// <summary>가중치 문법을 깨는 글자(괄호·콜론·따옴표)를 빼고 한 줄로 만든다. 끝의 마침표도 뗀다 — <c>(문장:1.7)</c>로 감쌀 것이라.</summary>
    public static string Clean(string text)
    {
        var sb = new StringBuilder(text.Length);
        foreach (char c in text)
        {
            if ("()[]{}:\"“”".Contains(c)) continue;
            sb.Append(c is '\r' or '\n' ? ' ' : c);
        }
        return Spaces().Replace(sb.ToString(), " ").Trim().TrimEnd('.', ' ');
    }

    private static string MatchCase(string original, string word)
    {
        if (original.Length > 1 && original.All(c => !char.IsLetter(c) || char.IsUpper(c))) return word.ToUpperInvariant();
        return char.IsUpper(original[0]) ? char.ToUpperInvariant(word[0]) + word[1..] : word;
    }
}
