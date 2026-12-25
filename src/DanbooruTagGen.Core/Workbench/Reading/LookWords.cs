using System.Text.RegularExpressions;

namespace DanbooruTagGen.Core.Workbench.Reading;

/// <summary>모델이 쓴 문장에서 여자의 생김새(머리 · 눈 · 피부색 · 체형 · 동물 귀 같은 몸 특징)를 덜어 낸다. 캐릭터 쪽에서 정하므로
/// 문장에 남으면 한 줄에서 부딪힌다(사용자 결정 2026-12-22). 흔한 꼴만 지우고, 애매한 것은 남겨 <see cref="Has"/>로 표시한다.
/// 남자 쪽 생김새는 건드리지 않는다(상대가 어떤 사람인지가 컨셉일 수 있다). 젖은 머리 · 감은 눈 같은 상태는 생김새가 아니다.</summary>
public static partial class LookWords
{
    private const string Colour =
        "(?:jet-black|blonde?|black|brown|red|silver|white|gr[ae]y|pink|blue|green|purple|violet|orange|golden|gold|dark|light|pale|platinum|" +
        "auburn|ginger|chestnut|brunette|crimson|emerald|amber|aqua|teal|honey|ash|navy|scarlet|azure)";

    private const string Shape =
        "(?:shoulder-length|waist-length|medium-length|chin-length|long|short|curly|straight|wavy|braided|flowing|silky|fluffy|bobbed|cropped|" +
        "voluminous|lustrous|sleek)";

    private const string Look = "(?:" + Colour + "|" + Shape + ")";
    // 되풀이 수를 묶어 둔다 — 실제 꾸밈말은 몇 개뿐이고, 묶지 않으면 꾸밈말이 길게 되풀이된 글에서 정규식이 제곱으로 헤맨다.
    private const string LookSeq = Look + @"(?:(?:\s*,\s*|\s+and\s+|[\s-]+)" + Look + "){0,8}";

    // 머리끈 · 머리핀 같은 소품의 색은 생김새가 아니다.
    private const string HairNoun = @"hair(?![ -](?:ribbon|clip|band|tie|ornament|pin|bow|flower|accessor|scrunchie|piece|net|dryer|brush|stick|spray))\b";

    private const string StyleNoun = @"(?:ponytails?|twin ?tails|twintails|pigtails|braids?|plaits?|updo|bob\s+cut|hime\s+cut|bangs)";
    private const string StyleMod = @"(?:(?:high|low|side|loose|neat|long|short|single|twin|french|thick)\s+)*";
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
        "(?:curvy|curvaceous|slender|slim|petite|voluptuous|muscular|athletic|toned|plump|chubby|thick|busty|hourglass|lean|lithe|willowy|small|tiny|shapely|buxom)";

    private const string BodyNoun = @"(?:figure|build|body|frame|physique)\b";

    private const string Item =
        @"(?:her\s+)?(?:" +
        @"(?:an?\s+)?" + LookSeq + @"[\s-]+" + HairNoun + HairTail +
        @"|hair" + HairTie +   // 꾸밈말 없는 머리는 묶은 모양이 따라올 때만 지운다
        @"|(?:an?\s+|two\s+)?" + StyleMod + StyleNoun + @"\b" +
        @"|" + LookSeq + @"[\s-]+eyes\b" +
        @"|" + SkinAdj + @"(?:[\s,-]+" + SkinAdj + @")*[\s-]+skin\b" +
        @"|tan\s?lines\b|an?\s+(?:deep\s+|dark\s+|light\s+)?tan\b" +
        @"|(?:a\s+pair\s+of\s+)?(?:(?:" + Colour + @"|small|large|big|long)\s+)*" + EarKind + @"[\s-]+ears\b" +
        @"|(?:an?\s+|two\s+|nine\s+|multiple\s+)?(?:(?:" + Colour + @"|small|large|big|long|thin|swishing|curled)\s+)*" + TailKind + @"[\s-]+tails?\b" +
        @"|(?:(?:a\s+pair\s+of|two|small|large|big|curved|curling|demon|devil|dragon|oni|goat|ram|sheep|" + Colour + @")\s+)*horns\b" +
        @"|(?:(?:a\s+pair\s+of|small|large|big|demon|demonic|devil|angel|angelic|bat|dragon|fairy|feathered|feathery|butterfly|" + Colour + @")\s+)*wings\b" +
        @"|(?:a\s+few\s+|light\s+|faint\s+)?freckles\b" +
        @"|(?:an?\s+)?" + BodyAdj + @"(?:(?:\s*,\s*|\s+and\s+|\s+)" + BodyAdj + @")*\s+" + BodyNoun +
        ")";

    private const string Link = @"(?:\s*,\s*(?:and\s+)?|\s+and\s+)";

