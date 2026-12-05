using System.ComponentModel;
using DanbooruTagGen.Mcp.Services;
using ModelContextProtocol.Server;

namespace DanbooruTagGen.Mcp.Tools;

[McpServerToolType]
public sealed class RuleTools(RuleBook rules, Reply reply)
{
    /// <summary>한 단계의 로컬 룰이 이보다 길면 제목만 준다(본문은 id나 query로).</summary>
    private const int InlineLimit = 3000;

    [McpServerTool(Name = "rules_get", ReadOnly = true), Description("룰 읽기. 인자 없이 부르면 단계별 목차, stage는 그 단계 룰, id는 하나 전체, query는 낱말 검색. 단계가 바뀌거나 설계를 시작할 때 부른다.")]
    public string Get(
        [Description("core, flow, talk, design, format, verify, safety")] string? stage = null,
        [Description("룰 id")] string? id = null,
        [Description("찾을 낱말(모두 맞는 것)")] string? query = null,
        [Description("true면 보관한 룰 목록")] bool archived = false)
    {
        if (archived)
        {
            var list = rules.Archived();
            return reply.Build("rules_get", list.Count == 0 ? "보관한 룰이 없습니다."
                : string.Join("\n", list.Select(r => $"{r.Id}  [{r.Stage}] {r.Title}")), detail: true);
        }
        if (id != null)
        {
            var rule = rules.Get(id) ?? throw new ToolError($"룰 '{id}'가 없습니다.");
            return reply.Build("rules_get", $"[{rule.Stage}] {rule.Title}\n{rule.Text}", detail: true);
        }
        if (query != null)
        {
            var found = rules.Search(query);
            return reply.Build("rules_get", found.Count == 0 ? $"'{query}'에 맞는 룰이 없습니다." : Render(found), detail: true);
        }
        if (stage != null) return reply.Build("rules_get", Render(rules.For(stage)), detail: true);

        var all = rules.All();
        return reply.Build("rules_get", string.Join("\n", RuleBook.Stages.Select(s =>
            $"{s}: 운영 {all.Count(r => r.Stage == s && !r.Local)}개, 제작 원칙 {all.Count(r => r.Stage == s && r.Local)}개")));
    }

    [McpServerTool(Name = "rule_add"), Description("새 제작 룰을 로컬에 추가한다. 사용자가 앞으로도 지킬 것을 말했을 때. 비슷한 룰이 있으면 먼저 보여 준다.")]
    public string Add(
        string title,
        [Description("flow, talk, design, format, verify, safety")] string stage,
        [Description("룰 본문")] string text,
        [Description("왜 생긴 룰인가")] string reason,
        [Description("비슷한 룰이 있어도 추가")] bool force = false)
    {
        var rule = rules.Add(title, stage, text, reason, force);
        return reply.Build("rule_add", $"추가했습니다: {rule.Id}  [{rule.Stage}] {rule.Title}");
    }

    [McpServerTool(Name = "rule_edit"), Description("로컬 제작 룰의 제목·단계·본문을 고친다. 고치기 전 내용은 rules-history에 남는다. 운영 룰은 고치지 않는다.")]
    public string Edit(
        [Description("룰 id")] string id,
        [Description("왜 고치는가")] string reason,
        [Description("새 제목")] string? title = null,
        [Description("새 단계: flow, talk, design, format, verify, safety")] string? stage = null,
        [Description("새 본문(전체)")] string? text = null)
    {
        var rule = rules.Edit(id, title, stage, text, reason);
        return reply.Build("rule_edit", $"고쳤습니다: {rule.Id}  [{rule.Stage}] {rule.Title} (이전 내용은 rules-history)");
    }

    [McpServerTool(Name = "rule_archive"), Description("로컬 제작 룰을 보관한다. 지우지 않고 rules_get과 비슷한 룰 검사에서 뺀다. rule_restore로 되살린다.")]
    public string Archive([Description("룰 id")] string id, [Description("왜 보관하는가")] string reason)
    {
        var rule = rules.Archive(id, reason);
        return reply.Build("rule_archive", $"보관했습니다: {rule.Id}  [{rule.Stage}] {rule.Title}");
    }

    [McpServerTool(Name = "rule_restore"), Description("보관한 제작 룰을 되살린다.")]
    public string Restore([Description("룰 id")] string id)
    {
        var rule = rules.Restore(id);
        return reply.Build("rule_restore", $"되살렸습니다: {rule.Id}  [{rule.Stage}] {rule.Title}");
    }

    private static string Render(IReadOnlyList<Rule> list)
    {
        bool inline = list.Where(r => r.Local).Sum(r => r.Text.Length) <= InlineLimit;
        var full = list.Where(r => inline || !r.Local).Select(r => $"## {r.Title} ({r.Id})\n{Body(r)}");
        var titles = inline ? [] : list.Where(r => r.Local).Select(r => $"{r.Id}  {r.Title}").Prepend("제작 원칙(본문은 id나 query로):");
        return string.Join("\n", full.Concat(titles));
    }

    /// <summary>운영 룰 파일의 첫 제목은 이미 위에 적었다.</summary>
    private static string Body(Rule r) => r.Text.StartsWith("# ") ? r.Text[(r.Text.IndexOf('\n') + 1)..] : r.Text;
}
