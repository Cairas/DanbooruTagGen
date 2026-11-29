using System.Diagnostics;
using System.Text;
using System.Text.Json;
using DanbooruTagGen.Mcp.Services;

namespace DanbooruTagGen.Mcp.Tests;

/// <summary>빌드된 서버를 실제 프로세스로 띄워 JSON-RPC로 말한다.</summary>
public sealed class StdioClient : IDisposable
{
    public static string ServerExe { get; } = Path.ChangeExtension(typeof(McpPaths).Assembly.Location, ".exe");
    private static readonly UTF8Encoding Utf8 = new(false);
    private readonly Process _p;
    private int _id;

    /// <summary>stdout에 나온 모든 줄.</summary>
    public List<string> Lines { get; } = new();
    public JsonElement Initialize { get; }

    public StdioClient(TestRepo t, string? fileName = null, params string[] args)
    {
        _p = Start(t, fileName ?? ServerExe, args);
        _p.ErrorDataReceived += (_, _) => { };
        _p.BeginErrorReadLine();
        Initialize = Request("initialize", new { protocolVersion = "2025-06-18", capabilities = new { }, clientInfo = new { name = "t", version = "1" } });
        Send(new { jsonrpc = "2.0", method = "notifications/initialized" });
    }

    public static Process Start(TestRepo t, string fileName, params string[] args)
    {
        var info = new ProcessStartInfo(fileName)
        {
            RedirectStandardInput = true, RedirectStandardOutput = true, RedirectStandardError = true, UseShellExecute = false,
            StandardInputEncoding = Utf8, StandardOutputEncoding = Utf8, StandardErrorEncoding = Utf8, CreateNoWindow = true,
        };
        foreach (var a in args) info.ArgumentList.Add(a);
        info.Environment["DTG_MCP_HOME"] = t.Home;
        info.Environment["DTG_APPDATA"] = t.AppData;
        info.Environment["DTG_REPO"] = t.Repo;
        return Process.Start(info)!;
    }

    public JsonElement Request(string method, object @params)
    {
        int id = ++_id;
        Send(new { jsonrpc = "2.0", id, method, @params });
        while (true)
        {
            var read = _p.StandardOutput.ReadLineAsync();
            if (!read.Wait(TimeSpan.FromSeconds(30))) throw new TimeoutException(method);
            var line = read.Result ?? throw new InvalidOperationException("서버가 끝남: " + method);
            Lines.Add(line);
            var doc = JsonDocument.Parse(line).RootElement;
            if (doc.TryGetProperty("id", out var got) && got.ValueKind == JsonValueKind.Number && got.GetInt32() == id) return doc.GetProperty("result");
        }
    }

    public (bool IsError, string Text) Call(string tool, object args)
    {
        var r = Request("tools/call", new { name = tool, arguments = args });
        var text = string.Join("\n", r.GetProperty("content").EnumerateArray().Select(c => c.GetProperty("text").GetString()));
        return (r.TryGetProperty("isError", out var e) && e.GetBoolean(), text);
    }

    private void Send(object message)
    {
        _p.StandardInput.WriteLine(JsonSerializer.Serialize(message));
        _p.StandardInput.Flush();
    }

    public void Dispose()
    {
        try
        {
            _p.StandardInput.Close();
            if (!_p.WaitForExit(5000)) _p.Kill(true);
        }
        catch (InvalidOperationException) { }
        catch (IOException) { }
        _p.Dispose();
    }
}
