using ModelContextProtocol;

namespace DanbooruTagGen.Mcp.Services;

/// <summary>도구가 거절할 때 쓰는 예외. <see cref="McpException"/>이라야 메시지가 그대로 에이전트에게 전달된다
/// (다른 예외는 SDK가 내용을 가린다). 메시지는 "무엇이 막혔나 + 고칠 방법".</summary>
public sealed class ToolError(string message) : McpException(message);
