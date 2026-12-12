using System.Globalization;
using DanbooruTagGen.Core.Tags;

namespace DanbooruTagGen.Core.Characters;

public enum PersonSex { Unknown, Female, Male }

/// <summary>캐릭터의 태그 하나와 그 태그가 나온 그림의 비율(둘째 자료에는 비율이 없어 null).</summary>
public sealed record CharacterTrait(string Tag, double? Share);

/// <summary>자료에 있는 캐릭터 하나. <paramref name="Copyright"/>는 둘째 자료에만 있다(없으면 빈 문자열).</summary>
public sealed record CharacterEntry(string Tag, string Copyright, int Posts, PersonSex Sex, IReadOnlyList<CharacterTrait> Traits)
{
    /// <summary>괄호로 붙은 구별 말을 뗀 이름: <c>gwen_(league_of_legends)</c> → <c>gwen</c>.</summary>
    public string BaseName { get; } = CharacterInput.BaseOf(Tag);
    public string Qualifier { get; } = CharacterInput.QualifierOf(Tag);
}

/// <summary>받아 둔 캐릭터 자료(설계 2026-12-12). 먼저 찾는 것은 특징마다 비율이 있는 Mexes/booru-tags-to-natural-language,
/// 없으면 목록만 있는 Laxhar/noob-wiki. 어린 쪽 표시는 둘째 자료에만 있어 늘 그쪽으로 확인한다.</summary>
public sealed class CharacterData
{
    public const string CharactersFile = "characters.csv";
    public const string TraitsFile = "character_traits.csv";
    public const string MapFile = "character_map.csv";
    public const string PhrasesFile = "phrases.csv";
    public const string WikiFile = "danbooru_character.csv";

    /// <summary>둘째 자료의 어린 쪽 표시. 하나라도 있으면 그 캐릭터로는 만들지 않는다.</summary>
    private static readonly HashSet<string> YoungMarks = new(StringComparer.Ordinal)
        { "loli", "shota", "child", "oppai loli", "aged down", "toddler", "baby", "kindergarten uniform", "kindergarten bag", "female child", "male child" };

    private readonly Dictionary<string, CharacterEntry> _entries = new(StringComparer.Ordinal);
    private readonly Dictionary<string, List<CharacterEntry>> _byWords = new(StringComparer.Ordinal);
    private readonly Dictionary<string, bool> _young = new(StringComparer.Ordinal);
    private readonly Dictionary<string, string> _map = new(StringComparer.Ordinal);
    private readonly Dictionary<string, string> _slots = new(StringComparer.Ordinal);
    private readonly Dictionary<string, string> _phrases = new(StringComparer.Ordinal);
    private readonly HashSet<string> _adults;

    private CharacterData(IEnumerable<string> adults) => _adults = adults.Select(a => a.Trim()).Where(a => a.Length > 0).ToHashSet(StringComparer.Ordinal);

    public int Count => _entries.Count;

    public CharacterEntry? Find(string tag) => _entries.GetValueOrDefault(tag);

    /// <summary>이름의 낱말이 같은(순서 무관) 캐릭터들, 그림 많은 순.</summary>
    public IReadOnlyList<CharacterEntry> SameWords(string baseName) =>
        _byWords.TryGetValue(CharacterInput.WordsKey(baseName), out var found) ? found : Array.Empty<CharacterEntry>();

    /// <summary>이 낱말들이 모두 들어 있는 이름의 캐릭터들(일부만 쓴 이름), 그림 많은 순.</summary>
    public IReadOnlyList<CharacterEntry> Containing(IReadOnlyList<string> words, int max) =>
        _byWords.Where(p => words.All(p.Key.Split(' ').Contains)).SelectMany(p => p.Value).OrderByDescending(e => e.Posts).Take(max).ToList();

    /// <summary>Rule34 이름 대응표. 틀린 짝이 있어(bulma → bra) 다른 길로 못 찾았을 때만 쓴다.</summary>
    public string? MapOf(string tag) => _map.GetValueOrDefault(tag);

    /// <summary>어린 쪽 표시가 있나. 둘째 자료에 없는 캐릭터면 null(모른다).</summary>
    public bool? IsMarkedYoung(string tag) => _young.TryGetValue(tag, out var young) ? young : null;

    /// <summary>표시가 있지만 원작에서 성인으로 나오는 캐릭터(저장소의 예외 목록).</summary>
    public bool IsAdultException(string tag) => _adults.Contains(tag);

    /// <summary>태그의 갈래("appearance:hair", "clothing:top" …). 모르면 null.</summary>
    public string? SlotOf(string tag) => _slots.GetValueOrDefault(tag);

