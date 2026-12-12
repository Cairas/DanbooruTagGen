using System.Text.RegularExpressions;

namespace DanbooruTagGen.Core.Characters;

/// <summary>모델이 쓴 문장을 앱이 확인한다: 고른 특징이 다 있나, 주지 않은 머리색 · 눈색 · 인종 · 표식이 들어갔나.
/// 낱말로 보는 것이라 조금 너그럽다 — 같은 뜻의 흔한 말은 받아 준다.</summary>
public static partial class PersonCheck
{
    public const int MaxWords = 90;

    /// <summary>이것만 어긴 문장은 다시 써 보되, 그래도 안 되면 쓴다(특징은 다 맞다).</summary>
    public const string NoComparison = "do not compare with \"like ...\" or \"as if\"";

    /// <summary>문제들(영어 — 다시 쓸 때 그대로 모델에게 준다). 없으면 빈 목록.</summary>
    public static IReadOnlyList<string> Problems(PersonSpec spec, string sentence)
    {
        var problems = new List<string>();
        if (!sentence.StartsWith(spec.Head, StringComparison.OrdinalIgnoreCase)) problems.Add($"it must begin with \"{spec.Head}\"");
        if (sentence.Contains(". ", StringComparison.Ordinal)) problems.Add("it must be one phrase, not several sentences");
        if (sentence.Split(' ', StringSplitOptions.RemoveEmptyEntries).Length > MaxWords) problems.Add("it is too long");
        if (Comparison().IsMatch(sentence)) problems.Add(NoComparison);
        foreach (var t in spec.Traits)
            if (!Has(sentence, t)) problems.Add($"\"{t.En}\" is missing");

        var given = spec.Head + " , " + string.Join(" , ", spec.Traits.Select(t => t.En));
        var givenColors = ColorsOf(given);
        foreach (var part in new[] { Part.Hair, Part.Eyes })
            foreach (var color in ColorsOf(sentence).Where(c => c.Part == part).Select(c => c.Word).Distinct())
                if (!givenColors.Any(g => g.Part != Part.None && (g.Part == part) && SameColor(g.Word, color)))
                    problems.Add($"\"{color}\" {(part == Part.Hair ? "hair" : "eyes")} was not given");
        var givenWords = Tokens(given).ToHashSet(StringComparer.Ordinal);
        var words = Tokens(sentence);
        foreach (var word in words.Distinct())
            if ((Ethnic.Contains(word) || Marks.Contains(word)) && !givenWords.Any(g => Same(g, word) || Curly.Contains(g) && Curly.Contains(word))) problems.Add($"\"{word}\" was not given");
        return problems;
    }

    /// <summary>"like polished amber" — 비유에 든 물건이 그림에 나온다.</summary>
    [GeneratedRegex(@"(?<!-)\blike (?:a|an|the|[a-z-]+)\b|\bas if\b", RegexOptions.IgnoreCase)] private static partial Regex Comparison();

    private static bool Has(string sentence, PersonTrait trait)
    {
        if (trait.Kind is TraitKind.HairColor or TraitKind.EyeColor)
        {
            var part = trait.Kind == TraitKind.HairColor ? Part.Hair : Part.Eyes;
            var wanted = ColorGroupsOf(trait.En);
            var got = ColorsOf(sentence).Where(c => c.Part == part || c.Part == Part.None).ToList();
            if (wanted.Count > 0) return wanted.All(group => got.Any(c => group.Any(w => SameColor(w, c.Word))));
        }
        var content = Tokens(trait.En).Where(w => !Small.Contains(w)).ToList();
        if (content.Count == 0) return true;
        var words = Tokens(sentence);
        return content.Count(c => words.Any(w => Same(c, w))) * 2 >= content.Count;
    }

    /// <summary>붙어 있는 색 낱말은 한 색이다("platinum blonde"는 둘 중 하나만 나와도 된다). 떨어져 있으면 다른 색이라 다 있어야 한다("black hair fading to red tips").</summary>
    private static List<List<string>> ColorGroupsOf(string english)
    {
        var groups = new List<List<string>>();
        bool open = false;
        foreach (var word in Tokens(english))
            if (Colors.Contains(word))
            {
                if (!open) groups.Add(new List<string>());
                groups[^1].Add(word);
                open = true;
            }
            else if (!Shades.Contains(word)) open = false;
        return groups;
    }

    /// <summary>사용자가 적은 말이 이미 정한 종류들("long black hair" → 머리색 · 길이). 자료에서 고른 같은 종류는 뺀다.</summary>
    public static IReadOnlySet<TraitKind> Covers(string english)
    {
        var kinds = new HashSet<TraitKind>();
        foreach (var (_, part) in ColorsOf(english))
            if (part == Part.Hair) kinds.Add(TraitKind.HairColor);
            else if (part == Part.Eyes) kinds.Add(TraitKind.EyeColor);
        var words = Tokens(english);
        if (words.Any(HairNouns.Contains) && words.Any(LengthWords.Contains)) kinds.Add(TraitKind.HairLength);
        if (words.Contains("skin") || words.Contains("complexion") || words.Contains("skinned")) kinds.Add(TraitKind.Skin);
        return kinds;
    }

