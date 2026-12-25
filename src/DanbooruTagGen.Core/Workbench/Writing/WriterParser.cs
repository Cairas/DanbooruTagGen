using System.Text.Json;
using System.Text.RegularExpressions;

namespace DanbooruTagGen.Core.Workbench.Writing;

/// <summary>문장 만들기 후보 하나. <see cref="Ko"/>는 보기용 한국어 뜻(없으면 빈 문자열).
/// <see cref="Close"/>: 이미 있는 문장이나 다른 후보와 뜻이 거의 같으면 그 문장(<see cref="WriterMeaning"/>) — 창이 표시만 한다.</summary>
public sealed record WriterCandidate(string En, string Ko, string? Direction = null)
{
    public WriterClose? Close { get; init; }

    /// <summary>거름이 여자의 생김새를 덜어 냈다(<see cref="WriterFilter.Check(WriterCandidate, IReadOnlyCollection{string}, int, bool)"/>) — 창이 알린다.</summary>
    public bool LooksTrimmed { get; init; }
}

/// <summary>모델 답에서 후보를 읽는다. 스키마가 먹으면 깔끔하지만, 서버가 스키마를 못 받거나 다른 모델을 쓰면 군더더기가 붙는다:
/// 생각 블록(<c>&lt;think&gt;</c>)과 앞뒤 말을 건너뛰고, 필드 이름이 달라도(sentence · text …) 문자열만 와도 받아 준다.
/// 끝까지 읽을 수 없으면 null — 고치는 시도(다시 묻기)는 부르는 쪽이 한다.</summary>
public static partial class WriterParser
{
    private static readonly string[] EnNames = { "en", "sentence", "text", "english" };
    private static readonly string[] KoNames = { "ko", "korean", "meaning" };

    [GeneratedRegex(@"<think>.*?</think>", RegexOptions.Singleline | RegexOptions.IgnoreCase)]
    private static partial Regex ThinkBlock();

    /// <summary>후보 목록. 읽을 수 없으면 null.</summary>
    public static IReadOnlyList<WriterCandidate>? Candidates(string content)
    {
        using var doc = Parse(content);
        if (doc is null) return null;
        var array = doc.RootElement.ValueKind == JsonValueKind.Array ? doc.RootElement : FirstArray(doc.RootElement);
        if (array is not { } items) return null;
        return items.EnumerateArray().Select(Item).Where(c => c is not null).Select(c => c!).ToList();
    }

    /// <summary>후보 답 맨 앞의 "understood"(모델이 읽은 요청, 영어 한 줄). 없거나 못 읽으면 null.</summary>
    public static string? Understood(string content)
    {
        using var doc = Parse(content);
        if (doc is null || doc.RootElement.ValueKind != JsonValueKind.Object) return null;
        return doc.RootElement.TryGetProperty("understood", out var u) && u.ValueKind == JsonValueKind.String
               && u.GetString() is { } text && text.Trim().Length > 0 ? text.Trim() : null;
    }

    /// <summary>퍼뜨리기 답: 방향 키마다 <c>{en, ko}</c>. 방향 순서대로 돌려주고, 칸이 없거나 영어가 없는 방향은 빈 후보로 둔다
    /// (필터가 "빈 것"으로 세어 어느 방향이 빠졌는지 보인다). 읽을 수 없으면 null.</summary>
    public static IReadOnlyList<WriterCandidate>? Spread(string content, IReadOnlyList<WriterDirection> directions)
    {
        using var doc = Parse(content);
        if (doc is null || doc.RootElement.ValueKind != JsonValueKind.Object) return null;
        var root = doc.RootElement;
        return directions.Select(d =>
                root.TryGetProperty(d.Key, out var e) && Item(e) is { } c ? c with { Direction = d.Label } : new WriterCandidate("", "", d.Label))
            .ToList();
    }

    /// <summary>같은 뜻의 다른 말 답(<see cref="WriterPrompts.SynonymsSchema"/>): 물은 낱말마다 최대 <see cref="MaxSynonyms"/>개를 차례로 모은다.
    /// 소문자 · 앞뒤 문장부호를 떼고, 1~3낱말의 영어 글자만 받는다. 물은 낱말(의 다른 모양)과 앞서 나온 것은 뺀다. 읽을 수 없으면 null.</summary>
    public static IReadOnlyList<string>? Synonyms(string content, IReadOnlyList<string> words)
    {
        using var doc = Parse(content);
        if (doc is null || doc.RootElement.ValueKind != JsonValueKind.Object
            || !doc.RootElement.TryGetProperty("items", out var items) || items.ValueKind != JsonValueKind.Array) return null;
        var asked = words.Select(w => w.Trim().ToLowerInvariant()).ToList();
        var result = new List<string>();
        foreach (var item in items.EnumerateArray())
        {
            if (item.ValueKind != JsonValueKind.Object || !item.TryGetProperty("word", out var w) || w.ValueKind != JsonValueKind.String) continue;
            var word = (w.GetString() ?? "").Trim().ToLowerInvariant();
            if (!asked.Contains(word) || !item.TryGetProperty("same", out var same) || same.ValueKind != JsonValueKind.Array) continue;
            int taken = 0;
            foreach (var e in same.EnumerateArray())
            {
                if (taken >= MaxSynonyms) break;
                if (e.ValueKind != JsonValueKind.String) continue;
                var text = SynonymEdge().Replace((e.GetString() ?? "").ToLowerInvariant(), "");
                if (!SynonymText().IsMatch(text) || text.Split(' ', StringSplitOptions.RemoveEmptyEntries).Length > 3) continue;
                text = string.Join(' ', text.Split(' ', StringSplitOptions.RemoveEmptyEntries));
                if (WriterRepeats.Uses(text, asked) || result.Contains(text)) continue;
                result.Add(text);
                taken++;
            }
        }
        return result;
    }

