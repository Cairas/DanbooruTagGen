using System.Text.RegularExpressions;
using DanbooruTagGen.Core.Generation;

namespace DanbooruTagGen.Core.Workbench.Reading;

/// <summary>옷을 덜 때도 남길 걸친 것 — 컨셉 태그(켜진 고정 · 카드 · 축)에 가면 · 헤드폰이 있으면 그것은 컨셉의 것이다(2026-12-29 AF).</summary>
[Flags]
public enum WornKeep { None = 0, Mask = 1, Headphones = 2 }

/// <summary>옷을 캐릭터 쪽에서 정할 때(컨셉의 옷이 빼기 — 사용자 결정 2026-12-28) 모델이 쓴 문장에서 여자의 옷을 덜어 낸다.
/// "wearing …", "dressed in …", "She wears …", 사람 바로 뒤의 "in a white bikini"를 지운다. 참고 그림 캐릭터의 옷이 문장에 남으면 그 옷이 그려진다.
/// 벗은 정도(unbuttoned · pulled aside · lifted …)나 거의 벗은 상태("only a shirt")가 붙은 옷은 남긴다 — 그 상태는 컨셉의 것이다.
/// 남자 쪽 옷은 건드리지 않는다.</summary>
public static partial class ClothingWords
{
    private const string Mod =
        "(?:" + LookWords.Colour + "|navy|beige|cream|khaki|maroon|" +
        "lace|lacy|silk|silky|satin|leather|latex|vinyl|pvc|cotton|denim|wool|woolen|woollen|knit|knitted|velvet|mesh|fishnet|sheer|nylon|spandex|" +
        "frilled|frilly|ruffled|pleated|tight|tight-fitting|form-fitting|skin-tight|skintight|loose|loose-fitting|short|long|mini|skimpy|revealing|" +
        "low-cut|strapless|sleeveless|short-sleeved|long-sleeved|off-shoulder|off-the-shoulder|cropped|oversized|thigh-high|knee-high|" +
        "striped|plaid|checkered|floral|polka-dot|ribbed|traditional|elegant|casual|formal|cute|sexy|simple|matching|thin|laced|" +
        "button-up|button-down|collared|high-waisted|low-rise|v-neck|turtleneck|backless|halter|one-piece|two-piece|string|micro|" +
        "school|maid|nurse|sailor|bunny|police|gym|wedding|cheerleader|nun|office|business|evening|cocktail|summer|swim|winter|" +
        "china|chinese|japanese|french|victorian|gothic|lolita|playboy|competition|tennis|track|bridal|lingerie|kimono|bikini|" +
        "lab|pencil|a-line|maxi|midi|wrap|cargo|yoga|sports|trench|bomber|puffer|baseball|crew-neck|scoop-neck|sweetheart|bodycon|tiered|layered|" +
        "see-through|transparent|chunky|fuzzy)";

    // 다른 뜻도 있는 말(pants 헐떡이다, dress 입다, coat 바르다)은 Found에서 her · a · the 뒤일 때만 옷으로 본다.
    private const string AmbigNoun = "(?:pants|dress|coat|robe|boots|suit)";

    // 뚜껑도 cap이다("the cap off the bottle") — Found에서는 her · a 뒤이거나 종류가 붙을 때만 옷으로 본다.
    private const string CapNoun = "(?:caps?)";

    // 가면 · 헤드폰도 걸친 것이다(2026-12-29 AF). "a mask of pleasure"는 표정, "masks her moans"는 감추다.
    private const string WornNoun =
        "(?:(?:gas|face|eye|surgical|mouth|half|masquerade|domino|fox|oni|hannya)\\s+)?masks?(?!\\s+(?:of|her|his|their)\\b)|headphones|headsets?|earphones|earbuds|earmuffs";

