using System.Text.RegularExpressions;
using DanbooruTagGen.Core.Generation;

namespace DanbooruTagGen.Core.Workbench.Reading;

/// <summary>태거 점수를 모델이 잘못 읽지 않을 힌트로 바꾼 것. 사람 수, 여자 쪽 특징, 남자 쪽 특징, 그 밖.</summary>
public sealed record TagHintGroups(IReadOnlyList<string> People, IReadOnlyList<string> Women, IReadOnlyList<string> Men, IReadOnlyList<string> Other)
{
    /// <summary>그림 속 사람(<see cref="PictureCast.Of"/> — 태그 기준값과 따로 판단한다).</summary>
    public PictureCast Cast { get; init; } = PictureCast.Unknown;
}

/// <summary>태거 결과를 그림 읽기용 힌트로 만든다. 그대로 주면 모델이 <c>1girl</c>을 "소녀"로 읽고(성인 규칙 위반),
/// 피부색·신체 특징을 엉뚱한 사람에게 붙인다. 그래서 세는 태그는 사람 수로, girl/boy는 woman/man으로 바꾸고,
/// 어린 쪽·메타·검열 태그는 빼고, 남은 것을 누구 특징인지로 나눈다.
/// 못 쓰는 낱말(<see cref="SentenceGuard.Blocking"/> — school uniform · mature …)이 든 태그는 어디에도 주지 않는다: 주면 모델이 그대로 옮겨 적어 답이 통째로 버려졌다
/// (사용자가 본 "문장을 받지 못했습니다", 2026-12-27). 옷은 다른 태그(세일러복 · 주름치마)가 말한다.</summary>
public static partial class TagHints
{
    private static readonly Dictionary<string, string> Counts = new(StringComparer.Ordinal)
    {
        ["1girl"] = "one woman", ["2girls"] = "two women", ["3girls"] = "three women", ["4girls"] = "four women",
        ["5girls"] = "five women", ["6+girls"] = "six or more women", ["multiple_girls"] = "several women",
        ["1boy"] = "one man", ["2boys"] = "two men", ["3boys"] = "three men", ["4boys"] = "four men",
        ["5boys"] = "five men", ["6+boys"] = "six or more men", ["multiple_boys"] = "several men",
    };

    [GeneratedRegex(@"loli|shota|child|aged_down|kid|_text$|speech_bubble|^comic$|monochrome|greyscale|translat|censor|artist_name|watermark")]
    private static partial Regex Drop();

    [GeneratedRegex(@"\b(girl|boy)(s?)\b")]
    private static partial Regex YouthWord();

    [GeneratedRegex(@"\bwom[ae]n\b|breast|pussy|nipple|areola|cleavage|clitor|vagin")]
    private static partial Regex WomanSide();

    [GeneratedRegex(@"\bmale\b|\bm[ae]n\b|penis|testic|erection")]
    private static partial Regex ManSide();

    /// <param name="isLook">캐릭터 생김새 태그(<see cref="TagJudge.IsCharacterLook"/>). 주면 뺀다 — 주면 모델이 그대로 문장에 옮겨 적는다.</param>
    public static TagHintGroups From(AnalyzedImage image, float threshold, Func<string, bool>? isLook = null)
    {
        var raw = image.General.Where(kv => kv.Value >= threshold && isLook?.Invoke(kv.Key) != true)
            .OrderByDescending(kv => kv.Value).ThenBy(kv => kv.Key, StringComparer.Ordinal)
            .Select(kv => kv.Key).ToList();
        var people = raw.Where(Counts.ContainsKey).Select(t => Counts[t]).ToList();
        var rest = raw.Where(t => !Counts.ContainsKey(t) && !Drop().IsMatch(t)).Select(Plain).Where(Speakable).ToList();
        List<string> women = new(), men = new(), other = new();
        foreach (var t in rest)
        {
            var side = Side(t, rest);
            (side == 'w' ? women : side == 'm' ? men : other).Add(t);
        }
        return new TagHintGroups(people, women, men, other) { Cast = PictureCast.Of(image) };
    }

