using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace DanbooruTagGen.Core.Workbench.Reading;

/// <summary>작품 전체에 대한 답. <see cref="Values"/>는 영어 항목들(누구·어디·상대·틀…), <see cref="Json"/>은 그것을 전제 질문에 그대로 넣을 글.</summary>
public sealed record StoryFacts(IReadOnlyDictionary<string, string> Values, string StoryKo, string Json);

/// <summary>전제 후보 하나: 영어 문장(프롬프트에 들어갈 것)과 한국어 뜻.</summary>
public sealed record PremiseCandidate(string En, string Ko);

/// <summary>쪽 하나의 장면 문장. <see cref="NudeOrSex"/>가 거짓이면 이야기 쪽(넣지 않고 카드를 끌 후보). 서로 다른 그림은 늘 참이다.</summary>
public sealed record SceneLine(bool NudeOrSex, string En, string Ko)
{
    /// <summary>쓸 문장이 없는(빈 <see cref="En"/>) 까닭이 못 쓰는 낱말이면 답에 나온 그 낱말(<see cref="SentenceGuard.Blocking"/>) — 확인 창 알림에 보인다
    /// (사용자가 본 "알림에 못 쓰는 낱말이 안 나왔다", 2026-12-27). 알림용이라 지난 결과로 저장하지 않고, 같은 줄인지 볼 때도 보지 않는다(글이 같으면 같은 줄).</summary>
    [JsonIgnore]
    public IReadOnlyList<string> Blocked { get; init; } = [];

    public bool Equals(SceneLine? other) => other is not null && NudeOrSex == other.NudeOrSex && En == other.En && Ko == other.Ko;

    public override int GetHashCode() => HashCode.Combine(NudeOrSex, En, Ko);
}

/// <summary>모델의 JSON 답을 읽는다. 작은 모델이라 모양이 흔들린다 — 문자열 자리에 배열이 오면 "; "로 잇고,
/// 빠진 키는 빈 값, 잘리거나 JSON이 아니면 null(부른 쪽이 다시 묻는다).</summary>
public static class ReadingParser
{
    private static readonly JsonSerializerOptions FactsJson = new() { WriteIndented = true, Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping };

    public static ImageReading? Page(string json) => Read(json, o => new ImageReading
    {
        Text = List(o, "text"),
        PageType = Str(o, "page_type"),
        Scene = Str(o, "scene"),
        SceneKo = Str(o, "scene_ko"),
        StoryKo = Str(o, "story_ko"),
    });

    public static StoryFacts? Facts(string json) => Read(json, o =>
    {
        var values = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var p in o.EnumerateObject())
            if (p.Name != "story_ko") values[p.Name] = Text(p.Value);
        return new StoryFacts(values, Str(o, "story_ko"), JsonSerializer.Serialize(values, FactsJson));
    });

    public static PremiseCandidate? Premise(string json) => Read(json, o => new PremiseCandidate(Str(o, "premise_en"), Str(o, "premise_ko")));

    public static SceneLine? Line(string json) => Read(json, o => new SceneLine(Bool(o, "nude_or_sex"), Str(o, "line"), Str(o, "line_ko")));

    /// <summary>서로 다른 그림의 문장. 노출 여부로 가리지 않으므로 늘 넣을 것(<see cref="SceneLine.NudeOrSex"/> 참)으로 준다.</summary>
    public static SceneLine? Picture(string json) => Read(json, o => new SceneLine(true, Str(o, "line"), Str(o, "line_ko")));

    public static string? Summary(string json) => Read(json, o => Str(o, "summary"));

    /// <summary>자동 다듬기의 답: 고친 영어 문장.</summary>
    public static string? Fix(string json) => Read(json, o => Str(o, "line"));

    /// <summary>그림과 맞대보기의 답(<see cref="PictureCheck"/>): 그림에 없다고 짚은 곳(문장에서 베낀 말). 그 칸이 없으면 못 읽은 것(null).</summary>
    public static IReadOnlyList<string>? Unseen(string json) => Read<List<string>>(json, o => o.TryGetProperty("not_in_picture", out _) ? List(o, "not_in_picture") : null);

    public static string? Korean(string json) => Read(json, o => Str(o, "korean"));

    /// <summary>한글이 한 글자라도 있는가.</summary>
    public static bool HasHangul(string text) => text.Any(c => c is >= '가' and <= '힣');

    private static T? Read<T>(string json, Func<JsonElement, T?> map) where T : class
    {
        // 답이 ```json 울타리에 싸여 올 때가 있다 — 첫 '{'부터 마지막 '}'까지만 본다.
        int start = json.IndexOf('{'), end = json.LastIndexOf('}');
        if (start < 0 || end <= start) return null;
        try
        {
            using var doc = JsonDocument.Parse(json.AsMemory(start, end - start + 1));
            return doc.RootElement.ValueKind == JsonValueKind.Object ? map(doc.RootElement) : null;
        }
        catch (JsonException) { return null; }
    }

    private static string Str(JsonElement o, string key) => o.TryGetProperty(key, out var v) ? Text(v).Trim() : "";

    private static List<string> List(JsonElement o, string key)
    {
        if (!o.TryGetProperty(key, out var v)) return new List<string>();
        if (v.ValueKind != JsonValueKind.Array) return Text(v) is { Length: > 0 } one ? new List<string> { one } : new List<string>();
        return v.EnumerateArray().Select(Text).Where(t => t.Length > 0).ToList();
    }

    private static bool Bool(JsonElement o, string key) =>
        o.TryGetProperty(key, out var v) && (v.ValueKind == JsonValueKind.True
                                             || (v.ValueKind == JsonValueKind.String && v.GetString()?.Trim().Equals("true", StringComparison.OrdinalIgnoreCase) == true));

    private static string Text(JsonElement v) => v.ValueKind switch
    {
        JsonValueKind.String => v.GetString() ?? "",
        JsonValueKind.Array => string.Join("; ", v.EnumerateArray().Select(Text).Where(t => t.Length > 0)),
        JsonValueKind.Number => v.GetRawText(),
        JsonValueKind.True => "true",
        JsonValueKind.False => "false",
        JsonValueKind.Null or JsonValueKind.Undefined => "",
        _ => v.GetRawText(),
    };
}