    private const string KindNoun =
        "(?:" + WornNoun + "|sundress|gown|skirts?|miniskirt|blouse|shirts?|t-shirt|tank\\s+top|crop\\s+top|tube\\s+top|bikini\\s+top|halter\\s+top|" +
        "sweater|cardigan|hoodie|jacket|blazer|vest|uniforms?|serafuku|bikini|swimsuit|swimwear|leotard|bodysuit|lingerie|bra|panties|" +
        "underwear|thong|g-string|sports\\s+bra|stockings|thigh-?highs|knee-?highs|pantyhose|tights|socks|garter\\s+belts?|garters|apron|kimono|yukata|qipao|cheongsam|" +
        "hakama|leggings|shorts|jeans|trousers|bloomers|corset|bustier|negligee|nightgown|nightie|pajamas|bathrobe|gloves|" +
        "high\\s+heels|stilettos|shoes|sneakers|sandals|loafers|hat|beret|beanie|headband|headdress|veil|necktie|bow\\s+tie|armou?r|" +
        "neckerchief|scarf|scarves|choker|camisole|chemise|babydoll|tunic|poncho|parka|raincoat|overcoat|windbreaker|overalls|jumpsuit|romper|" +
        "tracksuit|sarong|obi|wetsuit|plugsuit|mittens)";

    // 두루 말(outfit · clothes)은 Found에서 종류가 붙어야 옷 이름으로 본다.
    private const string GenericNoun = "(?:outfits?|costumes?|attire|clothes|clothing|garments?|ensemble)";

    private const string Noun = "(?:" + KindNoun + "|" + AmbigNoun + "|" + CapNoun + "|" + GenericNoun + ")\\b";

    private const string Detail =
        "(?:trim|frills|lace|ruffles|neckline|collar|bows?|ribbons?|buttons|straps|sleeves|slit|cutouts?|pattern|print|accents|details|hem|belt|" +
        "ties|laces|zipper|hood|cape|embroidery|sequins|stripes)";

    private const string ModJoin = @"(?:[\s-]+|\s*,\s*|\s+and\s+)";

    // "a black and white maid outfit with lace trim" — 되풀이 수를 묶어 둔다(LookWords와 같은 까닭).
    private const string Item =
        @"(?:(?:an?|her|a\s+pair\s+of|matching|some)\s+)?(?:" + Mod + ModJoin + "){0,6}" + Noun +
        @"(?:\s+with\s+(?:an?\s+)?(?:" + Mod + @"[\s-]+){0,4}(?:" + Noun + "|" + Detail + @"\b))?";

    private const string Link = @"(?:\s*,\s*(?:and\s+)?|\s+and\s+)";

    private const string List = Item + "(?:" + Link + Item + "){0,12}";

    private const string BodyPart =
        "(?:feet|foot|legs?|thighs?|calves|knees?|ankles?|neck|head|hair|wrists?|arms?|hands?|fingers?|ears?|waist|hips?|shoulders?|chest|breasts?|body|torso|figure|curves|face)";

    // 옷 뒤의 몸 자리("on her feet", "around her neck")는 옷과 같이 덜어 낸다 — 남기면 "A woman around her neck smiles"가 된다(2026-12-28 AA).
    // "around her waist · ankles"는 벗은 정도라 그보다 먼저 걸려 옷째 남는다.
    private const string BodySpot =
        @"\s+(?:on|around|over|across|at|in)\s+(?:both\s+of\s+)?her\s+(?:(?:left|right|bare|slender|long|small|delicate|pale)\s+)?" + BodyPart + @"\b";

    // "dressed in white", "clad in black leather": 옷 이름 없이 색 · 감만 적힌 옷 — 입는 말 바로 뒤일 때만.
    private const string ModOnly =
        @"(?<=\b(?:dressed|clad|clothed)\s+in\s+)(?:all\s+)?(?:" + Mod + @")(?:(?:\s+and\s+|[\s-]+)(?:" + Mod + @")){0,2}\b";

