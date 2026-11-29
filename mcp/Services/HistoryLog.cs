using System.Globalization;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace DanbooruTagGen.Mcp.Services;

/// <summary>파일 하나의 변경. 글은 저장소 파일 전체이고, null은 파일이 없음(새로 만듦·지움)을 뜻한다.
/// RelPath는 data 폴더 기준이다(저장소와 빌드 출력이 같은 구조라 한 값으로 양쪽을 가리킨다).</summary>
public sealed record FileChange(string Kind, string Id, string RelPath, string? Before, string? After)
{
    public const string Recipe = "recipe", Pools = "pools", Conflicts = "conflicts";
    public const string PoolsPath = "presets/pools.json", ConflictsPath = "conflicts.csv";
}

public enum BatchStatus { Pending, Done, RolledBack }

public sealed record BatchItem(string Kind, string Id, string RelPath, bool HasBefore, bool HasAfter);

public sealed class Batch
{
    public string Id { get; set; } = "";
    public DateTime At { get; set; }
    public string Tool { get; set; } = "";
    public string? Work { get; set; }
    public BatchStatus Status { get; set; }
    public bool Undone { get; set; }
    /// <summary>이 배치가 되돌린 배치.</summary>
    public string? UndoOf { get; set; }
    public List<BatchItem> Items { get; set; } = [];
}

/// <summary>반영 기록(history/{배치}). 쓰기 전에 이전·이후 글을 먼저 남기므로, 도중에 죽어도 되돌릴 수 있다.
/// 프리셋은 git에 없어서 이 기록이 유일한 되돌리기 길이다.</summary>
public sealed class HistoryLog(McpPaths paths, WriteGate gate)
{
    private static readonly JsonSerializerOptions Json = new()
    {
        WriteIndented = true, PropertyNamingPolicy = JsonNamingPolicy.CamelCase, Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
        Converters = { new JsonStringEnumConverter() },
    };

    public Batch Begin(string tool, string? work, IReadOnlyList<FileChange> changes, string? undoOf = null)
    {
        var now = DateTime.Now;
        var batch = new Batch
        {
            Id = now.ToString("yyyyMMdd-HHmmss-fff", CultureInfo.InvariantCulture) + "-" + Guid.NewGuid().ToString("N")[..4],
            At = now, Tool = tool, Work = work, Status = BatchStatus.Pending, UndoOf = undoOf,
            Items = changes.Select(c => new BatchItem(c.Kind, c.Id, c.RelPath, c.Before != null, c.After != null)).ToList(),
        };
        for (int i = 0; i < changes.Count; i++)
        {
            if (changes[i].Before is { } before) gate.WriteText(FileOf(batch.Id, $"{i}.before"), before);
            if (changes[i].After is { } after) gate.WriteText(FileOf(batch.Id, $"{i}.after"), after);
        }
        Save(batch);
        return batch;
    }

    public void Save(Batch batch) => gate.WriteText(FileOf(batch.Id, "batch.json"), JsonSerializer.Serialize(batch, Json));

    public Batch Get(string id) => TryRead(id) ?? throw new ToolError($"기록 '{id}'가 없습니다. history로 확인하세요.");

    /// <summary>최신순. id를 주면 그 레시피·풀 파일을 건드린 것만.</summary>
    public IReadOnlyList<Batch> List(string? id, int limit)
    {
        var dir = paths.Sub("history");
        if (!Directory.Exists(dir)) return [];
        return Directory.EnumerateDirectories(dir).Select(d => Path.GetFileName(d)!).OrderByDescending(n => n, StringComparer.Ordinal)
            .Select(TryRead).OfType<Batch>().Where(b => id == null || b.Items.Any(i => i.Id == id || i.Id == "preset-r-" + id)).Take(limit).ToList();
    }

    /// <summary>쓰는 도중 끊긴 배치.</summary>
    public IReadOnlyList<Batch> Pending() => List(null, int.MaxValue).Where(b => b.Status == BatchStatus.Pending && !b.Undone).ToList();

    public IReadOnlyList<FileChange> Changes(Batch batch) => batch.Items.Select((item, i) => new FileChange(item.Kind, item.Id, item.RelPath,
        item.HasBefore ? File.ReadAllText(FileOf(batch.Id, $"{i}.before")) : null,
        item.HasAfter ? File.ReadAllText(FileOf(batch.Id, $"{i}.after")) : null)).ToList();

    private Batch? TryRead(string id)
    {
        if (id.Length == 0 || id.Any(c => !char.IsAsciiLetterOrDigit(c) && c != '-')) return null;
        var file = FileOf(id, "batch.json");
        try { return File.Exists(file) ? JsonSerializer.Deserialize<Batch>(File.ReadAllText(file), Json) : null; }
        catch (Exception ex) when (ex is JsonException or IOException) { return null; }
    }

    private string FileOf(string id, string name) => Path.Combine(paths.Sub("history"), id, name);
}
