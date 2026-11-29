using System.Globalization;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;
using DanbooruTagGen.Core.Models;
using DanbooruTagGen.Core.Persistence;

namespace DanbooruTagGen.Mcp.Services;

/// <summary>초안 안의 풀 변경 하나. <see cref="BaseHash"/>가 null이면 새 풀.</summary>
public sealed class PoolChange
{
    public string Id { get; set; } = "";
    public string? BaseHash { get; set; }
    public string Json { get; set; } = "{}";

    [JsonIgnore] public Pool Pool => JsonSerializer.Deserialize<Pool>(Json, JsonStore.Options)!;
    [JsonIgnore] public JsonObject Node => JsonNode.Parse(Json)!.AsObject();
}

/// <summary>앱 감시 밖(AppData)에 두는 작업본. 반영하기 전까지 프리셋과 앱은 바뀌지 않는다.</summary>
public sealed class Draft
{
    public string Id { get; set; } = "";
    public string TargetId { get; set; } = "";
    public bool IsNew { get; set; }
    /// <summary>초안을 뜰 때 원본 파일의 해시(새 레시피면 null). 반영할 때 원본이 그대로인지 대조한다.</summary>
    public string? BaseHash { get; set; }
    /// <summary>초안을 뜰 때의 원본 글(새 레시피면 null). 반영이 거절될 때 무엇이 바뀌었는지 보여 주는 데 쓴다.</summary>
    public string? BaseText { get; set; }
    public string DocText { get; set; } = "";
    public List<PoolChange> PoolChanges { get; set; } = [];
    /// <summary>의도한 자연어라고 선언한 구절(정규화한 키).</summary>
    public List<string> NaturalPhrases { get; set; } = [];
    public string? CheckedHash { get; set; }
    public string? SampledHash { get; set; }
    public int? SampleSeed { get; set; }
    public DateTime CreatedAt { get; set; }
    public DateTime UpdatedAt { get; set; }

    [JsonIgnore] public RecipeDoc Doc => RecipeDoc.Load(DocText);
    [JsonIgnore] public string ContentHash =>
        RecipeDoc.HashOf(DocText + "\n" + string.Join("\n", PoolChanges.OrderBy(p => p.Id, StringComparer.Ordinal).Select(p => p.Id + p.Json)));
    [JsonIgnore] public bool IsChecked => CheckedHash != null && CheckedHash == ContentHash;
    [JsonIgnore] public bool IsSampled => SampledHash != null && SampledHash == ContentHash;

    /// <summary>이 초안을 반영했을 때의 풀들.</summary>
    public Dictionary<string, Pool> EffectivePools(IReadOnlyDictionary<string, Pool> pools)
    {
        var result = new Dictionary<string, Pool>(pools, StringComparer.Ordinal);
        foreach (var c in PoolChanges) result[c.Id] = c.Pool;
        return result;
    }
}

public sealed partial class DraftStore(McpPaths paths, WriteGate gate, Library library)
{
    private const string DiscardedFolder = "discarded", CommittedFolder = "committed";
    private static readonly JsonSerializerOptions Json = new()
    {
        WriteIndented = true, PropertyNamingPolicy = JsonNamingPolicy.CamelCase, Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
    };

    /// <summary>새 레시피 초안. slots를 주면 그대로 담되, 앱이 못 읽을 형식이면 만들지 않는다.</summary>
    public Draft New(string name, string category, JsonElement? slots)
    {
        if (string.IsNullOrWhiteSpace(name)) throw new ToolError("레시피 이름이 비었습니다.");
        using (gate.Lock())
        {
            var doc = RecipeDoc.FromRecipe(new Recipe { Id = NextRecipeId(), Name = name.Trim(), Category = category.Trim() });
            if (slots is { } given)
            {
                if (JsonNode.Parse(given.GetRawText()) is not JsonArray array) throw new ToolError("slots는 목록이어야 합니다.");
                doc.Root["slots"] = new JsonArray(array.Select(TypeFirst).ToArray());
            }
            var recipe = doc.ToRecipe();
            var lib = library.Get();
            foreach (var slot in recipe.Slots) SlotRules.Check(slot, lib.Pools, lib.BundledPoolIds);
            return Create(recipe.Id, isNew: true, baseHash: null, doc);
        }
    }