    private const string Undress =
        @"(?:unbutton(?:ed|s|ing)?|open|opened|opens|undone|unzip(?:ped|s)?|unfastened|unhooked|untied|loosened|" +
        @"pulled\s+(?:up|down|aside|open|off|back|apart)|pull(?:s|ing)?\s+(?:up|down|aside|off)|pushed\s+(?:up|aside|down)|" +
        @"lift(?:ed|s|ing)?|raised|hiked\s+up|rolled\s+up|rid(?:es|ing)\s+up|rode\s+up|torn|ripped|tattered|remov(?:ed|es|ing)|half-removed|half-off|" +
        @"falling\s+off|slip(?:s|ping|ped)\s+off|takes?\s+off|taking\s+off|took\s+off|strip(?:s|ping|ped)?|undress(?:es|ing|ed)?|" +
        @"disheveled|dishevelled|askew|around\s+her\s+(?:ankles|knees|thighs|waist)|down\s+to|off\s+one\s+shoulder|partially|half|barely|" +
        // "without her shoes" · "without a bra"는 입은 옷이 아니라 벗은 정도다
        @"nothing\s+but|nothing\s+else|only|just|naked|nude|topless|bottomless|except\s+for|without|aside|expos(?:ing|es|ed)|reveal(?:s|ing\s+her)|show(?:s|ing)\s+her|" +
        // 손이 옷 속으로 — 입은 옷이 아니라 하는 일이다("her hand in her panties", "his fingers slip under her skirt", "up her skirt").
        @"(?:hands?|fingers?|fist|thumbs?)\s+(?:[a-z]+\s+){0,2}(?:in|into|inside|under|beneath|down|up)\s+her|(?:under|beneath|up|into|inside)\s+her)";

    // 옷 가게 · 옷장 · 옷 칸은 곳이다("a dress shop").
    private const string NotPlace =
        @"(?![\s-]+(?:shops?|stores?|rooms?|cafes?|bars?|clubs?|sections?|aisles?|racks?|closets?|wardrobes?|drawers?|pockets?|bags?|boxes|catalogs?|boutiques?|factory|department))";

    // "pulls her skirt up" · "slides her panties down" · "steps out of": 옷을 벗기는 동작(문장 안의 벗은 정도로만 — 옷 바로 뒤의 말로는 보지 않는다.
    // "in a red dress, pulling her panties down"에서 벗기는 것은 원피스가 아니다).
    private const string HandsOn =
        @"(?:pull(?:s|ing|ed)?|push(?:es|ing|ed)?|slid(?:es?|ing)?|tug(?:s|ging|ged)?|hik(?:es?|ing|ed)|roll(?:s|ing|ed)?|yank(?:s|ing|ed)?|peel(?:s|ing|ed)?|" +
        @"lift(?:s|ing|ed)?|drag(?:s|ging|ged)?|hitch(?:es|ing|ed)?)\s+(?:her|the)\s+(?:" + Mod + @"[\s-]+){0,3}(?:" + KindNoun + "|" + AmbigNoun + "|" + GenericNoun + @")\s+" +
        @"(?:up|down|aside|off|open|apart|back|away)|step(?:s|ping|ped)?\s+out\s+of";

    [GeneratedRegex(@"\b(?:" + Undress + "|" + HandsOn + @")\b", RegexOptions.IgnoreCase)]
    private static partial Regex UndressWord();

    // 손에 든 옷("holds her panties", "a pair of panties") · 남자의 옷("the man's shirt")은 그녀가 입은 옷이 아니다.
    private const string HoldVerb =
        @"(?:hold(?:s|ing)?|held|clutch(?:es|ing|ed)?|grip(?:s|ping|ped)?|grab(?:s|bing|bed)?|sniff(?:s|ing|ed)?|bit(?:es?|ing|ten)|toss(?:es|ing|ed)?|" +
        @"throw(?:s|ing|n)?|threw|drop(?:s|ping|ped)?|twirl(?:s|ing|ed)?|wav(?:es|ing|ed)|lick(?:s|ing|ed)?|carr(?:y|ies|ying|ied)|offer(?:s|ing|ed)?|stuff(?:s|ing|ed)?)";

