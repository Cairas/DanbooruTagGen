using System.Text.RegularExpressions;

namespace DanbooruTagGen.Core.Characters;

/// <summary>모델이 쓴 문장을 앱이 확인한다: 고른 특징이 다 있나, 주지 않은 머리색 · 눈색 · 인종 · 표식이 들어갔나.
/// 낱말로 보는 것이라 조금 너그럽다 — 같은 뜻의 흔한 말은 받아 준다.</summary>
public static partial class PersonCheck
{
    public const int MaxWords = 90;

    /// <summary>문제들(영어 — 다시 쓸 때 그대로 모델에게 준다). 없으면 빈 목록.</summary>
    public static IReadOnlyList<string> Problems(PersonSpec spec, string sentence)
    {
        var problems = new List<string>();
        if (!sentence.StartsWith(spec.Head, StringComparison.OrdinalIgnoreCase)) problems.Add($"it must begin with \"{spec.Head}\"");
        if (sentence.Contains(". ", StringComparison.Ordinal)) problems.Add("it must be one phrase, not several sentences");
        if (sentence.Split(' ', StringSplitOptions.RemoveEmptyEntries).Length > MaxWords) problems.Add("it is too long");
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
            if ((Ethnic.Contains(word) || Marks.Contains(word)) && !givenWords.Any(g => Same(g, word))) problems.Add($"\"{word}\" was not given");
        return problems;
    }

    private static bool Has(string sentence, PersonTrait trait)
    {
        if (trait.Kind is TraitKind.HairColor or TraitKind.EyeColor)
        {
            var part = trait.Kind == TraitKind.HairColor ? Part.Hair : Part.Eyes;
            var wanted = ColorsOf(trait.En).Select(c => c.Word).ToList();
            if (wanted.Count > 0) return ColorsOf(sentence).Any(c => (c.Part == part || c.Part == Part.None) && wanted.Any(w => SameColor(w, c.Word)));
        }
        var content = Tokens(trait.En).Where(w => !Small.Contains(w)).ToList();
        if (content.Count == 0) return true;
        var words = Tokens(sentence);
        return content.Count(c => words.Any(w => Same(c, w))) * 2 >= content.Count;
    }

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
        w[i] == "tails" && i > 0 && w[i - 1] == "twin" ? Part.Hair : HairNouns.Contains(w[i]) ? Part.Hair : EyeNouns.Contains(w[i]) ? Part.Eyes : OtherNouns.Contains(w[i]) ? Part.Other : Part.None;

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
        Set("black raven jet ebony obsidian onyx inky"), Set("brown chestnut brunette chocolate hazel umber coffee"), Set("blonde blond golden gold flaxen platinum honey yellow"),
        Set("red crimson scarlet ruby auburn fiery burgundy reddish vermilion"), Set("auburn chestnut copper"), Set("orange copper ginger amber"), Set("yellow gold golden amber topaz honey"), Set("blue navy azure sapphire cobalt indigo cerulean icy"),
        Set("aqua teal turquoise cyan"), Set("green emerald jade"), Set("purple violet lavender lilac amethyst plum"), Set("pink rose magenta rosy"), Set("grey gray silver silvery ash ashen steel slate"), Set("white snowy ivory"), Set("platinum ash ashen"),
    ];
    private static readonly HashSet<string> Colors = ColorGroups.SelectMany(g => g).ToHashSet(StringComparer.Ordinal);
    private static readonly HashSet<string> Shades = Set("dark light pale deep bright vivid soft icy rich warm cool");

    private static readonly HashSet<string> HairNouns = Set("hair hairstyle haired braid braids ponytail ponytails twintails pigtails bun buns bangs locks lock tresses bob curls waves sidelocks sidelock strands strand ringlets fringe mane updo topknot undercut streaks highlights tips");
    private static readonly HashSet<string> EyeNouns = Set("eyes eye eyed irises iris gaze");
    private static readonly HashSet<string> OtherNouns = Set("skin complexion lips lipstick horns horn ears ear tail tails wings wing nails pupils sclera eyeshadow eyeliner eyelashes lashes eyebrows brows dress gown armor shirt skirt jacket coat cloak suit trousers pants robe robes gloves boots ribbon bow hat cape tie necktie choker scarf tattoo tattoos markings marking mark scar halo scales fur kimono clothes clothing beard mustache stubble leather plate fabric cloth jewelry earrings figure body build undertone undertones sheen");

    private static readonly HashSet<string>[] Synonyms =
    [
        Set("long waist hip flowing lengthy"), Set("short cropped chin"), Set("shoulder medium mid"), Set("breasts bust chest bosom busty breast"), Set("large big full ample generous heavy busty voluptuous huge"), Set("huge enormous massive very large"), Set("medium modest moderate"),
        Set("mole beauty"), Set("bangs fringe"), Set("sidelocks sidelock strands locks"), Set("twin two double pair"), Set("bun buns"), Set("ponytail tail"), Set("spiky spiked spikes"), Set("wavy waves waving wave"), Set("curly curls curled curling"), Set("messy tousled tousling untidy disheveled"), Set("marking markings mark marks"),
        Set("muscular muscles muscled"), Set("toned athletic fit"), Set("slender slim lean"), Set("look expression gaze demeanor air presence aura bearing impression"), Set("upturned slanted"), Set("downturned drooping"), Set("pointed pointy"), Set("tanned tan bronzed"), Set("pale fair porcelain"), Set("ringed rings ring concentric"), Set("lashes eyelashes"), Set("plump soft"), Set("figure body build frame physique"), Set("narrow slim"), Set("ringlet ringlets drill"), Set("covering hiding obscuring concealing falling"),
        Set("caucasian white western"), Set("asian east"), Set("heavy lidded hooded half"), Set("haughty arrogant proud"), Set("gentle soft tender"), Set("fierce intense"), Set("commanding authoritative"),
    ];

    /// <summary>특징을 찾을 때 세지 않는 낱말.</summary>
    private static readonly HashSet<string> Small = Set("a an the her his their with and or on of in at to up down out over under from for by very extremely hair eyes eye face one wearing has having is woman man female male");

    private static readonly HashSet<string> Ethnic = Set("asian japanese korean chinese mongolian thai vietnamese filipino indian persian iranian arab arabian turkish greek italian spanish latina latino hispanic french german scandinavian nordic swedish norwegian danish russian slavic ukrainian polish irish scottish british english celtic brazilian mexican african nigerian ethiopian egyptian european caucasian mediterranean american");
    private static readonly HashSet<string> Marks = Set("mole freckles freckled scar scars scarred tattoo tattoos tattooed horns horn wings winged glasses spectacles eyepatch beard bearded mustache stubble halo fangs piercings antlers");
}
