using System.Security.Cryptography;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Nodes;
using DanbooruTagGen.Core.Models;
using DanbooruTagGen.Core.Persistence;

namespace DanbooruTagGen.Mcp.Services;

/// <summary>프리셋 JSON을 글자 그대로에 가깝게 읽고 쓴다: 필드 순서·모르는 필드·줄바꿈·파일 끝 줄바꿈을 보존한다.
/// Recipe로 읽어 다시 쓰면 모르는 필드가 사라지고 한글이 \uXXXX로 바뀌어, 한 군데 고쳐도 파일 전체가 바뀐다.</summary>
internal static class PresetJson
{
    public static JsonNode Parse(string text, string what)
    {
        try
        {
            var node = JsonNode.Parse(text) ?? throw new ToolError($"{what}: 내용이 비어 있습니다.");
            Touch(node);
            return node;
        }
        catch (JsonException ex) { throw new ToolError($"{what}: JSON 오류 — {ex.Message}"); }
        catch (ArgumentException ex) { throw new ToolError($"{what}: 같은 이름의 필드가 두 번 있습니다 — {ex.Message}"); }
    }

    /// <summary>JsonObject는 처음 쓸 때 만들어져서, 겹친 필드 오류도 그때 난다. 미리 만들어 읽는 시점에 드러낸다.</summary>
    private static void Touch(JsonNode? node)
    {
        if (node is JsonObject o) foreach (var (_, v) in o) Touch(v);
        else if (node is JsonArray a) foreach (var v in a) Touch(v);
    }

    public static string NewLineOf(string text) => text.Contains("\r\n") ? "\r\n" : "\n";
    public static string TailOf(string text) => text.EndsWith("\r\n") ? "\r\n" : text.EndsWith('\n') ? "\n" : "";

    public static string Write(JsonNode node, string newLine, string tail) =>
        Unescape(node.ToJsonString(newLine == "\r\n" ? Crlf : Lf)) + tail;

    private static readonly JsonSerializerOptions Crlf = Options("\r\n"), Lf = Options("\n");

    private static JsonSerializerOptions Options(string newLine) => new()
    {
        WriteIndented = true, NewLine = newLine, Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
    };

    /// <summary>느슨한 인코더도 이모지(보조 평면 글자)는 이스케이프 두 개로 쓴다. 원래 글자로 되돌린다.</summary>
    private static string Unescape(string json)
    {
        if (!json.Contains("\\uD", StringComparison.OrdinalIgnoreCase)) return json;
        var sb = new StringBuilder(json.Length);
        for (int i = 0; i < json.Length; i++)
        {
            if (json[i] == '\\' && i + 1 < json.Length && json[i + 1] != 'u')
            {
                sb.Append(json[i]).Append(json[++i]);
                continue;
            }
            if (TryUnit(json, i, out var high) && char.IsHighSurrogate(high) && TryUnit(json, i + 6, out var low) && char.IsLowSurrogate(low))
            {
                sb.Append(high).Append(low);
                i += 11;
                continue;
            }
            sb.Append(json[i]);
        }
        return sb.ToString();
    }

    private static bool TryUnit(string s, int at, out char unit)
    {
        unit = '\0';
        if (at + 6 > s.Length || s[at] != '\\' || s[at + 1] != 'u') return false;
        if (!ushort.TryParse(s.AsSpan(at + 2, 4), System.Globalization.NumberStyles.HexNumber, null, out var v)) return false;
        unit = (char)v;
        return true;
    }
}

/// <summary>레시피 파일의 글. 해시로 "읽은 뒤 바뀌었는가"를 판정한다.</summary>
public sealed class RecipeDoc
{
    private readonly string _tail;

    private RecipeDoc(JsonObject root, string newLine, string tail)
    {
        Root = root;
        NewLine = newLine;
        _tail = tail;
    }

    public JsonObject Root { get; }
    public string NewLine { get; }
    public string Hash => HashOf(ToText());

    public static RecipeDoc Load(string text) =>
        PresetJson.Parse(text, "레시피") is JsonObject root
            ? new RecipeDoc(root, PresetJson.NewLineOf(text), PresetJson.TailOf(text))
            : throw new ToolError("레시피가 JSON 객체가 아닙니다.");

