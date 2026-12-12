using System.Text;
using System.Text.Json;
using DanbooruTagGen.Core.Workbench.Reading;
using DanbooruTagGen.Core.Workbench.Writing;

namespace DanbooruTagGen.Core.Characters;

/// <param name="Plain">모델이 두 번 다 틀려 앱이 특징을 이어 붙인 문장이다.</param>
/// <param name="Problems">첫 답이 어긴 것(기록용).</param>
public sealed record PersonText(string En, string Ko, bool Plain, IReadOnlyList<string> Problems);

/// <summary>고른 특징을 문장으로(설계 2026-12-12). 모델에게는 특징만 준다 — 캐릭터 이름을 주면 기억으로 특징을 더한다.</summary>
public sealed class PersonWriter(ILlmChat chat, Action<string>? log = null)
{
    /// <summary>한 번에 맡기는 사람 수. 많으면 8B가 사람끼리 특징을 섞는다.</summary>
    public const int ChunkSize = 5;

    /// <summary>틀린 사람만 다시 묻는 횟수. 한 번으로는 14명 중 2명이 단순 문장이 됐다(실측 2026-12-13).</summary>
    private const int MaxRetries = 2;

    private const string Rules =
        "Rules: each description is ONE flowing English noun phrase, not a list and not several sentences. It must begin with exactly the given opening words. " +
        "Mention every listed feature of that person and keep colors and lengths exactly as listed. " +
        "Add nothing that is not listed: no other hair or eye color, no ethnicity, no marks, no body type, no clothing or accessories, no pose, no action, no place, no name, no age. ";

    /// <summary>실측(2026-12-13): 낱말 수만 적으면 8B가 특징을 나열하고 17낱말에서 끝냈다. 무엇을 늘릴지 말해 줘야 길어진다.</summary>
    private const string LongRules =
        "Be rich and detailed about the hair and the face: add the texture, shine and thickness of the hair and how the listed hairstyle sits, and the shade, depth and shine of the eyes. " +
        "Use plain visual words and no comparisons (never \"like ...\"), because compared things would appear in the picture. " +
        "Do not invent waves, curls, braids or bangs that are not listed, and do not say where the person looks. " +
        "Mention the body only if a body feature is listed, and then briefly, in the listed words; otherwise say nothing about body or build. ";

    /// <param name="people">최대 <see cref="ChunkSize"/>명.</param>
    public async Task<IReadOnlyList<PersonText>> WriteAsync(IReadOnlyList<PersonSpec> people, bool longer, CancellationToken ct)
    {
        // 가슴 크기는 모델에게 맡기지 않고 앱이 끝에 그대로 붙인다 — 맡기면 길게 부풀리거나 빠뜨린다(실측 2026-12-13)
        var sizes = people.Select(p => p.Traits.FirstOrDefault(t => t.Kind == TraitKind.Body && PersonCheck.MentionsBreasts(t.En))?.En).ToList();
        var asked = people.Select((p, i) => sizes[i] is null ? p : p with { Traits = p.Traits.Where(t => t.En != sizes[i]).ToList() }).ToList();
        var texts = await WriteAskedAsync(asked, longer, ct);
        return texts.Select((t, i) => sizes[i] is not { } size ? t
            : t.Plain ? t with { En = people[i].Plain() }
            : t with { En = $"{t.En}, with {size}", Ko = t.Ko.Length == 0 ? "" : t.Ko + (TraitWords.KoreanOfSize(size) is { } ko ? $", {ko}" : "") }).ToList();
    }

