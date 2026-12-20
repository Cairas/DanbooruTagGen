using System.Globalization;
using System.IO.Compression;
using System.Text.Json;

namespace DanbooruTagGen.Core.Persistence;

/// <summary>읽을 수 없는 사용자 데이터 파일. <see cref="Good"/>: 그 파일이 멀쩡히 든 가장 최근 백업(없으면 null).</summary>
public sealed record BrokenDataFile(string Name, string Reason, BackupEntry? Good);

/// <summary>앱이 데이터를 읽기 전에 파일이 멀쩡한지 보고, 손상됐으면 백업에서 그 파일만 되살린다.
/// <para>왜: <see cref="JsonStore.LoadOrDefault{T}"/>는 손상된 파일을 말없이 빈 값으로 돌려준다. 그대로 켜지면 다음 자동 저장이
/// 빈 목록을 덮어써서, 백업이 있어도 모른 채 쓰다가 오래된 백업이 지워질 수 있었다.</para></summary>
public static class DataRepair
{
    /// <summary>읽을 수 없는 파일들. 파일이 없는 것은 문제가 아니다(처음 실행). 잠긴 파일의 IOException은 그대로 올린다.</summary>
    /// <param name="types">파일 이름 → 저장된 형식.</param>
    public static IReadOnlyList<BrokenDataFile> Find(string dataDir, string backupDir, IReadOnlyDictionary<string, Type> types)
    {
        var broken = new List<BrokenDataFile>();
        IReadOnlyList<BackupEntry>? backups = null;
        foreach (var (name, type) in types)
        {
            var path = Path.Combine(dataDir, name);
            if (!File.Exists(path) || ProblemOf(JsonStore.ReadWithRetry(path), type) is not { } reason) continue;
            backups ??= BackupStore.List(backupDir);
            broken.Add(new BrokenDataFile(name, reason, backups.FirstOrDefault(b => IsGoodIn(b.Path, name, type))));
        }
        return broken;
    }

    /// <summary>손상된 파일을 옆 이름으로 치우고 백업의 것으로 바꾼다. 반환: 치워 둔 파일 경로.</summary>
    public static string RestoreFromBackup(BrokenDataFile file, string dataDir, DateTime now)
    {
        if (file.Good is not { } backup) throw new InvalidOperationException($"{file.Name}: 되살릴 백업이 없습니다.");
        var tmp = Path.Combine(dataDir, file.Name + ".restore-tmp");
        using (var zip = ZipFile.OpenRead(backup.Path))
            zip.GetEntry(file.Name)!.ExtractToFile(tmp, overwrite: true);   // 다 푼 다음에 원본을 치운다 — 풀다 실패하면 아무것도 안 바뀐다
        var aside = SetAside(dataDir, file.Name, now);
        File.Move(tmp, Path.Combine(dataDir, file.Name));
        return aside;
    }

    /// <summary>손상된 파일을 "이름.broken-시각"으로 옮긴다(덮어써지지 않게 남겨 둔다). 반환: 옮긴 경로.</summary>
    public static string SetAside(string dataDir, string name, DateTime now)
    {
        var aside = Path.Combine(dataDir, $"{name}.broken-{now.ToString("yyyyMMdd-HHmmss", CultureInfo.InvariantCulture)}");
        File.Move(Path.Combine(dataDir, name), aside, overwrite: true);
        return aside;
    }

    private static bool IsGoodIn(string zipPath, string name, Type type)
    {
        try
        {
            using var zip = ZipFile.OpenRead(zipPath);
            if (zip.GetEntry(name) is not { } entry) return false;
            using var reader = new StreamReader(entry.Open());
            return ProblemOf(reader.ReadToEnd(), type) is null;
        }
        catch (Exception ex) when (ex is IOException or InvalidDataException or UnauthorizedAccessException) { return false; }
    }

    private static string? ProblemOf(string json, Type type)
    {
        try { return JsonSerializer.Deserialize(json, type, JsonStore.Options) is null ? "내용이 비어 있습니다." : null; }
        // NotSupportedException: 슬롯의 type 표시가 빠진 경우 등.
        catch (Exception ex) when (ex is JsonException or NotSupportedException) { return ex.Message; }
    }
}
