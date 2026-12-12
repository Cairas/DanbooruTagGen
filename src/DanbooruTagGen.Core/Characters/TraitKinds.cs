using System.Text.RegularExpressions;

namespace DanbooruTagGen.Core.Characters;

/// <summary>사람 생김새의 종류. 차례가 곧 창과 문장에 나오는 차례다. Extra는 사용자가 직접 적은 것.</summary>
public enum TraitKind { Ethnicity, Skin, HairColor, HairLength, HairStyle, EyeColor, EyeShape, Face, Species, Look, Body, Outfit, Accessory, Age, Extra }

/// <summary>태그 → 종류. 어느 종류도 아닌 태그(노출 · 행위 · 상대방의 몸 · 표정 · 구도)는 null이라 인물에 들어가지 않는다.</summary>
public static partial class TraitKinds
{
    public static string Korean(TraitKind kind) => kind switch
    {
        TraitKind.Ethnicity => "인종", TraitKind.Skin => "피부", TraitKind.HairColor => "머리색", TraitKind.HairLength => "머리 길이",
        TraitKind.HairStyle => "머리 모양", TraitKind.EyeColor => "눈색", TraitKind.EyeShape => "눈매", TraitKind.Face => "얼굴 표식",
        TraitKind.Species => "종족 특징", TraitKind.Look => "인상", TraitKind.Body => "체형", TraitKind.Outfit => "복장", TraitKind.Accessory => "장신구", TraitKind.Age => "나이대", _ => "직접 적음",
    };

    /// <summary>한 사람에게 하나만 있는 종류(여러 색 머리 · 짝눈은 고르는 쪽이 둘까지 둔다).</summary>
    public static bool IsExclusive(TraitKind kind) =>
        kind is TraitKind.Skin or TraitKind.HairColor or TraitKind.HairLength or TraitKind.EyeColor or TraitKind.Ethnicity or TraitKind.Look or TraitKind.Age;

    private const string Colors = "black|blue|brown|blonde|white|pink|grey|purple|red|green|orange|aqua|silver|yellow|light_brown|light_blue|light_purple|light_green|dark_blue|dark_green";

    [GeneratedRegex($"^(?:{Colors})_hair$")] private static partial Regex HairColor();
    [GeneratedRegex($"^(?:{Colors})_eyes$")] private static partial Regex EyeColor();
    [GeneratedRegex($"^(?:{Colors})_skin$")] private static partial Regex SkinColor();
    [GeneratedRegex(@"(?:_ears|_tails?|_horns?|_wings|antlers)$")] private static partial Regex AnimalPart();
    [GeneratedRegex(@"nude|naked|topless|bottomless|underwear|panties|bra$|swimsuit|bikini|lingerie|school|serafuku|gakuran|sailor|kindergarten|randoseru|gym_uniform|buruma|torn|open_clothes|_lift|_pull|unbuttoned|unzipped|cutout|see-through|revealing|no_|downblouse|alternate|official|cosplay|contemporary|adapted|bandaid|bound|gag|collar$|leash|pasties|cum|condom|wet|off_shoulder|strap_slip|undress|removed|aside|around_one|costume_switch|^bare_|^covered_|^jewelry$")]
    private static partial Regex OutfitBlocked();

    private static readonly HashSet<string> Lengths = Set("bald very_short_hair short_hair medium_hair long_hair very_long_hair absurdly_long_hair");

    /// <summary>머리에 여러 색이 있다는 표시. 색을 둘 남기게 하고, 뜻이 뻔한 것은 문장에 넣지 않는다.</summary>
    public static readonly IReadOnlySet<string> TwoColorHair = Set("multicolored_hair two-tone_hair split-color_hair gradient_hair streaked_hair colored_inner_hair colored_tips");

    private static readonly HashSet<string> NotStyles = Set("multicolored_hair two-tone_hair floating_hair official_alternate_hairstyle official_alternate_hair_color alternate_hairstyle alternate_hair_color alternate_hair_length hair_intakes black_fur white_fur monkey_tail shortstack roots_(hair) lion_mane beard_stubble eyebrows_hidden_by_hair hair_down wet_hair holding_own_hair hair_spread_out hair_extensions ring_hair_extensions hair_flaps animal_ear_hair_tubes absurdly_big_hair hair_tie_in_mouth braided_base");

