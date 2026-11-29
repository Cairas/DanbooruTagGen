using System.Text;
using DanbooruTagGen.Mcp.Services;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

// stdout은 MCP 프로토콜 전용이다. 로그는 전부 stderr로 보낸다.
var utf8 = new UTF8Encoding(false);
Console.OutputEncoding = utf8;
Console.InputEncoding = utf8;

if (args is ["--finish-install", var repoRoot, var version])
{
    try { Installer.Finish(McpPaths.FromEnvironment().Home, repoRoot, version); return 0; }
    catch (ToolError ex) { Console.Error.WriteLine(ex.Message); return 1; }
}

var paths = McpPaths.FromEnvironment();
var gate = new WriteGate(paths);

// 세션 시작·압축 훅이 부른다. 저장소나 태그 사전 없이도 빠르게 끝나야 하고, 실패해도 세션을 막지 않는다.
if (args is ["--brief"])
{
    Console.Out.Write(new WorkLog(paths, gate).Brief());
    return 0;
}

if (args is ["--import-rules", ..])
{
    try
    {
        var report = new RuleImporter(paths, gate).Run(args.Contains("--force"));
        Console.Out.WriteLine($"옮김 {report.Imported}개 · 통째로 뺌 {report.Excluded.Count}개 · 문단만 뺌 {report.Trimmed.Count}곳 · 제목 겹침 {report.Duplicates.Count}개 — {Path.Combine(paths.Sub("reports"), "import-excluded.md")}");
        return 0;
    }
    catch (ToolError ex) { Console.Error.WriteLine(ex.Message); return 1; }
}

var callLog = new CallLog(gate, paths);
callLog.Prune(DateTime.Now);

var builder = Host.CreateApplicationBuilder();
builder.Logging.ClearProviders();
builder.Logging.AddConsole(o => o.LogToStandardErrorThreshold = LogLevel.Trace);
builder.Logging.SetMinimumLevel(LogLevel.Warning);
builder.Services
    .AddSingleton(paths)
    .AddSingleton(gate)
    .AddSingleton(callLog)
    .AddSingleton<Library>()
    .AddSingleton<RuleBook>()
    .AddSingleton<CheckRunner>()
    .AddSingleton<SampleRunner>()
    .AddSingleton<DraftStore>()
    .AddSingleton<DraftEditor>()
    .AddSingleton<DraftGate>()
    .AddSingleton<HistoryLog>()
    .AddSingleton<Trash>()
    .AddSingleton<Publisher>()
    .AddSingleton<DraftCommitter>()
    .AddSingleton<Remover>()
    .AddSingleton<ConflictEditor>()
    .AddSingleton<BulkEditor>()
    .AddSingleton(new ConfirmTokens())
    .AddSingleton<WorkLog>()
    .AddSingleton<IFooter>(s => s.GetRequiredService<WorkLog>())
    .AddSingleton<Reply>();
builder.Services.AddMcpServer(o =>
    {
        o.ServerInfo = new() { Name = "danbooru", Version = "1.0" };
        o.ServerInstructions = new RuleBook(paths, gate).Core;
    })
    .WithStdioServerTransport()
    .WithRequestFilters(f => f.AddCallToolFilter(CallFilter.Wrap))
    .WithToolsFromAssembly();
await builder.Build().RunAsync();
return 0;
