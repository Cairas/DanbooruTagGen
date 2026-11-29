using System.Text.Encodings.Web;
using System.Text.Json;

namespace DanbooruTagGen.Mcp.Services;

public sealed record TrashItem(string Batch, string RecipeId, string Name, string RelPath, DateTime At, string File);

/// <summary>지운 레시피(trash/{배치}/{파일}). 지우기 전에 먼저 넣는다.</summary>
public sealed class Trash(McpPaths paths, WriteGate gate)
{
    private const string MetaExtension = ".meta";
    private static readonly JsonSerializerOptions Json = new() { WriteIndented = true, Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping };

    public void Put(string batch, FileChange deletion)
    {
        var file = FileOf(batch, deletion.RelPath);
        var name = RecipeDoc.Load(deletion.Before!).Root["name"]?.ToString() ?? "";
        gate.WriteText(file, deletion.Before!);
        gate.WriteText(file + MetaExtension, JsonSerializer.Serialize(new TrashItem(batch, deletion.Id, name, deletion.RelPath, DateTime.Now, file), Json));
    }

    public void Remove(string batch, string relPath)
    {
        foreach (var f in new[] { FileOf(batch, relPath), FileOf(batch, relPath) + MetaExtension })
            if (File.Exists(f)) gate.Delete(f);
    }

    /// <summary>최근에 지운 순.</summary>
    public IReadOnlyList<TrashItem> List()
    {
        var dir = paths.Sub("trash");
        if (!Directory.Exists(dir)) return [];
        return Directory.EnumerateFiles(dir, "*" + MetaExtension, SearchOption.AllDirectories).Select(Read).OfType<TrashItem>()
            .Where(t => File.Exists(t.File)).OrderByDescending(t => t.At).ToList();
    }

    private static TrashItem? Read(string meta)
    {
        try
        {
            // 폴더를 옮겨도 되도록 파일 위치는 적힌 값이 아니라 메타 파일 옆을 쓴다.
            return JsonSerializer.Deserialize<TrashItem>(File.ReadAllText(meta), Json) is { } item ? item with { File = meta[..^MetaExtension.Length] } : null;
        }
        catch (Exception ex) when (ex is JsonException or IOException) { return null; }
    }

    private string FileOf(string batch, string relPath) => Path.Combine(paths.Sub("trash"), batch, Path.GetFileName(relPath));
}