    [GeneratedRegex(@"(?<lead>,\s*)?\b(?<w>with)\s+(?<items>" + Item + "(?:" + Link + Item + @")*)(?:(?<and>\s+and\b)|(?<trail>\s*,))?", RegexOptions.IgnoreCase)]
    private static partial Regex WithLooks();

    [GeneratedRegex(@"\bher\s+" + LookSeq + @"[\s-]+(?<n>" + HairNoun + @"|eyes\b)", RegexOptions.IgnoreCase)]
    private static partial Regex HerHairOrEyes();

    [GeneratedRegex(@"\bher\s+" + StyleMod + StyleNoun + @"\b", RegexOptions.IgnoreCase)]
    private static partial Regex HerStyle();

    [GeneratedRegex(@"\bher\s+" + SkinAdj + @"(?:[\s,-]+" + SkinAdj + @")*[\s-]+skin\b", RegexOptions.IgnoreCase)]
    private static partial Regex HerSkin();

    [GeneratedRegex(@"\bher\s+" + BodyAdj + @"(?:(?:\s*,\s*|\s+and\s+|\s+)" + BodyAdj + @")*\s+(?<n>" + BodyNoun + ")", RegexOptions.IgnoreCase)]
    private static partial Regex HerBody();

    [GeneratedRegex(@"(?<lead>,\s*)(?:with\s+)?her\s+hair" + HairTie + @"(?<trail>\s*,)?", RegexOptions.IgnoreCase)]
    private static partial Regex HairClause();

    [GeneratedRegex(@"\b(?<art>an?|the)\s+(?:blonde|brunette|redhead)\b(?=\s*[,.;]|\s*$|\s+(?:in|on|at|with|and|wearing|who|is|was|sits|stands|lies|kneels|leans|smiles|looks|holds)\b)", RegexOptions.IgnoreCase)]
    private static partial Regex LookNoun();

    private const string FemaleNoun =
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

    [GeneratedRegex(@"\b(?:(?<f>woman|women|lady|ladies|she|her|hers|herself)|(?<m>man|men|male|males|he|him|his|himself|guy|guys))\b(?!['’]s\b)", RegexOptions.IgnoreCase)]
    private static partial Regex Person();

