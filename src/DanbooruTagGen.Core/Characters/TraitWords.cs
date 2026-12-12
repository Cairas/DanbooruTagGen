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

    /// <summary>모델이 자주 틀리는 역할 말("여기사"를 "here's a"로 옮겼다). 이것은 모델에게 묻지 않는다.</summary>
    private static readonly Dictionary<string, string> Roles = new(StringComparer.Ordinal)
    {
        ["여기사"] = "female knight", ["기사"] = "knight", ["성기사"] = "paladin", ["여전사"] = "female warrior", ["전사"] = "warrior", ["여검사"] = "female sword fighter", ["검사"] = "sword fighter", ["마녀"] = "witch", ["마법사"] = "mage", ["여마법사"] = "female mage",
        ["궁수"] = "archer", ["여궁수"] = "female archer", ["암살자"] = "assassin", ["도적"] = "rogue", ["사제"] = "priest", ["여사제"] = "priestess", ["성녀"] = "holy priestess", ["무녀"] = "shrine priestess", ["수녀"] = "nun", ["여왕"] = "queen", ["왕"] = "king", ["여신"] = "goddess", ["황제"] = "emperor", ["여제"] = "empress",
        ["용병"] = "mercenary", ["해적"] = "pirate", ["여해적"] = "female pirate", ["닌자"] = "ninja", ["사무라이"] = "samurai", ["군인"] = "soldier", ["여군"] = "female soldier", ["여경"] = "policewoman", ["경찰"] = "police officer", ["비서"] = "secretary", ["교사"] = "teacher", ["여교사"] = "female teacher", ["의사"] = "doctor", ["여의사"] = "female doctor", ["간호사"] = "nurse",
        ["메이드"] = "maid", ["하녀"] = "maid", ["회사원"] = "office worker", ["귀족"] = "noble", ["귀부인"] = "noblewoman", ["무희"] = "dancer", ["모험가"] = "adventurer", ["사냥꾼"] = "hunter", ["엘프"] = "elf", ["여자"] = "woman", ["여성"] = "woman", ["남자"] = "man", ["남성"] = "man",
    };

    public static string? RoleOf(string korean) => Roles.GetValueOrDefault(korean);

    private static readonly (string En, string Ko)[] Korean =
    [
        ("mole", "점"), ("twin tails", "양갈래 머리"), ("ponytail", "포니테일"), ("braid", "땋은 머리"), ("sidelocks", "옆머리"), ("hair bun", "틀어 올린 머리"), ("bangs", "앞머리"), ("spiky", "삐죽삐죽한"), ("ringed eyes", "고리 무늬 눈"), ("stray strand", "삐친 머리카락"),
        ("ringlet", "돌돌 말린 머리"), ("upturned eyes", "눈꼬리가 올라간 눈"), ("downturned eyes", "눈꼬리가 처진 눈"), ("heavy-lidded", "반쯤 감긴 눈"), ("bob cut", "단발"), ("auburn", "적갈색"), ("amber", "호박색"),
        ("temples", "관자놀이"), ("cheekbones", "광대뼈"), ("nape", "목덜미"), ("jawline", "턱선"), ("scalp", "두피"), ("collarbone", "쇄골"), ("sheen", "윤기"), ("tousled", "헝클어진"),
    ];

    public static string? KoreanOfSize(string english) => english switch
    {
        "small breasts" => "작은 가슴", "medium breasts" or "medium-sized breasts" => "보통 크기의 가슴", "large breasts" => "큰 가슴", "huge breasts" => "아주 큰 가슴", "gigantic breasts" => "엄청나게 큰 가슴", _ => null,
    };

    /// <summary>한국어 뜻에 쓸 말("mole = 점"). 들어 있는 특징의 것만.</summary>
    public static IReadOnlyList<string> KoreanHints(string english) =>
        Korean.Where(k => english.Contains(k.En, StringComparison.OrdinalIgnoreCase)).Select(k => $"{k.En} = {k.Ko}").ToList();

    public static string Their(PersonSex sex) => sex switch { PersonSex.Female => "her", PersonSex.Male => "his", _ => "their" };
}