    /// <summary>새 레시피 파일. 기존 파일 대부분과 같은 CRLF로 쓴다.</summary>
    public static RecipeDoc FromRecipe(Recipe recipe) =>
        new(JsonSerializer.SerializeToNode(recipe, JsonStore.Options)!.AsObject(), "\r\n", "");

    public RecipeDoc Clone() => new(Root.DeepClone().AsObject(), NewLine, _tail);

    public string ToText() => PresetJson.Write(Root, NewLine, _tail);

    /// <summary>앱이 읽는 것과 같은 방식으로 읽는다. 앱이 조용히 빼 버릴 형식(소수 weight, 모르는 슬롯 종류 등)은 여기서 거절한다.</summary>
    public Recipe ToRecipe()
    {
        if (Root["id"]?.GetValueKind() != JsonValueKind.String || string.IsNullOrWhiteSpace(Root["id"]!.GetValue<string>())) throw new ToolError("레시피에 id가 없습니다.");
        try
        {
            var recipe = Root.Deserialize<Recipe>(JsonStore.Options) ?? throw new ToolError("레시피가 비어 있습니다.");
            if (recipe.Slots is null || recipe.Labels is null) throw new ToolError("레시피의 slots나 labels가 null입니다.");
            foreach (var s in recipe.Slots.OfType<RandomPoolSlot>())
                if (s.ChancePercent == RandomPoolSlot.UnparsedChance) throw new ToolError($"슬롯 '{s.Label}'의 chancePercent는 정수여야 합니다.");
            return recipe;
        }
        catch (Exception ex) when (ex is JsonException or NotSupportedException or InvalidOperationException)
        {
            throw new ToolError($"레시피 형식 오류 — {ex.Message} (weight·개수·확률은 정수만, 슬롯 type은 fixed·randomPool·alternative)");
        }
    }

    /// <summary>내용 해시. 줄바꿈 차이는 무시한다 — 앱이 저장하면서 LF를 CRLF로 바꾼 것만으로 "바뀜"이 되지 않게.</summary>
    public static string HashOf(string fileText) =>
        Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(fileText.Replace("\r\n", "\n"))))[..12].ToLowerInvariant();
}

/// <summary>pools.json의 글. 풀 하나를 바꿔도 다른 풀의 글자는 그대로다.</summary>
public sealed class PoolsDoc
{
    private readonly JsonArray _root;
    private readonly string _newLine;
    private readonly string _tail;

    private PoolsDoc(JsonArray root, string newLine, string tail)
    {
        _root = root;
        _newLine = newLine;
        _tail = tail;
    }

    public static PoolsDoc Load(string text) =>
        PresetJson.Parse(text, "pools.json") is JsonArray root
            ? new PoolsDoc(root, PresetJson.NewLineOf(text), PresetJson.TailOf(text))
            : throw new ToolError("pools.json이 목록이 아닙니다.");

    public JsonObject? Pool(string id) => IndexOf(id) is var i and >= 0 ? _root[i]!.AsObject() : null;

    public void Replace(string id, JsonObject pool)
    {
        int i = IndexOf(id);
        if (i < 0) throw new ToolError($"풀 '{id}'가 pools.json에 없습니다.");
        _root[i] = pool;
    }

    public void Add(JsonObject pool)
    {
        var id = pool["id"]!.GetValue<string>();
        if (IndexOf(id) >= 0) throw new ToolError($"풀 '{id}'가 이미 있습니다.");
        _root.Add((JsonNode)pool);
    }

    public void Remove(string id)
    {
        int i = IndexOf(id);
        if (i < 0) throw new ToolError($"풀 '{id}'가 pools.json에 없습니다.");
        _root.RemoveAt(i);
    }

    public string ToText() => PresetJson.Write(_root, _newLine, _tail);

    public static string HashOf(JsonObject pool) => RecipeDoc.HashOf(PresetJson.Write(pool, "\n", ""));

    private int IndexOf(string id)
    {
        for (int i = 0; i < _root.Count; i++)
            if (_root[i] is JsonObject o && o["id"]?.GetValueKind() == JsonValueKind.String && o["id"]!.GetValue<string>() == id) return i;
        return -1;
    }
}
