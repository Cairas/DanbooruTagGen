using System.Text;
using DanbooruTagGen.Mcp.Services;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

// stdout은 MCP 프로토콜 전용이다. 로그는 전부 stderr로 보낸다.
var utf8 = new UTF8Encoding(false);
Console.OutputEncoding = utf8;
Console.InputEncoding = utf8;

var builder = Host.CreateApplicationBuilder();
builder.Logging.ClearProviders();
builder.Logging.AddConsole(o => o.LogToStandardErrorThreshold = LogLevel.Trace);
builder.Logging.SetMinimumLevel(LogLevel.Warning);
builder.Services.AddSingleton(McpPaths.FromEnvironment());
builder.Services.AddMcpServer(o => o.ServerInfo = new() { Name = "danbooru", Version = "1.0" })
    .WithStdioServerTransport()
    .WithToolsFromAssembly();
await builder.Build().RunAsync();
return 0;
