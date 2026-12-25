using System.ComponentModel;
using DanbooruTagGen.Mcp.Services;
using ModelContextProtocol.Server;

namespace DanbooruTagGen.Mcp.Tools;

[McpServerToolType]
public sealed class BulkTools(BulkEditor editor, Publisher publisher, ConfirmTokens tokens, WorkLog work, Reply reply)
{
    private const string Op = "bulk";

    [McpServerTool(Name = "bulk_preview", ReadOnly = true), Description("여러 레시피 일괄 변경(태그 교체·제거, 풀 교체, 카테고리, 이름, 안 쓰이는 implies 표식 빼기·표식 이름 바꾸기) 미리보기와 확인 번호. 결과를 사용자에게 보이고 답을 받은 뒤 bulk_apply를 부른다.")]
    public string Preview(BulkOp op, [Description("없으면 번들 레시피 전체")] string[]? recipeIds = null, [Description("공용 풀의 후보도(태그 교체·제거)")] bool includePools = false)
    {
        var plan = editor.Plan(op, recipeIds, includePools);
        return reply.Build("bulk_preview", $"{plan.Description}\n확인 번호: {tokens.Issue(Op, plan.Payload, plan.State)} (10분)");
    }

    [McpServerTool(Name = "bulk_apply", Destructive = true), Description("미리보기한 일괄 변경을 적용한다. 사용자가 하라고 답한 뒤에만. 인자는 미리보기와 같아야 한다. 한 번의 undo로 전부 되돌아온다.")]
    public string Apply(BulkOp op, [Description("bulk_preview의 확인 번호")] string token, string[]? recipeIds = null, bool includePools = false)
    {
        var plan = editor.Plan(op, recipeIds, includePools);
        tokens.Redeem(token, Op, plan.Payload, plan.State);
        var batch = publisher.Apply("bulk_apply", plan.Changes, work.Current?.Id);
        foreach (var c in plan.Changes.Take(20)) work.Touch(c.Id);
        return reply.Build("bulk_apply", $"적용했습니다 (기록 {batch}, undo로 되돌릴 수 있음)\n{plan.Description}");
    }
}