    public const int MaxSynonyms = 6;

    [GeneratedRegex(@"^[\s\p{P}]+|[\s\p{P}]+$")]
    private static partial Regex SynonymEdge();

    [GeneratedRegex(@"^[a-z][a-z' \-]*$")]
    private static partial Regex SynonymText();

    /// <summary>다듬기 답 하나: <c>{en, ko}</c> 또는 목록의 첫 후보. 영어가 없으면 null.</summary>
    public static WriterCandidate? Single(string content)
    {
        using var doc = Parse(content);
        if (doc is null) return null;
        var root = doc.RootElement;
        if (root.ValueKind == JsonValueKind.Object && Item(root) is { En.Length: > 0 } direct) return direct;
        var array = root.ValueKind == JsonValueKind.Array ? root : FirstArray(root);
        return array is { } items ? items.EnumerateArray().Select(Item).FirstOrDefault(c => c is { En.Length: > 0 }) : null;
    }

    /// <summary>다른 답(표현 제안 등)도 같은 너그러움으로 읽는다: 생각 블록 · 앞뒤 말을 건너뛰고, 잘린 목록은 닫아 본다. 못 읽으면 null.</summary>
    internal static JsonDocument? Json(string content) => Parse(content);

    /// <summary>객체를 먼저 보되, 맨 앞이 '['면 배열부터 본다(첫 '{'부터 읽으면 배열의 첫 항목만 잡힌다).</summary>
    private static JsonDocument? Parse(string content)
    {
        var text = ThinkBlock().Replace(content ?? "", "");
        int obj = text.IndexOf('{'), arr = text.IndexOf('[');
        bool arrayFirst = arr >= 0 && (obj < 0 || arr < obj);
        return arrayFirst
            ? TrySpan(text, '[', ']') ?? TrySpan(text, '{', '}')
            : TrySpan(text, '{', '}') ?? TrySpan(text, '[', ']');
    }

    /// <summary>첫 여는 괄호부터 마지막 닫는 괄호까지. 길이 한도에서 잘려 목록이 안 닫혔으면 마지막 온전한 항목 뒤를 닫아 본다
    /// (<c>{"candidates":[{…},{…},{"en":"C 잘림</c> → 앞의 두 개).</summary>
    private static JsonDocument? TrySpan(string text, char open, char close)
    {
        int start = text.IndexOf(open), end = text.LastIndexOf(close);
        if (start < 0 || end <= start) return null;
        var span = text[start..(end + 1)];
        return TryParse(span) ?? (open == '{' ? TryParse(span + "]}") ?? TryParse(span + "}") : TryParse(span + "]"));
    }

    private static JsonDocument? TryParse(string json)
    {
        try { return JsonDocument.Parse(json); }
        catch (JsonException) { return null; }
    }

    /// <summary>"candidates"가 있으면 그것, 없으면 처음 나오는 배열 값.</summary>
    private static JsonElement? FirstArray(JsonElement root)
    {
        if (root.ValueKind != JsonValueKind.Object) return null;
        if (root.TryGetProperty("candidates", out var c) && c.ValueKind == JsonValueKind.Array) return c;
        foreach (var p in root.EnumerateObject())
            if (p.Value.ValueKind == JsonValueKind.Array) return p.Value;
        return null;
    }

    private static WriterCandidate? Item(JsonElement e) => e.ValueKind switch
    {
        JsonValueKind.String => new WriterCandidate(e.GetString() ?? "", ""),
        JsonValueKind.Object => new WriterCandidate(Field(e, EnNames), Field(e, KoNames)),
        _ => null,
    };

    private static string Field(JsonElement o, string[] names)
    {
        foreach (var p in o.EnumerateObject())
            if (names.Contains(p.Name, StringComparer.OrdinalIgnoreCase) && p.Value.ValueKind == JsonValueKind.String)
                return p.Value.GetString() ?? "";
        return "";
    }
}