    /// <summary>태그의 영어 표현("{pos}"는 her/his 자리). 따로 없으면 null — 밑줄만 띄우면 된다.</summary>
    public string? PhraseOf(string tag) => _phrases.GetValueOrDefault(tag);

    public static bool IsInstalled(string folder) =>
        new[] { CharactersFile, TraitsFile, MapFile, PhrasesFile, WikiFile }.All(f => File.Exists(Path.Combine(folder, f)));

    public static CharacterData LoadFolder(string folder, IEnumerable<string> adults) => Load(f => File.OpenText(Path.Combine(folder, f)), adults);

    /// <param name="open">파일 이름으로 여는 법(시험에서는 문자열).</param>
    public static CharacterData Load(Func<string, TextReader> open, IEnumerable<string> adults)
    {
        var data = new CharacterData(adults);
        var traits = new Dictionary<string, List<CharacterTrait>>(StringComparer.Ordinal);
        foreach (var row in Rows(open, TraitsFile, 4))
        {
            if (!traits.TryGetValue(row[0], out var list)) traits[row[0]] = list = new List<CharacterTrait>();
            list.Add(new CharacterTrait(row[1], Number(row[3])));
            data._slots.TryAdd(row[1], row[2]);
        }
        var shared = new Dictionary<string, (int Posts, PersonSex Sex)>(StringComparer.Ordinal);
        foreach (var row in Rows(open, CharactersFile, 4))
            shared[row[0]] = ((int)(Number(row[1]) ?? 0), SexOf(Number(row[2]) ?? 0, Number(row[3]) ?? 0));
        foreach (var row in Rows(open, MapFile, 2)) data._map.TryAdd(row[0], row[1]);
        foreach (var row in Rows(open, PhrasesFile, 4))
            if (row[1] == "danbooru" && row[2] is "has" or "wears" && row[3].Length > 0) data._phrases.TryAdd(row[0], row[3]);

        foreach (var row in Rows(open, WikiFile, 5))
        {
            var core = row[3].Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
            if (core.Length == 0) continue;
            data._young[row[0]] = core.Any(YoungMarks.Contains);
            bool girl = core.Contains("1girl"), boy = core.Contains("1boy");
            var sex = girl == boy ? PersonSex.Unknown : girl ? PersonSex.Female : PersonSex.Male;
            int posts = (int)(Number(row[4]) ?? 0);
            if (shared.Remove(row[0], out var better))
                data.Add(new CharacterEntry(row[0], row[1], Math.Max(posts, better.Posts), better.Sex == PersonSex.Unknown ? sex : better.Sex, TraitsOr(row[0], core)));
            else data.Add(new CharacterEntry(row[0], row[1], posts, sex, TraitsOr(row[0], core)));
        }
        foreach (var (tag, (posts, sex)) in shared) data.Add(new CharacterEntry(tag, "", posts, sex, traits.GetValueOrDefault(tag) ?? new List<CharacterTrait>()));
        foreach (var list in data._byWords.Values) list.Sort((a, b) => b.Posts.CompareTo(a.Posts));
        return data;

        IReadOnlyList<CharacterTrait> TraitsOr(string tag, string[] core) =>
            traits.TryGetValue(tag, out var known) ? known
                : core.Distinct(StringComparer.Ordinal).Select(t => new CharacterTrait(t.Replace(' ', '_'), null)).ToList();
    }

    private void Add(CharacterEntry entry)
    {
        if (!_entries.TryAdd(entry.Tag, entry)) return;
        var key = CharacterInput.WordsKey(entry.BaseName);
        if (!_byWords.TryGetValue(key, out var list)) _byWords[key] = list = new List<CharacterEntry>();
        list.Add(entry);
    }

    /// <summary>혼자 나온 그림의 성별 비율. 한쪽이 뚜렷하지 않으면 모름(사용자가 고른다).</summary>
    private static PersonSex SexOf(double girl, double boy) =>
        girl >= 0.7 && boy < 0.3 ? PersonSex.Female : boy >= 0.7 && girl < 0.3 ? PersonSex.Male : PersonSex.Unknown;

    private static double? Number(string text) => double.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out var n) ? n : null;

    private static IEnumerable<IReadOnlyList<string>> Rows(Func<string, TextReader> open, string file, int minFields)
    {
        using var reader = open(file);
        reader.ReadLine();   // 머리글
        while (reader.ReadLine() is { } line)
        {
            var row = CsvTagParser.SplitCsvFields(line);
            if (row.Count >= minFields && row[0].Length > 0) yield return row;
        }
    }
}
