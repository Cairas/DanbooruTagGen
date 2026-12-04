using System.Text;

namespace DanbooruTagGen.Mcp.Services;

/// <summary>서버에서 파일을 쓰는 유일한 통로.
/// <para>왜 하나로 모으나: "MCP를 어떻게 쓰든 git이 달라지지 않는다"와 "앱 소유 파일을 안 건드린다"를 도구마다 지키게 하면
/// 하나만 빠뜨려도 깨진다. 여기서 경로를 허용 목록과 대조하고, 나머지 코드는 File.Write 계열을 부르지 않는다.</para></summary>
public sealed class WriteGate(McpPaths paths)
{
    // 백신·검색 색인·편집기가 방금 쓴 파일을 1초 남짓 열고 있을 수 있다. 예전 3회 × 80ms(0.24초)로는 모자라
    // bin\Verify 사본 하나 때문에 반영이 통째로 실패했다(2026-12-04). 늘려 가며 기다려 합계 약 4초.
    private static readonly int[] RetryDelaysMs = [50, 100, 200, 300, 400, 500, 600, 800, 1000];
    private const string TempFolder = ".mcp-tmp";
    private static readonly UTF8Encoding Utf8 = new(false);

    /// <summary>임시 파일에 다 쓴 뒤 바꿔 끼운다. 실패하면 원본은 그대로다.</summary>
    public void WriteText(string path, string text)
    {
        var (full, root) = Check(path);
        var tempDir = root.TempDir ?? Path.GetDirectoryName(full)!;
        Directory.CreateDirectory(Path.GetDirectoryName(full)!);
        Directory.CreateDirectory(tempDir);
        var temp = Path.Combine(tempDir, Guid.NewGuid().ToString("N") + ".tmp");
        try
        {
            File.WriteAllText(temp, text, Utf8);
            Retry(full, () =>
            {
                if (File.Exists(full)) File.Replace(temp, full, null);
                else File.Move(temp, full);
            });
        }
        finally
        {
            if (File.Exists(temp)) File.Delete(temp);
            if (root.TempDir != null) RemoveIfEmpty(root.TempDir);
        }
    }

    /// <summary>로그용 덧붙이기. 서버 폴더에서만 된다 — 덧붙이기는 중간에 끊기면 반쪽이 남으므로 데이터 파일에는 쓰지 않는다.</summary>
    public void AppendLine(string path, string line)
    {
        var (full, root) = Check(path);
        if (!root.IsHome) throw new ToolError($"덧붙이기는 MCP 폴더에서만 됩니다: {full}");
        Directory.CreateDirectory(Path.GetDirectoryName(full)!);
        Retry(full, () =>
        {
            using var stream = new FileStream(full, FileMode.Append, FileAccess.Write, FileShare.Read);
            stream.Write(Utf8.GetBytes(line + "\n"));
        });
    }

    public void Move(string from, string to)
    {
        var (source, _) = Check(from);
        var (target, _) = Check(to);
        Directory.CreateDirectory(Path.GetDirectoryName(target)!);
        Retry(source, () => File.Move(source, target, overwrite: false));
    }

    public void Delete(string path)
    {
        var (full, _) = Check(path);
        Retry(full, () => File.Delete(full));
    }

    /// <summary>설치된 옛 버전 폴더를 지운다. 이름을 바꿔 보고 안 되면(실행 중) 손대지 않는다 —
    /// 그냥 지우면 아직 안 읽힌 DLL부터 사라져 돌고 있는 서버가 망가진다. 반환: 지웠는가.</summary>
    public bool TryRemoveVersion(string version)
    {
        var dir = Path.Combine(paths.Home, "bin", version);
        Check(Path.Combine(dir, "x"));
        var parked = dir + ".old";
        try
        {
            Directory.Move(dir, parked);
            Directory.Delete(parked, recursive: true);
            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return false;
        }
    }

    /// <summary>프로세스 사이 잠금. 같은 저장소를 여러 세션이 동시에 고치지 못하게 한다.</summary>
    public IDisposable Lock(int timeoutMs = 10000)
    {
        Directory.CreateDirectory(paths.Home);
        var file = Path.Combine(paths.Home, ".lock");
        var deadline = Environment.TickCount64 + timeoutMs;
        while (true)
        {
            try { return new FileStream(file, FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None); }
            catch (IOException) when (Environment.TickCount64 < deadline) { Thread.Sleep(50); }
            catch (IOException) { throw new ToolError("다른 세션이 쓰는 중입니다. 잠시 뒤 다시 시도해 주세요."); }
        }
    }

