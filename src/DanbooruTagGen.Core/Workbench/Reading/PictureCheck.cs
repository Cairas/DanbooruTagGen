using System.Text.RegularExpressions;

namespace DanbooruTagGen.Core.Workbench.Reading;

/// <summary>맞대보기 한 줄의 결과(설계 2026-12-26 E): 그림에 없다고 짚은 곳(문장에 있는 것만 — 없으면 빈 목록)과,
/// 고칠 것으로 골랐으면(<see cref="IssueKinds.Unseen"/>) 고친 줄(고르지 않았거나 못 고쳤으면 null).</summary>
public sealed record LineCheck(IReadOnlyList<string> Unseen, SceneLine? Fixed);

/// <summary>그림과 맞대보기(설계 2026-12-26 E): 다 쓴 장면 문장을 그 그림과 맞대어, 문장 가운데 그림에 없거나 다르게 있는 곳을 문장에서 그대로 베껴 받는다.
/// 모델이 문장에 없는 말을 보내면 버린다 — 짚은 곳이 문장 밖이면 고칠 수도 보일 수도 없다. 모델 답도 틀릴 수 있어 확인 창에는 "확인할 것"으로만 보인다.</summary>
public static partial class PictureCheck
{
    /// <summary>여러 줄 원문 글의 줄바꿈을 \n으로 — 원문 문자열은 소스 파일의 줄바꿈을 따라, 받은 곳(CRLF로 받은 저장소)에 따라 질문 글이 달라졌다(2026-12-29 AF).</summary>
    private static string Lf(string text) => text.ReplaceLineEndings("\n");

    /// <summary>한 줄에 짚는 곳의 수 — 많으면 고치기가 문장을 통째로 다시 쓴다.</summary>
    public const int Most = 4;

    /// <summary>이보다 짧은 말은 짚은 곳으로 치지 않는다("he" · "a" 같은 것은 문장 어디에나 있다).</summary>
    private const int MinLength = 3;

    private static readonly string Ask = Lf("""
        The picture is attached. Below is English text that another model wrote from this picture for an image generator. It can be wrong.
        Compare the text with the picture. Find the parts of the text that the picture does not show, or shows differently: a person, a body part, a hand, an object, a piece of clothing, an action, a pose or a place that is not in the picture, or not the way the text says.
        Copy each such part word for word from the text, a few words each. Do not list what the picture shows correctly, and do not list what the text leaves out.@CAST@

        text: @LINE@

        Reply with JSON only:
        {"not_in_picture": ["words copied from the text"]}
        If the whole text matches the picture: {"not_in_picture": []}
        """);

    /// <summary>그림(부르는 쪽이 싣는다)과 함께 물을 글. <paramref name="cast"/>: 그림 속 사람(태거) — 확실할 때만 한 줄 더한다.</summary>
    public static string Prompt(string line, PictureCast? cast = null) =>
        Ask.Replace("@CAST@", ReadingPrompts.CastLine(cast) is { Length: > 0 } people ? "\n" + people : "").Replace("@LINE@", line.Trim());

    /// <summary>답에서 짚은 곳들. 그 칸이 없거나 JSON이 아니면 null(못 읽음 — 다시 묻는다).</summary>
    public static IReadOnlyList<string>? Read(string content) => ReadingParser.Unseen(content);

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
