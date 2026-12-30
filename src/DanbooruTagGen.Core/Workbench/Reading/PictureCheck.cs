using System.Text.RegularExpressions;

namespace DanbooruTagGen.Core.Workbench.Reading;

/// <summary>맞대보기 한 줄의 결과(설계 2026-12-26 E): 그림에 없다고 짚은 곳(문장에 있는 것만 — 없으면 빈 목록)과,
/// 고칠 것으로 골랐으면(<see cref="IssueKinds.Unseen"/>) 고친 줄(고르지 않았거나 못 고쳤으면 null).</summary>
public sealed record LineCheck(IReadOnlyList<string> Unseen, SceneLine? Fixed)
{
    /// <summary>글에 빠진 것(설계 2026-12-30 AL): 그림에는 있는데 처음 글이 말하지 않은 중요한 것(모델이 쓴 짧은 말, <see cref="PictureCheck.LeftOutPhrases"/>). 없으면 빈 목록.</summary>
    public IReadOnlyList<string> LeftOut { get; init; } = [];

    /// <summary>글에 빠진 것을 더한 줄(고칠 것으로 골랐을 때 — 그림에 없는 것을 고쳤으면 그 위에). 고르지 않았거나 못 더했으면 null.</summary>
    public SceneLine? Added { get; init; }

    /// <summary>앱이 고친 마지막 줄(더한 줄, 없으면 그림에 없는 것을 고친 줄). 고치지 않았으면 null.</summary>
    public SceneLine? Final => Added ?? Fixed;
}

/// <summary>한 줄 맞대보기의 답: 그림에 없는 곳(문장에 있는 것만, <see cref="PictureCheck.Phrases"/>)과 글에 빠진 것(<see cref="PictureCheck.LeftOutPhrases"/>).</summary>
public sealed record PictureFinding(IReadOnlyList<string> Unseen, IReadOnlyList<string> LeftOut);

/// <summary>그림과 맞대보기(설계 2026-12-26 E): 다 쓴 장면 문장을 그 그림과 맞대어, 문장 가운데 그림에 없거나 다르게 있는 곳을 문장에서 그대로 베껴 받는다.
/// 모델이 문장에 없는 말을 보내면 버린다 — 짚은 곳이 문장 밖이면 고칠 수도 보일 수도 없다. 모델 답도 틀릴 수 있어 확인 창에는 "확인할 것"으로만 보인다.</summary>
/// <remarks>같은 물음에서 글에 빠진 것도 받는다(설계 2026-12-30 AL — 사용자: "그림을 60%쯤만 따른다"): 하는 일 · 몸 놓임 · 손 · 닿는 곳 · 구도처럼 장면을 이루는 것만,
/// 모델이 쓴 짧은 말로(글에 없으니 베낄 수 없다). 생김새 · 옷 · 분위기 · 배경의 작은 것 · 켜진 축이 고르는 칸은 묻지 않는다.</remarks>
public static partial class PictureCheck
{
    /// <summary>여러 줄 원문 글의 줄바꿈을 \n으로 — 원문 문자열은 소스 파일의 줄바꿈을 따라, 받은 곳(CRLF로 받은 저장소)에 따라 질문 글이 달라졌다(2026-12-29 AF).</summary>
    private static string Lf(string text) => text.ReplaceLineEndings("\n");

    /// <summary>한 줄에 짚는 곳의 수 — 많으면 고치기가 문장을 통째로 다시 쓴다.</summary>
    public const int Most = 4;

    /// <summary>한 줄에 받는 글에 빠진 것의 수 — 많으면 더한 글이 길이 한도를 넘고, 작은 것까지 끼어든다.</summary>
    public const int MostLeftOut = 3;

    /// <summary>이보다 짧은 말은 짚은 곳으로 치지 않는다("he" · "a" 같은 것은 문장 어디에나 있다).</summary>
    private const int MinLength = 3;

    private static readonly string Ask = Lf("""
        The picture is attached. Below is English text that another model wrote from this picture for an image generator. It can be wrong.
        Compare the text with the picture and make two lists.
        not_in_picture: the parts of the text that the picture does not show, or shows differently: a person, a body part, a hand, an object, a piece of clothing, an action, a pose or a place that is not in the picture, or not the way the text says.
        Copy each such part word for word from the text, a few words each. Do not list what the picture shows correctly.
        left_out: at most three important things the picture clearly shows that the text does not say: @KINDS@. Write each in a few plain English words about the picture.
        Do not list looks (hair, eyes, skin, body type), clothing, the mood, writing in the picture, small background details, or anything the text already says.@SKIP@@CAST@

        text: @LINE@

        Reply with JSON only:
        {"not_in_picture": ["words copied from the text"], "left_out": ["a few words about the picture"]}
        Give an empty list where there is nothing: {"not_in_picture": [], "left_out": []}
        """);