    /// <summary>내보내기 위치 확인. 저장소와 앱 데이터 안은 거절한다(git 흔적·앱 파일 훼손 방지). 폴더는 이미 있어야 한다.</summary>
    public void EnsureExportTarget(string fullPath)
    {
        var full = Qualify(fullPath);
        var dir = Path.GetDirectoryName(full)!;
        if (!Directory.Exists(dir)) throw new ToolError($"내보낼 폴더가 없습니다: {dir}");
        var resolved = ResolveLinks(dir);
        foreach (var forbidden in new[] { paths.RepoRoot, paths.AppDataDir }.OfType<string>())
            if (IsInside(full, forbidden) || IsInside(resolved, forbidden) || SamePath(resolved, forbidden))
                throw new ToolError($"저장소와 앱 데이터 안에는 내보내지 않습니다: {dir}");
    }

    private sealed record Root(string Path, bool IsFile, string? TempDir, bool IsHome);

    private IEnumerable<Root> Roots()
    {
        yield return new Root(paths.Home, false, null, true);
        if (paths.RepoRoot is null) yield break;
        foreach (var data in paths.OutputDataDirs.Prepend(paths.DataDir))
        {
            var presets = Path.Combine(data, "presets");
            var temp = Path.Combine(presets, TempFolder);
            yield return new Root(presets, false, temp, false);
            yield return new Root(Path.Combine(data, "conflicts.csv"), true, temp, false);
        }
    }

    private (string Full, Root Root) Check(string path)
    {
        var full = Qualify(path);
        var root = Roots().FirstOrDefault(r => r.IsFile ? SamePath(full, r.Path) : IsInside(full, r.Path))
            ?? throw new ToolError($"여기에는 쓰지 않습니다: {full} — 쓸 수 있는 곳은 MCP 폴더, data\\presets, data\\conflicts.csv와 그 빌드 출력뿐입니다.");
        // 허용 폴더 안의 링크가 밖을 가리키면 이름만 안쪽인 바깥 쓰기가 된다.
        for (var p = full; p.Length >= root.Path.Length; p = Path.GetDirectoryName(p)!)
        {
            FileSystemInfo info = Directory.Exists(p) ? new DirectoryInfo(p) : new FileInfo(p);
            if (info.Exists && info.LinkTarget != null) throw new ToolError($"링크를 거쳐 쓰지 않습니다: {p}");
            if (SamePath(p, root.Path)) break;
        }
        return (full, root);
    }

    private static string Qualify(string path)
    {
        if (string.IsNullOrWhiteSpace(path) || !Path.IsPathFullyQualified(path)) throw new ToolError($"전체 경로가 아닙니다: '{path}'");
        var full = Path.GetFullPath(path);
        if (full.IndexOf(':', 2) >= 0) throw new ToolError($"쓸 수 없는 경로입니다: {full}");
        return full;
    }

    private static string ResolveLinks(string dir)
    {
        // 드라이브 루트("C:\")는 링크가 될 수 없고, 물어보면 예외가 난다.
        for (var p = dir; Path.GetDirectoryName(p) != null; p = Path.GetDirectoryName(p)!)
            if (new DirectoryInfo(p).ResolveLinkTarget(returnFinalTarget: true) is { } target)
                return ResolveLinks(Path.GetFullPath(Path.Combine(target.FullName, Path.GetRelativePath(p, dir))));
        return dir;
    }

    private static bool SamePath(string a, string b) =>
        string.Equals(Path.TrimEndingDirectorySeparator(a), Path.TrimEndingDirectorySeparator(b), StringComparison.OrdinalIgnoreCase);

    private static bool IsInside(string path, string dir) =>
        path.StartsWith(Path.TrimEndingDirectorySeparator(dir) + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase);

    private static void RemoveIfEmpty(string dir)
    {
        try { if (Directory.Exists(dir) && !Directory.EnumerateFileSystemEntries(dir).Any()) Directory.Delete(dir); }
        catch (IOException) { /* 다른 세션이 막 쓰는 중 — 남겨도 git 제외 폴더다 */ }
    }

    /// <summary>앱이 막 읽는 순간의 짧은 잠금은 기다린다.</summary>
    private static void Retry(string path, Action action)
    {
        for (int attempt = 1; ; attempt++)
        {
            try { action(); return; }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                if (attempt > RetryDelaysMs.Length)
                    throw new ToolError($"파일을 쓸 수 없습니다: {path} — {ex.Message} (다른 프로그램이 이 파일을 열고 있습니다. 잠시 뒤 다시 반영하면 됩니다.)");
                Thread.Sleep(RetryDelaysMs[attempt - 1]);
            }
        }
    }
}