    private async Task<IReadOnlyList<PersonText>> WriteAskedAsync(IReadOnlyList<PersonSpec> people, bool longer, CancellationToken ct)
    {
        var results = new PersonText?[people.Count];
        var problems = new IReadOnlyList<string>[people.Count];   // 첫 답이 어긴 것
        var latest = new IReadOnlyList<string>[people.Count];     // 바로 앞 답이 어긴 것 — 다시 물을 때 알린다
        var spare = new PersonText?[people.Count];   // 특징은 맞지만 짧거나 비유가 든 답 — 다시 써도 안 되면 이것을 쓴다
        await AskAsync(Enumerable.Range(0, people.Count).ToList(), false);
        for (int retry = 0; retry < MaxRetries; retry++)
        {
            var wrong = Enumerable.Range(0, people.Count).Where(i => results[i] is null).ToList();
            if (wrong.Count == 0) break;
            await AskAsync(wrong, true);
        }
        for (int i = 0; i < people.Count; i++) results[i] ??= spare[i] ?? new PersonText(people[i].Plain(), "", true, problems[i]);
        return results!;

        async Task AskAsync(List<int> which, bool again)
        {
            var reply = await chat.AskAsync(new ChatAsk(null, Prompt(which, again), null, again ? 0.4 : 0.7, 300 + 260 * which.Count, Schema(which.Count)), ct);
            var found = WriterParser.Spread(reply.Content, which.Select((_, n) => new WriterDirection(Key(n), "", "")).ToList());
            for (int n = 0; n < which.Count; n++)
            {
                int i = which[n];
                var (text, wrongs) = Accept(people[i], found?[n]);
                if (text is not null && wrongs.Count == 0 && longer && text.En.Count(c => c == ' ') + 1 < Words(people[i], true) * 0.6)
                {
                    if (spare[i] is null || text.En.Length > spare[i]!.En.Length) spare[i] = text;
                    (text, wrongs) = (null, [$"it is too short, write at least {Words(people[i], true) * 7 / 10} words"]);
                }
                if (text is not null && wrongs.Count > 0)
                {
                    spare[i] ??= text;
                    text = null;
                }
                latest[i] = wrongs;
                if (!again) problems[i] = wrongs;
                if (wrongs.Count > 0) log?.Invoke($"person {(again ? "retry" : "first")}: {string.Join("; ", wrongs)} | {found?[n].En}");
                if (text is not null) results[i] = text with { Problems = problems[i] };
            }
        }

        string Prompt(List<int> which, bool again)
        {
            var sb = new StringBuilder();
            sb.AppendLine("You describe the looks of adults for a character sheet. Write one description for each person below.");
            for (int n = 0; n < which.Count; n++)
            {
                var p = people[which[n]];
                sb.AppendLine($"{Key(n)}: begins with \"{p.Head}\"; features: {string.Join("; ", PersonSpec.Merged(p.Traits))}. {(longer ? $"At least {Words(p, true)} words" : $"About {Words(p, false)} words")}.");
                if (again && latest[which[n]].Count > 0) sb.AppendLine($"   Your last answer for {Key(n)} was wrong: {string.Join(", ", latest[which[n]])}. Fix this.");
            }
            sb.AppendLine(Rules + (longer ? LongRules : ""));
            var korean = TraitWords.KoreanHints(string.Join(" ", which.SelectMany(i => people[i].Traits).Select(t => t.En)));
            sb.AppendLine("Make the wording differ from person to person. \"ko\" is the same description in natural Korean, written only in Hangul" +
                          (korean.Count > 0 ? " (" + string.Join(", ", korean) + ")" : "") + ".");
            sb.AppendLine("Reply with JSON only: {" + string.Join(",", which.Select((_, n) => $"\"{Key(n)}\":{{\"en\":\"...\",\"ko\":\"...\"}}")) + "}");
            return sb.ToString();
        }
    }

    /// <summary>특징이 적으면 길게 써 달라고 해도 지어낼 것밖에 없다.</summary>
    private static int Words(PersonSpec person, bool longer) => Math.Min(longer ? 50 : 25, 10 + 7 * person.Traits.Count);