    [GeneratedRegex(
        @"\b" + LookSeq + @"[\s-]+(?:" + HairNoun + @"|haired\b|eyes\b|eyed\b)" +
        @"|\b(?:ponytails?|twin ?tails|twintails|pigtails|hairstyle|bangs|braids?|plaits?|hair\s+buns?|updo)\b" +
        @"|\b" + SkinAdj + @"[\s-]+skin(?:ned)?\b|\btan\s?lines\b" +
        @"|\b" + EarKind + @"[\s-]+ear(?:s|ed)\b|\b" + TailKind + @"[\s-]+tails?\b" +
        @"|\bhorn(?:s|ed)\b|\bwing(?:s|ed)\b|\bfreckle[sd]?\b" +
        @"|\b(?:blonde?|brunette|redhead(?:ed)?|red-headed)\b|\b(?:elf|elven|elfin|half-elf)\b" +
        @"|\b(?:busty|buxom|curvy|curvaceous|voluptuous|petite)\b|\b" + BodyAdj + @"\s+" + BodyNoun,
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

    [GeneratedRegex(@"^[\s,;]+|[\s,;]+$")]
    private static partial Regex EdgeCommas();

    [GeneratedRegex(@"\s{2,}")]
    private static partial Regex Spaces();

    /// <summary>영어 문장에서 여자의 생김새를 지운다. 고칠 것이 없으면 그대로 돌려준다.</summary>
    public static string Strip(string en)
    {
        if (string.IsNullOrWhiteSpace(en)) return en;
        var text = WithLooks().Replace(en, m => WithReplacement(m, m.Result("$`")));
        text = HerHairOrEyes().Replace(text, m => m.Value[..3] + " " + (m.Groups["n"].Value.StartsWith("eye", StringComparison.OrdinalIgnoreCase) ? "eyes" : "hair"));
        text = HerStyle().Replace(text, m => m.Value[..3] + " hair");
        text = HerSkin().Replace(text, m => m.Value[..3] + " skin");
        text = HerBody().Replace(text, m => m.Value[..3] + " " + m.Groups["n"].Value);
        text = HairClause().Replace(text, m => m.Groups["trail"].Success ? " " : "");
        text = LookNoun().Replace(text, m => Article(m.Groups["art"].Value, "woman") + " woman");
        text = AdjNearWoman().Replace(text, m => DropAdjs(m, text));
        text = AdjFarWoman().Replace(text, m => DropAdjs(m, text));
        if (text == en) return en;

        text = SpaceBeforeMark().Replace(text, "$1");
        text = RepeatedComma().Replace(text, "$1");
        text = CommaAfterStop().Replace(text, "$1 ");
        text = EdgeCommas().Replace(text, "");
        text = Spaces().Replace(text, " ").Trim();
        if (text.Length > 0 && char.IsUpper(en.TrimStart()[0]) && char.IsLower(text[0])) text = char.ToUpperInvariant(text[0]) + text[1..];
        return text;
    }

    /// <summary>지우고도 남은 여자의 생김새가 있는가 — 사람이 볼 문장으로 표시한다. 남자 쪽에 붙은 것은 치지 않는다.</summary>
    public static bool Has(string en) => Found(en).Count > 0;

    /// <summary>지우고도 남은 여자의 생김새 낱말들(나온 차례, <see cref="Has"/>와 같은 판단) — 자동 다듬기가 모델에게 짚어 준다.</summary>
    public static IReadOnlyList<string> Found(string en) =>
        string.IsNullOrWhiteSpace(en) ? []
        : AnyLook().Matches(en).Where(m => !ItsRightBefore().IsMatch(Tail(en, m.Index)) && !CreaturesWith(Tail(en, m.Index))
                && (!AboutMan(en, m.Index) || FemaleRightAfter().IsMatch(en[(m.Index + m.Length)..])))
            .Select(m => m.Value).ToList();

    private static string WithReplacement(Match m, string before)
    {
        if (AboutMan(before, m.Groups["w"].Index)) return m.Value;
        string lead = m.Groups["lead"].Value, with = m.Groups["w"].Value;
        if (lead.Length == 0 && CreatureRightBefore().IsMatch(Tail(before, before.Length)) && !RoleCreatureRightBefore().IsMatch(Tail(before, before.Length))) return m.Value;
        if (m.Groups["and"].Success) return lead + with;
        string items = m.Groups["items"].Value.TrimEnd();
        var next = NextWord(m.Result("$'"));
        bool hair = items.EndsWith("hair", StringComparison.OrdinalIgnoreCase), eyes = items.EndsWith("eyes", StringComparison.OrdinalIgnoreCase);
        if (next is not null && (hair && HairMotion.Contains(next) || eyes && EyeMotion.Contains(next)))
            return lead + with + (hair ? " her hair" : " her eyes") + m.Groups["trail"].Value;
        if (next is not null && (HairMotion.Contains(next) || EyeMotion.Contains(next)) && !m.Groups["trail"].Success) return m.Value;
        if (m.Groups["trail"].Success) return lead.Length > 0 ? " " : ",";
        return "";
    }

    private static string DropAdjs(Match m, string text)
    {
        if (!m.Groups["art"].Success) return "";
        var next = NextWord(text[(m.Index + m.Length)..]) ?? "";
        return Article(m.Groups["art"].Value.Trim(), next) + " ";
    }

    // a/an을 뒤 낱말에 맞춘다. the는 그대로, 대문자도 그대로.
    private static string Article(string art, string next)
    {
        if (art.Equals("the", StringComparison.OrdinalIgnoreCase)) return art;
        bool vowel = next.Length > 0 && "aeiouAEIOU".Contains(next[0]);
        string word = vowel ? "an" : "a";
        return art.Length > 0 && char.IsUpper(art[0]) ? char.ToUpperInvariant(word[0]) + word[1..] : word;
    }

    private static string? NextWord(string rest)
    {
        var t = rest.TrimStart();
        int end = 0;
        while (end < t.Length && (char.IsLetter(t[end]) || t[end] == '-')) end++;
        return end == 0 ? null : t[..end];
    }

    /// <summary>앞에서 가장 가까운 사람 낱말이 남자 쪽이면 그 생김새는 남자의 것으로 본다("a man with short black hair").</summary>
    private static bool AboutMan(string text, int index)
    {
        Match? last = null;
        foreach (Match p in Person().Matches(text[..Math.Min(index, text.Length)])) last = p;
        return last is not null && last.Groups["m"].Success;
    }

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

    /// <summary>한국어 문장에서 "금발의 여자", "푸른 눈을 가진 여자" 같은 꼴만 지운다(바로 뒤가 여자일 때만 — "하얀 눈이 내리는"은 그대로).</summary>
    public static string StripKo(string ko)
    {
        // 두 꼴 모두 뒤에 여자 낱말이 있어야 한다 — 없으면 훑지 않는다(꾸밈말이 길게 되풀이된 글에서 정규식이 헤매지 않게).
        if (string.IsNullOrWhiteSpace(ko) || !KoPersonAny().IsMatch(ko)) return ko;
        var text = KoAdj().Replace(KoLooks().Replace(ko, ""), "");
        return text == ko ? ko : Spaces().Replace(text, " ").Trim();
    }
}
