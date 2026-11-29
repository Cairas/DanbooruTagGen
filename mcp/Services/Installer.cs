using System.Text.Json;

namespace DanbooruTagGen.Mcp.Services;

/// <summary>install.cmd의 마지막 단계. 게시가 끝난 새 실행본이 자기 자신을 등록한다.
/// current.txt를 맨 마지막에 바꾸므로 앞 단계가 실패하면 이전 버전이 그대로 쓰인다.</summary>
public static class Installer
{
    private const int KeepOldVersions = 2;

    public static void Finish(string home, string repoRoot, string version)
    {
        var paths = new McpPaths(home, Path.GetDirectoryName(Path.GetFullPath(home))!, repoRoot);
        var repo = paths.RequireRepo();
        var versionDir = Path.Combine(paths.Home, "bin", version);
        if (!File.Exists(Path.Combine(versionDir, "DanbooruTagGen.Mcp.exe")))
            throw new ToolError($"설치할 실행본이 없습니다: {versionDir}");

        var gate = new WriteGate(paths);
        gate.WriteText(paths.ConfigFile, JsonSerializer.Serialize(new { repoRoot = repo, sourceStamp = SourceStamp(repo) }));
        gate.WriteText(Path.Combine(paths.Home, "run.cmd"), File.ReadAllText(Path.Combine(versionDir, "run.cmd")));
        gate.WriteText(Path.Combine(paths.Home, "current.txt"), version + "\r\n");

        var old = Directory.GetDirectories(Path.Combine(paths.Home, "bin")).Select(d => Path.GetFileName(d)!)
            .Where(v => v != version && !v.EndsWith(".old", StringComparison.Ordinal))
            .OrderByDescending(v => v, StringComparer.Ordinal).Skip(KeepOldVersions).ToList();
        foreach (var v in old) gate.TryRemoveVersion(v);
    }

    /// <summary>서버를 이루는 소스의 가장 늦은 수정 시각(UTC). 설치본이 낡았는지 판단하는 데 쓴다.</summary>
    public static DateTime SourceStamp(string repoRoot) =>
        new[] { Path.Combine(repoRoot, "mcp"), Path.Combine(repoRoot, "src", "DanbooruTagGen.Core") }
            .Where(Directory.Exists)
            .SelectMany(d => Directory.EnumerateFiles(d, "*", SearchOption.AllDirectories))
            .Where(f => Path.GetExtension(f) is ".cs" or ".csproj" or ".md" or ".cmd")
            .Where(f => !Path.GetRelativePath(repoRoot, f).Split(Path.DirectorySeparatorChar).Any(p => p is "bin" or "obj"))
            .Select(File.GetLastWriteTimeUtc)
            .DefaultIfEmpty(DateTime.UnixEpoch)
            .Max();
}
