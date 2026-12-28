using System.Text;
using System.Text.RegularExpressions;

namespace DanbooruTagGen.Core.Workbench.Reading;

/// <summary>모델이 쓴 문장에서 여자의 생김새(머리 · 눈 · 피부색 · 체형 · 동물 귀 같은 몸 특징)를 덜어 낸다. 캐릭터 쪽에서 정하므로
/// 문장에 남으면 한 줄에서 부딪힌다(사용자 결정 2026-12-22). 흔한 꼴만 지우고, 애매한 것은 남겨 <see cref="Has"/>로 표시한다.
/// 남자 쪽 생김새는 건드리지 않는다(상대가 어떤 사람인지가 컨셉일 수 있다). 젖은 머리 · 감은 눈 같은 상태는 생김새가 아니다.</summary>
public static partial class LookWords
{
    // 두 낱말 색의 앞 낱말("jet black", "dirty blonde")은 색과 한 덩어리다 — 따로 두면 상태 말로 남아 "her dirty hair"가 된다(2026-12-28 X).
    private const string ColourLead =
        "(?:jet|snow|ice|sky|baby|steel|pastel|neon|electric|bubblegum|strawberry|dirty|pitch|blood|cherry|rose|midnight|royal|powder|forest|sea|ocean|wine|coal|inky)[\\s-]+";

    // 귀 · 꼬리 · 뿔 · 날개 앞에는 한 낱말 색만 본다 — 그 앞의 두 낱말 색은 드물어 정규식을 키우지 않는다.
    private const string ColourWord =
        "(?:jet-black|blonde?|black|brown|red|silver|white|gr[ae]y|pink|blue|green|purple|violet|orange|golden|gold|dark|light|pale|platinum|" +
        "auburn|ginger|chestnut|brunette|crimson|emerald|amber|aqua|teal|honey|ash|navy|scarlet|azure|" +
        "raven|ebony|copper|bronze|mahogany|chocolate|caramel|lavender|lilac|mint|cyan|magenta|maroon|burgundy|coral|peach|hazel|" +
        "ruby|sapphire|amethyst|jade|topaz|obsidian|onyx|indigo|turquoise|cobalt|plum|sandy)";

    internal const string Colour = "(?:" + ColourLead + ")?" + ColourWord;

    private const string Shape =
        "(?:shoulder-length|waist-length|medium-length|chin-length|long|short|curly|straight|wavy|braided|flowing|silky|fluffy|bobbed|cropped|" +
        "voluminous|lustrous|sleek|heterochromatic|heterochromic)";

    private const string Look = "(?:" + Colour + "|" + Shape + ")";
    // 되풀이 수를 묶어 둔다 — 실제 꾸밈말은 몇 개뿐이고, 묶지 않으면 꾸밈말이 길게 되풀이된 글에서 정규식이 제곱으로 헤맨다.
    private const string LookSeq = Look + @"(?:(?:\s*,\s*|\s+and\s+|[\s-]+)" + Look + "){0,8}";

    // 머리끈 · 머리핀 같은 소품의 색은 생김새가 아니다. "hair stick(s) to her face"의 stick은 소품이 아니라 달라붙는다는 말이다.
    // 소품 이름은 낱말째 — "hair tied · pinned · brushed"는 묶은 · 꽂은 · 빗은 머리다(전에는 tie · pin · brush의 앞부분으로 보아 생김새를 놓쳤다, 2026-12-28 U).
    // locks · tresses · mane도 머리다(꾸밈말이 앞에 있을 때만 쓰인다 — "She locks eyes"는 건드리지 않는다).
    private const string HairNoun =
        @"(?:hair(?![ -](?:(?:ribbon|clip|band|tie|ornament|pin|bow|flower|scrunchie|piece|net|dryer|brush|spray)(?:e?s)?\b|accessor|" +
        @"stick(?!s?\s+(?:to|out|up|against|together|onto|into|around|across|down)\b)))|locks|tresses|mane)\b";

    private const string StyleNoun =
        @"(?:ponytails?|twin ?tails|twintails|pigtails|braids?|plaits?|updo|bob\s+cut|hime\s+cut|bangs|ahoge|side\s?locks|(?:twin|hair)\s+drills|odango|space\s+buns|pixie\s+cut|bowl\s+cut|ringlets)";
    private const string StyleMod = @"(?:(?:high|low|side|loose|neat|long|short|single|twin|french|thick|blunt|wispy|choppy|curtain|side-swept|straight|tight)\s+)*";
    private const string HairTie =
        @"\s+(?:(?:tied|pulled|done|styled|worn|gathered|up|back)\s+)*in(?:to)?\s+(?:an?\s+|two\s+)?" + StyleMod + "(?:" + StyleNoun + @"|buns?)\b";
    private const string HairTail = "(?:" + HairTie + ")?";

    private const string SkinAdj =
        "(?:dark|darker|tanned|tan|sun-?tanned|sun-kissed|bronzed|pale|fair|porcelain|olive|brown|chocolate|ebony|caramel|light|white|black|" +
        "blue|green|gr[ae]y|red|purple|pink|golden)";

    private const string EarKind =
        "(?:cat|fox|dog|wolf|bunny|rabbit|animal|elf|elven|elfin|pointy|pointed|horse|cow|mouse|bear|tiger|lion|sheep|goat|squirrel|raccoon|fluffy|furry)";

    private const string TailKind =
        "(?:cat|fox|dog|wolf|bunny|rabbit|animal|demon|devil|dragon|horse|cow|mouse|tiger|lion|lizard|monkey|squirrel|fluffy|furry|bushy)";

    private const string BodyAdj =
        "(?:curvy|curvaceous|slender|slim|petite|voluptuous|muscular|athletic|toned|plump|chubby|thick|busty|hourglass|lean|lithe|willowy|small|tiny|shapely|buxom|tall)";

    private const string BodyNoun = @"(?:figure|build|body|frame|physique)\b";

    // 그녀를 두고 말한 체형("She is slender") — small · tiny · tall · thick · lean은 체형 말고도 쓰여("She is small compared to the man") 보지 않는다(2026-12-28 AC).
    private const string SureBody = "(?:curvy|curvaceous|slender|slim|petite|voluptuous|muscular|athletic|toned|plump|chubby|busty|lithe|willowy|shapely|buxom)";
    private const string SheSubj = @"(?:she|(?:the|this)\s+(?:[a-z-]+\s+){0,2}?(?:woman|girl|lady))";
    private const string SheIsLead = SheSubj + @"\s+(?:is|was|looks|appears|seems)\s+(?:(?:very|quite|rather|incredibly|extremely|slightly)\s+){0,2}";

    // 점(mole)은 몸 어디에 있다고 써 있을 때만 생김새로 본다("the mole on the wall map"은 아니다).
    private const string MoleSpot =
        @"\s+(?:under|below|beneath|above|on|near|beside|by)\s+(?:her\s+)?(?:(?:left|right)\s+)?" +
        @"(?:eye|lips?|mouth|chin|cheek|breast|nose|shoulder|neck|thigh|chest|collarbone|back)\b";

    // 살갗 · 체형 — with 목록 앞에 서면 그 목록은 그녀의 것이다(StripHasAt, 2026-12-28 AC).
    private const string SkinItem = @"(?:an?\s+)?" + SkinAdj + @"(?:[\s,-]+" + SkinAdj + @")*[\s-]+(?:skin|complexion)\b";
    private const string BodyItem = @"(?:an?\s+)?" + BodyAdj + @"(?:(?:\s*,\s*|\s+and\s+|\s+)" + BodyAdj + @")*\s+" + BodyNoun;

    // 주근깨 · 태닝 자국이 있는 자리("freckles across her nose", "tan lines from a bikini")는 그 생김새와 한 덩어리다 — 자리만 남으면 앞 생김새에 붙는다.
    private const string FacePart = "(?:cheeks|nose|face|shoulders|chest|body|arms|back|skin)";
    private const string FreckleSpot =
        @"(?:\s+(?:(?:scattered|sprinkled|dusted|spread)\s+)?(?:on|across|over|along|dotting)\s+(?:her\s+)?" + FacePart + @"(?:\s+and\s+(?:her\s+)?" + FacePart + @")?\b)?";
    private const string TanSpot =
        @"(?:\s+from\s+(?:an?\s+|her\s+)?(?:bikini|swimsuit|one-piece|swimwear|bra|tank\s+top)(?:\s+(?:top|bottoms?|straps?))?\b)?";