    /// <summary>기존 레시피의 초안. 앱 전용 레시피는 번들로 옮기는 새 레시피가 된다(id 유지).</summary>
    public Draft From(RecipeEntry entry)
    {
        if (entry.Path is null) return Create(entry.Recipe.Id, isNew: true, baseHash: null, RecipeDoc.FromRecipe(entry.Recipe));
        var text = File.ReadAllText(entry.Path);
        return Create(entry.Recipe.Id, isNew: false, RecipeDoc.HashOf(text), RecipeDoc.Load(text), text);
    }

    public Draft Get(string id) => Read(FileOf(id)) ?? throw new ToolError($"초안 '{id}'가 없습니다. 열린 초안: {string.Join(", ", List().Select(d => $"{d.Id}({d.TargetId})"))}");

    public IReadOnlyList<Draft> List() => ReadAll(paths.Sub("drafts"));

    public void Save(Draft draft)
    {
        draft.UpdatedAt = DateTime.Now;
        gate.WriteText(FileOf(draft.Id), JsonSerializer.Serialize(draft, Json));
    }

    /// <summary>잠근 뒤 다시 읽어 고친다. 점검처럼 오래 걸리는 일이 끝나고 표시를 남길 때, 그 사이의 편집을 덮지 않는다.</summary>
    public void Update(string id, Action<Draft> change)
    {
        using (gate.Lock())
        {
            var draft = Get(id);
            change(draft);
            Save(draft);
        }
    }

    /// <summary>버린 초안도 남겨 둔다 — 실수로 버린 것을 되찾고, 번호를 다시 쓰지 않기 위해.</summary>
    public void Discard(string id) => MoveTo(id, DiscardedFolder);

    /// <summary>반영한 초안을 열린 목록에서 뺀다.</summary>
    public void Archive(string id) => MoveTo(id, CommittedFolder);

    private void MoveTo(string id, string folder)
    {
        Get(id);
        gate.Move(FileOf(id), Path.Combine(paths.Sub("drafts"), folder, id + ".json"));
    }

    /// <summary>지금까지 쓰인 모든 번호(저장소·빌드 출력·시딩 장부·앱·휴지통·초안) 다음 번호. 지운 번호는 다시 쓰지 않는다 —
    /// 시딩 장부에 남은 id를 다시 쓰면 앱이 "사용자가 지운 것"으로 보고 넣지 않는다.</summary>
    public string NextRecipeId()
    {
        var lib = library.Get();
        var ids = lib.Recipes.Select(r => r.Recipe.Id)
            .Concat(lib.Settings.SeededIds)
            .Concat(paths.OutputDataDirs.Prepend(paths.DataDir).Select(d => Path.Combine(d, "presets", "recipes")).SelectMany(FileNames))
            .Concat(FileNames(paths.Sub("trash")))
            .Concat(new[] { "", DiscardedFolder, CommittedFolder }.SelectMany(f => ReadAll(Path.Combine(paths.Sub("drafts"), f))).Select(d => d.TargetId));
        int max = ids.Select(i => RecipeNumber().Match(i)).Where(m => m.Success).Select(m => int.Parse(m.Groups[1].Value, CultureInfo.InvariantCulture)).DefaultIfEmpty(0).Max();
        return $"preset-r-n{max + 1}";
    }

