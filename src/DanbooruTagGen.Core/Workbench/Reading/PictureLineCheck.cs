using System.Text.RegularExpressions;

namespace DanbooruTagGen.Core.Workbench.Reading;

/// <summary>서로 다른 그림의 문장 가운데 사람이 봐야 할 것만 고른다 — 수백 장을 하나씩 보지 않게.
/// 모델을 다시 부르지 않고 글과 태거 점수만으로 본다. 비슷한 문장은 표시하지 않는다: 뜻 점수로는 장소만 다른 그림도 같다고 나온다.</summary>
public static partial class PictureLineCheck
{
    public const string NoLine = "문장을 만들지 못함";
    public const string TooShort = "문장이 너무 짧음";
    public const string TooLong = "문장이 너무 김";
    public const string Looks = "생김새(머리 · 눈 · 몸 특징)가 남아 있음";
    public const string ManNotTagged = "문장에는 남자가 있는데 태그 분석에는 없음";
    public const string Absent = "없는 것을 말하는 말이 있음(not · without 등)";
    public const string Vague = "추측 · 추상적인 말이 있음(seems · maybe · taboo 등)";
    public const string Inside = "몸속 보기(x-ray · 단면 등)가 있음";

    private const int FewestWords = 6;

    /// <summary>이보다 길면 표시한다. 장면 문장은 50~60낱말까지 쓰라고 묻는다(<see cref="ReadingPrompts.PictureWords"/>) — 말로 고치기도 이만큼까지 받는다.</summary>
    public const int MostWords = 80;

    /// <summary>이보다 낮으면 태거도 남자가 없다고 본 것으로 친다(태그로 칠 기준보다 훨씬 낮게 잡아, 애매하면 표시하지 않는다).</summary>
    private const float ManScore = 0.1f;

    [GeneratedRegex(@"\b(?:man|men|male|males|his|him)\b", RegexOptions.IgnoreCase)]
    private static partial Regex ManWords();

    [GeneratedRegex(@"boys?\b|\bmales?\b|\bm[ae]n\b|penis|testic|erection")]
    private static partial Regex ManTags();

    /// <summary>이미지 Id → 확인할 까닭들. 걸리지 않은 그림은 들어 있지 않다.</summary>
    public static IReadOnlyDictionary<string, IReadOnlyList<string>> Find(IReadOnlyList<(AnalyzedImage Image, string En)> lines)
    {
        var same = lines.Where(l => l.En.Trim().Length > 0)
            .GroupBy(l => l.En.Trim(), StringComparer.OrdinalIgnoreCase)
            .Where(g => g.Count() > 1)
            .ToDictionary(g => g.Key, g => g.Select(l => l.Image).ToList(), StringComparer.OrdinalIgnoreCase);
        var found = new Dictionary<string, IReadOnlyList<string>>(StringComparer.Ordinal);
        foreach (var (image, raw) in lines)
        {
            var reasons = Reasons(image, raw.Trim(), same).ToList();
            if (reasons.Count > 0) found[image.Id] = reasons;
        }
        return found;
    }

    private static IEnumerable<string> Reasons(AnalyzedImage image, string en, IReadOnlyDictionary<string, List<AnalyzedImage>> same)
    {
        if (en.Length == 0) { yield return NoLine; yield break; }
        if (same.TryGetValue(en, out var group))
        {
            var others = group.Where(i => i.Id != image.Id).ToList();
            yield return others.Count == 1
                ? $"{others[0].DisplayName}와(과) 문장이 똑같음"
                : $"{others[0].DisplayName} 외 {others.Count - 1}장과 문장이 똑같음";
        }
        int words = en.Split(' ', StringSplitOptions.RemoveEmptyEntries).Length;
        if (words < FewestWords) yield return TooShort;
        else if (words > MostWords) yield return TooLong;
        var issues = LineIssues.Of(en);
        if (issues.Looks.Count > 0) yield return Looks;
        if (issues.Absent.Count > 0) yield return Absent;
        if (issues.Vague.Count > 0) yield return Vague;
        if (issues.Inside.Count > 0) yield return Inside;
        if (ManWords().IsMatch(en) && image.General.Count > 0
            && !image.General.Any(kv => kv.Value >= ManScore && ManTags().IsMatch(kv.Key.Replace('_', ' ')))) yield return ManNotTagged;
    }
}