    private const string Item =
        @"(?:her\s+)?(?:" +
        @"(?:an?\s+)?" + LookSeq + @"[\s-]+" + HairNoun + HairTail +
        @"|hair" + HairTie +   // 꾸밈말 없는 머리는 묶은 모양이 따라올 때만 지운다
        @"|(?:an?\s+|two\s+)?" + StyleMod + StyleNoun + @"\b" +
        @"|" + LookSeq + @"[\s-]+eyes\b" +
        @"|" + SkinItem +
        @"|heterochromia\b|(?:one|the\s+other|another)\s+" + Colour + @"(?:[\s-]+eye)?\b" +
        @"|(?:an?\s+)?(?:(?:small|tiny|little|single)\s+)?beauty\s+mark(?:" + MoleSpot + @")?\b|(?:an?\s+)?(?:(?:small|tiny|little|single)\s+)?mole" + MoleSpot +
        @"|tan\s?lines\b" + TanSpot + @"|an?\s+(?:deep\s+|dark\s+|light\s+)?tan\b" +
        @"|(?:a\s+pair\s+of\s+)?(?:(?:" + ColourWord + @"|small|large|big|long)\s+)*" + EarKind + @"[\s-]+ears\b" +
        @"|(?:an?\s+|two\s+|nine\s+|multiple\s+)?(?:(?:" + ColourWord + @"|small|large|big|long|thin|swishing|curled)\s+)*" + TailKind + @"[\s-]+tails?\b" +
        @"|(?:(?:a\s+pair\s+of|two|small|large|big|curved|curling|demon|devil|dragon|oni|goat|ram|sheep|" + ColourWord + @")\s+)*horns\b" +
        @"|(?:(?:a\s+pair\s+of|small|large|big|demon|demonic|devil|angel|angelic|bat|dragon|fairy|feathered|feathery|butterfly|" + ColourWord + @")\s+)*wings\b" +
        @"|(?:a\s+(?:light\s+|faint\s+)?(?:dusting|smattering|sprinkling|sprinkle|scattering)\s+of\s+|a\s+few\s+|light\s+|faint\s+)?freckles\b" + FreckleSpot +
        @"|" + BodyItem +
        ")";

    private const string Link = @"(?:\s*,\s*(?:and\s+)?|\s+and\s+)";

    [GeneratedRegex(@"(?<lead>,\s*)?\b(?<w>with)\s+(?<items>" + Item + "(?:" + Link + Item + @")*)(?:(?<and>\s+and\b)|(?<trail>\s*,))?", RegexOptions.IgnoreCase)]
    private static partial Regex WithLooks();

    // ── 가슴 크기: 가슴 컨셉이 아니면 캐릭터 쪽 몸이라 문장에서 뺀다(부르는 쪽이 breastSize로 알린다, 2026-12-28). 모양 말은 크기 말과 붙어 있을 때만 함께 뺀다. ──

    private const string BreastSize =
        "(?:large|larger|big|bigger|huge|enormous|massive|giant|gigantic|colossal|ample|generous|heavy|hefty|sizable|sizeable|voluptuous|" +
        "small|smaller|tiny|modest|petite|flat|medium-sized|medium|average-sized|oversized|full)";

    private const string BreastShape = "(?:perky|round|rounded|firm|soft|plump|saggy|sagging|pert|supple|shapely|perfect|natural)";

    private const string BreastNoun = @"(?:breasts?|boobs|tits|bust|chest|bosom|cleavage)\b";

    private const string BreastJoin = @"(?:\s*,\s*|\s+and\s+|[\s-]+)";

    private const string BreastSeq =
        @"(?:(?:very|extremely|incredibly|impossibly|rather|quite|fairly|truly|surprisingly|absolutely)\s+){0,2}" +
        "(?:" + BreastShape + BreastJoin + "){0,3}" + BreastSize + "(?:" + BreastJoin + "(?:" + BreastSize + "|" + BreastShape + ")){0,3}";

    private const string BreastItem = @"(?:an?\s+)?(?:pair\s+of\s+)?" + BreastSeq + @"[\s-]+" + BreastNoun;

    private const string ItemB = "(?:" + Item + "|" + BreastItem + ")";

    [GeneratedRegex(@"(?<lead>,\s*)?\b(?<w>with)\s+(?<items>" + ItemB + "(?:" + Link + ItemB + @")*)(?:(?<and>\s+and\b)|(?<trail>\s*,))?", RegexOptions.IgnoreCase)]
    private static partial Regex WithLooksB();

    [GeneratedRegex(@"(?<art>\b(?:an?|the)\s+)?\b" + BreastSeq + @"[\s-]+(?=" + BreastNoun + ")", RegexOptions.IgnoreCase)]
    private static partial Regex BreastSizeWords();

    [GeneratedRegex(@"\b" + BreastSeq + @"[\s-]+" + BreastNoun + @"|\b" + BreastSize + @"-breasted\b", RegexOptions.IgnoreCase)]
    private static partial Regex BreastLook();

    private static readonly HashSet<string> BreastMotion = new(StringComparer.OrdinalIgnoreCase)
    {
        "bouncing", "jiggling", "swaying", "exposed", "bare", "pressed", "squeezed", "spilling", "heaving", "hanging", "out", "free",
        "glistening", "covered", "showing", "visible", "shaking", "wobbling", "dangling", "flattened", "squished", "pushed",
    };

    // "her" 또는 "the (young) woman's" — 여자의 것이라고 써 있는 꼴.
    private const string HerP = @"(?<p>\bher|\b(?:the|this|that)\s+(?:[a-z-]+\s+)?(?:woman|girl|lady)['’]s)";

    // "her wet black hair": 사이의 상태 말(wet)은 두고 생김새만 뺀다.
    private const string HerPre = @"(?<pre>(?:\s+(?!(?:" + Look + @"|and|or|with|to|of|on|in|at|his|the|a|an)\b)[a-z-]+){0,2})";

    [GeneratedRegex(HerP + HerPre + @"\s+" + LookSeq + @"[\s-]+(?<n>" + HairNoun + @"|eyes\b)", RegexOptions.IgnoreCase)]
    private static partial Regex HerHairOrEyes();

    // 뒤 낱말(<c>v</c>)도 본다 — 여럿인 머리 모양("her bangs cover")을 "her hair"로 줄이면 동사를 맞춘다(<see cref="Singular"/>).
    [GeneratedRegex(HerP + @"\s+" + StyleMod + "(?<s>" + StyleNoun + @")\b(?<v>\s+[a-z]+\b)?", RegexOptions.IgnoreCase)]
    private static partial Regex HerStyle();

    [GeneratedRegex(HerP + @"\s+" + SkinAdj + @"(?:[\s,-]+" + SkinAdj + @")*[\s-]+(?:skin|complexion)\b", RegexOptions.IgnoreCase)]
    private static partial Regex HerSkin();

    [GeneratedRegex(HerP + @"\s+" + BodyAdj + @"(?:(?:\s*,\s*|\s+and\s+|\s+)" + BodyAdj + @")*\s+(?<n>" + BodyNoun + ")", RegexOptions.IgnoreCase)]
    private static partial Regex HerBody();

    // "Her fox ears twitch" → "Her ears twitch": 동물 귀만 생김새다 — 사람 귀는 남아도 된다(2026-12-28 AB).
    [GeneratedRegex(HerP + @"\s+(?:(?:" + ColourWord + @"|small|large|big|long|soft|twitching|perked)\s+)*(?:" + EarKind + @"[\s-]+)+ears\b", RegexOptions.IgnoreCase)]
    private static partial Regex HerEars();

    private const string FeatureMod =
        @"(?:(?:a\s+pair\s+of|pair\s+of|two|" + ColourWord + @"|small|large|big|long|thin|soft|swishing|curled|curved|curling|feathered|feathery|demonic|angelic)\s+)*";

    private const string Feature =
        FeatureMod + @"(?:(?:" + TailKind + @"[\s-]+)+tails?|(?:(?:demon|devil|dragon|oni|goat|ram|sheep|bat|angel|fairy|butterfly)[\s-]+)?(?:horns|wings))\b";

    /// <summary>꼬리 · 날개 · 뿔이 주어인 문장("Her fluffy tail sways behind her.", "Her black wings spread wide.") — 그 몸 자체가 생김새라
    /// 줄일 수 없어 통째로 뺀다. 뒤에 그녀 · 남자의 다른 절이 붙으면 그 절만 남긴다(2026-12-28 AB). 남자 · 다른 것의 꼬리 · 날개는 her가 아니라 걸리지 않는다.</summary>
    [GeneratedRegex(@"(?<=(?:^|[.!?;]\s+))" + HerP + @"\s+" + Feature + @"(?:(?:\s*,\s*(?:and\s+)?|\s+and\s+)(?:her\s+)?" + Feature + @"){0,2}" +
        @"(?<pred>(?:\s+(?!(?:and|or|with)\b)[^.!?;]*)?)(?<stop>[.!?;]|$)", RegexOptions.IgnoreCase)]
    private static partial Regex FeatureSentence();

    // 빼는 문장 뒤에 이어지는 그녀 · 남자의 다른 절("…, and her legs are spread", "… as she spins").
    [GeneratedRegex(@"(?:,\s*(?:(?:and|but|while|as|when)\s+)?|\s+(?:and|but|while|as|when)\s+)(?=(?:she|her|he|his|the\s+man|they)\b)", RegexOptions.IgnoreCase)]
    private static partial Regex OtherClauseNext();

    /// <summary>통째로 빼는 문장(생김새 · 옷이 주어)의 술어 뒤에 그녀 · 남자의 다른 절이 있으면 그 절만 남긴다. 없으면 빈 글(<see cref="ClothingWords"/>도 쓴다).</summary>
    internal static string KeptClause(string pred, string stop)
    {
        var other = OtherClauseNext().Match(pred);
        return other.Success ? Capital(pred[(other.Index + other.Length)..]) + stop : "";
    }

    // "Her hair, a deep shade of purple, falls": 머리 · 눈 뒤에 쉼표로 덧붙인 색은 뺀다.
    [GeneratedRegex(HerP + @"\s+(?<n>hair|eyes|locks|tresses|mane)\s*,\s*(?:(?:an?\s+)?(?:(?:deep|dark|light|pale|bright|rich|vibrant|striking|soft|vivid|beautiful|lovely|stunning)\s+){0,2}(?:shade|hue|tone|colou?r)\s+of\s+)?" + LookSeq + @"\s*,", RegexOptions.IgnoreCase)]
    private static partial Regex HairAppositive();

