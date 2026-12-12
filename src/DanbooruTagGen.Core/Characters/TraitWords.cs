namespace DanbooruTagGen.Core.Characters;

/// <summary>태그 → 문장에 쓸 영어 표현. 그림 사이트 말(ahoge · tsurime)은 여기서 풀어 쓰고, 나머지는 자료의 표현 → 밑줄만 띄운 것 순서.</summary>
public static class TraitWords
{
    private static readonly Dictionary<string, string> Words = new(StringComparer.Ordinal)
    {
        ["bald"] = "a bald head", ["very_short_hair"] = "very short hair", ["medium_hair"] = "shoulder-length hair", ["absurdly_long_hair"] = "extremely long hair",
        ["ahoge"] = "a single stray strand of hair sticking up", ["huge_ahoge"] = "a large stray strand of hair sticking up", ["heart_ahoge"] = "a heart-shaped stray strand of hair sticking up",
        ["antenna_hair"] = "two thin strands of hair sticking up", ["hair_between_eyes"] = "bangs falling between {pos} eyes", ["long_hair_between_eyes"] = "long bangs falling between {pos} eyes",
        ["hair_over_one_eye"] = "bangs covering one eye", ["hair_over_eyes"] = "bangs covering {pos} eyes", ["hair_behind_ear"] = "hair tucked behind one ear", ["hair_over_shoulder"] = "hair draped over one shoulder",
        ["twintails"] = "twin tails", ["short_twintails"] = "short twin tails", ["low_twintails"] = "low twin tails", ["braided_twintails"] = "braided twin tails", ["two_side_up"] = "two small side ponytails with the rest left down", ["one_side_up"] = "a small side ponytail with the rest left down",
        ["ponytail"] = "a ponytail", ["side_ponytail"] = "a side ponytail", ["high_ponytail"] = "a high ponytail", ["low_ponytail"] = "a low ponytail", ["short_ponytail"] = "a short ponytail", ["braided_ponytail"] = "a braided ponytail", ["folded_ponytail"] = "a folded ponytail",
        ["braid"] = "braided hair", ["single_braid"] = "a single braid", ["twin_braids"] = "twin braids", ["low_twin_braids"] = "low twin braids", ["side_braid"] = "a side braid", ["side_braids"] = "side braids", ["crown_braid"] = "a crown braid", ["french_braid"] = "a French braid", ["half_up_braid"] = "a half-up braid", ["multiple_braids"] = "multiple braids",
        ["sidelocks"] = "long sidelocks framing {pos} face", ["single_sidelock"] = "a single long sidelock", ["hair_bun"] = "a hair bun", ["single_hair_bun"] = "a single hair bun", ["double_bun"] = "double hair buns", ["cone_hair_bun"] = "cone-shaped hair buns", ["single_side_bun"] = "a single side bun", ["half_updo"] = "a half updo", ["topknot"] = "a topknot",
        ["drill_hair"] = "ringlet curls", ["twin_drills"] = "twin ringlet curls", ["drill_sidelocks"] = "curled ringlet sidelocks", ["hair_rings"] = "looped hair rings", ["spiked_hair"] = "spiky hair", ["bob_cut"] = "a bob cut", ["hime_cut"] = "a hime cut", ["undercut"] = "an undercut", ["sidecut"] = "a side-shaved cut", ["buzz_cut"] = "a buzz cut", ["pompadour"] = "a pompadour", ["mohawk"] = "a mohawk", ["afro"] = "an afro",
        ["blunt_bangs"] = "straight blunt bangs", ["double-parted_bangs"] = "double-parted bangs", ["hair_slicked_back"] = "slicked-back hair", ["hair_pulled_back"] = "hair pulled back", ["curtained_hair"] = "curtain bangs", ["flipped_hair"] = "hair flipped out at the ends", ["tentacle_hair"] = "tentacle-like hair", ["fiery_hair"] = "flame-like hair", ["beehive_hairdo"] = "a beehive hairdo",
        ["short_hair_with_long_locks"] = "long sidelocks", ["low-tied_long_hair"] = "hair tied low at the back", ["gradient_hair"] = "gradient-colored hair", ["split-color_hair"] = "hair split down the middle in two colors", ["colored_inner_hair"] = "a different inner hair color", ["colored_tips"] = "colored hair tips", ["big_hair"] = "voluminous hair", ["straight_hair"] = "straight hair",
        ["tsurime"] = "sharp upturned eyes", ["tareme"] = "gentle downturned eyes", ["sanpaku"] = "small irises showing the whites of {pos} eyes", ["jitome"] = "heavy-lidded eyes", ["heterochromia"] = "mismatched eye colors", ["eyelashes"] = "thick eyelashes", ["eyeshadow"] = "eyeshadow", ["eyeliner"] = "eyeliner", ["colored_sclera"] = "colored sclera",
        ["symbol-shaped_pupils"] = "symbol-shaped pupils", ["two-tone_eyes"] = "two-tone eyes", ["symbol_in_eye"] = "a symbol in one eye", ["star_in_eye"] = "a star in one eye", ["ringed_eyes"] = "ringed eyes",
        ["dark-skinned_female"] = "dark skin", ["dark-skinned_male"] = "dark skin", ["tan"] = "tanned skin", ["albino"] = "albino-pale skin",
        ["medium_breasts"] = "medium breasts", ["gigantic_breasts"] = "gigantic breasts", ["muscular"] = "a muscular build", ["muscular_female"] = "a muscular build", ["muscular_male"] = "a muscular build", ["toned_female"] = "a toned body", ["fat_man"] = "a fat body", ["tall"] = "a tall build", ["tall_female"] = "a tall build", ["narrow_waist"] = "a narrow waist",
        ["mole"] = "a mole", ["facial_mark"] = "a facial marking", ["scar"] = "a scar", ["lipstick"] = "lipstick", ["sideburns"] = "sideburns", ["goatee"] = "a goatee", ["halo"] = "a halo", ["kyuubi"] = "nine fox tails", ["one-eyed"] = "a single eye",
    };

    public static string English(string tag, PersonSex sex, Func<string, string?>? phraseOf = null) =>
        (Words.GetValueOrDefault(tag) ?? phraseOf?.Invoke(tag) ?? tag.Replace('_', ' ')).Replace("{pos}", Their(sex));

    public static string Their(PersonSex sex) => sex switch { PersonSex.Female => "her", PersonSex.Male => "his", _ => "their" };
}