    [GeneratedRegex(@"(?:\b" + HoldVerb + @"\s+(?:(?:her|his|the|a|an|one|some|a\s+pair\s+of|pairs?\s+of)\s+)?|\b(?:man|men|guy|male)['’]s\s+)(?:" + Mod + @"[\s-]+){0,3}$",
        RegexOptions.IgnoreCase)]
    private static partial Regex HeldBefore();

    // 벗어 둔 옷("Her bra lies on the floor", "Her panties hang from one ankle").
    [GeneratedRegex(@"^\s+(?:(?:lies|lie|lying|lay|laid|rests?|resting)\s+(?:on|in|beside|next\s+to|by|under)\b|(?:hangs?|hanging|hung|dangl(?:es|ing|ed))\s+(?:from|off)\b|" +
        @"(?:is|are|was|were)\s+(?:discarded|tossed|thrown|scattered|crumpled|left)\b)", RegexOptions.IgnoreCase)]
    private static partial Regex LeftAfter();

    // 옷 바로 뒤에 벗은 정도가 오면("a skirt pulled up to her waist") 그 옷은 남긴다. without은 그 옷이 아니라 다른 것이 없다는 말이다
    // ("in a red dress without her shoes" — 원피스는 입은 옷). "and nothing else"는 그 옷 하나만 걸친 상태다("in a hoodie and nothing else").
    [GeneratedRegex(@"^\s*(?:,\s*)?(?:(?:and\s+)?nothing\s+else\b|(?:(?:that|which)\s+(?:is|are)\s+|(?:is|are|was|were)\s+)?(?!without\b)" + Undress + @"\b)", RegexOptions.IgnoreCase)]
    private static partial Regex UndressAfter();

    /// <summary>"She is wearing …", "The woman, who is wearing …", "… and is wearing …", "She is in a maid outfit": 절째 덜어 낸다.
    /// be 뒤의 in은 입은 옷 절이다 — in 덜기(<see cref="InClothes"/>)로 두면 "She is, kneeling"처럼 is만 남았다(2026-12-28 T).</summary>
    [GeneratedRegex(@"(?:(?<who>,\s*who\s+(?:is|was)\s+)|(?<and>\s+and\s+(?<be>is\s+|was\s+)?)|" +
        @"(?<=(?:^|[.!?;]\s+))(?:(?:additionally|also|furthermore|moreover|in\s+addition|finally|lastly),\s+)?" +
        @"(?<subj>she|(?:the|this|an?)\s+(?:[a-z-]+\s+){0,2}?(?:woman|girl|lady))\s+(?<be>(?:is|was)\s+)?(?:(?:also|still|now)\s+)?)" +
        @"(?<verb>wearing|wears|wore|sports|sported|sporting|dons|donned|donning|has\s+on|had\s+on|dressed\s+in|clad\s+in|clothed\s+in|(?<=\b(?:is|was)\s+)in)\s+" +
        @"(?<list>" + List + "|" + ModOnly + ")", RegexOptions.IgnoreCase)]
    private static partial Regex WearsClause();

    /// <summary>"A woman wearing …", ", clad in …,": 꾸미는 말째 덜어 낸다.</summary>
    [GeneratedRegex(@"(?<lead>,\s*)?\b(?<verb>wearing|sporting|donning|dressed\s+in|clad\s+in|clothed\s+in)\s+(?<list>" + List + "|" + ModOnly + ")" +
        "(?:" + BodySpot + @")?(?<trail>\s*,)?", RegexOptions.IgnoreCase)]
    private static partial Regex Wearing();