    /// <summary>그림(부르는 쪽이 싣는다)과 함께 물을 글. <paramref name="cast"/>: 그림 속 사람(태거) — 확실할 때만 한 줄 더한다.
    /// <paramref name="elsewhere"/>: 켜진 축이 고르는 칸 — 글에 빠진 것으로 묻지 않는다(문장에 쓰지 말라고 한 것이다).
    /// <paramref name="core"/>: 컨셉 핵심(<see cref="ConceptWords.Core"/>, 설계 2026-12-30 AN) — 비지 않으면 글에 빠진 것의 맨 앞 종류로 묻는다.</summary>
    public static string Prompt(string line, PictureCast? cast = null, Elsewhere elsewhere = Elsewhere.None, string core = "") =>
        Ask.Replace("@KINDS@", Kinds(elsewhere, core)).Replace("@SKIP@", Skip(elsewhere))
            .Replace("@CAST@", ReadingPrompts.CastLine(cast) is { Length: > 0 } people ? "\n" + people : "").Replace("@LINE@", line.Trim());

    private static string Kinds(Elsewhere elsewhere, string core)
    {
        var kinds = new List<string>();
        if (!string.IsNullOrWhiteSpace(core)) kinds.Add($"how the theme of this picture set ({core.Trim()}) shows");
        kinds.Add("what each person is doing");
        if (!elsewhere.HasFlag(Elsewhere.Pose)) kinds.Add("how a body is placed or posed");
        kinds.Add("where a hand is and what it touches");
        kinds.Add("where two bodies touch");
        if (!elsewhere.HasFlag(Elsewhere.Viewpoint)) kinds.Add("how the shot is framed");
        return string.Join(", ", kinds);
    }

    private static string Skip(Elsewhere elsewhere)
    {
        var skip = new List<string>();
        if (elsewhere.HasFlag(Elsewhere.Expression)) skip.Add("her facial expression");
        if (elsewhere.HasFlag(Elsewhere.Viewpoint)) skip.Add("the camera angle or framing");
        if (elsewhere.HasFlag(Elsewhere.Pose)) skip.Add("her body pose");
        if (elsewhere.HasFlag(Elsewhere.Position)) skip.Add("the name of the sex position");
        if (elsewhere.HasFlag(Elsewhere.Props)) skip.Add("props, toys or body decorations");
        return skip.Count == 0 ? "" : $" Also do not list {string.Join(", ", skip)}: they are chosen separately.";
    }

    /// <summary>답에서 짚은 곳들. 그 칸이 없거나 JSON이 아니면 null(못 읽음 — 다시 묻는다).</summary>
    public static IReadOnlyList<string>? Read(string content) => ReadingParser.Unseen(content);

    /// <summary>답에서 글에 빠진 것(<see cref="ReadingParser.LeftOut"/>) — 그 칸이 없으면 빈 목록.</summary>
    public static IReadOnlyList<string> ReadLeftOut(string content) => ReadingParser.LeftOut(content) ?? [];

    /// <summary>글에 빠진 것으로 받은 말을 다듬는다: 따옴표 · 문장부호를 벗기고, 너무 짧은 것 · 이미 글에 있는 것(<see cref="Covered"/>) ·
    /// 문장에 쓰면 안 되는 말(생김새 · 옷 · 없는 것 · 추측 · 몸속 — <see cref="LineIssues"/>)이 든 것 · 앞의 것과 겹치는 것은 버린다. 많아야 <see cref="MostLeftOut"/>개.</summary>
    public static IReadOnlyList<string> LeftOutPhrases(IEnumerable<string> found, string line, CharacterOwned owned = default)
    {
        var kept = new List<string>();
        foreach (var raw in found)
        {
            var phrase = Spaces().Replace(raw.Trim().Trim('"', '\'', '.', ',', ';', ':', '!', '?', '-', ' '), " ");
            if (phrase.Length < MinLength || ContentWords(phrase).Count == 0 || Covered(line, phrase) || LineIssues.Of(phrase, owned).Any) continue;
            if (kept.Any(k => Covered(k, phrase) || Covered(phrase, k))) continue;
            kept.Add(phrase);
            if (kept.Count == MostLeftOut) break;
        }
        return kept;
    }