    private static readonly HashSet<string> EyeShapes = Set("symbol-shaped_pupils slit_pupils star-shaped_pupils diamond-shaped_pupils cross-shaped_pupils flower-shaped_pupils x-shaped_pupils ringed_eyes glowing_eyes colored_sclera black_sclera yellow_sclera red_sclera green_sclera white_pupils bright_pupils red_pupils multicolored_eyes two-tone_eyes star_in_eye symbol_in_eye tsurime tareme sanpaku jitome long_eyelashes eyelashes colored_eyelashes white_eyelashes eyeshadow red_eyeshadow blue_eyeshadow pink_eyeshadow purple_eyeshadow black_eyeshadow eyeliner red_eyeliner mismatched_pupils clock_eyes heterochromia");

    private static readonly HashSet<string> Faces = Set("mole mole_under_eye mole_under_mouth mole_above_mouth mole_on_cheek mole_above_eye multiple_moles scar scar_on_face scar_across_eye scar_on_cheek scar_on_nose scar_on_forehead scar_on_mouth cross_scar facial_mark forehead_mark whisker_markings heart_facial_mark crescent_facial_mark marking_on_cheek freckles facial_tattoo teardrop_tattoo stitched_face bags_under_eyes thick_eyebrows short_eyebrows forked_eyebrows curly_eyebrows no_eyebrows beard goatee mustache stubble long_beard thick_beard full_beard braided_beard facial_hair sideburns long_sideburns red_lips black_lips purple_lips pink_lips blue_lips green_lips thick_lips lipstick forehead_jewel skin_fang facepaint");

    private static readonly HashSet<string> SpeciesMore = Set("tail horns wings halo antennae fins head_fins claws scales extra_arms extra_eyes animal_ear_fluff kyuubi multiple_tails two_tails body_fur whiskers single_horn single_wing one-eyed robot_joints doll_joints mechanical_arms prosthetic_arm single_mechanical_arm");
    private static readonly HashSet<string> NotSpecies = Set("fake_animal_ears hair_ears robot_ears_headphones ears_through_headwear notched_ear extra_ears colored_inner_animal_ears heart_tail tail_wagging low_wings detached_wings");

    private static readonly HashSet<string> Skins = Set("dark_skin dark-skinned_female dark-skinned_male very_dark_skin pale_skin tan colored_skin albino");

    private static readonly HashSet<string> Sizes = Set("small_breasts medium_breasts large_breasts huge_breasts gigantic_breasts");
    private static readonly HashSet<string> Bodies = Set("muscular muscular_female muscular_male toned toned_female abs curvy plump fat fat_man wide_hips narrow_waist thick_thighs large_pectorals tattoo arm_tattoo shoulder_tattoo neck_tattoo leg_tattoo chest_tattoo body_markings scar_on_arm scar_on_chest tall tall_female");

    /// <summary>가슴 크기 — 체형 가운데 하나만 고르는 묶음.</summary>
    public static bool IsBreastSize(string tag) => Sizes.Contains(tag);

    /// <param name="slot">자료가 적어 둔 갈래(옷인지 알아보는 데만 쓴다). 모르면 null.</param>
    public static TraitKind? KindOf(string tag, string? slot)
    {
        if (HairColor().IsMatch(tag)) return TraitKind.HairColor;
        if (EyeColor().IsMatch(tag)) return TraitKind.EyeColor;
        if (Lengths.Contains(tag)) return TraitKind.HairLength;
        if (EyeShapes.Contains(tag)) return TraitKind.EyeShape;
        if (Faces.Contains(tag)) return TraitKind.Face;
        if (Skins.Contains(tag) || SkinColor().IsMatch(tag)) return TraitKind.Skin;
        if (Sizes.Contains(tag) || Bodies.Contains(tag)) return TraitKind.Body;
        if (slot == "appearance:hair") return NotStyles.Contains(tag) ? null : TraitKind.HairStyle;
        if (slot is null && HairStyleLike().IsMatch(tag) && !NotStyles.Contains(tag)) return TraitKind.HairStyle;
        if (slot is null or "appearance:anatomy")
            return !NotSpecies.Contains(tag) && (SpeciesMore.Contains(tag) || AnimalPart().IsMatch(tag)) ? TraitKind.Species : null;
        if (slot.StartsWith("clothing:", StringComparison.Ordinal) && slot != "clothing:underwear")
            return OutfitBlocked().IsMatch(tag) ? null : TraitKind.Outfit;
        return null;
    }

    [GeneratedRegex("^(?:ahoge|.*(?:braids?|ponytail|twintails|bangs|sidelocks|drills|hair_bun|bob_cut|_updo))$")]
    private static partial Regex HairStyleLike();

    private static HashSet<string> Set(string words) => words.Split(' ').ToHashSet(StringComparer.Ordinal);
}