    internal static bool HasHairNoun(string english) => Tokens(english).Any(w => HairNouns.Contains(w) || w == "head");
    internal static bool HasEyeNoun(string english) => Tokens(english).Any(EyeNouns.Contains);

    public static bool MentionsBreasts(string english) => Tokens(english).Any(w => w is "breasts" or "bust" or "breasted" or "busty" or "chested");

    /// <summary>인종만 적은 말("asian", "asian woman", "a Korean")이면 그 낱말(첫 글자 대문자), 아니면 null.</summary>
    public static string? EthnicityOnly(string english)
    {
        var words = Tokens(english).Where(w => w is not ("a" or "an" or "woman" or "man" or "female" or "male" or "person")).ToList();
        return words.Count is 1 or 2 && words.All(w => Ethnic.Contains(w) || w is "middle" or "eastern" or "east" or "south" or "southeast" or "north" or "western" or "sri" or "puerto") && words.Any(w => Ethnic.Contains(w) || w == "eastern")
            ? string.Join(' ', words.Select(w => char.ToUpperInvariant(w[0]) + w[1..])) : null;
    }

    private static readonly HashSet<string> LengthWords = Set("long short medium shoulder waist hip cropped");

    private enum Part { None, Hair, Eyes, Other }

    /// <summary>색 낱말마다 무엇의 색인지: 뒤따르는 명사(쉼표 · and · with를 넘지 않고), 없으면 앞의 명사("eyes of deep blue").</summary>
    private static List<(string Word, Part Part)> ColorsOf(string text)
    {
        var w = Word().Matches(text.ToLowerInvariant()).Select(m => m.Value).ToList();
        var found = new List<(string, Part)>();
        for (int i = 0; i < w.Count; i++)
        {
            if (!Colors.Contains(w[i])) continue;
            var part = Part.None;
            for (int j = i + 1; j < w.Count && j <= i + 7 && part == Part.None; j++)
            {
                if (w[j] == "," || w[j] is "with" or "and" or "over" or "under" or "framing" or "falling" && !(w[j] == "and" && j + 1 < w.Count && (Colors.Contains(w[j + 1]) || Shades.Contains(w[j + 1])))) break;
                part = PartOf(w, j);
            }
            for (int j = i - 1; j >= 0 && j >= i - 5 && part == Part.None; j--)
            {
                if (w[j] is "with" or "and") break;
                part = PartOf(w, j);
            }
            found.Add((w[i], part));
        }
        return found;
    }

    private static Part PartOf(List<string> w, int i) =>
        w[i] == "tails" && i > 0 && w[i - 1] == "twin" || w[i] == "crown" && i + 1 < w.Count && w[i + 1].StartsWith("braid", StringComparison.Ordinal) ? Part.Hair : HairNouns.Contains(w[i]) ? Part.Hair : EyeNouns.Contains(w[i]) ? Part.Eyes : OtherNouns.Contains(w[i]) ? Part.Other : Part.None;

    [GeneratedRegex(@"[a-z]+|,")] private static partial Regex Word();

    private static List<string> Tokens(string text) => Word().Matches(text.ToLowerInvariant()).Select(m => m.Value).Where(x => x != ",").ToList();

    private static bool SameColor(string a, string b) => a == b || ColorGroups.Any(g => g.Contains(a) && g.Contains(b));

    private static bool Same(string a, string b)
    {
        if (a == b) return true;
        if (Synonyms.Any(g => g.Contains(a) && g.Contains(b))) return true;
        int common = Math.Min(a.Length, b.Length);
        return common >= 4 && a[..Math.Min(5, common)] == b[..Math.Min(5, common)];
    }

    private static HashSet<string> Set(string words) => words.Split(' ').ToHashSet(StringComparer.Ordinal);

    private static readonly HashSet<string>[] ColorGroups =
    [
        Set("black raven jet ebony obsidian onyx inky"), Set("brown chestnut brunette chocolate hazel umber coffee caramel"), Set("blonde blond golden gold flaxen platinum honey yellow"),
        Set("red crimson scarlet ruby auburn fiery burgundy reddish vermilion"), Set("auburn chestnut copper"), Set("orange copper ginger amber"), Set("yellow gold golden amber topaz honey"), Set("blue navy azure sapphire cobalt indigo cerulean icy"),
        Set("aqua teal turquoise cyan"), Set("green emerald jade mint olive"), Set("purple violet lavender lilac amethyst plum"), Set("pink rose magenta rosy"), Set("grey gray grayish greyish silver silvery ash ashen steel slate"), Set("white snowy ivory silvery platinum"), Set("platinum ash ashen"),
    ];
    private static readonly HashSet<string> Colors = ColorGroups.SelectMany(g => g).ToHashSet(StringComparer.Ordinal);
    private static readonly HashSet<string> Shades = Set("dark light pale deep bright vivid soft icy rich warm cool");

