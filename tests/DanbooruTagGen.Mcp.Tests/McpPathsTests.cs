using DanbooruTagGen.Mcp.Services;

namespace DanbooruTagGen.Mcp.Tests;

public class McpPathsTests
{
    [Fact]
    public void NoRepo_RequireRepoThrows()
    {
        using var t = new TestRepo();
        var ex = Assert.Throws<ToolError>(() => new McpPaths(t.Home, t.AppData, null).RequireRepo());
        Assert.Contains("install.cmd", ex.Message);
    }

    [Fact]
    public void RepoWithoutPresets_RequireRepoThrows()
    {
        using var t = new TestRepo();
        var empty = Directory.CreateDirectory(Path.Combine(t.Root, "빈 폴더")).FullName;
        Assert.Throws<ToolError>(() => new McpPaths(t.Home, t.AppData, empty).RequireRepo());
    }

    [Fact]
    public void OutputDirs_OnlyWithPresets()
    {
        using var t = new TestRepo();
        Assert.Equal(new[] { t.Output }, t.Paths.OutputDataDirs);
    }

    [Fact]
    public void FromEnvironment_ReadsRepoFromConfig()
    {
        using var t = new TestRepo();
        TestRepo.Write(Path.Combine(t.Home, "config.json"), System.Text.Json.JsonSerializer.Serialize(new { repoRoot = t.Repo }));
        var env = new Dictionary<string, string?> { ["DTG_MCP_HOME"] = t.Home, ["DTG_APPDATA"] = t.AppData };
        Assert.Equal(t.Repo, McpPaths.FromEnvironment(k => env.GetValueOrDefault(k)).RepoRoot);
    }

    [Fact]
    public void FromEnvironment_NeverGuessesFromCurrentFolder()
    {
        using var t = new TestRepo();
        var env = new Dictionary<string, string?> { ["DTG_MCP_HOME"] = t.Home, ["DTG_APPDATA"] = t.AppData };
        Assert.Null(McpPaths.FromEnvironment(k => env.GetValueOrDefault(k)).RepoRoot);
    }
}
