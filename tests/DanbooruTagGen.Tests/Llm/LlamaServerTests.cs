using DanbooruTagGen.Llm;

namespace DanbooruTagGen.Tests.Llm;

public sealed class LlamaServerTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "dtg-llama-" + Guid.NewGuid().ToString("N"));

    public LlamaServerTests() => Directory.CreateDirectory(_dir);

    public void Dispose()
    {
        try { Directory.Delete(_dir, recursive: true); } catch (IOException) { }
    }

    [Fact]
    public void BuildArguments_PagePhase()
    {
        var args = LlamaServer.BuildArguments(new LlamaServerOptions(@"C:\x\llama-server.exe", @"C:\m dir\model.gguf", @"C:\m dir\proj.gguf",
            4096, TextOnly: false, @"C:\log.txt"), 5123);
        Assert.Contains("-m \"C:\\m dir\\model.gguf\"", args);
        Assert.Contains("--mmproj \"C:\\m dir\\proj.gguf\"", args);
        Assert.Contains("-ngl 99", args);
        Assert.Contains("-c 4096", args);
        Assert.Contains("--host 127.0.0.1", args);
        Assert.Contains("--port 5123", args);
        Assert.Contains("--no-webui", args);
        Assert.DoesNotContain("-ctk", args);
    }

    [Fact]
    public void BuildArguments_TextPhase()
    {
        var args = LlamaServer.BuildArguments(new LlamaServerOptions("s.exe", "m.gguf", "p.gguf", 16384, TextOnly: true, "log.txt"), 5124);
        Assert.DoesNotContain("--mmproj", args);
        Assert.Contains("-c 16384 -fa on -ctk q8_0 -ctv q8_0 -np 8 -kvu", args);
    }

    [Fact]
    public void BuildArguments_Extra()
    {
        var args = LlamaServer.BuildArguments(new LlamaServerOptions("s.exe", "m.gguf", "p.gguf", 4096, TextOnly: false, "log.txt", Extra: ["--reasoning", "off"]), 5125);
        Assert.Contains("--reasoning off --host 127.0.0.1", args);
    }

    [Fact]
    public async Task Start_ExitsEarly_ThrowsWithLogTail()
    {
        var exe = Path.Combine(_dir, "fake-server.cmd");
        File.WriteAllText(exe, "@echo loading model\r\n@echo boom: cuda error\r\n@exit /b 1\r\n");
        var log = Path.Combine(_dir, "server.log");
        var options = new LlamaServerOptions(exe, "m.gguf", null, 4096, TextOnly: true, log);

        var started = DateTime.UtcNow;
        var ex = await Assert.ThrowsAsync<LlamaServerException>(() => LlamaServer.StartAsync(options, TimeSpan.FromSeconds(30), CancellationToken.None));

        Assert.Contains("boom: cuda error", ex.Message);
        Assert.True(DateTime.UtcNow - started < TimeSpan.FromSeconds(10));
        Assert.Contains("boom", File.ReadAllText(log));
    }

    [Fact]
    public async Task Start_MissingExe_ThrowsServerException()
    {
        var options = new LlamaServerOptions(Path.Combine(_dir, "nope.exe"), "m.gguf", null, 4096, TextOnly: true, Path.Combine(_dir, "l.log"));
        await Assert.ThrowsAsync<LlamaServerException>(() => LlamaServer.StartAsync(options, TimeSpan.FromSeconds(5), CancellationToken.None));
    }
}