    /// <summary>장면 문장 질문에 줄 카드 · 고정 태그를 낱말로(<see cref="From"/>와 같은 변환): 가중치를 벗기고, 세는 태그는 사람 수로,
    /// 어린 쪽 · 메타 태그와 생김새는 빼고, girl/boy는 woman/man으로, 밑줄은 띄어쓰기로. 같은 것은 한 번만, 넣은 순서대로 ", "로 잇는다.
    /// 문장(카드에 들어간 장면 문장)은 넣지 않는다 — 넣으면 모델이 그대로 베낀다. <paramref name="most"/>: 많아야 이만큼(앞에서부터).</summary>
    public static string Words(IEnumerable<string> raws, Func<string, bool>? isLook, int most = int.MaxValue)
    {
        var words = new List<string>();
        var seen = new HashSet<string>(StringComparer.Ordinal);
        foreach (var raw in raws)
        {
            if (string.IsNullOrWhiteSpace(raw) || BundleTags.IsSentence(raw)) continue;
            foreach (var key in CandidateKeys.Of(raw))
            {
                if (isLook?.Invoke(key) == true || AnimaTags.IsSafety(key)) continue;   // 등급은 그림에 그릴 것이 아니다
                string? word = Counts.TryGetValue(key, out var people) ? people : Drop().IsMatch(key) ? null : Plain(key);
                if (word is { Length: > 0 } && Speakable(word) && seen.Add(word)) words.Add(word);
                if (words.Count >= most) return string.Join(", ", words);
            }
        }
        return string.Join(", ", words);
    }

    /// <summary>사람 수를 세는 태그인가(1girl · 2boys …).</summary>
    public static bool IsCount(string key) => Counts.ContainsKey(key);

    /// <summary>JoyCaption에 줄 태그(설계 2026-12-26 E): 기준 이상을 점수순으로, 낱말로(girl/boy는 woman/man, 밑줄은 띄어쓰기). 사람 수(사람 줄이 따로 말한다) ·
    /// 메타 · 어린 쪽 · 생김새(주면 그대로 옮겨 적는다) · 몸속 보기(<see cref="TagJudge.InsideViewKeys"/> — 묘사가 몸속을 말하면 몸에 구멍이 그려진다)는 뺀다.
    /// 같은 낱말은 한 번, 많아야 <paramref name="most"/>개를 ", "로 잇는다. 남는 것이 없으면 빈 글.</summary>
    public static string ForCaption(AnalyzedImage image, float threshold, Func<string, bool>? isLook, int most = 30) =>
        string.Join(", ", image.General
            .Where(kv => kv.Value >= threshold && !Counts.ContainsKey(kv.Key) && !Drop().IsMatch(kv.Key) && !TagJudge.InsideViewKeys.Contains(kv.Key) && isLook?.Invoke(kv.Key) != true)
            .OrderByDescending(kv => kv.Value).ThenBy(kv => kv.Key, StringComparer.Ordinal)
            .Select(kv => Plain(kv.Key)).Where(Speakable).Distinct(StringComparer.Ordinal).Take(most));

    /// <summary>문장에 써도 되는 낱말인가(고쳐도 남는 못 쓰는 낱말이 없다 — girl/boy는 <see cref="Plain"/>이 이미 바꿨다).</summary>
    private static bool Speakable(string word) => SentenceGuard.Blocking(word).Count == 0;

    private static string Plain(string tag) =>
        YouthWord().Replace(tag.Replace('_', ' '), m => (m.Groups[1].Value == "girl" ? "wom" : "m") + (m.Groups[2].Value.Length > 0 ? "en" : "an"));

    /// <summary>피부색은 태그만으로는 누구 것인지 모른다 — 남자/여자 쪽 피부색 태그가 한쪽만 있을 때만 그쪽에 붙인다.</summary>
    private static char Side(string tag, IReadOnlyList<string> all)
    {
        if (tag == "dark skin")
        {
            bool male = all.Contains("dark-skinned male"), female = all.Contains("dark-skinned female");
            return male && !female ? 'm' : female && !male ? 'w' : 'o';
        }
        if (tag.Contains("female", StringComparison.Ordinal) || WomanSide().IsMatch(tag)) return 'w';
        if (ManSide().IsMatch(tag)) return 'm';
        return 'o';
    }
}