    /// <summary>"A woman in a white bikini", "She lies on the bed in a white bikini": in 뒤가 옷 이름일 때만("in bed"는 그대로).
    /// 몸 바로 뒤의 in("her hand in her panties")은 하는 일이고, 옷 가게 · 옷장("in a dress shop")은 곳이다.</summary>
    // clad · dressed 뒤의 in은 입는 말의 것이다 — 그 in만 덜면 "She is clad that hugs her curves"가 된다(2026-12-28 AA).
    [GeneratedRegex(@"(?<lead>,\s*)?(?<!\b(?:hands?|fingers?|fist|thumbs?|tongue|face|head|cock|penis|dick|arms?|feet|foot|toes?|legs?)\s+)(?<!\b(?:clad|dressed|clothed)\s+)\bin\s+(?<list>" + List + ")" +
        NotPlace + "(?:" + BodySpot + @")?(?<trail>\s*,)?", RegexOptions.IgnoreCase)]
    private static partial Regex InClothes();

    [GeneratedRegex(@"\b(?:is|was|are|were|who)\s+$", RegexOptions.IgnoreCase)]
    private static partial Regex BeBefore();

    [GeneratedRegex(@"^\s*(?:[.!?;]|$)")]
    private static partial Regex ClauseEnd();

    [GeneratedRegex(@"^\s+and\s+", RegexOptions.IgnoreCase)]
    private static partial Regex AndNext();

    // 곳 · 자리 말("on the stage", "in the kitchen") — "She is in a leotard on the stage"는 옷만 빼도 문장이 된다. with는 넣지 않는다("She is with her legs spread").
    [GeneratedRegex(@"^\s+(?:on|at|in|inside|outside|by|near|under|beneath|beside|behind|against|atop|over|across|among|between|next\s+to|in\s+front\s+of)\b", RegexOptions.IgnoreCase)]
    private static partial Regex PlaceNext();

    [GeneratedRegex(@"^\s*,\s*(?:and\s+)?", RegexOptions.IgnoreCase)]
    private static partial Regex CommaNext();

    // "She wears a bikini as she leans against a car" → "She leans against a car": she 뒤는 늘 동사다.
    [GeneratedRegex(@"^\s*,?\s*(?:as|while|and)\s+she\s+(?=[a-z])", RegexOptions.IgnoreCase)]
    private static partial Regex AsSheNext();

    [GeneratedRegex(@"^" + BodySpot, RegexOptions.IgnoreCase)]
    private static partial Regex BodySpotNext();

    // 옷을 꾸미는 that · which 절("a black dress that clings to her body")은 옷의 일부다 — 쉼표나 문장 끝까지.
    [GeneratedRegex(@"^\s+(?:that|which)\s+[^,.;!?]*", RegexOptions.IgnoreCase)]
    private static partial Regex RelativeNext();

    /// <summary>옷이 주어인 문장("Her outfit consists of …", "A black choker adorns her neck.", "The red dress she wears is short.") ·
    /// 몸이 옷에 싸인 문장("Her legs are clad in black stockings.", "On her feet are black high heels.") — 통째로 옷 이야기다(2026-12-28 AA).
    /// 맨 앞 pants("Her pants grow louder") · the cap("The cap of the bottle")은 옷이 아닐 때가 많아 꾸밈말이 붙어야 본다.</summary>
    [GeneratedRegex(@"(?<=(?:^|[.!?;]\s+))(?:(?!(?:her|the|this|that)\s+pants\b|(?:the|this|that)\s+caps?\b)(?=(?:her|the|this|that|an?|matching)\s|(?:" + Mod + @")[\s-]|" + KindNoun + @"\b)(?:(?:the|this|that)\s+)?" +
        @"|(?:her|both\s+of\s+her)\s+(?:(?:long|slender|bare|shapely|small|delicate)\s+)?" + BodyPart +
        @"\s+(?:is|are)\s+(?:clad|covered|dressed|wrapped|encased|sheathed|adorned|decorated)\s+(?:in|with|by)\s+" +
        @"|(?:on|around)\s+her\s+" + BodyPart + @"\s+(?:is|are|sits?|rests?)\s+)" +
        @"(?<list>" + List + ")" + NotPlace + @"(?<pred>(?:\s+(?!(?:and|or|with)\b)[^.!?;]*)?)(?<stop>[.!?;]|$)", RegexOptions.IgnoreCase)]
    private static partial Regex GarmentSentence();

