using System.Text.Json;

namespace DanbooruTagGen.Mcp.Services;

/// <summary>서버가 다루는 모든 경로의 단일 출처.
/// <para>저장소 위치는 설치할 때 기록한 것(또는 DTG_REPO)만 쓴다. 현재 폴더로 추측하면 다른 저장소에서 켰을 때
/// 엉뚱한 data/presets를 고칠 수 있다.</para></summary>
public sealed class McpPaths
{
    public const string HomeVariable = "DTG_MCP_HOME";
    public const string AppDataVariable = "DTG_APPDATA";
    public const string RepoVariable = "DTG_REPO";

    public McpPaths(string home, string appDataDir, string? repoRoot)
    {
        Home = Path.GetFullPath(home);
        AppDataDir = Path.GetFullPath(appDataDir);
        RepoRoot = string.IsNullOrWhiteSpace(repoRoot) ? null : Path.TrimEndingDirectorySeparator(Path.GetFullPath(repoRoot));
    }

    public static McpPaths FromEnvironment(Func<string, string?>? get = null)
    {
        get ??= Environment.GetEnvironmentVariable;
        var appData = NonEmpty(get(AppDataVariable))
            ?? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "DanbooruTagGen");
        var home = NonEmpty(get(HomeVariable)) ?? Path.Combine(appData, "mcp");
        return new McpPaths(home, appData, NonEmpty(get(RepoVariable)) ?? ReadConfiguredRepo(Path.Combine(home, "config.json")));
    }

    /// <summary>서버 전용 폴더(초안·작업 기록·백업 등). 앱 AppData 안에 있지만 앱 파일과 섞이지 않는다.</summary>
    public string Home { get; }
    /// <summary>앱 사용자 데이터 폴더. 서버는 여기(Home 제외)를 읽기만 한다.</summary>
    public string AppDataDir { get; }
    public string? RepoRoot { get; }

    public string ConfigFile => Path.Combine(Home, "config.json");
    public string DataDir => Path.Combine(RequireRepo(), "data");
    public string PresetsDir => Path.Combine(DataDir, "presets");
    public string PoolsFile => Path.Combine(PresetsDir, "pools.json");
    public string RecipesDir => Path.Combine(PresetsDir, "recipes");
    public string ConflictsFile => Path.Combine(DataDir, "conflicts.csv");
    public string RequiresFile => Path.Combine(DataDir, "requires.csv");
    public string TokenizersDir => Path.Combine(DataDir, "tokenizers");

    /// <summary>태그 사전 병합 순서 — 앱(AppPaths.BundledCsvFiles)과 같아야 빈도·분류가 같게 나온다.</summary>
    public IReadOnlyList<string> CsvFiles =>
        new[] { "danbooru_tags.csv", "danbooru.csv", "extra-quality-tags.csv", "ko-aliases.csv", "ko-categories.csv", "ko-nsfw.csv" }
            .Select(f => Path.Combine(DataDir, f)).ToList();

    /// <summary>앱이 실제로 읽는 빌드 출력의 data 폴더들. 프리셋이 한 번도 복사되지 않은 출력은 뺀다.</summary>
    public IReadOnlyList<string> OutputDataDirs
    {
        get
        {
            var bin = Path.Combine(RequireRepo(), "src", "DanbooruTagGen.App", "bin");
            if (!Directory.Exists(bin)) return Array.Empty<string>();
            return Directory.EnumerateDirectories(bin)
                .SelectMany(config => Directory.EnumerateDirectories(config, "net*"))
                .Select(tfm => Path.Combine(tfm, "data"))
                .Where(d => Directory.Exists(Path.Combine(d, "presets")))
                .OrderBy(d => d, StringComparer.OrdinalIgnoreCase).ToList();
        }
    }

    public string Sub(string folder) => Path.Combine(Home, folder);
    public string AppFile(string name) => Path.Combine(AppDataDir, name);

    /// <summary>저장소 루트. 기록이 없거나 프리셋 폴더가 없으면 거절한다.</summary>
    public string RequireRepo()
    {
        if (RepoRoot is null)
            throw new ToolError("저장소 위치를 모릅니다. 저장소의 mcp\\install.cmd를 실행해 주세요.");
        if (!Directory.Exists(Path.Combine(RepoRoot, "data", "presets", "recipes")))
            throw new ToolError($"저장소에 data\\presets\\recipes가 없습니다: {RepoRoot} — 위치가 바뀌었으면 mcp\\install.cmd를 다시 실행해 주세요.");
        return RepoRoot;
    }

    private static string? NonEmpty(string? s) => string.IsNullOrWhiteSpace(s) ? null : s;

    private static string? ReadConfiguredRepo(string configFile)
    {
        if (!File.Exists(configFile)) return null;
        try
        {
            using var doc = JsonDocument.Parse(File.ReadAllText(configFile));
            return doc.RootElement.TryGetProperty("repoRoot", out var v) ? NonEmpty(v.GetString()) : null;
        }
        catch (Exception ex) when (ex is IOException or JsonException or UnauthorizedAccessException)
        {
            return null;
        }
    }
}
