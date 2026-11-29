using System.ComponentModel;
using DanbooruTagGen.Mcp.Services;
using ModelContextProtocol.Server;

namespace DanbooruTagGen.Mcp.Tools;

[McpServerToolType]
public sealed class SafetyTools(HistoryLog history, Publisher publisher, Remover remover, ConfirmTokens tokens, Reply reply)
{
    private const string DeleteOp = "delete";

    [McpServerTool(Name = "delete_preview", ReadOnly = true), Description("레시피·풀을 지우면 무엇이 영향을 받는지와 확인 번호. 결과를 사용자에게 보이고 답을 받은 뒤 delete_apply를 부른다.")]
    public string DeletePreview(string[]? recipeIds = null, string[]? poolIds = null)
    {
        var plan = remover.Plan(recipeIds ?? [], poolIds ?? []);
        return reply.Build("delete_preview", $"{plan.Description}\n확인 번호: {tokens.Issue(DeleteOp, plan.Payload, plan.State)} (10분)");
    }

    [McpServerTool(Name = "delete_apply", Destructive = true), Description("미리보기한 것을 실제로 지운다. 사용자가 지우라고 답한 뒤에만. 대상은 미리보기와 같아야 한다.")]
    public string DeleteApply([Description("delete_preview의 확인 번호")] string token, string[]? recipeIds = null, string[]? poolIds = null)
    {
        var plan = remover.Plan(recipeIds ?? [], poolIds ?? []);
        tokens.Redeem(token, DeleteOp, plan.Payload, plan.State);
        var batch = remover.Apply(plan);
        return reply.Build("delete_apply", $"지웠습니다 (기록 {batch}, undo로 되돌릴 수 있음)\n{plan.Description}");
    }

    [McpServerTool(Name = "restore"), Description("휴지통에서 되살린다. 인자 없이 부르면 휴지통 목록.")]
    public string Restore([Description("레시피 id")] string? id = null)
    {
        if (id == null)
        {
            var list = remover.Trashed();
            return reply.Build("restore", list.Count == 0 ? "휴지통이 비었습니다." : string.Join("\n", list.Select(t => $"{t.RecipeId}  {t.Name} · {t.At:MM-dd HH:mm}")));
        }
        var item = remover.Restore(id);
        return reply.Build("restore", $"되살렸습니다: {item.RecipeId} {item.Name}");
    }

    [McpServerTool(Name = "history", ReadOnly = true), Description("반영 기록(최신순). 레시피 id를 주면 그 레시피 것만.")]
    public string History(string? id = null, int limit = 10)
    {
        var list = history.List(id, limit);
        return reply.Build("history", list.Count == 0 ? "기록이 없습니다." : string.Join("\n", list.Select(Line)));
    }

    [McpServerTool(Name = "undo", Destructive = true), Description("반영을 되돌린다. 인자 없으면 마지막 것, batch를 주면 그 기록. 그 뒤에 바뀐 파일이 있으면 거절한다.")]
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
