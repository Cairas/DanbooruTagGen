using System.Text.Json;
using ModelContextProtocol.Protocol;
using ModelContextProtocol.Server;

namespace DanbooruTagGen.Mcp.Services;

/// <summary>모든 도구 호출을 감싼다: 기록을 남기고, 거절 이유를 앞머리 없이 그대로 돌려준다.
/// 예상 못한 예외도 종류와 메시지를 알려 준다 — 가려지면 에이전트가 이유를 지어낸다.</summary>
public static class CallFilter
{
    public static McpRequestHandler<CallToolRequestParams, CallToolResult> Wrap(McpRequestHandler<CallToolRequestParams, CallToolResult> next) =>
        async (context, cancellationToken) =>
        {
            var log = (CallLog)context.Services!.GetService(typeof(CallLog))!;
            var tool = context.Params?.Name ?? "?";
            var args = JsonSerializer.Serialize(context.Params?.Arguments, LogJson);
            try
            {
                var result = await next(context, cancellationToken);
                log.Add(tool, args, result.IsError == true ? "error" : "ok");
                return result;
            }
            catch (ToolError ex)
            {
                log.Add(tool, args, "거절: " + ex.Message);
                return Error(ex.Message);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                log.Add(tool, args, $"오류: {ex}");
                return Error($"예상하지 못한 오류 — {ex.GetType().Name}: {ex.Message}");
            }
        };

    private static readonly JsonSerializerOptions LogJson = new() { Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping };

    private static CallToolResult Error(string message)
    {
        if (message.Length > Reply.Chars) message = message[..Reply.Chars] + "…";
        return new CallToolResult { IsError = true, Content = [new TextContentBlock { Text = message }] };
    }
}