    // 옷이 보이는 · 벗겨진 상태("Her panties are visible", "Her shoes are off")는 컨셉의 것이다.
    [GeneratedRegex(@"\b(?:visible|peek(?:s|ing)?\s+out|on\s+display|(?:is|are)\s+off)\b", RegexOptions.IgnoreCase)]
    private static partial Regex ShowWord();

    // 덜기는 모두 옷 이름이나 "dressed · clad · clothed in"이 있어야 걸린다 — 둘 다 없는 글은 바로 돌려준다(옷 없는 줄이 대부분이다).
    [GeneratedRegex(@"\b" + Noun + @"|\b(?:dressed|clad|clothed)\s+in\b", RegexOptions.IgnoreCase)]
    private static partial Regex AnyClothingHint();

    [GeneratedRegex(@"(?:\b(?:" + Mod + @"[\s-]+){1,3}(?:" + KindNoun + "|" + AmbigNoun + "|" + CapNoun + "|" + GenericNoun + @")\b" +
        @"|\b" + KindNoun + @"\b|(?<=\b(?:her|a|an|the)\s+)" + AmbigNoun + @"\b|(?<=\b(?:her|a)\s+)" + CapNoun + @"\b)" + NotPlace, RegexOptions.IgnoreCase)]
    private static partial Regex AnyClothing();

    private static readonly char[] Stops = ['.', '!', '?', ';'];

    /// <summary>영어 문장에서 여자의 옷을 지운다. 고칠 것이 없으면 그대로 돌려준다.</summary>
    /// <param name="keep">컨셉의 것이라 남길 걸친 것(<see cref="KeepOf"/>) — 그것이 든 옷 목록은 목록째 남긴다.</param>
    public static string Strip(string en, WornKeep keep = WornKeep.None)
    {
        if (string.IsNullOrWhiteSpace(en) || !AnyClothingHint().IsMatch(en)) return en;
        var text = en;
        // 옷 문장을 빼고 남긴 절이 다시 옷 문장일 수 있다("Her shirt is white, her skirt is black, and she smiles.").
        for (int round = 0; round < 3; round++)
        {
            var next = GarmentSentence().Replace(text, m => GarmentReplacement(m, text, keep));
            if (next == text) break;
            text = next;
        }
        var clauses = WearsClause().Matches(text);
        // 뒤에서부터 — 앞 절의 자리가 바뀌지 않는다.
        for (int i = clauses.Count - 1; i >= 0; i--) text = StripClause(text, clauses[i], keep);
        text = Wearing().Replace(text, m => WearingReplacement(m, text, keep));
        // be 바로 뒤의 in은 입은 옷 절이 덜지 못한 것(술어라 빼면 "The woman is while …") — 그대로 두고 옷 문제로 짚는다
        text = InClothes().Replace(text, m => Kept(text, m.Groups["list"], keep) || AfterBe(text, m.Index) ? m.Value : Gap(m));
        return text == en ? en : LookWords.Tidy(text, en);
    }