    private static (PersonText? Text, IReadOnlyList<string> Problems) Accept(PersonSpec person, WriterCandidate? raw)
    {
        if (raw is null || raw.En.Trim().Length == 0) return (null, ["there was no answer"]);
        if (WriterFilter.IsRefusal(raw.En)) return (null, ["it must be a description"]);
        var en = SentenceGuard.Clean(raw.En);
        if (PersonGuard.Repair(en, out var word) is not { } repaired) return (null, [$"never use the word \"{word}\""]);
        if (repaired.Any(c => char.IsLetter(c) && c > 'ɏ')) return (null, ["\"en\" must be English"]);
        var problems = PersonCheck.Problems(person, repaired);
        if (problems.Any(p => p != PersonCheck.NoComparison)) return (null, problems);
        var ko = PersonGuard.Repair(SentenceGuard.Clean(string.Concat(raw.Ko.Where(c => !char.IsLetter(c) || c < 'ɐ' || c is >= '가' and <= '힣'))), out _) ?? "";   // 한자 · 러시아 글자가 섞여 나올 때가 있다
        return (new PersonText(person.Head + repaired[person.Head.Length..], ko, false, []), problems);
    }

    private static string Key(int n) => $"p{n + 1}";

    private static string Schema(int count) =>
        "{\"type\":\"object\",\"properties\":{" +
        string.Join(",", Enumerable.Range(0, count).Select(n => $"\"{Key(n)}\":{{\"type\":\"object\",\"properties\":{{\"en\":{{\"type\":\"string\",\"maxLength\":600}},\"ko\":{{\"type\":\"string\",\"maxLength\":400}}}},\"required\":[\"en\",\"ko\"]}}")) +
        "},\"required\":[" + string.Join(",", Enumerable.Range(0, count).Select(n => $"\"{Key(n)}\"")) + "]}";

    /// <summary>한국어로 적은 특징과 주제를 짧은 영어로. 못 옮긴 것은 null(부르는 쪽이 알린다). 영어는 그대로 돌려준다.</summary>
    public async Task<IReadOnlyList<string?>> ToEnglishAsync(IReadOnlyList<string> texts, CancellationToken ct)
    {
        var result = texts.Select(t => NeedsTranslation(t) ? TraitWords.RoleOf(t.Trim()) : t.Trim()).ToArray();
        var asked = Enumerable.Range(0, texts.Count).Where(i => result[i] is null).ToList();
        foreach (var part in asked.Chunk(12))
        {
            var sb = new StringBuilder("Translate each Korean text into a short, literal English phrase that describes a person (a role such as \"female knight\" or a visible feature such as \"a scar on her cheek\"). Translate only what is written and add nothing.\n");
            for (int n = 0; n < part.Length; n++) sb.AppendLine($"t{n + 1}: {texts[part[n]]}");
            sb.AppendLine("Reply with JSON only: {" + string.Join(",", part.Select((_, n) => $"\"t{n + 1}\":\"...\"")) + "}");
            var schema = "{\"type\":\"object\",\"properties\":{" + string.Join(",", part.Select((_, n) => $"\"t{n + 1}\":{{\"type\":\"string\",\"maxLength\":160}}")) +
                         "},\"required\":[" + string.Join(",", part.Select((_, n) => $"\"t{n + 1}\"")) + "]}";
            var reply = await chat.AskAsync(new ChatAsk(null, sb.ToString(), null, 0.1, 100 + 60 * part.Length, schema), ct);
            for (int n = 0; n < part.Length; n++)
                if (Text(reply.Content, $"t{n + 1}") is { } en && !NeedsTranslation(en) && !WriterFilter.IsRefusal(en)) result[part[n]] = PersonGuard.Repair(SentenceGuard.Clean(en), out _);
            log?.Invoke("translated: " + string.Join(" / ", part.Select(i => $"{texts[i]} = {result[i] ?? "(failed)"}")));
        }
        return result;
    }

    public static bool NeedsTranslation(string text) => text.Any(c => char.IsLetter(c) && c > 'ɏ');

    private static string? Text(string content, string key)
    {
        int start = content.IndexOf('{'), end = content.LastIndexOf('}');
        if (start < 0 || end <= start) return null;
        try
        {
            using var doc = JsonDocument.Parse(content[start..(end + 1)]);
            return doc.RootElement.TryGetProperty(key, out var v) && v.ValueKind == JsonValueKind.String && v.GetString() is { } s && s.Trim().Length > 0 ? s.Trim() : null;
        }
        catch (JsonException) { return null; }
    }
}
