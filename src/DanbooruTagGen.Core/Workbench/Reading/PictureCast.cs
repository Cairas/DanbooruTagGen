using System.Text.RegularExpressions;

namespace DanbooruTagGen.Core.Workbench.Reading;

/// <summary>그림 속 사람(설계 2026-12-25 D): 여자 혼자 · 여자만 · 남자도 · 모름.</summary>
public enum CastKind { Unknown, WomanAlone, WomenOnly, WithMen }

/// <summary>태거 점수로 안 그림 속 사람. 묻는 글이 남자를 먼저 꺼내면(“the woman and the man”) 없는 남자를 지어낸다 —
/// 태거가 확신할 때만 "여자 혼자 · 여자만"이라고 하고, 남자는 있을 때만 말한다. 애매하면 <see cref="CastKind.Unknown"/>(아무 말도 하지 않는다).
/// 기준은 사용자의 태그 기준값과 따로 둔다 — 늘 같은 판단. "남자 없음"은 확인 창의 ⚠(<see cref="PictureLineCheck.ManNotTagged"/>)와 같은 기준이다.</summary>
public sealed partial record PictureCast(CastKind Kind, IReadOnlyList<string> People)
{
    public static PictureCast Unknown { get; } = new(CastKind.Unknown, []);

    /// <summary>수 태그 · solo를 믿는 점수.</summary>
    public const float SureScore = 0.5f;

    /// <summary>남자 쪽 태그가 모두 이보다 낮아야 "남자 없음"(태그로 칠 기준보다 훨씬 낮게 — 애매하면 말하지 않는다).</summary>
    public const float NoManScore = 0.1f;

    /// <summary>보는 사람의 손이 보이는 그림 — 누구 손인지 몰라 사람 수를 말하지 않는다.</summary>
    private const float PovHandsScore = 0.35f;

    private static readonly (string Tag, string Words, int? Count, bool Man)[] Counts =
    [
        ("1girl", "one woman", 1, false), ("2girls", "two women", 2, false), ("3girls", "three women", 3, false), ("4girls", "four women", 4, false),
        ("5girls", "five women", 5, false), ("6+girls", "six or more women", null, false), ("multiple_girls", "several women", null, false),
        ("1boy", "one man", 1, true), ("2boys", "two men", 2, true), ("3boys", "three men", 3, true), ("4boys", "four men", 4, true),
        ("5boys", "five men", 5, true), ("6+boys", "six or more men", null, true), ("multiple_boys", "several men", null, true),
    ];

    [GeneratedRegex(@"boys?\b|\bmales?\b|\bm[ae]n\b|penis|testic|erection")]
    private static partial Regex ManTags();

    /// <summary>"남자 없음"이 아니다 — 남자 쪽 태그가 <see cref="NoManScore"/> 이상.</summary>
    public static bool ManTagged(AnalyzedImage image) =>
        image.General.Any(kv => kv.Value >= NoManScore && ManTags().IsMatch(kv.Key.Replace('_', ' ')));

    /// <summary>"남자 없음"이라고 말해도 되는 그림.</summary>
    public bool NoMan => Kind is CastKind.WomanAlone or CastKind.WomenOnly;

    /// <summary>사람 수. 모르면(“여럿”뿐이거나 한쪽 수를 모름) null.</summary>
    public int? Persons { get; private init; }

    public static PictureCast Of(AnalyzedImage image)
    {
        if (image.General.Count == 0 || Score(image, "pov_hands") >= PovHandsScore) return Unknown;
        var sure = Counts.Where(c => Score(image, c.Tag) >= SureScore).ToList();
        bool manTagged = ManTagged(image);
        var women = sure.Where(c => !c.Man).ToList();
        var men = sure.Where(c => c.Man).ToList();
        var people = Said(women).Concat(Said(men)).ToList();
        if (!manTagged && women.Count > 0)
        {
            bool alone = Score(image, "solo") >= SureScore && women.Count == 1 && women[0].Count == 1;
            return new(alone ? CastKind.WomanAlone : CastKind.WomenOnly, people) { Persons = Sum(women) };
        }
        // 남자 수만 말하면 여자를 지운다 — 여자 수도 확실할 때만
        if (men.Count > 0 && women.Count > 0) return new(CastKind.WithMen, people) { Persons = Sum(women) + Sum(men) };
        return Unknown;
    }

    private static float Score(AnalyzedImage image, string tag) => image.General.GetValueOrDefault(tag);

    /// <summary>한쪽을 말로: 정확한 수 가운데 가장 큰 것, 없으면 "여럿"(six or more · several 중 앞의 것).</summary>
    private static IEnumerable<string> Said(IReadOnlyList<(string Tag, string Words, int? Count, bool Man)> side)
    {
        if (side.Count == 0) yield break;
        yield return side.Where(c => c.Count is not null).OrderByDescending(c => c.Count).Select(c => c.Words).FirstOrDefault() ?? side[0].Words;
    }

    /// <summary>한쪽(여자 · 남자) 수: 정확한 수 태그 가운데 가장 큰 것(2girls에는 늘 multiple_girls가 따라붙는다), 정확한 수가 없으면 모름.</summary>
    private static int? Sum(IReadOnlyList<(string Tag, string Words, int? Count, bool Man)> side) =>
        side.Where(c => c.Count is not null).Select(c => c.Count).DefaultIfEmpty(null).Max();
}
