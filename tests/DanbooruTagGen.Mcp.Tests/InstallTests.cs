using System.Text.Json;
using DanbooruTagGen.Mcp.Services;

namespace DanbooruTagGen.Mcp.Tests;

public class InstallTests
{
    [Fact]
    public void Finish_WritesConfigPointerAndLauncher()
    {
        using var t = new TestRepo();
        FakeVersion(t, "20260101-000000");
        Installer.Finish(t.Home, t.Repo, "20260101-000000");
        Assert.Equal("20260101-000000", File.ReadAllText(Path.Combine(t.Home, "current.txt")).Trim());
        Assert.True(File.Exists(Path.Combine(t.Home, "run.cmd")));
        using var doc = JsonDocument.Parse(File.ReadAllText(Path.Combine(t.Home, "config.json")));
        Assert.Equal(t.Repo, doc.RootElement.GetProperty("repoRoot").GetString());
        Assert.True(doc.RootElement.GetProperty("sourceStamp").GetDateTime() <= DateTime.UtcNow);
    }

    [Fact]
    public void Finish_BadRepo_KeepsPointer()
    {
        using var t = new TestRepo();
        FakeVersion(t, "old");
        Installer.Finish(t.Home, t.Repo, "old");
        FakeVersion(t, "new");
        Assert.Throws<ToolError>(() => Installer.Finish(t.Home, Path.Combine(t.Root, "없음"), "new"));
        Assert.Throws<ToolError>(() => Installer.Finish(t.Home, t.Repo, "없는 버전"));
        Assert.Equal("old", File.ReadAllText(Path.Combine(t.Home, "current.txt")).Trim());
    }

    [Fact]
    public void Finish_PrunesUnusedOldVersions_ButNotRunningOnes()
    {
        using var t = new TestRepo();
        foreach (var v in new[] { "20260101-000000", "20260102-000000", "20260103-000000", "20260104-000000", "20260105-000000" }) FakeVersion(t, v);
        var inUse = Path.Combine(t.Home, "bin", "20260101-000000", "DanbooruTagGen.Mcp.exe");
        using (new FileStream(inUse, FileMode.Open, FileAccess.Read, FileShare.Read))
            Installer.Finish(t.Home, t.Repo, "20260105-000000");
        var left = Directory.GetDirectories(Path.Combine(t.Home, "bin")).Select(Path.GetFileName).Order().ToArray();
        Assert.Equal(new[] { "20260101-000000", "20260103-000000", "20260104-000000", "20260105-000000" }, left);
        Assert.Equal(2, Directory.GetFiles(Path.Combine(t.Home, "bin", "20260101-000000")).Length);
    }

    private static void FakeVersion(TestRepo t, string version)
    {
        TestRepo.Write(Path.Combine(t.Home, "bin", version, "DanbooruTagGen.Mcp.exe"), "exe");
        TestRepo.Write(Path.Combine(t.Home, "bin", version, "run.cmd"), "@echo off\r\n");
    }
}
