using System.ComponentModel;
using DanbooruTagGen.Mcp.Services;
using ModelContextProtocol.Server;

namespace DanbooruTagGen.Mcp.Tools;

[McpServerToolType]
public sealed class StatusTools(McpPaths paths)
{
    [McpServerTool(Name = "status", ReadOnly = true), Description("지금 상태(진행 중인 작업, 저장소, 서버). 세션을 시작하거나 대화가 압축된 뒤 가장 먼저 부른다.")]
    public string Status([Description("메모")] string? note = null) =>
        $"저장소: {paths.RequireRepo()}\nMCP 폴더: {paths.Home}" + (note is null ? "" : $"\n메모: {note}");
}
