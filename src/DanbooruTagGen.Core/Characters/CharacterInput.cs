using System.Text.RegularExpressions;
using DanbooruTagGen.Core.Generation;

namespace DanbooruTagGen.Core.Characters;

/// <summary>이름 줄 하나. <paramref name="Name"/>은 사용자가 쓴 글자 그대로(결과 줄의 맨 앞에 앱이 붙인다),
/// <paramref name="Hints"/>는 첫 쉼표 뒤에 적은 특징들(꼭 지킨다), <paramref name="Written"/>은 이미 문장이 붙어 있는 줄.</summary>
public sealed partial record CharacterInput(string Raw, string Name, IReadOnlyList<string> Hints, bool Written)
{
    /// <summary>적은 특징 하나가 이보다 길면 특징이 아니라 이미 늘려 둔 문장이다.</summary>
    private const int MaxHintWords = 8;

    /// <summary>여러 줄 → 이름 줄들. 빈 줄 · 같은 줄 · <c>#</c>으로 시작하는 줄(꺼 둔 줄, 메모)은 건너뛴다.</summary>
    public static IReadOnlyList<CharacterInput> Parse(string text) =>
        (text ?? "").Split('\n').Select(l => l.Trim().TrimEnd(',').TrimEnd()).Where(l => l.Length > 0 && l[0] != '#')
            .Distinct(StringComparer.Ordinal).Select(ParseLine).ToList();

    private static CharacterInput ParseLine(string line)
    {
        var pieces = TagKey.SplitList(line);
        if (pieces.Count <= 1) return new CharacterInput(line, line, Array.Empty<string>(), false);
        // 이름은 원문에서 잘라 그대로 둔다(자주도 접두 3::과 \( 포함)
        int comma = line.IndexOf(pieces[0], StringComparison.Ordinal) + pieces[0].Length;
        var hints = pieces.Skip(1).ToList();
        return new CharacterInput(line, line[..comma].TrimEnd(), hints,
            SentenceStart().IsMatch(hints[0]) || hints.Any(h => h.Split(' ', StringSplitOptions.RemoveEmptyEntries).Length > MaxHintWords));
    }

    /// <summary>앱이 만든 문장의 첫머리("an Asian woman with …"). 쉼표 사이가 짧은 문장은 길이로 알아볼 수 없다.</summary>
    [GeneratedRegex(@"^an?\s(?:[\w-]+\s){0,3}(?:woman|man)\s\w", RegexOptions.IgnoreCase)]
    private static partial Regex SentenceStart();

    /// <summary>찾기용 모양: 자주도 · 강조 괄호 · <c>\</c>를 떼고 소문자 · 밑줄로.</summary>
    public static string TagOf(string name)
    {
        var body = TagKey.ParsePickWeight(name ?? "") is { Explicit: true } pick ? pick.Body : name ?? "";
        return TagKey.KeyOf(body.Trim()).Replace("\\", "").Replace(' ', '_').Trim('_').ToLowerInvariant();
    }

    public static string BaseOf(string tag)
    {
        int at = tag.IndexOf("_(", StringComparison.Ordinal);
        return at > 0 ? tag[..at] : tag;
    }

    public static string QualifierOf(string tag)
    {
        int at = tag.IndexOf("_(", StringComparison.Ordinal);
        return at > 0 ? tag[(at + 1)..] : "";
    }

    /// <summary>낱말을 순서 없이 비교하는 열쇠: <c>jun_kazama</c>와 <c>kazama_jun</c>이 같다.</summary>
    public static string WordsKey(string name) => string.Join(' ', Words(name).OrderBy(w => w, StringComparer.Ordinal));

    public static IEnumerable<string> Words(string text) =>
        text.Replace("'", "").Split(new[] { '_', '-', ' ', '(', ')', ':', '.', '!' }, StringSplitOptions.RemoveEmptyEntries);
}
