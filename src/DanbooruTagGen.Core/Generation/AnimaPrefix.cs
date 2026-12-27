using System.Text.RegularExpressions;

namespace DanbooruTagGen.Core.Generation;

/// <summary>매 줄 앞에 붙는 품질 태그(앞머리)를 Anima 공식 모델 카드에 비춰 본다(설계 2026-12-27 P). 카드가 아는 앞머리 낱말은
/// 품질(masterpiece · best quality · good quality …), 점수(score_1 … score_9), 시기(year 2025 · newest …), 메타(highres · absurdres …), 안전 태그다.
/// 막지 않고 알리기만 한다 — 고칠지는 사용자가 정한다. 저장된 글은 건드리지 않는다.</summary>
public static partial class AnimaPrefix
{
    /// <summary>공식 카드의 권장 앞머리("masterpiece, best quality, score_7, safe")에서 <c>safe</c>를 뺀 것 — 안전 태그는 작업대가 장면 카드마다
    /// 그림 등급으로 붙인다(<see cref="AnimaTags"/>).</summary>
    public const string Recommended = "masterpiece, best quality, score_7";

    /// <summary>다른 모델(Illustrious · NoobAI · Animagine · SD1.5)의 품질 낱말. Anima 카드에는 없다.</summary>
    private static readonly HashSet<string> Unlearned = new(StringComparer.Ordinal)
    {
        "amazing_quality", "great_quality", "high_quality", "very_aesthetic", "aesthetic", "very_awa", "displeasing", "very_displeasing",
        "extremely_detailed", "very_detailed", "ultra_detailed", "ultra-detailed", "highly_detailed", "8k", "4k", "best_aesthetic",
    };

    private const string Uncensored = "uncensored";

    [GeneratedRegex(@"^score_\d$")]
    private static partial Regex Score();

    [GeneratedRegex(@"^score_\d_up$")]
    private static partial Regex PonyScore();

    /// <summary>앞머리에서 Anima 카드와 다른 곳마다 한 문장. 같은 낱말은 한 번만, 적힌 순서대로. 다른 곳이 없으면 빈 목록.</summary>
    public static IReadOnlyList<string> Notes(string prefix)
    {
        // 쉼표 목록으로 자른다(TagKey.SplitList) — TagKey.Split은 공백 낱말이 섞인 목록을 문장 하나로 본다.
        var pieces = TagKey.SplitList(prefix ?? "").Select(p => TagKey.StripWeight(p, out _).Trim())
            .Select(text => new TagFragment(text, TagKey.Normalize(text))).Where(f => f.Key.Length > 0)
            .DistinctBy(f => f.Key, StringComparer.Ordinal).ToList();
        var notes = new List<string>();
        void Note(Func<TagFragment, bool> which, Func<string, int, string> say)
        {
            var hit = pieces.Where(which).Select(f => f.Text).ToList();
            if (hit.Count > 0) notes.Add(say(string.Join(" · ", hit), hit.Count));
        }

        Note(f => Unlearned.Contains(f.Key), (words, _) => $"{words} — Anima 공식 카드에 없는 낱말입니다(토큰만 쓰고 잘 듣지 않습니다)");
        Note(f => PonyScore().IsMatch(f.Key), (words, _) => $"{words} — Pony 표기입니다. Anima는 score_7처럼 숫자만 씁니다");
        int scores = pieces.Count(f => Score().IsMatch(f.Key));
        if (scores > 1)
            Note(f => Score().IsMatch(f.Key), (words, n) => $"점수 태그가 {n}개입니다({words}) — 공식 권장은 score_7 하나입니다");
        Note(f => f.Key == Uncensored, (words, _) => $"{words} — 품질이 아니라 내용 태그라 모든 줄(등급이 safe인 장면까지)에 붙습니다");
        Note(f => AnimaTags.IsSafety(f.Key), (words, _) => $"{words} — 안전 태그는 작업대가 장면 카드마다 그림 등급으로 붙입니다. 앞머리에도 있으면 한 줄에 등급이 둘이 됩니다");
        return notes;
    }
}
