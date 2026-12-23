using System.Text.RegularExpressions;

namespace DanbooruTagGen.Core.Workbench.Reading;

/// <summary>장면 문장에 남은 고칠 것(설계 2026-12-24): 지우고도 남은 여자의 생김새, 없는 것을 말하는 말(그림 모델은 말한 것을 그려 넣는다 —
/// docs/tagqna-tips.md), 추측 · 추상 말(그릴 것이 없다). 모델 없이 글로만 찾는다. 나온 만큼 담는다 — 고친 답이 나아졌는지 <see cref="Count"/>로 본다.</summary>
public sealed partial record LineIssues(IReadOnlyList<string> Looks, IReadOnlyList<string> Absent, IReadOnlyList<string> Vague)
{
    public int Count => Looks.Count + Absent.Count + Vague.Count;

    public bool Any => Count > 0;

    private static readonly LineIssues None = new([], [], []);

    public static LineIssues Of(string en) =>
        string.IsNullOrWhiteSpace(en) ? None : new(LookWords.Found(en), Found(AbsentWords(), en), Found(VagueWords(), en));

    // 낱말 전체만 — nose · knot · notice는 아니다.
    [GeneratedRegex(@"\b(?:not|no|without|never|nothing|none|neither|nor|nobody|nowhere|cannot|missing|absent|lacks?|lacking)\b|\b[a-z]+n['’]t\b",
        RegexOptions.IgnoreCase)]
    private static partial Regex AbsentWords();

    // 추측(seems · maybe …)과 그릴 것이 없는 추상 말(taboo · atmosphere …). appear는 "appears to"만 — "a man appears in the doorway"는 보이는 일이다.
    [GeneratedRegex(
        @"\b(?:seem(?:s|ed|ingly)?|appear(?:s|ed|ing)?\s+to|apparently|possibly|perhaps|maybe|might|could\s+be|may\s+be|likely|probably|presumably|" +
        @"suggest\w*|impl(?:y|ies|ied|ying)|as\s+if|as\s+though|somehow|something|sort\s+of|kind\s+of|" +
        @"taboo|betray\w*|violat\w*|illicit|forbidden|secret(?:ly)?|intima\w*|sensual\w*|passion\w*|atmosphere|mood|sense\s+of|conve(?:y|ys|ying)|evok(?:e|es|ing))\b",
        RegexOptions.IgnoreCase)]
    private static partial Regex VagueWords();

    private static List<string> Found(Regex words, string en) => words.Matches(en).Select(m => m.Value).ToList();
}
