using System.Text;
using System.Text.Json;
using DanbooruTagGen.Core.Workbench.Reading;
using DanbooruTagGen.Core.Workbench.Writing;

namespace DanbooruTagGen.Core.Characters;

/// <param name="Ko">한국어 뜻. 문장을 쓸 때는 비어 있고 <see cref="PersonWriter.ToKoreanAsync"/>로 채운다.</param>
/// <param name="Plain">모델이 두 번 다 틀려 앱이 특징을 이어 붙인 문장이다.</param>
/// <param name="Problems">첫 답이 어긴 것(기록용).</param>
public sealed record PersonText(string En, string Ko, bool Plain, IReadOnlyList<string> Problems);

/// <summary>고른 특징을 문장으로(설계 2026-12-12). 모델에게는 특징만 준다 — 캐릭터 이름을 주면 기억으로 특징을 더한다.</summary>
public sealed class PersonWriter(ILlmChat chat, Action<string>? log = null)
{
    /// <summary>한 번에 맡기는 사람 수. 많으면 8B가 사람끼리 특징을 섞는다. 실측(2026-12-13, 30명): 5명씩 차례로 160초 → 3명씩 동시에 32초 → 한국어 뜻을 따로 받으면 12초.</summary>
    public const int ChunkSize = 3;

    /// <summary>한 번에 옮기는 문장 수.</summary>
    private const int KoreanChunk = 4;

    /// <summary>틀린 사람만 다시 묻는 횟수. 한 번으로는 14명 중 2명이 단순 문장이 됐다(실측 2026-12-13).</summary>
    private const int MaxRetries = 2;

    private const string Rules =
        "Rules: each description is ONE flowing English noun phrase, not a list and not several sentences. It must begin with exactly the given opening words. " +
        "Mention every listed feature of that person, in the order listed, and keep colors and lengths exactly as listed. " +
        "Add nothing that is not listed: no other hair or eye color, no ethnicity, no marks, no body type, no clothing or accessories, no pose, no action, no place, no name, no age or sign of aging beyond the opening words. ";

    /// <summary>실측(2026-12-13): 낱말 수만 적으면 8B가 특징을 나열하고 17낱말에서 끝냈다. 무엇을 늘릴지 말해 줘야 길어진다.</summary>
    private const string LongRules =
        "Be rich and detailed about the hair and the face: add the texture, shine and thickness of the hair and how the listed hairstyle sits, and the shade, depth and shine of the eyes. " +
        "Use plain visual words and no comparisons (never \"like ...\"), because compared things would appear in the picture. " +
        "Do not invent waves, curls, braids or bangs that are not listed, and do not say where the person looks. " +
        "Mention the body only if a body feature is listed, and then briefly, in the listed words; otherwise say nothing about body or build. ";

    /// <summary>영어 문장만 쓴다. 한국어 뜻은 <see cref="ToKoreanAsync"/>로 따로 받는다 — 함께 받으면 세 배 걸린다.</summary>
    /// <param name="got">다 쓴 묶음이 나올 때마다(첫 사람의 차례, 문장들). 묶음의 순서는 뒤섞이고, 부르는 스레드도 정해져 있지 않다.</param>
    public async Task<IReadOnlyList<PersonText>> WriteAsync(IReadOnlyList<PersonSpec> people, bool longer, CancellationToken ct, Action<int, IReadOnlyList<PersonText>>? got = null)
    {
        // 가슴 크기는 모델에게 맡기지 않고 앱이 끝에 그대로 붙인다 — 맡기면 길게 부풀리거나 빠뜨린다(실측 2026-12-13)
        var sizes = people.Select(p => p.Traits.FirstOrDefault(t => t.Kind == TraitKind.Body && PersonCheck.MentionsBreasts(t.En))?.En).ToList();
        var asked = people.Select((p, i) => sizes[i] is null ? p : p with { Traits = p.Traits.Where(t => t.En != sizes[i]).ToList() }).ToList();
        var parts = asked.Chunk(ChunkSize).ToList();
        int degree = ChatParallel.Degree(parts.Select(p => Ask(p, Enumerable.Range(0, p.Length).ToList(), null, longer)), ChatParallel.ServerSlots);
        var texts = await ChatParallel.MapAsync(parts, degree, async (part, n, token) =>
        {
            int start = n * ChunkSize;
            var done = (await WriteAskedAsync(part, longer, token).ConfigureAwait(false)).Select((t, i) => sizes[start + i] is not { } size ? t
                : t with { En = t.Plain ? people[start + i].Plain() : $"{t.En}, with {size}" }).ToList();
            got?.Invoke(start, done);
            return done;
        }, ct).ConfigureAwait(false);
        return texts.SelectMany(t => t).ToList();
    }

