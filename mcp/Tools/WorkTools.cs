using System.ComponentModel;
using DanbooruTagGen.Mcp.Services;
using ModelContextProtocol.Server;

namespace DanbooruTagGen.Mcp.Tools;

[McpServerToolType]
public sealed class WorkTools(WorkLog work, Reply reply)
{
    [McpServerTool(Name = "work_start"), Description("컨셉 작업을 열거나(title) 닫힌·다른 작업을 이어서 연다(resume). 컨셉 상의를 시작할 때 부른다.")]
    public string Start(
        [Description("새 작업 제목")] string? title = null,
        [Description("이루려는 것 한 줄")] string? goal = null,
        [Description("이어 갈 작업 id(work_list)")] string? resume = null)
    {
        var item = resume != null ? work.Resume(resume) : work.Start(title ?? "", goal);
        return reply.Build("work_start", WorkLog.Describe(item));
    }

    [McpServerTool(Name = "work_update"), Description("작업 기록에 합의·기각·열린 질문·다음 할 일·사용자가 한 말을 적고 단계를 바꾼다. 정해질 때마다 바로 부른다. 목록은 덧붙는다.")]
    public string Update(
        [Description("상의, 피치, 승인, 초안, 샘플, 반영 중 하나")] string? stage = null,
        [Description("새로 합의한 것")] string[]? agreed = null,
        [Description("기각한 안과 이유")] Rejection[]? rejected = null,
        [Description("아직 안 정한 질문")] string[]? open = null,
        [Description("답이 나온 질문(적힌 그대로)")] string[]? resolved = null,
        [Description("다음 할 일")] string? next = null,
        [Description("사용자가 한 말 그대로")] string? quote = null,
        [Description("목표를 고칠 때")] string? goal = null)
    {
        WorkStage? parsed = null;
        if (stage != null)
            parsed = Enum.TryParse<WorkStage>(stage, out var s) && Enum.IsDefined(s) ? s
                : throw new ToolError($"단계 '{stage}'는 없습니다. {string.Join(", ", Enum.GetNames<WorkStage>())} 중 하나입니다.");
        var item = work.Update(new WorkUpdate
        {
            Stage = parsed, Goal = goal, Agreed = agreed ?? [], Rejected = rejected ?? [], Open = open ?? [], Resolved = resolved ?? [], Next = next, Quote = quote,
        });
        return reply.Build("work_update", $"적었습니다. 합의 {item.Agreed.Count} · 기각 {item.Rejected.Count} · 열린 질문 {item.Open.Count}");
    }

    [McpServerTool(Name = "work_list", ReadOnly = true), Description("작업 목록. 기본은 열린 것만.")]
    public string List([Description("닫힌 작업도")] bool all = false)
    {
        var items = work.List(all);
        var body = items.Count == 0 ? "작업이 없습니다." : string.Join("\n", items.Select(w =>
            $"{w.Id}  {w.Title} · {w.Stage}{(w.ClosedAt is { } c ? $" · 닫음 {c:MM-dd} {w.Result}" : "")} · {w.UpdatedAt:MM-dd HH:mm}"));
        return reply.Build("work_list", body);
    }

    [McpServerTool(Name = "work_close"), Description("지금 작업을 닫는다(끝났거나 그만둘 때).")]
    public string Close([Description("결과 한 줄")] string result)
    {
        var item = work.Close(result);
        return reply.Build("work_close", $"닫았습니다: {item.Title}");
    }
}