    [GeneratedRegex(@"(?<lead>,\s*)(?:with\s+)?her\s+hair" + HairTie + @"(?<trail>\s*,)?", RegexOptions.IgnoreCase)]
    private static partial Regex HairClause();

    [GeneratedRegex(@"\b(?<art>an?|the)\s+(?:blonde|brunette|redhead)\b(?=\s*[,.;]|\s*$|\s+(?:in|on|at|with|and|wearing|who|is|was|sits|stands|lies|kneels|leans|smiles|looks|holds)\b)", RegexOptions.IgnoreCase)]
    private static partial Regex LookNoun();

    internal const string FemaleNoun =
        @"(?:woman|women|lady|ladies|wife|wives|housewife|housewives|mother|mothers|mom|mum|milf|nurse|nurses|maid|maids|secretary|waitress|bride|" +
        @"idol|gal|gyaru|nun|cheerleader|succubus|witch|princess|queen|landlady|girlfriend|sister|heroine|actress|stewardess|hostess|policewoman|businesswoman)\b";

    // "black maid uniform"의 색은 옷의 것이다.
    private const string FemaleNounAlone =
        FemaleNoun + @"(?![\s-]+(?:uniform|outfit|costume|dress|cap|apron|headdress|headband|clothes|clothing|attire|suit|style|cafe|bar))";

    // 사람 꾸밈말이 분명한 것 — 사이에 낱말 하나("a busty office lady")가 있어도 지운다.
    private const string SureAdj =
        "(?:" + Look + @"[\s-]haired|" + Colour + @"[\s-]eyed|" + SkinAdj + @"[\s-]skinned|" + EarKind + @"[\s-]eared|" +
        "tanned|sun-?tanned|freckled|busty|buxom|curvy|curvaceous|voluptuous|petite|blonde?|brunette|red-?headed|redhead|ginger)";

    // 색처럼 다른 뜻도 있는 것은 바로 뒤가 여자일 때만("a black bunny woman"의 검정은 옷이다).
    private const string NearAdj =
        "(?:" + SureAdj + "|pale|slender|slim|muscular|athletic|toned|plump|chubby|" +
        "elf|elven|elfin|half-elf|horned|winged|demon|black|white|dark|tan)";

    private const string AdjJoin = @"(?:\s*,\s*|\s+and\s+|\s+)";

    [GeneratedRegex(@"\b(?<art>(?:an?|the)\s+)?(?<adjs>" + NearAdj + "(?:" + AdjJoin + NearAdj + @")*)\s+(?=" + FemaleNounAlone + ")", RegexOptions.IgnoreCase)]
    private static partial Regex AdjNearWoman();

    [GeneratedRegex(@"\b(?<art>(?:an?|the)\s+)?(?<adjs>" + SureAdj + "(?:" + AdjJoin + SureAdj + @")*)\s+(?=[a-z]+\s+" + FemaleNounAlone + ")", RegexOptions.IgnoreCase)]
    private static partial Regex AdjFarWoman();

    [GeneratedRegex(@"^\s+(?:[a-z-]+\s+)?" + FemaleNoun, RegexOptions.IgnoreCase)]
    private static partial Regex FemaleRightAfter();

    // "The woman, a blonde, is kneeling": 사람 뒤의 덧붙임은 통째로 뺀다("a woman"으로 바꾸면 "The woman, a woman,"이 된다).
    [GeneratedRegex(@"(?<=\b(?:she|her|girl|" + FemaleNoun + @"))\s*,\s*an?\s+(?:(?:" + Look + @"|young|petite|busty|curvy|tall|slender)[\s-]+){0,4}(?:blonde|brunette|redhead)\s*(?:,|(?=[.;!?]|$))", RegexOptions.IgnoreCase)]
    private static partial Regex LookAppositive();

    [GeneratedRegex(@"\b(?<art>(?:an?|the)\s+)?" + BreastSize + @"-breasted\s+(?=(?:[a-z-]+\s+)?" + FemaleNounAlone + ")", RegexOptions.IgnoreCase)]
    private static partial Regex BreastedWoman();

    /// <summary>"its (huge leathery) wings": 사람이 아닌 것(용 · 짐승)의 몸 — 앞의 her와 상관없이 여자의 생김새가 아니다(표현 제안 2026-12-25).</summary>
    [GeneratedRegex(@"\bits\s+(?:(?!(?:her|hers|she|herself)\b)[a-z-]+\s+){0,3}$", RegexOptions.IgnoreCase)]
    private static partial Regex ItsRightBefore();

    // 사람이 아닌 것. 여자를 가리킬 수도 있는 말(악마 · 서큐버스, 펫 플레이의 pet · kitten · puppy, 바니 bunny, 인형 doll,
    // 로봇 · 석상 · 슬라임 소녀)은 넣지 않는다 — 넣으면 그 여자의 귀 · 꼬리가 남는다.
    private const string Creature =
        @"(?:(?:dragon|wyvern|wyrm|drake|beast|monster|creature|animal|dog|cat|fox|horse|bird|bat|owl|eagle|hawk|raven|crow|dove|" +
        @"moth|insect|bug|spider|snake|serpent|lizard|fish|unicorn|pegasus|griffin|gryphon|phoenix|tiger|lion|bear|rabbit|deer|stag|goat|" +
        @"ram|bull|pig|boar|squirrel|rat|dinosaur|tentacle|golem|plush|plushie|teddy)(?:e?s)?" +
        @"|wolf|wolves|mice|mouse|butterfly|butterflies)";

    // "she is / acts like / turns into a fox": 여자가 그 짐승 역할이다 — 그때의 귀 · 꼬리는 여자의 것.
    private const string Role = @"(?:\b(?:is|was|as|like|becomes?|became|into|plays?|playing)\s+(?:an?|the)\s+(?:[a-z-]+\s+){0,2})";

    /// <summary>"a dragon with large wings": 짐승 · 용 바로 뒤의 with는 그것의 몸이다(앞에 she가 있어도). 쉼표가 끼거나 여자가 그 짐승 역할이면 여자 쪽으로 본다.</summary>
    [GeneratedRegex(@"\b" + Creature + @"\s*$", RegexOptions.IgnoreCase)]
    private static partial Regex CreatureRightBefore();

    [GeneratedRegex(Role + Creature + @"\s*$", RegexOptions.IgnoreCase)]
    private static partial Regex RoleCreatureRightBefore();

    // 사이에 her · she가 끼면("a dragon with large wings and her long hair") 그 뒤는 여자의 것이다.
    private const string NotHers = @"(?:(?!(?:her|hers|she|herself)\b)[a-z-]+\s+){0,5}$";

    [GeneratedRegex(@"\b" + Creature + @"\s+with\s+" + NotHers, RegexOptions.IgnoreCase)]
    private static partial Regex CreatureWithBefore();

    [GeneratedRegex(Role + Creature + @"\s+with\s+" + NotHers, RegexOptions.IgnoreCase)]
    private static partial Regex RoleCreatureWithBefore();

    /// <summary>"the dragon's (huge) wings", "the wolves' tails": 짐승의 것이라고 써 있다.</summary>
    [GeneratedRegex(@"\b" + Creature + @"(?:['’]s|['’])\s+(?:(?!(?:her|hers|she|herself)\b)[a-z-]+\s+){0,3}$", RegexOptions.IgnoreCase)]
    private static partial Regex CreaturesBefore();

    // 앞 낱말 몇 개만 보는 검사들 — 긴 글에서 매번 처음부터 훑지 않게 끝 부분만 넘긴다(낱말 다섯 · 역할 말 · 짐승 이름이 넉넉히 든다).
    private static string Tail(string text, int end) => text[Math.Max(0, end - 160)..end];

    private static bool CreaturesWith(string before) =>
        CreaturesBefore().IsMatch(before) || CreatureWithBefore().IsMatch(before) && !RoleCreatureWithBefore().IsMatch(before);

    [GeneratedRegex(@"\b(?:(?<f>woman|women|lady|ladies|she|her|hers|herself)|(?<m>man|men|male|males|he|him|his|himself|guy|guys))\b(?!['’]s\b)", RegexOptions.IgnoreCase | RegexOptions.RightToLeft)]
    private static partial Regex Person();

    // 앞에서 가장 가까운 사람 낱말 — 오른쪽에서부터 하나만 찾는다. 앞 글 전체를 훑으면 긴 글에서 옷 · 생김새마다 처음부터 다시 읽어
    // 글 길이의 제곱으로 느려진다(2026-12-28 AA: 5,000자 설명 114ms).
    private static Match NearestPerson(string text, int index) => Person().Match(text, 0, Math.Min(index, text.Length));

