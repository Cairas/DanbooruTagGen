namespace DanbooruTagGen.Core.Characters;

/// <summary>고른 것들을 모델에게 줄 <see cref="PersonSpec"/>으로 모은다. 사용자가 적은 말이 자료보다 먼저다.</summary>
public static class PersonSpecs
{
    /// <summary>문장에 나오는 차례: 머리 → 눈 → 얼굴 · 인상 → 체형 → 복장. 주는 차례대로 쓰게 한다.</summary>
    private static readonly TraitKind[] Order =
    [
        TraitKind.HairColor, TraitKind.HairLength, TraitKind.HairStyle, TraitKind.EyeColor, TraitKind.EyeShape, TraitKind.Face, TraitKind.Skin,
        TraitKind.Look, TraitKind.Body, TraitKind.Species, TraitKind.Outfit, TraitKind.Accessory,
    ];

    /// <param name="traits">켜진 특징(종류 + 영어).</param>
    /// <param name="fixedEnglish">사용자가 적은 말(줄에 적은 특징 · 직접 더한 것 · 공통 말), 영어로 옮긴 것.</param>
    /// <param name="role">주제에서 나온 역할("female knight"). 없으면 null.</param>
    public static PersonSpec Build(PersonSex sex, string? role, IReadOnlyList<PersonTrait> traits, IReadOnlyList<string> fixedEnglish)
    {
        string? ethnicity = traits.FirstOrDefault(t => t.Kind == TraitKind.Ethnicity)?.En;
        var extras = new List<string>();
        foreach (var text in fixedEnglish.Select(t => t.Trim().Trim(',', '.')).Where(t => t.Length > 0).Distinct(StringComparer.OrdinalIgnoreCase))
            if (PersonCheck.EthnicityOnly(text) is { } given) ethnicity = given;
            else extras.Add(text);

        var covered = extras.SelectMany(PersonCheck.Covers).ToHashSet();
        bool breasts = extras.Any(PersonCheck.MentionsBreasts);
        var kept = traits.Where(t => t.Kind is not (TraitKind.Ethnicity or TraitKind.Age) && !covered.Contains(t.Kind) && !(breasts && PersonCheck.MentionsBreasts(t.En)))
            .OrderBy(t => Array.IndexOf(Order, t.Kind)).Select(t => t with { En = WithNoun(t.Kind, t.En) });
        return new PersonSpec(PersonSpec.MakeHead(sex, ethnicity, role, traits.FirstOrDefault(t => t.Kind == TraitKind.Age)?.En), kept.Concat(extras.Select(e => new PersonTrait(TraitKind.Extra, e))).ToList(), sex);
    }

    /// <summary>직접 더한 값은 "초록"처럼 낱말만 올 수 있다 — 무엇의 색인지 붙인다.</summary>
    private static string WithNoun(TraitKind kind, string en) => kind switch
    {
        TraitKind.HairColor or TraitKind.HairLength when !PersonCheck.HasHairNoun(en) => en + " hair",
        TraitKind.EyeColor when !PersonCheck.HasEyeNoun(en) => en + " eyes",
        TraitKind.Skin when !en.Contains("skin", StringComparison.OrdinalIgnoreCase) => en + " skin",
        _ => en,
    };
}