    private async Task<IReadOnlyList<PersonText>> WriteAskedAsync(IReadOnlyList<PersonSpec> people, bool longer, CancellationToken ct)
    {
        var results = new PersonText?[people.Count];
        var problems = new IReadOnlyList<string>[people.Count];   // 첫 답이 어긴 것
        var latest = new IReadOnlyList<string>[people.Count];     // 바로 앞 답이 어긴 것 — 다시 물을 때 알린다
        var spare = new PersonText?[people.Count];   // 특징은 맞지만 짧거나 비유가 든 답 — 다시 써도 안 되면 이것을 쓴다
        await AskAsync(Enumerable.Range(0, people.Count).ToList(), false).ConfigureAwait(false);
        for (int retry = 0; retry < MaxRetries; retry++)
        {
            var wrong = Enumerable.Range(0, people.Count).Where(i => results[i] is null).ToList();
            if (wrong.Count == 0) break;
            await AskAsync(wrong, true).ConfigureAwait(false);
        }
        for (int i = 0; i < people.Count; i++) results[i] ??= spare[i] ?? new PersonText(people[i].Plain(), "", true, problems[i]);
        return results!;

        async Task AskAsync(List<int> which, bool again)
        {
            var reply = await chat.AskAsync(Ask(people, which, again ? latest : null, longer), ct).ConfigureAwait(false);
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
    }

    /// <param name="latest">다시 쓸 때: 사람마다 앞 답이 어긴 것. 처음이면 null.</param>
    private static ChatAsk Ask(IReadOnlyList<PersonSpec> people, IReadOnlyList<int> which, IReadOnlyList<IReadOnlyList<string>>? latest, bool longer)
    {
        var sb = new StringBuilder();
        sb.AppendLine("You describe the looks of adults for a character sheet. Write one description for each person below.");
        for (int n = 0; n < which.Count; n++)
        {
            var p = people[which[n]];
            sb.AppendLine($"{Key(n)}: begins with \"{p.Head}\"; features: {string.Join("; ", PersonSpec.Merged(p.Traits))}. {(longer ? $"At least {Words(p, true)} words" : $"About {Words(p, false)} words")}.");
            if (latest?[which[n]] is { Count: > 0 } wrongs) sb.AppendLine($"   Your last answer for {Key(n)} was wrong: {string.Join(", ", wrongs)}. Fix this.");
        }
        sb.AppendLine(Rules + (longer ? LongRules : ""));
        sb.AppendLine("Make the wording differ from person to person.");
        sb.AppendLine("Reply with JSON only: {" + string.Join(",", which.Select((_, n) => $"\"{Key(n)}\":\"...\"")) + "}");
        return new ChatAsk(null, sb.ToString(), null, latest is null ? 0.7 : 0.4, 100 + 160 * which.Count, Schema(which.Select((_, n) => Key(n)), 600));
    }

    /// <summary>고치기 도구의 "말로 고치기": 쓴 문장 하나를 사람의 말(한국어일 수 있다)대로 고친다. 인물 규칙은 그대로 — 머리말로 시작하고,
    /// 고른 특징을 다 담고, 없는 것을 더하지 않는다. 어기면 무엇을 어겼는지 알려 한 번 더 묻고, 그래도면 null(부르는 쪽이 알린다).
    /// 원래 문장 그대로 오면 한 번 더 묻고, 또 그대로면 그대로 돌려준다(부르는 쪽이 "같은 문장"이라고 알린다).</summary>
    public async Task<PersonText?> RefineAsync(PersonSpec person, string en, string instruction, CancellationToken ct)
    {
        IReadOnlyList<string>? wrongs = null;
        for (int attempt = 0; attempt < 2; attempt++)
        {
            var reply = await chat.AskAsync(RefineAsk(person, en, instruction, wrongs), ct).ConfigureAwait(false);
            var found = WriterParser.Spread(reply.Content, [new WriterDirection(Key(0), "", "")]);
            var (text, problems) = Accept(person, found?[0]);
            if (text is not null && problems.Count == 0)
            {
                if (attempt > 0 || !string.Equals(text.En.Trim(), en.Trim(), StringComparison.OrdinalIgnoreCase)) return text;
                problems = [SameAsBefore];
            }
            wrongs = problems;
            log?.Invoke($"person refine {(attempt == 0 ? "first" : "retry")}: {string.Join("; ", problems)} | {found?[0].En}");
        }
        return null;
    }

    private const string SameAsBefore = "it was the same as the description — change it as the request says";

    private static ChatAsk RefineAsk(PersonSpec person, string en, string instruction, IReadOnlyList<string>? wrongs)
    {
        var sb = new StringBuilder();
        sb.AppendLine("You describe the looks of adults for a character sheet. Rewrite the description below as the request says.");
        sb.AppendLine($"Description: {en}");
        sb.AppendLine($"Request (it may be Korean): {instruction.Trim()}");
        sb.AppendLine($"It must begin with \"{person.Head}\". Features: {string.Join("; ", PersonSpec.Merged(person.Traits))}.");
        if (wrongs is { Count: > 0 }) sb.AppendLine($"Your last answer was wrong: {string.Join(", ", wrongs)}. Fix this.");
        sb.AppendLine(Rules + "Follow the request only where it keeps these rules; do not compare with \"like ...\".");
        sb.AppendLine("Reply with JSON only: {\"" + Key(0) + "\":\"...\"}");
        return new ChatAsk(null, sb.ToString(), null, wrongs is null ? 0.6 : 0.4, 300, Schema([Key(0)], 600));
    }

    /// <summary>특징이 적으면 길게 써 달라고 해도 지어낼 것밖에 없다.</summary>
    private static int Words(PersonSpec person, bool longer) => Math.Min(longer ? 50 : 25, 10 + 7 * person.Traits.Count);

    private static (PersonText? Text, IReadOnlyList<string> Problems) Accept(PersonSpec person, WriterCandidate? raw)
    {
        if (raw is null || raw.En.Trim().Length == 0) return (null, ["there was no answer"]);
        if (WriterFilter.IsRefusal(raw.En)) return (null, ["it must be a description"]);
        var en = System.Text.RegularExpressions.Regex.Replace(SentenceGuard.Clean(raw.En), @"[\s,;:]+(?:and|with)?[\s,;:]*$", "");   // 쉼표에서 끝낼 때가 있다
        if (PersonGuard.Repair(en, out var word) is not { } repaired) return (null, [$"never use the word \"{word}\""]);
        if (repaired.Any(c => char.IsLetter(c) && c > 'ɏ')) return (null, ["\"en\" must be English"]);
        var problems = PersonCheck.Problems(person, repaired);
        if (problems.Any(p => p != PersonCheck.NoComparison)) return (null, problems);
        return (new PersonText(person.Continue(repaired[person.Head.Length..]), "", false, []), problems);
    }

    private static string Key(int n) => $"p{n + 1}";

    private static string Schema(IEnumerable<string> keys, int maxLength) =>
        "{\"type\":\"object\",\"properties\":{" + string.Join(",", keys.Select(k => $"\"{k}\":{{\"type\":\"string\",\"maxLength\":{maxLength}}}")) +
        "},\"required\":[" + string.Join(",", keys.Select(k => $"\"{k}\"")) + "]}";

    /// <summary>쓴 문장의 한국어 뜻. 못 옮긴 것은 빈 글이다(뜻은 없어도 문장은 쓸 수 있다).</summary>
    /// <param name="got">옮긴 묶음이 나올 때마다(첫 문장의 차례, 뜻들). 부르는 스레드는 정해져 있지 않다.</param>
    public async Task<IReadOnlyList<string>> ToKoreanAsync(IReadOnlyList<PersonToKorean> sentences, CancellationToken ct, Action<int, IReadOnlyList<string>>? got = null)
    {
        var parts = sentences.Chunk(KoreanChunk).ToList();
        var asks = parts.Select(KoreanAsk).ToList();
        var texts = await ChatParallel.MapAsync(asks, ChatParallel.Degree(asks, ChatParallel.ServerSlots), async (ask, n, token) =>
        {
            var reply = await chat.AskAsync(ask, token).ConfigureAwait(false);
            var done = parts[n].Select((p, i) => Korean(Text(reply.Content, $"t{i + 1}"), SizeOf(p.En)) is var ko && ko.Length > 0 && p.KnowsHead ? $"{p.HeadKo}. {ko}" : ko).ToList();
            got?.Invoke(n * KoreanChunk, done);
            return done;
        }, ct).ConfigureAwait(false);
        return texts.SelectMany(t => t).ToList();
    }

    private static ChatAsk KoreanAsk(IReadOnlyList<PersonToKorean> part)
    {
        var sb = new StringBuilder("Translate each English text about a person's looks into natural, fluent Korean, written only in Hangul. Keep every feature and color, in the same order, and add nothing. " +
            "Write each translation as one smooth sentence with proper particles and endings, closed with a verb ending in -다, never as a list of separate words. " +
            "If the text begins with a person (\"a Russian woman with ...\"), begin with that person too and keep their gender; if it begins with \"with\", begin with the looks and do not mention the person.\n");
        for (int n = 0; n < part.Count; n++)
        {
            var p = part[n];
            var text = SizeOf(p.En) is { } size ? p.En[..^$", with {size}".Length] : p.En;
            sb.AppendLine($"t{n + 1}: {(p.KnowsHead ? text[Math.Min(text.Length, p.Head.Length)..].TrimStart(',', ' ') : text)}");
            var notes = p.Notes.Concat(TraitWords.KoreanHints(p.En)).Distinct().ToList();
            if (notes.Count > 0) sb.AppendLine($"   words for t{n + 1}: {string.Join(", ", notes)}");
        }
        sb.AppendLine("Reply with JSON only: {" + string.Join(",", part.Select((_, n) => $"\"t{n + 1}\":\"...\"")) + "}");
        return new ChatAsk(null, sb.ToString(), null, 0.2, 100 + 200 * part.Count, Schema(part.Select((_, n) => $"t{n + 1}"), 400));
    }

    /// <summary>앱이 문장 끝에 붙인 가슴 크기. 뜻도 앱이 붙인다.</summary>
    private static string? SizeOf(string en) =>
        en.LastIndexOf(", with ", StringComparison.Ordinal) is >= 0 and var at && en[(at + 7)..] is var tail && TraitWords.KoreanOfSize(tail) is not null ? tail : null;

    private static string Korean(string? raw, string? size)
    {
        // 한자 · 러시아 글자가 섞여 나올 때가 있다
        var ko = PersonGuard.Repair(SentenceGuard.Clean(string.Concat((raw ?? "").Where(c => !char.IsLetter(c) || c < 'ɐ' || c is >= '가' and <= '힣'))), out _) ?? "";
        if (!ko.Any(c => c is >= '가' and <= '힣')) return "";
        return size is null ? ko : $"{ko.TrimEnd('.')}, {TraitWords.KoreanOfSize(size)}";
    }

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
            var reply = await chat.AskAsync(new ChatAsk(null, sb.ToString(), null, 0.1, 100 + 60 * part.Length, Schema(part.Select((_, n) => $"t{n + 1}"), 160)), ct);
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