    private static readonly HashSet<string> HairNouns = Set("hair hairstyle haired braid braids ponytail ponytails twintails pigtails bun buns bangs locks lock tresses bob curls waves sidelocks sidelock strands strand ringlets fringe mane updo topknot undercut streak streaks highlights tips chignon cornrows dreadlocks mullet quiff pompadour mohawk afro");
    private static readonly HashSet<string> EyeNouns = Set("eyes eye eyed irises iris gaze");
    private static readonly HashSet<string> OtherNouns = Set("skin complexion lips lipstick horns horn ears ear tail tails wings wing nails pupils sclera eyeshadow eyeliner eyelashes lashes eyebrows brows dress gown armor shirt skirt jacket coat cloak suit trousers pants robe robes gloves boots ribbon bow hat cape tie necktie choker scarf tattoo tattoos markings marking mark scar halo scales fur kimono clothes clothing beard mustache stubble leather plate fabric cloth jewelry earrings earring glasses spectacles sunglasses monocle eyepatch necklace hairpin headband tiara circlet crown flower flowers beret beanie hood mask veil veils bracelet pendant beads feather feathers collar cuff uniform sweater hoodie turtleneck jeans blouse jersey toga hanbok sari qipao tuxedo cassock habit vest blazer leggings corset outfit gear cardigan overalls trim rune cheeks cheek nose freckles blush figure body build undertone undertones sheen");

    private static readonly HashSet<string>[] Synonyms =
    [
        Set("long waist hip flowing lengthy"), Set("short cropped chin"), Set("shoulder medium mid"), Set("breasts bust chest bosom busty breast"), Set("large big full ample generous heavy busty voluptuous huge"), Set("huge enormous massive very large"), Set("medium modest moderate"),
        Set("mole beauty"), Set("bangs fringe"), Set("sidelocks sidelock strands locks"), Set("twin two double pair"), Set("bun buns"), Set("ponytail tail"), Set("spiky spiked spikes"), Set("wavy waves waving wave"), Set("curly curls curled curling"), Set("messy tousled tousling untidy disheveled"), Set("marking markings mark marks"),
        Set("muscular muscles muscled"), Set("toned athletic fit muscular"), Set("curvy curvaceous voluptuous hourglass full"), Set("broad burly stocky heavyset huge muscular"), Set("slender slim lean slight"), Set("look expression gaze demeanor air presence aura bearing impression"), Set("upturned slanted"), Set("downturned drooping"), Set("pointed pointy"), Set("tanned tan bronzed"), Set("pale fair porcelain"), Set("ringed rings ring concentric"), Set("lashes eyelashes"), Set("plump soft"), Set("figure body build frame physique"), Set("narrow slim"), Set("ringlet ringlets drill"), Set("covering hiding obscuring concealing falling"),
        Set("caucasian white western"), Set("asian east"), Set("heavy lidded hooded half"), Set("haughty arrogant proud"), Set("gentle soft tender"), Set("fierce intense"), Set("commanding authoritative"),
    ];

    /// <summary>파마머리를 curls라고, 컬을 waves라고 풀어 쓰는 것은 지어낸 것이 아니다.</summary>
    private static readonly HashSet<string> Curly = Set("curls curled curly coily permed ringlet ringlets wavy waves flipped windswept beachy afro");

    /// <summary>특징을 찾을 때 세지 않는 낱말.</summary>
    private static readonly HashSet<string> Small = Set("a an the her his their with and or on of in at to up down out over under from for by very extremely hair eyes eye face one wearing has having is woman man female male");

    private static readonly HashSet<string> Ethnic = Set("asian japanese korean chinese mongolian thai vietnamese filipino indian persian iranian arab arabian turkish greek italian spanish latina latino hispanic french german scandinavian nordic swedish norwegian danish russian slavic ukrainian polish irish scottish british english celtic brazilian mexican african nigerian ethiopian egyptian european caucasian mediterranean american taiwanese tibetan indonesian malaysian burmese cambodian nepalese pakistani lankan kazakh uzbek lebanese armenian georgian moroccan kenyan somali portuguese austrian swiss dutch belgian welsh finnish icelandic czech hungarian romanian bulgarian serbian croatian lithuanian canadian australian cuban rican jamaican colombian venezuelan peruvian argentine chilean hawaiian maori polynesian eurasian");
    private static readonly HashSet<string> Marks = Set("mole freckles freckled scar scars scarred tattoo tattoos tattooed horns horn wings winged glasses spectacles eyepatch beard bearded mustache stubble fangs piercings antlers breasts bust bosom busty slender slim petite curvy curvaceous voluptuous muscular athletic toned plump lean burly stocky wavy waves curly curls braid braids braided ponytail pigtails bun buns bangs fringe wrinkles wrinkled matronly motherly");
}