    [GeneratedRegex(
        @"\b" + LookSeq + @"[\s-]+(?:" + HairNoun + @"|haired\b|eyes\b|eyed\b)" +
        @"|\b(?:ponytails?|twin ?tails|twintails|pigtails|hairstyle|bangs|braids?|plaits?|hair\s+buns?|updo|ahoge|side\s?locks|odango|ringlets|(?:twin|hair)\s+drills|pixie\s+cut|bowl\s+cut|space\s+buns)\b" +
        @"|\b" + SkinAdj + @"[\s-]+(?:skin(?:ned)?|complexion)\b|\btan\s?lines\b|\bheterochrom(?:ia|ic|atic)\b" +
        @"|\bbeauty\s+marks?\b|\bmoles?" + MoleSpot +
        @"|\b" + EarKind + @"[\s-]+ear(?:s|ed)\b|\b" + TailKind + @"[\s-]+tails?\b" +
        @"|\bhorn(?:s|ed)\b|\bwing(?:s|ed)\b|\bfreckle[sd]?\b" +
        @"|\b(?:blonde?|brunette|redhead(?:ed)?|red-headed)\b|\b(?:elf|elven|elfin|half-elf)\b" +
        @"|\b(?:busty|buxom|curvy|curvaceous|voluptuous|petite)\b|\b" + BodyAdj + @"\s+" + BodyNoun +
        @"|(?<=\b" + SheIsLead + @")(?:slender|slim|lithe|willowy|shapely|muscular|athletic|toned|plump|chubby)\b" +
        @"|\b(?:hair|eyes|skin)\s+(?:is|are|was|were|looks?|appears?|seems?)\s+(?:an?\s+)?(?:" + PredFill + @"[\s-]+){0,3}(?:" + Look + "|" + SkinAdj + @")\b" +
        @"|\b(?:body|figure|build|physique)\s+(?:is|are|was|were|looks?|appears?|seems?)\s+(?:an?\s+)?(?:(?:very|quite|rather|incredibly|extremely|slightly)\s+){0,2}" + BodyAdj + @"\b",
        RegexOptions.IgnoreCase)]
    private static partial Regex AnyLook();

    // 머리 · 눈이 하는 일(흩날리다, 감다)이 뒤따르면 지우지 않고 "her hair"로 줄인다 — 지우면 그 움직임이 여자에게 붙는다.
    private static readonly HashSet<string> HairMotion = new(StringComparer.OrdinalIgnoreCase)
    {
        "flowing", "spilling", "cascading", "falling", "framing", "covering", "fanning", "spreading", "swaying", "sticking", "clinging",
        "hanging", "blowing", "streaming", "tumbling", "draping", "dripping", "billowing", "whipping", "trailing", "bouncing", "swinging",
        "flying", "fluttering", "pooling", "curling", "tied", "pulled", "spread", "fanned", "splayed", "pinned", "swept", "tucked", "loose",
        "down", "up", "matted", "plastered", "stuck", "draped", "tangled", "damp", "wet", "messy", "disheveled", "dishevelled",
    };

    private static readonly HashSet<string> EyeMotion = new(StringComparer.OrdinalIgnoreCase)
    {
        "gazing", "looking", "staring", "shining", "glistening", "watering", "sparkling", "glinting", "fixed", "locked", "closed",
        "half-closed", "narrowed", "wide", "rolled", "rolling", "teary", "brimming", "half-lidded", "downcast", "glazed", "unfocused",
    };

    [GeneratedRegex(@"\s+([,.;!?])")]
    private static partial Regex SpaceBeforeMark();

    [GeneratedRegex(@"([,;])(?:\s*[,;])+")]
    private static partial Regex RepeatedComma();

    [GeneratedRegex(@"([.!?])\s*[,;]\s*")]
    private static partial Regex CommaAfterStop();

    // "The woman sits on a chair;." — 뒤 절을 덜고 남은 쉼표 · 쌍반점(2026-12-28 Z).
    [GeneratedRegex(@"\s*[,;]+\s*([.!?])")]
    private static partial Regex CommaBeforeStop();

    [GeneratedRegex(@"^[\s,;]+|[\s,;]+$")]
    private static partial Regex EdgeCommas();

    [GeneratedRegex(@"\s{2,}")]
    private static partial Regex Spaces();

    /// <summary>영어 문장에서 여자의 생김새를 지운다. 고칠 것이 없으면 그대로 돌려준다.</summary>
    /// <param name="breastSize">가슴 컨셉이 아닐 때 — 가슴 크기 말도 캐릭터 쪽 몸으로 보고 뺀다.</param>
    public static string Strip(string en, bool breastSize = false)
    {
        if (string.IsNullOrWhiteSpace(en)) return en;
        var text = FeatureSentence().Replace(en, m => KeptClause(m.Groups["pred"].Value, m.Groups["stop"].Value));
        text = (breastSize ? WithLooksB() : WithLooks()).Replace(text, m => WithReplacement(m, m.Result("$`"), breastSize));
        text = HerHairOrEyes().Replace(text, m => m.Groups["p"].Value + m.Groups["pre"].Value + " " + HairWord(m.Groups["n"].Value));
        text = HerStyle().Replace(text, m => m.Groups["p"].Value + " hair" + Singular(m.Groups["s"].Value, m.Groups["v"].Value));
        text = HerSkin().Replace(text, m => m.Groups["p"].Value + " skin");
        text = HerBody().Replace(text, m => m.Groups["p"].Value + " " + m.Groups["n"].Value);
        text = HerEars().Replace(text, m => m.Groups["p"].Value + " ears");
        text = HairAppositive().Replace(text, m => m.Groups["p"].Value + " " + m.Groups["n"].Value);
        text = HairClause().Replace(text, m => m.Groups["trail"].Success ? " " : "");
        text = LookAppositive().Replace(text, "");
        text = LookNoun().Replace(text, m => Article(m.Groups["art"].Value, "woman") + " woman");
        text = AdjNearWoman().Replace(text, m => DropAdjs(m, text));
        text = AdjFarWoman().Replace(text, m => DropAdjs(m, text));
        text = SheIsBody().Replace(text, SheIsBodyReplacement);
        text = StripHas(text, breastSize);
        // has 목록("She has small breasts and pale skin.")을 먼저 본다 — 크기 말을 먼저 지우면 목록이 생김새로 보이지 않는다.
        if (breastSize)
        {
            text = BreastSizeWords().Replace(text, m => AboutMan(text, m.Index) ? m.Value
                : m.Groups["art"].Success ? Article(m.Groups["art"].Value.Trim(), NextWord(text[(m.Index + m.Length)..]) ?? "") + " " : "");
            text = BreastedWoman().Replace(text, m => DropAdjs(m, text));
        }
        text = Predicate().Replace(text, PredicateReplacement);
        text = WearsHairStyle().Replace(text, "");
        return text == en ? en : Tidy(text, en);
    }

    // "eyes"는 그대로, "hair …"는 "hair", 머리를 가리키는 다른 낱말(locks · tresses · mane)은 동사 수가 맞도록 그 낱말 그대로.
    private static string HairWord(string n) =>
        n.StartsWith("eye", StringComparison.OrdinalIgnoreCase) ? "eyes" : n.StartsWith("hair", StringComparison.OrdinalIgnoreCase) ? "hair" : n.ToLowerInvariant();

    /// <summary>덜어 낸 뒤 다듬는다 — 빈 문장 · 껍데기 문장을 빼고 겹친 쉼표 · 빈칸을 줄이고, 원문이 대문자로 시작했으면 첫 글자를 맞춘다(<see cref="ClothingWords"/>도 쓴다).</summary>
    internal static string Tidy(string text, string en)
    {
        text = DropEmptySentences(text);
        text = SpaceBeforeMark().Replace(text, "$1");
        text = RepeatedComma().Replace(text, "$1");
        text = CommaBeforeStop().Replace(text, "$1");
        text = CommaAfterStop().Replace(text, "$1 ");
        text = EdgeCommas().Replace(text, "");
        text = Spaces().Replace(text, " ").Trim();
        if (text.Length > 0 && char.IsUpper(en.TrimStart()[0]) && char.IsLower(text[0])) text = char.ToUpperInvariant(text[0]) + text[1..];
        return text;
    }

    /// <summary>지우고도 남은 여자의 생김새가 있는가 — 사람이 볼 문장으로 표시한다. 남자 쪽에 붙은 것은 치지 않는다.</summary>
    public static bool Has(string en, bool breastSize = false) => Found(en, breastSize).Count > 0;

    /// <summary>지우고도 남은 여자의 생김새 낱말들(나온 차례, <see cref="Has"/>와 같은 판단) — 자동 다듬기가 모델에게 짚어 준다.</summary>
    public static IReadOnlyList<string> Found(string en, bool breastSize = false)
    {
        if (string.IsNullOrWhiteSpace(en)) return [];
        IEnumerable<Match> hits = AnyLook().Matches(en);
        if (breastSize) hits = hits.Concat(BreastLook().Matches(en)).OrderBy(m => m.Index);
        return hits.Where(m => !ItsRightBefore().IsMatch(Tail(en, m.Index)) && !CreaturesWith(Tail(en, m.Index))
                && (!AboutMan(en, m.Index) || FemaleRightAfter().IsMatch(en[(m.Index + m.Length)..])))
            .Select(m => m.Value).ToList();
    }

    private static string WithReplacement(Match m, string before, bool breast)
    {
        if (AboutMan(before, m.Groups["w"].Index)) return m.Value;
        string lead = m.Groups["lead"].Value, with = m.Groups["w"].Value;
        if (lead.Length == 0 && CreatureRightBefore().IsMatch(Tail(before, before.Length)) && !RoleCreatureRightBefore().IsMatch(Tail(before, before.Length))) return m.Value;
        // "with long hair and holds a cup": and 뒤가 동사 · 새 절이면 with 목록이 통째로 빠진다 — with만 남기면 "with holds"가 된다.
        if (m.Groups["and"].Success) return VerbOrClause(m.Result("$'")) ? lead + m.Groups["and"].Value : lead + with;
        string items = m.Groups["items"].Value.TrimEnd();
        var next = NextWord(m.Result("$'"));
        bool hair = HairAtEnd().IsMatch(items), eyes = items.EndsWith("eyes", StringComparison.OrdinalIgnoreCase);
        var chest = breast ? BreastNounAtEnd().Match(items) : Match.Empty;
        if (next is not null && (hair && HairMotion.Contains(next) || eyes && EyeMotion.Contains(next) || chest.Success && BreastMotion.Contains(next)))
            return lead + with + (hair ? " her hair" : eyes ? " her eyes" : " her " + chest.Value) + m.Groups["trail"].Value;
        if (next is not null && (HairMotion.Contains(next) || EyeMotion.Contains(next) || breast && BreastMotion.Contains(next)) && !m.Groups["trail"].Success) return m.Value;
        if (m.Groups["trail"].Success) return lead.Length > 0 ? " " : ",";
        return "";
    }

