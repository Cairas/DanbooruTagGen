using System.Text.RegularExpressions;

namespace DanbooruTagGen.Core.Workbench.Reading;

/// <summary>헷갈리기 쉬운 태그의 뜻(설계 2026-12-25 D). 태그가 아니라 자연어로 옮기다 보니 상태(벌어져 · 올라가 있음)를 행동(지금 손으로 벌림 · 올림)으로 읽어
/// 손이 늘고(사용자가 본 손 3~4개), 몸속을 말하면 몸에 구멍이 그려진다. 뜻은 단부루 위키 본문으로 확인한 것만 넣는다
/// (docs/picture-expression-research.md 5절 — 읽지 못한 태그는 넣지 않는다). 태그 낱말은 밑줄 대신 띄어쓰기(<see cref="TagHints"/>와 같다).</summary>
public static partial class TagGlossary
{
    /// <summary>한 질문에 싣는 풀이의 수 — 그림을 싣는 서버(문맥 4,096)에서도 질문이 넘치지 않게.</summary>
    public const int Most = 6;

    private const string Lift = "is raised (by her, by someone else or just lifted), so describe a hand on it only if you see one";

    private static readonly (string Word, string Meaning)[] Entries =
    [
        ("gaping", "the anus or pussy stays open by itself after sex, with nobody holding it open (no hands)"),
        ("spread pussy", "the pussy lips are held wide open, usually by fingers (say whose only if you see them)"),
        ("spreading own pussy", "her own fingers hold her pussy lips open"),
        ("spreading another's pussy", "someone else's fingers hold the pussy lips open"),
        ("spread anus", "the anus is held open, usually by fingers or by pulling the buttocks apart"),
        ("spread legs", "the legs are wide apart, a posture (nobody needs to hold them)"),
        ("panties aside", "the panties are pushed to one side so the genitals show, not pulled down"),
        ("panty pull", "the panties sit lower than normal, pulled down but not off (nobody has to be pulling them now)"),
        ("clothes pull", "the clothing has been pulled down to show the breasts or crotch (nobody has to be pulling it now)"),
        ("clothes lift", "the clothing " + Lift),
        ("skirt lift", "the skirt " + Lift),
        ("shirt lift", "the shirt " + Lift),
        ("dress lift", "the dress " + Lift),
        ("lifting own clothes", "she lifts her own clothing with her hands"),
        ("lifting another's clothes", "someone lifts another person's clothing"),
        ("double handjob", "one person gives two handjobs at once, one hand on each of two penises"),
        ("two-handed handjob", "one person strokes one penis with both hands"),
        ("cooperative handjob", "two or more people stroke the same penis"),
        // 아래 여섯은 E 작업(2026-12-26)에 위키 본문으로 읽었다 — 괄호는 그림대로 쓰게 하는 지시(손 · 몸속).
        ("handjob", "a penis is massaged by hand, usually until ejaculation (describe only the hands you can see doing it)"),
        ("fingering", "fingers rub or go into the pussy, anus or mouth (if she does it to herself, it is masturbation)"),
        ("cum in pussy", "cum has been left inside her pussy after ejaculation (describe only what shows from the outside, such as cum at the opening)"),
        ("imminent penetration", "vaginal or anal penetration is about to happen but has not happened yet (nothing is inside yet)"),
        ("deep penetration", "the penis is all the way in, to the base, with only the testicles showing (describe it from the outside)"),
        ("spread ass", "the buttocks are spread apart to fully show the anus (say whose hands only if you see them)"),
        ("grabbing another's breast", "someone gropes another person's breast with a hand"),
        ("grabbing own breast", "she gropes her own breast with her own hand"),
        ("pov hands", "one or both of the viewer's own hands reach into the picture (they are the viewer's, not another person's)"),
        ("stomach bulge", "the belly bulges outward from deep penetration, seen from the outside (not a view inside the body)"),
        ("internal cumshot", "an x-ray or cross-section view of ejaculation inside the body (leave that inside view out)"),
        ("x-ray", "a see-through view of the inside of a body (leave it out)"),
        ("cross-section", "a separate inset drawing the inside of a body (leave it out)"),
        ("anal cross-section", "a separate inset drawing the inside of a body (leave it out)"),
    ];

    private static readonly Dictionary<string, string> Meanings = Entries.ToDictionary(e => e.Word, e => e.Meaning, StringComparer.OrdinalIgnoreCase);

    // 그림 설명(자연어)에서 찾을 것 — 구멍 이야기의 gaping만("mouth gaping"은 아니다), 볼록한 배, 몸속 보기.
    [GeneratedRegex(@"\bgap(?:e|es|ed|ing)\b(?:\s+[\w'-]+){0,3}?\s+(?:pussy|anus|asshole|vagina|hole)\b|\b(?:pussy|anus|asshole|vagina|hole)\b(?:\s+[\w'-]+){0,3}?\s+gap(?:e|es|ed|ing)\b",
        RegexOptions.IgnoreCase)]
    private static partial Regex GapingText();

    [GeneratedRegex(@"\bstomach\s+bulge|\bbulg(?:e|es|ing)\s+(?:in|of|on)\s+(?:her|the)\s+(?:stomach|belly|abdomen)|\b(?:belly|stomach|abdomen)\s+bulg\w*",
        RegexOptions.IgnoreCase)]
    private static partial Regex BulgeText();

    [GeneratedRegex(@"\bx-?rays?\b", RegexOptions.IgnoreCase)]
    private static partial Regex XrayText();

    [GeneratedRegex(@"\bcross-?sections?\b", RegexOptions.IgnoreCase)]
    private static partial Regex CrossSectionText();

    /// <summary>"낱말 = 뜻" 목록: <paramref name="words"/>(태그 낱말)에 맞는 것, 이어서 <paramref name="text"/>(그림 설명)에서 찾은 것. 같은 것은 한 번, 많아야 <see cref="Most"/>개.</summary>
    public static IReadOnlyList<string> For(IEnumerable<string> words, string? text = null)
    {
        var found = new List<string>();
        foreach (var word in words) Add(found, word.Trim());
        if (!string.IsNullOrWhiteSpace(text))
        {
            if (GapingText().IsMatch(text)) Add(found, "gaping");
            if (BulgeText().IsMatch(text)) Add(found, "stomach bulge");
            if (XrayText().IsMatch(text)) Add(found, "x-ray");
            if (CrossSectionText().IsMatch(text)) Add(found, "cross-section");
        }
        return found.Take(Most).Select(w => $"{w} = {Meanings[w]}").ToList();
    }

    private static void Add(List<string> found, string word)
    {
        if (Meanings.ContainsKey(word) && !found.Contains(word, StringComparer.OrdinalIgnoreCase)) found.Add(word.ToLowerInvariant());
    }

    /// <summary>질문에 붙일 한 줄(앞에 줄바꿈). 풀 것이 없으면 빈 글.</summary>
    public static string Note(IEnumerable<string> words, string? text = null) =>
        For(words, text) is { Count: > 0 } glosses ? "\nWhat some of these words mean here: " + string.Join("; ", glosses) + "." : "";

    /// <summary>카드 · 고정 태그 낱말(<see cref="TagHints.Words"/>, ", "로 이음)을 낱말 목록으로.</summary>
    public static IEnumerable<string> Split(string tags) => tags.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
}