    /// <summary>지우고도 남은 여자의 옷 이름들(나온 차례) — 확인 창 · 자동 다듬기가 "옷" 문제로 짚는다. 벗은 정도가 적힌 문장과 남자의 옷은 치지 않는다.</summary>
    /// <param name="keep">컨셉의 것이라 치지 않을 걸친 것(<see cref="KeepOf"/>).</param>
    public static IReadOnlyList<string> Found(string en, WornKeep keep = WornKeep.None)
    {
        if (string.IsNullOrWhiteSpace(en)) return [];
        var found = new List<string>();
        // 문장마다 한 번만 잰다 — 옷 이름마다 문장을 다시 훑으면 긴 글에서 느리다(수백 줄을 한 번에 거른다).
        int sentence = -1;
        bool undress = false;
        foreach (Match m in AnyClothing().Matches(en))
        {
            int start = m.Index == 0 ? 0 : en.LastIndexOfAny(Stops, m.Index - 1) + 1;
            if (start != sentence)
            {
                int end = en.IndexOfAny(Stops, m.Index);
                var span = en.AsSpan(start, (end < 0 ? en.Length : end) - start);
                (sentence, undress) = (start, UndressWord().IsMatch(span) || ShowWord().IsMatch(span));   // 덜기가 남기는 상태와 같은 판단
            }
            if (undress || Worn(m.ValueSpan, keep) || LookWords.AboutMan(en, m.Index) || Handled(en, m)) continue;
            found.Add(m.Value);
        }
        return found;
    }

    /// <summary>입은 옷이 아니라 들거나 벗어 둔 옷인가 — 짚으면 고치기가 그 낱말을 빼 컨셉의 동작이 사라진다(2026-12-28 T).</summary>
    private static bool Handled(string en, Match m) =>
        HeldBefore().IsMatch(en.AsSpan(Math.Max(0, m.Index - 60), Math.Min(m.Index, 60))) || LeftAfter().IsMatch(en.AsSpan(m.Index + m.Length));

    /// <summary>컨셉 태그에서 남길 걸친 것: 태그 이름에 mask가 있으면 가면, headphone · headset · earphone · earbud · earmuff가 있으면 헤드폰.
    /// no_mask처럼 없다는 태그는 치지 않는다.</summary>
    public static WornKeep KeepOf(IEnumerable<string> conceptTags)
    {
        var keep = WornKeep.None;
        foreach (var tag in conceptTags)
        {
            var key = TagKey.KeyOf(tag);
            if (key.StartsWith("no_", StringComparison.Ordinal)) continue;
            if (key.Contains("mask", StringComparison.Ordinal)) keep |= WornKeep.Mask;
            if (HeadphoneKeys.Any(h => key.Contains(h, StringComparison.Ordinal))) keep |= WornKeep.Headphones;
        }
        return keep;
    }

    private static readonly string[] HeadphoneKeys = ["headphone", "headset", "earphone", "earbud", "earmuff"];

    /// <summary>남길 걸친 것이 든 글인가 — 옷 목록 · 찾은 옷 이름에.</summary>
    private static bool Worn(ReadOnlySpan<char> text, WornKeep keep) =>
        keep.HasFlag(WornKeep.Mask) && text.Contains("mask", StringComparison.OrdinalIgnoreCase)
        || keep.HasFlag(WornKeep.Headphones) && (text.Contains("headphone", StringComparison.OrdinalIgnoreCase) || text.Contains("headset", StringComparison.OrdinalIgnoreCase)
            || text.Contains("earphone", StringComparison.OrdinalIgnoreCase) || text.Contains("earbud", StringComparison.OrdinalIgnoreCase) || text.Contains("earmuff", StringComparison.OrdinalIgnoreCase));

    // 벗은 정도가 앞에 붙은 옷("an unbuttoned shirt", "only a shirt")은 목록에 들지 않아 처음부터 남는다 — 뒤에 붙은 것만 본다.
    private static bool Kept(string text, Group list, WornKeep keep) =>
        Worn(list.ValueSpan, keep) || UndressAfter().IsMatch(text.AsSpan(list.Index + list.Length)) || LookWords.AboutMan(text, list.Index);