    private static bool VerbOrClause(string rest) => NextWord(rest) is { } w && Verbs.Contains(w) || ClauseStart().IsMatch(rest.TrimStart());

    private static string DropAdjs(Match m, string text)
    {
        if (!m.Groups["art"].Success) return "";
        var next = NextWord(text[(m.Index + m.Length)..]) ?? "";
        return Article(m.Groups["art"].Value.Trim(), next) + " ";
    }

    // 여럿 꼴 동사 → 하나 꼴("Her bangs cover one eye" → "Her hair covers one eye"). 모르는 낱말은 그대로.
    private static readonly Dictionary<string, string> OneOf = new(StringComparer.OrdinalIgnoreCase)
    {
        ["are"] = "is", ["were"] = "was", ["have"] = "has", ["do"] = "does", ["bounce"] = "bounces", ["swing"] = "swings", ["sway"] = "sways",
        ["cover"] = "covers", ["hang"] = "hangs", ["fall"] = "falls", ["frame"] = "frames", ["flow"] = "flows", ["stick"] = "sticks",
        ["cling"] = "clings", ["drape"] = "drapes", ["whip"] = "whips", ["brush"] = "brushes", ["sweep"] = "sweeps", ["dangle"] = "dangles",
        ["flutter"] = "flutters", ["bob"] = "bobs", ["swish"] = "swishes", ["trail"] = "trails", ["spill"] = "spills", ["cascade"] = "cascades",
        ["tumble"] = "tumbles", ["rest"] = "rests", ["lie"] = "lies", ["move"] = "moves", ["shake"] = "shakes", ["fly"] = "flies", ["stream"] = "streams",
    };

    private static string Singular(string style, string next)
    {
        if (next.Length == 0 || !style.EndsWith('s')) return next;
        var word = next.TrimStart();
        return OneOf.TryGetValue(word, out var one) ? next[..(next.Length - word.Length)] + (char.IsUpper(word[0]) ? Capital(one) : one) : next;
    }

    // a/an을 뒤 낱말에 맞춘다. the는 그대로, 대문자도 그대로.
    private static string Article(string art, string next)
    {
        if (art.Equals("the", StringComparison.OrdinalIgnoreCase)) return art;
        bool vowel = next.Length > 0 && "aeiouAEIOU".Contains(next[0]);
        string word = vowel ? "an" : "a";
        return art.Length > 0 && char.IsUpper(art[0]) ? char.ToUpperInvariant(word[0]) + word[1..] : word;
    }

    internal static string? NextWord(string rest)
    {
        var t = rest.TrimStart();
        int end = 0;
        while (end < t.Length && (char.IsLetter(t[end]) || t[end] == '-')) end++;
        return end == 0 ? null : t[..end];
    }

    [GeneratedRegex(BreastNoun + "$", RegexOptions.IgnoreCase)]
    private static partial Regex BreastNounAtEnd();

    [GeneratedRegex(@"\b(?:hair|locks|tresses|mane)$", RegexOptions.IgnoreCase)]
    private static partial Regex HairAtEnd();

    // ── "She has …", "who has …", "… and has …": 목록을 쉼표 · and로 끊어 생김새인 조각만 빼고, 남는 것이 없으면 그 절을 뺀다. ──

    [GeneratedRegex(@"(?:(?<who>,\s*who\s+)|(?<and>(?:\s*,)?\s+and\s+(?:she\s+)?)|(?<=(?:^|[.!?;]\s+))(?<subj>she|(?:the|this)\s+(?:[a-z-]+\s+){0,2}?(?:woman|girl|lady))\s+)(?<has>has|had|sports)\s+", RegexOptions.IgnoreCase)]
    private static partial Regex HasStart();

    [GeneratedRegex(@"\b(?:she|her|girl|" + FemaleNoun + @")\s*$", RegexOptions.IgnoreCase)]
    private static partial Regex FemaleBefore();

    [GeneratedRegex(@"\s*,\s*(?:and\s+)?|\s+and\s+", RegexOptions.IgnoreCase)]
    private static partial Regex PartSep();

    // 생김새 앞에 흔히 붙는 꾸밈말("striking blue eyes", "smooth, fair skin", "a tall, slender figure").
    private const string Intens =
        "(?:striking|vivid|vibrant|bright|deep|piercing|beautiful|brilliant|soft|smooth|flawless|large|big|expressive|almond-shaped|round|" +
        "sharp|gentle|warm|icy|captivating|stunning|lovely|pretty|delicate|luminous|clear|glossy|shiny|thick|full|rich|natural|perfect|" +
        "creamy|milky|radiant|cute|narrow|sultry|alluring|mesmerizing|tall)";

    // 머리 · 눈 뒤의 설명("hair that falls past her shoulders")은 그 생김새의 일부다.
    private const string RelClause = @"(?:\s+(?:that|which)\s+[a-z'’ -]+)?";

    private const string PartLead = @"^(?:(?:an?|her|two|a\s+pair\s+of)\s+)?(?:" + Intens + @"(?:\s*,\s*|\s+and\s+|[\s-]+)){0,4}";

    [GeneratedRegex(PartLead + Item + RelClause + "$", RegexOptions.IgnoreCase)]
    private static partial Regex LookPart();

    [GeneratedRegex(PartLead + ItemB + RelClause + "$", RegexOptions.IgnoreCase)]
    private static partial Regex LookPartB();

    private const string AdjWord = "(?:" + Intens + "|" + Look + "|" + SkinAdj + "|" + BodyAdj + "|" + BreastSize + "|" + BreastShape + ")";

    // 꾸밈말만 있는 조각("long" in "long, wavy blonde hair")은 뒤 조각과 한 덩어리다.
    [GeneratedRegex(@"^(?:an?\s+)?" + AdjWord + @"(?:[\s-]+" + AdjWord + "){0,5}$", RegexOptions.IgnoreCase)]
    private static partial Regex AdjOnly();

    [GeneratedRegex("^" + AdjWord + "$", RegexOptions.IgnoreCase)]
    private static partial Regex AdjWordOnly();

    [GeneratedRegex(@"^(?:that|which)\b", RegexOptions.IgnoreCase)]
    private static partial Regex RelStart();

    // 목록이 끝나고 새 절이 시작하는 곳("…, and her eyes are green", "… and the man holds her").
    [GeneratedRegex(@"^(?:(?:she|he|they|it|his|while|as|but|so|then|where|when|although|though)\b|(?:the|a)\s+man\s+(?:[a-z]+s|is|was)\b|" +
        @"her\s+(?:[a-z-]+\s+){1,3}(?:is|are|was|were|has|have|looks?|seems?|appears?|falls?|hangs?|flows?|frames?|spills?|cascades?|" +
        // 손 · 다리가 하는 일("…, and her hands rest on her thighs") — 목록의 한 조각으로 읽으면 "She has her hands rest …"가 된다(2026-12-28 AC)
        @"rests?|lie|lies|press(?:es)?|grips?|holds?|clings?|covers?|reach(?:es)?|dangles?|spreads?|curls?|wraps?|clutch(?:es)?|cups?|" +
        @"touch(?:es)?|grabs?|rubs?|squeezes?|trembles?|shakes?|bounces?|sways?|jiggles?|glistens?|shines?|sparkles?|remains?|stays?|sits?|parts?)\b)", RegexOptions.IgnoreCase)]
    private static partial Regex ClauseStart();

    private static readonly HashSet<string> Verbs = new(StringComparer.OrdinalIgnoreCase)
    {
        "is", "are", "was", "were", "has", "have", "had", "can", "could", "will", "would", "does", "did", "seems", "appears", "remains", "stays",
        "wears", "sits", "stands", "kneels", "lies", "leans", "holds", "smiles", "gazes", "poses", "rests", "stares", "looks", "faces", "grips",
        "reaches", "lifts", "raises", "spreads", "squats", "bends", "straddles", "rides", "hugs", "kisses", "walks", "runs", "turns", "tilts",
        "arches", "presses", "covers", "touches", "grabs", "pulls", "clutches", "crouches", "lays", "sleeps", "bites", "licks", "sucks", "opens",
        "closes", "keeps", "shows", "exposes", "displays", "wraps", "blushes", "cries", "moans", "smirks", "glances", "peeks", "peers", "waves",
        "dances", "strokes", "rubs", "squeezes", "hides", "wipes", "adjusts", "lowers", "crosses", "folds", "places", "puts", "uses", "carries",
        "offers", "takes", "pushes", "drags", "tugs", "lets", "makes", "gets", "goes", "comes", "sports",
    };

    private readonly record struct Span(int Start, int End);

    private static string Of(string text, Span s) => text[s.Start..s.End];

