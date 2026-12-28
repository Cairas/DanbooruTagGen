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
    public const string Clothing = "옷 이름이 남아 있음(옷은 캐릭터 쪽에서 정함)";
    public const string ManNotTagged = "문장에는 남자가 있는데 태그 분석에는 없음";
    public const string Absent = "없는 것을 말하는 말이 있음(not · without 등)";
    public const string Vague = "추측 · 추상적인 말이 있음(seems · maybe · taboo 등)";
    public const string Inside = "몸속 보기(x-ray · 단면 등)가 있음";
    public const string TooManyHands = "손이 너무 많음(한 사람에 둘 넘게)";

    private const int FewestWords = 6;

    // he · himself · guy도 — 전에는 빠져 "He holds her hips"를 남자 없는 글로 보았다(남자 빼기의 확인도 이것을 쓴다, 2026-12-28 V).
    [GeneratedRegex(@"\b(?:man|men|male|males|his|him|he|himself|guy|guys)\b", RegexOptions.IgnoreCase)]
    private static partial Regex ManWords();

    // 손 하나의 말: 누구의(her · his · the woman's …) + 꾸밈말 둘까지(both · left · other …) + hand(s). handjob · hand-held는 아니다.
    // 꾸밈말에 다른 사람 · 전치사가 끼면 주인이 바뀌어("her with his hand") 그 앞에서 끊는다.
    [GeneratedRegex(@"\b(?:(?<owner>her|his|their|my|your|its|(?:the\s+)?(?:woman|man|women|men|viewer)'s)\s+)?" +
                    @"(?<mods>(?:(?!(?:her|his|their|my|your|its|with|and|or|on|in|of|to|while|the|a|an|by|from|at|as)\b)[\w'-]+\s+){0,2}?)(?<hand>hands?)\b(?!-)",
        RegexOptions.IgnoreCase)]
    private static partial Regex HandWords();

    [GeneratedRegex(@"\b(?:left|right|other|free|another|second)\b", RegexOptions.IgnoreCase)]
    private static partial Regex HandSide();

    [GeneratedRegex(@"\bboth\b", RegexOptions.IgnoreCase)]
    private static partial Regex BothWord();

    /// <summary>손 말 하나: 주인(her · his · their … — 모르면 빈 글, 주인 없는 "both hands"는 *), 어느 쪽(left · right · other — 없으면 빈 글), 두 손인가.</summary>
    private readonly record struct HandMention(string Owner, string Side, bool Pair);

    /// <summary>문장이 말하는 손의 수: hands는 둘, hand는 하나(handjob · hand-held는 세지 않는다).
    /// 같은 손을 두 번 말하면 한 번만(설계 2026-12-26 E): 누구의 · 어느 쪽 손인지가 같으면 하나로 보고, 주인 없는 "both hands"는 누군가의 "hands"가 있으면 그것,
    /// 같은 사람의 "hands"가 있으면 그 사람의 left · right · other 한 손은 그 둘 가운데 하나. 다른 말로 더한 손(her hands + her hand)은 더한다 — 셋째 손일 수 있다.</summary>
    public static int Hands(string en)
    {
        var mentions = HandWords().Matches(en).Select(Mention).ToHashSet();
        var pairs = mentions.Where(m => m.Pair && m.Owner is not ("" or "*")).Select(m => m.Owner).ToHashSet(StringComparer.Ordinal);
        return mentions.Where(m => !(m.Owner == "*" && pairs.Count > 0) && !(!m.Pair && m.Side.Length > 0 && pairs.Contains(m.Owner)))
            .Sum(m => m.Pair ? 2 : 1);
    }

    private static HandMention Mention(Match m)
    {
        var owner = m.Groups["owner"].Value.ToLowerInvariant();
        owner = owner.EndsWith("woman's", StringComparison.Ordinal) ? "her" : owner.EndsWith("man's", StringComparison.Ordinal) ? "his"
            : owner.EndsWith("women's", StringComparison.Ordinal) || owner.EndsWith("men's", StringComparison.Ordinal) ? "their"
            : owner.EndsWith("viewer's", StringComparison.Ordinal) ? "my" : owner;
        var mods = m.Groups["mods"].Value;
        bool pair = m.Groups["hand"].Value.Length == 5;
        if (owner.Length == 0 && pair && BothWord().IsMatch(mods)) owner = "*";
        var side = HandSide().Match(mods) is { Success: true } s ? s.Value.ToLowerInvariant() switch { "another" or "second" => "other", var v => v } : "";
        return new HandMention(owner, side, pair);
    }

    /// <summary>문장에 남자 말이 있나(man · men · male · he · his · him · himself · guy).</summary>
    public static bool MentionsMan(string en) => ManWords().IsMatch(en);

    /// <summary>이미지 Id → 확인할 까닭들. 걸리지 않은 그림은 들어 있지 않다.
    /// <paramref name="size"/>: 장면 문장 길이 — 그 한도(<see cref="SceneLengths.MostWords"/>)보다 길면 너무 김. <paramref name="owned"/>: 캐릭터 몫(<see cref="LineIssues.Of"/>).</summary>
    public static IReadOnlyDictionary<string, IReadOnlyList<string>> Find(IReadOnlyList<(AnalyzedImage Image, string En)> lines, SceneLength size = SceneLengths.Default,
        CharacterOwned owned = default)
    {
        int most = size.MostWords();
        var same = lines.Where(l => l.En.Trim().Length > 0)
            .GroupBy(l => l.En.Trim(), StringComparer.OrdinalIgnoreCase)
            .Where(g => g.Count() > 1)
            .ToDictionary(g => g.Key, g => g.Select(l => l.Image).ToList(), StringComparer.OrdinalIgnoreCase);
        var found = new Dictionary<string, IReadOnlyList<string>>(StringComparer.Ordinal);
        foreach (var (image, raw) in lines)
        {
            var reasons = Reasons(image, raw.Trim(), same, most, owned).ToList();
            if (reasons.Count > 0) found[image.Id] = reasons;
        }
        return found;
    }

    private static IEnumerable<string> Reasons(AnalyzedImage image, string en, IReadOnlyDictionary<string, List<AnalyzedImage>> same, int most, CharacterOwned owned)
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
        else if (words > most) yield return TooLong;
        var issues = LineIssues.Of(en, owned);
        if (issues.Looks.Count > 0) yield return Looks;
        if (issues.Clothing.Count > 0) yield return Clothing;
        if (issues.Absent.Count > 0) yield return Absent;
        if (issues.Vague.Count > 0) yield return Vague;
        if (issues.Inside.Count > 0) yield return Inside;
        // 태거도 남자가 없다고 본 그림(<see cref="PictureCast.NoManScore"/> — 애매하면 표시하지 않는다)
        if (ManWords().IsMatch(en) && image.General.Count > 0 && !PictureCast.ManTagged(image)) yield return ManNotTagged;
        // 한 사람에 손은 둘(설계 2026-12-25 D) — 사람 수를 아는 그림만. 고치지 않고 보이기만 한다(정책 C).
        if (PictureCast.Of(image).Persons is int persons && Hands(en) > persons * 2) yield return TooManyHands;
    }
}
