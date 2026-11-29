using System.ComponentModel;
using DanbooruTagGen.Mcp.Services;
using ModelContextProtocol.Server;

namespace DanbooruTagGen.Mcp.Tools;

[McpServerToolType]
public sealed class SafetyTools(HistoryLog history, Publisher publisher, Reply reply)
{
    [McpServerTool(Name = "history", ReadOnly = true), Description("반영 기록(최신순). 레시피 id를 주면 그 레시피 것만.")]
    public string History(string? id = null, int limit = 10)
    {
        var list = history.List(id, limit);
        return reply.Build("history", list.Count == 0 ? "기록이 없습니다." : string.Join("\n", list.Select(Line)));
    }

    [McpServerTool(Name = "undo"), Description("반영을 되돌린다. 인자 없으면 마지막 것, batch를 주면 그 기록. 그 뒤에 바뀐 파일이 있으면 거절한다.")]
    public string Undo(string? batch = null)
    {
        var id = publisher.Undo(batch);
        return reply.Build("undo", $"되돌렸습니다. 기록 {Line(history.Get(id))}");
    }

    internal static string Line(Batch b) =>
        $"{b.Id}  {b.Tool}{(b.UndoOf != null ? $"({b.UndoOf})" : "")} · {string.Join(", ", b.Items.Take(6).Select(i => i.Id + (i.HasBefore ? i.HasAfter ? "" : " 삭제" : " 새로")))}"
        + (b.Items.Count > 6 ? $" 외 {b.Items.Count - 6}개" : "")
        + (b.Undone ? " · 되돌림" : b.Status switch { BatchStatus.Pending => " · ⚠ 쓰는 도중 끊김", BatchStatus.RolledBack => " · 실패해 되돌림", _ => "" });
}