    private static readonly char[] Stops = ['.', '!', '?', ';'];

    internal static bool ClauseStarts(string part) => ClauseStart().IsMatch(part);

    internal static bool VerbStart(string part) =>
        NextWord(part) is { } w && (Verbs.Contains(w) || w.EndsWith("ing", StringComparison.OrdinalIgnoreCase) && !AdjWordOnly().IsMatch(w));

    private static string StripHas(string text, bool breast)
    {
        var found = HasStart().Matches(text);
        // 뒤에서부터 — 앞 절의 자리가 바뀌지 않는다.
        for (int i = found.Count - 1; i >= 0; i--) text = StripHasAt(text, found[i], breast);
        return text;
    }

    private static string StripHasAt(string text, Match m, bool breast)
    {
        bool who = m.Groups["who"].Success, and = m.Groups["and"].Success;
        if (who && !FemaleBefore().IsMatch(Tail(text, m.Index))) return text;
        if (and && !AboutWoman(text, m.Index)) return text;
        int hasAt = m.Groups["has"].Index, objStart = m.Index + m.Length;
        int regionEnd = text.IndexOfAny(Stops, objStart);
        if (regionEnd < 0) regionEnd = text.Length;

        var parts = new List<Span>();
        var seps = new List<Span>();
        int pos = objStart;
        foreach (Match s in PartSep().Matches(text[objStart..regionEnd]))
        {
            parts.Add(new(pos, objStart + s.Index));
            seps.Add(new(objStart + s.Index, objStart + s.Index + s.Length));
            pos = objStart + s.Index + s.Length;
        }
        int last = regionEnd;
        while (last > pos && char.IsWhiteSpace(text[last - 1])) last--;
        parts.Add(new(pos, last));
        // "a slender figure with large breasts": 살갗 · 체형 뒤의 with 목록은 그녀의 것이다 — 생김새를 따로 떼어 덜고 목록은 has 뒤에 남긴다(2026-12-28 AC).
        // with의 목적어는 새 절이 아니다("with her legs spread wide").
        var withObject = new HashSet<int>();
        for (int i = 0; i < parts.Count; i++)
        {
            if (Of(text, parts[i]).IndexOf(" with ", StringComparison.OrdinalIgnoreCase) < 0 || LookWith().Match(Of(text, parts[i])) is not { Success: true } lw) continue;
            int cut = parts[i].Start + lw.Groups["look"].Length, rest = parts[i].Start + lw.Length;
            seps.Insert(i, new(cut, rest));
            parts.Insert(i + 1, new(rest, parts[i].End));
            parts[i] = new(parts[i].Start, cut);
            withObject.Add(rest);
        }
        if (VerbStart(Of(text, parts[0]))) return text;

        int k = parts.Count;
        for (int i = 1; i < parts.Count; i++)
            if (!withObject.Contains(parts[i].Start) && (VerbStart(Of(text, parts[i])) || ClauseStart().IsMatch(Of(text, parts[i])))) { k = i; break; }

        var groups = new List<(Span Span, bool Look)>();
        for (int i = 0; i < k; i++)
        {
            int first = i;
            while (i + 1 < k && AdjOnly().IsMatch(Of(text, parts[i]))) i++;
            var span = new Span(parts[first].Start, parts[i].End);
            var piece = Of(text, span);
            bool look = IsLookPart(piece, breast) || RelStart().IsMatch(piece) && groups.Count > 0 && groups[^1].Look;
            // "freckles on her cheeks and nose": and로 끊긴 짧은 뒤 조각까지 생김새의 자리다 — 생김새 뒤의 짧은 조각만 본다(조각마다 묻기엔 LookPart가 무겁다).
            while (look && i + 1 < k && Of(text, parts[i + 1]).Trim().Split(' ').Length <= 2 && IsLookPart(text[span.Start..parts[i + 1].End], breast))
                span = new(span.Start, parts[++i].End);
            groups.Add((span, look));
        }
        if (!groups.Any(g => g.Look)) return text;

        int objEnd = parts[k - 1].End;
        if (groups.Any(g => !g.Look))
        {
            var kept = groups.Where(g => !g.Look).Select(g => Of(text, g.Span)).ToList();
            // ", with large breasts": 앞 생김새를 덜면 with가 has 바로 뒤에 선다("She has with …").
            if (WithLead().Match(kept[0]) is { Success: true } wl) kept[0] = kept[0][wl.Length..];
            return text[..objStart] + JoinList(kept) + text[objEnd..];
        }
        if (k == parts.Count) return text[..m.Index] + text[objEnd..];

        var sep = seps[k - 1];
        var next = parts[k];
        var nextText = Of(text, next);
        if (ClauseStart().IsMatch(nextText))
            return m.Groups["subj"].Success ? text[..m.Index] + Capital(text[next.Start..]) : text[..m.Index] + text[sep.Start..];
        if (Of(text, sep).Contains("and", StringComparison.OrdinalIgnoreCase)) return text[..hasAt] + text[next.Start..];  // "She is wearing …"
        if (who) return text[..m.Index] + " " + text[next.Start..];                                                          // "The woman sits …"
        if (and) return text[..m.Index] + text[sep.Start..];                                                                 // "She kneels, smiling …"
        return text[..hasAt] + (NextWord(nextText)!.EndsWith("ing", StringComparison.OrdinalIgnoreCase) ? "is " : "") + text[next.Start..];
    }

    private static bool IsLookPart(string piece, bool breast) => (breast ? LookPartB() : LookPart()).IsMatch(piece);

    [GeneratedRegex("(?<look>" + PartLead + "(?:" + SkinItem + "|" + BodyItem + @"))\s+with\s+(?=[a-z])", RegexOptions.IgnoreCase)]
    private static partial Regex LookWith();

    [GeneratedRegex(@"^with\s+", RegexOptions.IgnoreCase)]
    private static partial Regex WithLead();

    private static string JoinList(List<string> items) => items.Count switch
    {
        1 => items[0],
        2 => items[0] + " and " + items[1],
        _ => string.Join(", ", items.Take(items.Count - 1)) + ", and " + items[^1],
    };

    internal static string Capital(string s) => s.Length > 0 && char.IsLower(s[0]) ? char.ToUpperInvariant(s[0]) + s[1..] : s;

    // ── "Her hair is long and silver", "her eyes are a vivid green": 뒤에서 꾸미는 꼴. 상태(젖은, 감은)는 남긴다. ──

    private const string PredFill =
        "(?:very|quite|rather|vivid|vibrant|bright|deep|striking|piercing|brilliant|rich|natural|naturally|dyed|bleached|soft|warm|cool|icy|" +
        "glossy|shiny|lustrous|jet|pure|snow|beautiful)";

    private const string PredStop = @",\s*(?:and\s+)?(?:she|her|he|his|him|the|while|as|which|who)\b|\s+and\s+(?:she|her|he|his|the)\b";

    [GeneratedRegex(@"(?<lead>\s*,\s*(?:and\s+)?|\s+and\s+)?\b(?<subj>her|(?:the|this)\s+(?:[a-z-]+\s+)?(?:woman|girl|lady)['’]s)\s+(?<n>hair|eyes|skin|body|figure|build|physique)\s+" +
        @"(?<v>is|are|was|were|looks?|appears?|seems?)\s+(?<pred>(?:(?!" + PredStop + @")[^.;!?])+)" +
        // 뒤에 이어지는 절의 이음말(", and she …") — 앞 절이 통째로 빠지면 함께 덜어 낸다. 다음 낱말은 보기만 한다(다음 술어의 her를 먹지 않게).
        @"(?<after>\s*,\s*(?:and\s+)?|\s+and\s+)?(?(after)(?=(?<next>[a-z]+)\b))", RegexOptions.IgnoreCase)]
    private static partial Regex Predicate();

    [GeneratedRegex(@"\s*,\s*(?:and\s+)?|\s+and\s+|\s+or\s+", RegexOptions.IgnoreCase)]
    private static partial Regex PredSep();

    [GeneratedRegex(@"^(?:an?\s+)?(?:" + PredFill + @"[\s-]+){0,3}(?:(?:shade|hue|tone)\s+of\s+)?(?:" + Look + "|" + SkinAdj + @")(?:[\s-]+(?:" + Look + "|" + SkinAdj + @")){0,3}" +
        @"(?:\s+(?:in\s+colou?r|colou?red|toned))?(?:\s+with\s+(?:(?:faint|visible|noticeable|light|a\s+few)\s+)?(?:tan\s?lines|freckles))?$", RegexOptions.IgnoreCase)]
    private static partial Regex PredLook();

    // 몸 술어("Her body is slim and toned") — 체형 말만 생김새다.
    [GeneratedRegex(@"^(?:an?\s+)?(?:(?:very|quite|rather|incredibly|extremely|slightly)\s+){0,2}" + BodyAdj + @"(?:[\s-]+" + BodyAdj + "){0,3}$", RegexOptions.IgnoreCase)]
    private static partial Regex BodyPred();

    // 머리 모양 문장("Her hair is tied in a high ponytail", "is styled in two buns", "is braided") — 통째로 캐릭터 쪽이다.
    [GeneratedRegex(@"^(?:[a-z]+ly\s+)?(?:(?:tied|pulled|done|styled|worn|gathered|swept|arranged|pinned|twisted|fashioned|kept|put|parted|braided|plaited|cut)\s+)?" +
        @"(?:(?:up|back|down)\s+)?(?:(?:in(?:to)?|as|with)\s+)?(?:[a-z-]+\s+){0,4}?(?:" + StyleNoun + @"|buns?|chignon|updo)\b" +
        @"|^(?:(?:tied|pinned|put|done|swept)\s+up|braided|plaited|cut\s+(?:short|in\s+a\s+bob))\b", RegexOptions.IgnoreCase)]
    private static partial Regex HairstylePred();