    /// <summary><paramref name="text"/>에 아직 빠진 것 — 더한 답이 나아졌는지, 확인 창에 보일지(<see cref="Covered"/>).</summary>
    public static IReadOnlyList<string> StillLeftOut(string text, IEnumerable<string> leftOut) => leftOut.Where(p => !Covered(text, p)).ToList();

    /// <summary>글이 그 말을 담았다고 본다: 말의 내용 낱말 가운데 반을 넘는 것이 글에 있다. 글에 없던 것이라 베낀 말로 찾을 수 없어 낱말로 견준다 —
    /// 낱말 끝(-s · -es · -ed · -ing · -e)은 가리지 않고, 관사 · 대명사 · 짧은 이음말은 세지 않는다. 내용 낱말이 없으면 담았다고 본다.</summary>
    public static bool Covered(string text, string phrase)
    {
        var words = ContentWords(phrase);
        if (words.Count == 0) return true;
        var have = ContentWords(text).ToHashSet(StringComparer.Ordinal);
        return words.Count(have.Contains) * 2 > words.Count;
    }

    private static readonly HashSet<string> Stop = new(StringComparer.Ordinal)
    {
        "the", "and", "her", "his", "she", "him", "they", "them", "their", "its", "with", "from", "into", "onto", "for", "are", "was", "one", "other", "each",
        "both", "that", "this", "there", "than", "then", "very", "also", "which", "who", "whose", "has", "have", "being", "while", "about",
    };

    private static List<string> ContentWords(string text) =>
        Letters().Matches(text.ToLowerInvariant()).Select(m => Stem(m.Value)).Where(w => w.Length >= 3 && !Stop.Contains(w)).Distinct(StringComparer.Ordinal).ToList();

    private static string Stem(string word)
    {
        if (Stop.Contains(word)) return word;
        var w = word;
        if (w.Length > 5 && w.EndsWith("ing", StringComparison.Ordinal))
        {
            w = w[..^3];
            if (w.Length > 3 && w[^1] == w[^2]) w = w[..^1];   // gripping → grip
        }
        else if (w.Length > 4 && w.EndsWith("ed", StringComparison.Ordinal)) w = w[..^2];
        else if (w.Length > 4 && (w.EndsWith("ches", StringComparison.Ordinal) || w.EndsWith("shes", StringComparison.Ordinal) || w.EndsWith("sses", StringComparison.Ordinal)
                 || w.EndsWith("xes", StringComparison.Ordinal))) w = w[..^2];
        else if (w.Length > 3 && w.EndsWith('s') && !w.EndsWith("ss", StringComparison.Ordinal)) w = w[..^1];
        if (w.Length > 3 && w.EndsWith('e')) w = w[..^1];   // place · placed · places → plac
        return w;
    }

    [GeneratedRegex(@"[a-z]+")]
    private static partial Regex Letters();

    /// <summary>짚은 곳 가운데 문장에 낱말 그대로 있는 것만(대소문자 · 띄어쓰기는 가리지 않고, 낱말 중간은 치지 않는다), 문장에 적힌 꼴로.
    /// 앞뒤 따옴표 · 문장부호는 벗기고, 이미 고른 곳과 겹치면(하나가 다른 하나에 들면) 앞의 것만, 많아야 <see cref="Most"/>개.</summary>
    public static IReadOnlyList<string> Phrases(IEnumerable<string> found, string line)
    {
        var kept = new List<string>();
        foreach (var raw in found)
        {
            var phrase = Spaces().Replace(raw.Trim().Trim('"', '\'', '.', ',', ';', ':', '!', '?', ' '), " ");
            if (phrase.Length < MinLength || Find(line, phrase) is not { } match) continue;
            var written = Spaces().Replace(match.Value, " ");
            if (kept.Any(k => Find(k, written) is not null || Find(written, k) is not null)) continue;
            kept.Add(written);
            if (kept.Count == Most) break;
        }
        return kept;
    }

    /// <summary><paramref name="text"/>에 아직 남은 곳(<see cref="Phrases"/>와 같은 맞춤) — 고친 답이 나아졌는지, 확인 창에 보일지.</summary>
    public static IReadOnlyList<string> Remaining(string text, IEnumerable<string> phrases) => phrases.Where(p => Find(text, p) is not null).ToList();

    private static Match? Find(string text, string phrase)
    {
        var words = phrase.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        if (words.Length == 0) return null;
        var match = Regex.Match(text, @"(?<!\w)" + string.Join(@"\s+", words.Select(Regex.Escape)) + @"(?!\w)", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
        return match.Success ? match : null;
    }

    [GeneratedRegex(@"\s+")]
    private static partial Regex Spaces();
}
