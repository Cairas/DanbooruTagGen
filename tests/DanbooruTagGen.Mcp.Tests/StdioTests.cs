namespace DanbooruTagGen.Mcp.Tests;

public class StdioTests
{
    [Fact]
    public void KoreanRoundTrip()
    {
        using var t = new TestRepo();
        using var c = new StdioClient(t);
        var (isError, text) = c.Call("status", new { note = "형틀" });
        Assert.False(isError, text);
        Assert.Contains("형틀", text);
        Assert.Contains("저장소", text);
        Assert.All(c.Lines, l => Assert.StartsWith("{", l));
    }

    [Fact]
    public void KoreanRoundTrip_ThroughRunCmd()
    {
        using var t = new TestRepo();
        InstallFake(t);
        using var c = new StdioClient(t, "cmd.exe", "/c", Path.Combine(t.Home, "run.cmd"));
        var (isError, text) = c.Call("status", new { note = "형틀" });
        Assert.False(isError, text);
        Assert.Contains("형틀", text);
    }

    [Fact]
    public void RunCmd_NotInstalled_FailsOnStderr()
    {
        using var t = new TestRepo();
        File.Copy(Path.Combine(Path.GetDirectoryName(StdioClient.ServerExe)!, "run.cmd"), Path.Combine(t.Home, "run.cmd"));
        using var p = StdioClient.Start(t, "cmd.exe", "/c", Path.Combine(t.Home, "run.cmd"));
        p.StandardInput.Close();
        Assert.Equal("", p.StandardOutput.ReadToEnd());
        Assert.Contains("install.cmd", p.StandardError.ReadToEnd());
        p.WaitForExit();
        Assert.Equal(1, p.ExitCode);
    }

    [Fact]
    public void Rejection_ReachesClientAsIs()
    {
        using var t = new TestRepo();
        Directory.Delete(Path.Combine(t.Data, "presets"), true);
        using var c = new StdioClient(t);
        var (isError, text) = c.Call("status", new { });
        Assert.True(isError);
        Assert.StartsWith("저장소에 data", text);
    }

    /// <summary>설치된 모양(run.cmd + current.txt + bin\버전)을 흉내 낸다.</summary>
    internal static void InstallFake(TestRepo t)
    {
        var serverDir = Path.GetDirectoryName(StdioClient.ServerExe)!;
        File.Copy(Path.Combine(serverDir, "run.cmd"), Path.Combine(t.Home, "run.cmd"));
        TestRepo.Write(Path.Combine(t.Home, "current.txt"), "v1\r\n");
        Directory.CreateDirectory(Path.Combine(t.Home, "bin"));
        TestRepo.Junction(Path.Combine(t.Home, "bin", "v1"), serverDir);
    }
}