    // 머리 · 눈 · 살갗이 하는 일("flows down her back", "sparkle with tears") — 생김새 뒤에 이어지면 그것만 남긴다.
    private static readonly HashSet<string> PartVerbs = new(StringComparer.OrdinalIgnoreCase)
    {
        "flows", "flow", "flowed", "falls", "fall", "fell", "spills", "spill", "spilled", "cascades", "cascade", "cascaded", "frames", "frame", "framed",
        "hangs", "hang", "hung", "sticks", "stick", "clings", "cling", "drapes", "drape", "draped", "streams", "stream", "fans", "fan", "sways", "sway",
        "shines", "shine", "sparkles", "sparkle", "glistens", "glisten", "glows", "glow", "gleams", "gleam", "shimmers", "shimmer", "catches", "catch",
        "reflects", "reflect", "tumbles", "tumble", "curls", "curl", "drips", "drip", "brushes", "brush", "whips", "whip", "blows", "blow", "spreads",
        "spread", "look", "stare", "gaze", "glance", "peer", "meet", "meets", "well", "welling", "brim", "brims", "water", "waters", "narrow", "narrows",
        "widen", "widens", "sweeps", "sweep", "covers", "cover", "rests", "rest", "lies", "lie", "lay", "pools", "pool", "trails", "trail",
    };

    private static bool PartAction(string part) => NextWord(part) is { } w && (PartVerbs.Contains(w) || Verbs.Contains(w));

    // 낱말이 둘 이상인 -ing 구("falling over her shoulders") — 꾸밈말 하나("stunning")는 아니다.
    private static bool Participle(string part) =>
        NextWord(part) is { } w && w.EndsWith("ing", StringComparison.OrdinalIgnoreCase) && !AdjWordOnly().IsMatch(w) && part.Trim().Contains(' ');

    // 다시 짠 술어에 남길 상태 말("wet", "half-closed", "slightly messy") — 모르는 동사("twinkle")를 "are twinkle"로 만들지 않게.
    [GeneratedRegex(@"^(?:[a-z]+ly\s+)?(?:[a-z]+-)?(?:[a-z]+(?:ed|en|y|ish|ous|ful|less|ive|ing|al|ic|ent|ant|ble)|wet|damp|moist|dry|loose|open|shut|down|up|wide|slick|bare|back|smooth|soft|warm|hot|cold|clean|tight)\b",
        RegexOptions.IgnoreCase)]
    private static partial Regex StateStart();

    private static string PredicateReplacement(Match m)
    {
        var pred = m.Groups["pred"].Value.TrimEnd();
        string after = m.Groups["after"].Value;
        string Dropped()
        {
            if (after.Length == 0) return "";
            // ", and her hair is silver, and she smiles" → ", and she smiles" · "Her hair is silver, and she smiles" → "she smiles"(문장 첫 글자는 Tidy가)
            if (m.Groups["lead"].Success) return after;
            return m.Groups["next"].Value.ToLowerInvariant() is "she" or "her" ? "" : m.Value;
        }
        if (m.Groups["n"].Value.Equals("hair", StringComparison.OrdinalIgnoreCase) && HairstylePred().IsMatch(pred)) return Dropped();
        var segs = new List<(int Start, string Text)>();
        int at = 0;
        foreach (Match sep in PredSep().Matches(pred))
        {
            segs.Add((at, pred[at..sep.Index]));
            at = sep.Index + sep.Length;
        }
        segs.Add((at, pred[at..]));
        segs.RemoveAll(x => x.Text.Trim().Length == 0);
        bool body = m.Groups["n"].Value.ToLowerInvariant() is not ("hair" or "eyes" or "skin");
        var looks = segs.Select(x => (body ? BodyPred() : PredLook()).IsMatch(x.Text.Trim())).ToList();
        if (!looks.Contains(true)) return m.Value;
        if (!looks.Contains(false)) return Dropped();
        int first = looks.IndexOf(false);
        bool lead = first > 0;   // first는 처음 생김새가 아닌 조각 — 그 앞은 모두 생김새다
        // "Her body is slender, with large breasts and a narrow waist" → "She has large breasts and a narrow waist": 체형 · 살갗 술어 뒤의 with 목록은 그녀의 것이다(2026-12-28 AC)
        if (lead && m.Groups["n"].Value.ToLowerInvariant() is not ("hair" or "eyes") && WithLead().Match(segs[first].Text) is { Success: true } wl)
            return m.Groups["lead"].Value + Owner(m.Groups["subj"].Value) + " has " + pred[(segs[first].Start + wl.Length)..] + after;
        // "Her hair is long and flows down her back" → "Her hair flows down her back": 앞의 생김새만 덜고 동작은 그 머리의 것으로
        if (lead && PartAction(segs[first].Text))
            return m.Groups["lead"].Value + m.Groups["subj"].Value + " " + m.Groups["n"].Value + " " + pred[segs[first].Start..] + after;
        // "Her hair is long and silver, falling over her shoulders" → "Her hair is falling over her shoulders": -ing 구는 is 뒤에 그대로 선다(looks · seems 뒤는 아니다)
        if (lead && Participle(segs[first].Text) && m.Groups["v"].Value.ToLowerInvariant() is "is" or "are" or "was" or "were")
            return m.Value[..(m.Groups["pred"].Index - m.Index)] + pred[segs[first].Start..] + after;
        // 남는 조각이 꾸밈말이 아니라 긴 말 · 동작이면 다시 짜지 않는다 — Found가 짚는다.
        var kept = segs.Where((_, i) => !looks[i]).Select(x => x.Text.Trim()).ToList();
        if (kept.Any(p => p.Split(' ', StringSplitOptions.RemoveEmptyEntries).Length > 3 || PartAction(p) || !StateStart().IsMatch(p))) return m.Value;
        return m.Value[..(m.Groups["pred"].Index - m.Index)] + JoinList(kept) + after;
    }

    [GeneratedRegex(@"(?<=(?:^|[.!?;]\s+))(?<subj>" + SheSubj + @")\s+(?:is|was|looks|appears|seems)\s+(?:(?:very|quite|rather|incredibly|extremely|slightly)\s+){0,2}" +
        SureBody + @"(?:(?:\s*,\s*|\s+and\s+)(?:(?:very|quite|rather)\s+)?" + SureBody + @")*\b(?<rest>[^.!?;]*)", RegexOptions.IgnoreCase)]
    private static partial Regex SheIsBody();

    [GeneratedRegex(@"^\s*,?\s*(?<w>with|and)\s+", RegexOptions.IgnoreCase)]
    private static partial Regex SheIsNext();

    [GeneratedRegex(@"^\s*,\s*", RegexOptions.IgnoreCase)]
    private static partial Regex CommaLead();

    // "She is slender with large breasts" → "She has large breasts" · "… and kneels" → "She kneels" · "…, standing" → "She is standing". 다른 꼴은 그대로(Found가 짚는다).
    private static string SheIsBodyReplacement(Match m)
    {
        string subj = m.Groups["subj"].Value, rest = m.Groups["rest"].Value;
        if (rest.Trim().Length == 0) return "";
        if (SheIsNext().Match(rest) is { Success: true } next)
        {
            var after = rest[next.Length..];
            if (next.Groups["w"].Value.Equals("with", StringComparison.OrdinalIgnoreCase)) return subj + " has " + after;
            if (ClauseStart().IsMatch(after)) return Capital(after);
            return NextWord(after) is { } v && Verbs.Contains(v) ? subj + " " + after : m.Value;
        }
        if (CommaLead().Match(rest) is { Success: true } comma && NextWord(rest[comma.Length..]) is { } ing
            && ing.EndsWith("ing", StringComparison.OrdinalIgnoreCase) && !AdjWordOnly().IsMatch(ing))
            return subj + " is " + rest[comma.Length..];
        return m.Value;
    }

    // "Her" → "She", "the woman's" → "the woman" — 술어를 has 절로 다시 짤 때의 주어.
    private static string Owner(string subj) =>
        !subj.Equals("her", StringComparison.OrdinalIgnoreCase) ? subj[..^2] : char.IsUpper(subj[0]) ? "She" : "she";

    // "She wears her hair in a messy bun."
    [GeneratedRegex(@"(?:(?<lead>\s*,\s*(?:and\s+)?|\s+and\s+)|(?<=(?:^|[.!?;]\s+))(?<subj>she)\s+)(?:wears|keeps|styles)\s+her\s+hair\s+" +
        @"(?:(?:tied|pulled|done|styled|swept|pinned|gathered|braided)\s+)?(?:(?:up|back)\s+)?(?:in(?:to)?\s+)?(?:[a-z-]+\s+){0,4}?(?:" + StyleNoun + @"|buns?|chignon|updo)\b[^,.;!?]*", RegexOptions.IgnoreCase)]
    private static partial Regex WearsHairStyle();

    // ── 지우고 나서 빈 문장 · "She is a woman." 같은 껍데기 문장을 뺀다. ──

    [GeneratedRegex(@"(?<=[.!?])(\s+)")]
    private static partial Regex SentenceBreak();