    private Draft Create(string targetId, bool isNew, string? baseHash, RecipeDoc doc, string? originalText = null)
    {
        if (!SafeId().IsMatch(targetId)) throw new ToolError($"파일 이름으로 쓸 수 없는 id입니다: {targetId}");
        doc.ToRecipe();
        var now = DateTime.Now;
        var draft = new Draft
        {
            Id = now.ToString("MMdd-HHmmss", CultureInfo.InvariantCulture) + "-" + Guid.NewGuid().ToString("N")[..4],
            TargetId = targetId, IsNew = isNew, BaseHash = baseHash, BaseText = originalText, DocText = originalText ?? doc.ToText(), CreatedAt = now,
        };
        Save(draft);
        return draft;
    }

    /// <summary>System.Text.Json은 다형 판별자(type)가 맨 앞에 있어야 읽는다.</summary>
    private static JsonNode? TypeFirst(JsonNode? node)
    {
        if (node is not JsonObject o) throw new ToolError("slots의 각 항목은 객체여야 합니다.");
        var copy = new JsonObject();
        if (o["type"] is { } type) copy["type"] = type.DeepClone();
        foreach (var (k, v) in o)
            if (k != "type") copy[k] = v?.DeepClone();
        return copy;
    }

    private static IEnumerable<string> FileNames(string dir) =>
        Directory.Exists(dir) ? Directory.EnumerateFiles(dir, "*.json", SearchOption.AllDirectories).Select(f => Path.GetFileNameWithoutExtension(f)) : [];

    private string FileOf(string id) => SafeId().IsMatch(id) ? Path.Combine(paths.Sub("drafts"), id + ".json") : throw new ToolError($"초안 id가 아닙니다: {id}");

    private static List<Draft> ReadAll(string dir) =>
        Directory.Exists(dir) ? Directory.EnumerateFiles(dir, "*.json").Select(Read).OfType<Draft>().OrderByDescending(d => d.UpdatedAt).ToList() : [];

    private static Draft? Read(string file)
    {
        try { return File.Exists(file) ? JsonSerializer.Deserialize<Draft>(File.ReadAllText(file), Json) : null; }
        catch (Exception ex) when (ex is JsonException or IOException) { return null; }
    }

    [GeneratedRegex(@"^preset-r-n(\d{1,9})")] private static partial Regex RecipeNumber();
    [GeneratedRegex(@"^[A-Za-z0-9_-]+$")] private static partial Regex SafeId();
}

/// <summary>슬롯 하나의 숫자·풀 참조 규칙.</summary>
public static class SlotRules
{
    public static void Check(Slot slot, IReadOnlyDictionary<string, Pool> pools, IReadOnlySet<string> bundledPoolIds)
    {
        Numbers(slot);
        foreach (var id in RecipeText.PoolIds(slot)) PoolExists(id, slot.Label, pools, bundledPoolIds);
    }

    public static void Numbers(Slot slot)
    {
        if (slot is RandomPoolSlot r)
        {
            if (r.ChancePercent is < 0 or > 100) throw new ToolError($"'{r.Label}' 발동 확률은 0~100 정수입니다: {r.ChancePercent}");
            if (r.MinCount < 0 || r.MaxCount < r.MinCount) throw new ToolError($"'{r.Label}' 개수 범위가 잘못됐습니다: {r.MinCount}~{r.MaxCount}");
        }
        if (slot is AlternativeSlot a && a.Groups.FirstOrDefault(g => g.Weight < 0) is { } bad)
            throw new ToolError($"'{a.Label}' 그룹 '{bad.Label}'의 가중치는 0 이상 정수입니다: {bad.Weight}");
    }

    public static void PoolExists(string id, string label, IReadOnlyDictionary<string, Pool> pools, IReadOnlySet<string> bundledPoolIds)
    {
        if (!pools.ContainsKey(id)) throw new ToolError($"'{label}'이 참조하는 풀이 없습니다: {id}");
        if (!bundledPoolIds.Contains(id)) throw new ToolError($"'{label}'이 참조하는 풀 {id}는 앱 안에서만 만든 풀이라 번들 레시피에서 쓸 수 없습니다. pool_new로 만드세요.");
    }
}