    private static string GarmentReplacement(Match m, string text, WornKeep keep)
    {
        var list = m.Groups["list"];
        if (UndressWord().IsMatch(m.Value) || ShowWord().IsMatch(m.Value) || LeftAfter().IsMatch(text.AsSpan(list.Index + list.Length)) || Kept(text, list, keep)) return m.Value;
        return LookWords.KeptClause(m.Groups["pred"].Value, m.Groups["stop"].Value);   // "Her red dress flows around her as she spins." → "She spins."
    }

    private static string StripClause(string text, Match m, WornKeep keep)
    {
        var list = m.Groups["list"];
        if (Kept(text, list, keep)) return text;
        bool who = m.Groups["who"].Success, and = m.Groups["and"].Success;
        var rest = text[(list.Index + list.Length)..];
        if (BodySpotNext().Match(rest) is { Success: true } spot) rest = rest[spot.Length..];             // "She wears black heels on her feet."
        if (RelativeNext().Match(rest) is { Success: true } rel)
        {
            if (UndressWord().IsMatch(rel.Value)) return text;                                          // "a red bikini that barely covers her breasts"
            rest = rest[rel.Length..];                                                                  // "a black dress that clings to her body"
        }
        int verbAt = m.Groups["be"].Success ? m.Groups["be"].Index : m.Groups["verb"].Index;
        if (ClauseEnd().IsMatch(rest)) return text[..m.Index] + rest;
        var verb = m.Groups["verb"];
        if (verb.Value.Equals("in", StringComparison.OrdinalIgnoreCase) && PlaceNext().IsMatch(rest)) return text[..verb.Index].TrimEnd() + rest;   // "She is on the stage."

        var andNext = AndNext().Match(rest);
        if (andNext.Success && LookWords.VerbStart(rest[andNext.Length..]))
        {
            // and 절의 is도 be로 잡는다 — verbAt 앞은 "She kneels on the bed and "다.
            var next = rest[andNext.Length..];
            bool ing = m.Groups["be"].Success && LookWords.NextWord(next) is { } nw && nw.EndsWith("ing", StringComparison.OrdinalIgnoreCase);
            return text[..verbAt] + (ing ? m.Groups["be"].Value : "") + next;                    // "She kneels on the bed." · "She is lying on a bed."
        }

        // who 절 안의 as she는 두 절이 엉킨다("who dances, sits") — 그대로 두고 옷 문제로 짚는다.
        if (!who && AsSheNext().Match(rest) is { Success: true } asShe)
            return text[..verbAt] + rest[asShe.Length..];                                          // "She leans against a car." · "… on the bed and smiles."

        var comma = CommaNext().Match(rest);
        if (!comma.Success) return text;
        var after = rest[comma.Length..];
        if (LookWords.ClauseStarts(after))
            return m.Groups["subj"].Success ? text[..m.Index] + LookWords.Capital(after) : text[..m.Index] + rest;
        if (who) return text[..m.Index] + " " + after;                                            // "The woman sits …"
        if (and) return text[..m.Index] + rest;                                                    // "She kneels, smiling …"
        if (LookWords.NextWord(after) is { } w && w.EndsWith("ing", StringComparison.OrdinalIgnoreCase))
            return text[..verbAt] + (m.Groups["be"].Success ? m.Groups["be"].Value : "is ") + after;  // "She is kneeling …"
        return text;
    }

    private static string WearingReplacement(Match m, string text, WornKeep keep) =>
        AfterBe(text, m.Groups["verb"].Index) || Kept(text, m.Groups["list"], keep) ? m.Value : Gap(m);

    private static bool AfterBe(string text, int at) => BeBefore().IsMatch(text[Math.Max(0, at - 40)..at]);

    // 꾸미는 말을 뺀 자리: 앞뒤 쉼표 둘이면 둘 다, 뒤 쉼표만이면 그 쉼표는 남긴다("A woman wearing a skirt, smiling" → "A woman, smiling").
    private static string Gap(Match m) => m.Groups["trail"].Success && !m.Groups["lead"].Success ? "," : "";
}