    [GeneratedRegex(@"^\s*[,;]\s*(?:(?:and|but)\s+)?|^\s+", RegexOptions.IgnoreCase)]
    private static partial Regex LeadJoin();

    [GeneratedRegex(@"^[\s,;.!?]*$")]
    private static partial Regex EmptySentence();

    [GeneratedRegex(@"^(?:she|(?:the|this)\s+(?:young\s+)?(?:woman|girl|lady))\s+(?:is|was)\s+(?:an?\s+)?(?:(?:young|adult)\s+)?(?:woman|lady|girl)\s*[.!?]*$", RegexOptions.IgnoreCase)]
    private static partial Regex IdentitySentence();

    private static string DropEmptySentences(string text)
    {
        var tokens = SentenceBreak().Split(text);
        var sb = new StringBuilder();
        for (int i = 0; i < tokens.Length; i += 2)
        {
            var s = tokens[i];
            var cut = LeadJoin().Match(s);
            if (cut.Length > 0) s = s[cut.Length..];
            // 앞 절을 덜어 낸 문장("… bed. she smiles")도 대문자로 — 첫 문장은 원문을 따른다(Tidy 끝)
            if (i > 0 || cut.Value.AsSpan().IndexOfAny(',', ';') >= 0) s = Capital(s);
            if (EmptySentence().IsMatch(s) || IdentitySentence().IsMatch(s)) continue;
            if (sb.Length > 0) sb.Append(tokens[i - 1]);
            sb.Append(s);
        }
        return sb.ToString();
    }

    private static bool AboutWoman(string text, int index) => NearestPerson(text, index) is { Success: true } p && p.Groups["f"].Success;

    /// <summary>앞에서 가장 가까운 사람 낱말이 남자 쪽이면 그 생김새는 남자의 것으로 본다("a man with short black hair").</summary>
    internal static bool AboutMan(string text, int index) => NearestPerson(text, index) is { Success: true } p && p.Groups["m"].Success;

    // ── 한국어: 확인 창에 보이는 글이라 뚜렷한 꼴("금발의 여자가", "푸른 눈을 가진 여자")만 지운다. ──

    private const string KoColour =
        "(?:검은|검정|까만|새까만|흑갈색|금색|은색|흰|하얀|새하얀|빨간|붉은|파란|푸른|새파란|하늘색|분홍|분홍색|핑크|핑크색|보라|보라색|자주색|주황|주황색|" +
        "회색|잿빛|갈색|밤색|초록|초록색|녹색|연두색|황금빛|금빛|은빛|밝은|어두운|짙은|연한|검붉은)";

    private const string KoLength = "(?:긴|짧은|길고|짧고|기다란|곱슬곱슬한|곱슬|웨이브진|웨이브|땋은|묶은|찰랑이는|윤기\\s*나는|풍성한)";

    // 꾸밈말 되풀이는 여섯까지(영어 LookSeq와 같은 까닭).
    private const string KoItem =
        "(?:(?:(?:" + KoLength + "|" + KoColour + ")\\s*){1,6}(?:머리카락|머리칼|생머리|단발머리|머리)" +
        "|(?:(?:" + KoLength + "|" + KoColour + ")\\s*){0,6}(?:금발|흑발|은발|백발|적발|청발|갈발|단발|장발)(?:\\s*머리)?" +
        "|포니테일|트윈테일|양갈래\\s*머리|양갈래|땋은\\s*머리|올림머리" +
        "|(?:" + KoColour + "\\s*){1,6}(?:색\\s*)?(?:눈동자|눈)" +
        "|(?:(?:까무잡잡한|가무잡잡한|구릿빛|그을린|햇볕에\\s*그을린|창백한|뽀얀|" + KoColour + ")\\s*){1,6}피부" +
        "|(?:고양이|여우|강아지|늑대|토끼|동물|엘프|악마|용|호랑이|사자|염소)\\s*(?:귀|꼬리|뿔|날개)|뾰족한\\s*귀" +
        "|주근깨" +
        "|(?:(?:풍만한|글래머러스한|글래머한|날씬한|가녀린|늘씬한|근육질의?|탄탄한|육감적인|볼륨감\\s*있는|아담한|굴곡진)\\s*){1,6}(?:몸매|몸|체형))";

    private const string KoPerson =
        "(?:여자|여성|여인|아내|유부녀|주부|간호사|메이드|비서|그녀|아가씨|미녀|미인|누나|언니|엄마|어머니|부인|엘프)";

    [GeneratedRegex(KoItem + "(?:\\s*(?:과|와|에|,|하고|및)\\s*" + KoItem + "){0,6}(?:\\s*(?:을|를|이|가)\\s*(?:가진|지닌|한|단|달린|있는|난)|의|인)\\s*(?=" + KoPerson + ")")]
    private static partial Regex KoLooks();

    [GeneratedRegex("(?:금발|흑발|은발|백발|적발|갈색\\s*머리|까무잡잡한|가무잡잡한|글래머러스한|글래머한|풍만한|육감적인|가녀린|주근깨투성이의?|엘프)(?:의|인)?\\s+(?=" + KoPerson + ")")]
    private static partial Regex KoAdj();

    [GeneratedRegex(KoPerson)]
    private static partial Regex KoPersonAny();

    private const string KoPartMod = "(?:" + KoLength + "|" + KoColour + "|까무잡잡한|가무잡잡한|구릿빛|그을린|창백한|뽀얀)(?:색)?";

    // 꾸밈말 사이에 끼는 상태 말("헝클어진", "땀에 젖은") — 그림의 상황이라 남긴다.
    private const string KoStateMod = "(?:[가-힣]{1,4}[어아여]진|흐트러진|[가-힣]{0,3}(?:날리|들리|부끼)는|땀에\\s*젖은|젖은|엉킨|풀린|축축한|부스스한)";

    // 앞에서 이미 꾸밈말을 뺀 부위를 잇는 꼴("그녀의 머리와 푸른 눈")도 주인으로 본다.
    private const string KoHerOwner = "(?<p>(?:그녀|여자|여성)의\\s+(?:(?:머리카락|머리칼|머리|눈동자|눈|피부)\\s*(?:과|와|,|및)\\s*)*)";

    private const string KoMods = "(?<k>(?:(?:" + KoPartMod + "|" + KoStateMod + ")\\s*)";

    // "그녀의 긴 검은 머리카락이" → "그녀의 머리카락이": 여자의 것이라고 써 있는 머리 · 눈 · 피부는 꾸밈말만 뺀다(영어 HerHairOrEyes와 같은 꼴, 2026-12-28 W).
    // 남자의 것("남자의 검은 머리"), 상태("젖은 머리"), 다른 낱말("눈가", "머리띠")은 그대로.
    [GeneratedRegex(KoHerOwner + KoMods + "{1,6})(?<n>머리카락|머리칼|머리|눈동자|눈|피부)(?=[^가-힣]|$|(?:이|가|은|는|을|를|과|와|의|도|만|에|로|으로)(?![가-힣]))")]
    private static partial Regex KoHerPart();

    // "그녀의 은발이" → "그녀의 머리가": 색이 든 머리 이름은 "머리"로, 받침이 없어지니 조사를 맞춘다.
    [GeneratedRegex(KoHerOwner + KoMods + "{0,6})(?:금발|흑발|은발|백발|적발|청발|갈발|장발)(?<h>\\s*머리(?:카락|칼)?)?(?<j>이|은|을|과|가|는|를|와|의|도|만)?(?![가-힣])")]
    private static partial Regex KoHerHairName();

    [GeneratedRegex(KoPartMod + "(?![가-힣])\\s*")]
    private static partial Regex KoPartModWord();

    private static string KoHerPartReplacement(Match m) =>
        m.Groups["p"].Value + KoPartModWord().Replace(m.Groups["k"].Value, "") + m.Groups["n"].Value;

    private static string KoHerHairNameReplacement(Match m) =>
        m.Groups["p"].Value + KoPartModWord().Replace(m.Groups["k"].Value, "")
        + (m.Groups["h"].Success ? m.Groups["h"].Value.TrimStart() + m.Groups["j"].Value : "머리" + KoParticle(m.Groups["j"].Value));

    private static string KoParticle(string j) => j switch { "이" => "가", "은" => "는", "을" => "를", "과" => "와", _ => j };

    /// <summary>한국어 문장에서 "금발의 여자", "푸른 눈을 가진 여자" 같은 꼴만 지운다(바로 뒤가 여자일 때만 — "하얀 눈이 내리는"은 그대로).</summary>
    public static string StripKo(string ko)
    {
        // 두 꼴 모두 뒤에 여자 낱말이 있어야 한다 — 없으면 훑지 않는다(꾸밈말이 길게 되풀이된 글에서 정규식이 헤매지 않게).
        if (string.IsNullOrWhiteSpace(ko) || !KoPersonAny().IsMatch(ko)) return ko;
        var text = KoAdj().Replace(KoLooks().Replace(ko, ""), "");
        // 늘어놓은 부위("긴 금발, 푸른 눈, 하얀 피부")는 앞 부위를 덜어야 다음 부위의 주인이 보이니 바뀌지 않을 때까지(넷까지) 되풀이한다.
        for (var i = 0; i < 4; i++)
        {
            var before = text;
            text = KoHerHairName().Replace(KoHerPart().Replace(text, KoHerPartReplacement), KoHerHairNameReplacement);
            if (text == before) break;
        }
        return text == ko ? ko : Spaces().Replace(text, " ").Trim();
    }
}
