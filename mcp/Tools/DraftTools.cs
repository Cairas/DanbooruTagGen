using System.ComponentModel;
using System.Text;
using System.Text.Json;
using DanbooruTagGen.Core.Models;
using DanbooruTagGen.Mcp.Services;
using ModelContextProtocol.Server;

namespace DanbooruTagGen.Mcp.Tools;

[McpServerToolType]
public sealed class DraftTools(Library library, DraftStore drafts, DraftEditor editor, DraftGate gate, CheckRunner checks, SampleRunner samples, DraftCommitter committer, WorkLog work, Reply reply)
{
    [McpServerTool(Name = "draft_new"), Description("새 컨셉(레시피)의 초안을 만든다. 사용자가 승인한 뒤에만. slots에 슬롯 전체를 JSON 목록으로 줄 수 있다. 앱에는 아직 안 보인다.")]
    public string New(string name, string category, [Description("레시피 형식의 슬롯 목록(rules_get stage: format)")] JsonElement? slots = null)
    {
        var d = drafts.New(name, category, slots);
        work.Touch(d.TargetId);
        return reply.Build("draft_new", $"초안 {d.Id} · 새 레시피 {d.TargetId}\n{Show(d)}");
    }

    [McpServerTool(Name = "draft_from"), Description("기존 레시피를 고칠 초안을 뜬다. 앱 안에서만 만든 레시피는 열지 않는다. 풀을 고칠 때도 그 풀을 쓰는 레시피의 초안에서 고친다.")]
    public string From(string id)
    {
        var d = drafts.From(library.Find(id));
        work.Touch(d.TargetId);
        return reply.Build("draft_from", $"초안 {d.Id} · {d.TargetId}\n{Show(d)}");
    }

    [McpServerTool(Name = "draft_edit"), Description("초안을 고친다. 조작 여러 개를 한 번에, 하나라도 실패하면 전부 취소. nl에는 의도한 자연어 구절을 적는다.")]
    public string Edit(string draft, DraftOp[]? ops = null, [Description("의도한 자연어 구절(사전에 없는 게 당연한 것)")] string[]? nl = null)
    {
        var before = drafts.Get(draft);
        var beforeRecipe = before.Doc.ToRecipe();
        var beforePools = before.EffectivePools(library.Get().Pools);
        var (after, notes) = editor.Apply(draft, ops ?? [], nl ?? []);
        var pools = after.EffectivePools(library.Get().Pools);
        var lines = Diff(beforeRecipe, after.Doc.ToRecipe(), pools).Concat(PoolDiff(after.PoolChanges.Select(p => p.Id), beforePools, pools)).Concat(notes).ToList();
        if (nl is { Length: > 0 }) lines.Add("자연어로 선언: " + string.Join(" / ", nl));
        return reply.Build("draft_edit", (lines.Count == 0 ? "바뀐 것 없음" : string.Join("\n", lines)) + "\n" + State(after));
    }

    [McpServerTool(Name = "draft_show", ReadOnly = true), Description("초안 내용. 인자 없이 부르면 열린 초안 목록.")]
    public string ShowDraft(string? draft = null, bool detail = false)
    {
        if (draft == null)
        {
            var all = drafts.List();
            return reply.Build("draft_show", all.Count == 0 ? "열린 초안이 없습니다." : string.Join("\n", all.Select(d => $"{d.Id}  {d.TargetId}  {d.Doc.Root["name"]} · {d.UpdatedAt:MM-dd HH:mm} · {State(d)}")));
        }
        return reply.Build("draft_show", Show(drafts.Get(draft)), detail);
    }

    [McpServerTool(Name = "draft_diff", ReadOnly = true), Description("초안이 지금 저장된 레시피와 다른 점(슬롯·태그·풀).")]
    public string DraftDiff(string draft)
    {
        var d = drafts.Get(draft);
        var lib = library.Get();
        var pools = d.EffectivePools(lib.Pools);
        var sb = new StringBuilder();
        if (d.IsNew) sb.AppendLine($"새 레시피 {d.TargetId}").AppendLine(Show(d));
        else
        {
            var entry = library.Find(d.TargetId);
            if (entry.Hash != d.BaseHash) sb.AppendLine("⚠ 초안을 뜬 뒤 원본이 바뀌었습니다. 지금 원본과 비교한 결과입니다. 반영하려면 다시 떠야 합니다.");
            foreach (var l in Diff(entry.Recipe, d.Doc.ToRecipe(), pools)) sb.AppendLine(l);
        }
        foreach (var l in PoolDiff(d.PoolChanges.Select(p => p.Id), lib.Pools, pools)) sb.AppendLine(l);
        return reply.Build("draft_diff", sb.Length == 0 ? "다른 점 없음" : sb.ToString());
    }

    [McpServerTool(Name = "draft_check"), Description("초안 점검. 이번에 새로 생긴 막는 문제와 경고, 전체 점검 결과. 반영하려면 마지막 수정 뒤에 돌려야 한다.")]
    public string Check(string draft, [Description("등장률·조합까지(느림)")] bool deep = true)
    {
        var d = drafts.Get(draft);
        var lib = library.Get();
        var issues = gate.Evaluate(d, deep);
        List<CheckIssue> blocking = issues.Where(i => i.Blocking).ToList(), warnings = issues.Where(i => !i.Blocking).ToList();
        var sb = new StringBuilder();
        sb.AppendLine(blocking.Count == 0 ? "막는 문제 없음" : $"막는 문제 {blocking.Count}건");
        foreach (var i in blocking) sb.AppendLine("  ✖ " + i.Message);
        if (warnings.Count > 0) sb.AppendLine($"새 경고 {warnings.Count}건");
        foreach (var i in warnings) sb.AppendLine("  · " + i.Message);
        sb.AppendLine().Append(checks.Report(d.Doc.ToRecipe(), d.EffectivePools(lib.Pools), lib, deep).Text);
        if (CheckRunner.HookNote(lib) is { } note) sb.AppendLine().AppendLine(note);
        drafts.Update(d.Id, x => x.CheckedHash = d.ContentHash);
        return reply.Build("draft_check", sb.ToString(), detail: true);
    }

    [McpServerTool(Name = "draft_sample"), Description("초안에서 실제 줄을 뽑는다. 읽어 보고 장면이 갈라지는지, 앞뒤가 안 맞는지 확인한다. 반영하려면 마지막 수정 뒤에 돌려야 한다.")]
    public string Sample(string draft, int lines = 15, int? seed = null)
    {
        var d = drafts.Get(draft);
        var lib = library.Get();
        var recipe = d.Doc.ToRecipe();
        var (result, used) = samples.Run(recipe, d.EffectivePools(lib.Pools), lib, lines, seed);
        drafts.Update(d.Id, x =>
        {
            x.SampledHash = d.ContentHash;
            x.SampleSeed = used;
        });
        return reply.Build("draft_sample", OutputTools.Render($"초안 {d.Id} · {recipe.Name}", result, used, lines, CheckRunner.HookNote(lib)), detail: true);
    }

    [McpServerTool(Name = "draft_commit"), Description("초안을 프리셋에 반영한다(앱에 보이기 시작). 점검과 샘플을 마친 뒤, 사용자가 좋다고 했을 때. 새 레시피는 approval에 사용자가 한 말을 그대로 적는다.")]
    public string Commit(string draft, [Description("사용자가 승인한 말 그대로(새 레시피는 필수)")] string? approval = null)
    {
        var target = drafts.Get(draft).TargetId;
        var batch = committer.Commit(draft, approval);
        return reply.Build("draft_commit", $"반영했습니다: {target} (기록 {batch}, undo로 되돌릴 수 있음)\n앱이 켜져 있으면 자동으로, 꺼져 있으면 다음 실행 때 반영됩니다.");
    }

    [McpServerTool(Name = "draft_discard"), Description("초안을 버린다(AppData에 남겨 두므로 되찾을 수 있다). 프리셋은 그대로다.")]
    public string Discard(string draft)
    {
        drafts.Discard(draft);
        return reply.Build("draft_discard", $"초안 {draft}를 버렸습니다.");
    }

    private string Show(Draft d)
    {
        var pools = d.EffectivePools(library.Get().Pools);
        var r = d.Doc.ToRecipe();
        var sb = new StringBuilder();
        sb.AppendLine($"{r.Id}  {r.Name} · {r.Category} · 라벨 {string.Join(", ", r.Labels)} · 기본 {r.DefaultLineCount}줄");
        for (int i = 0; i < r.Slots.Count; i++) sb.AppendLine(RecipeText.SlotLine(i, r.Slots[i], pools));
        foreach (var p in d.PoolChanges) sb.AppendLine($"{(p.BaseHash == null ? "새 풀" : "풀 변경")} {RecipeText.PoolName(p.Id, pools)}: {string.Join(", ", p.Pool.Candidates)}");
        sb.Append(State(d));
        return sb.ToString();
    }

    private static string State(Draft d) => $"점검 {(d.IsChecked ? "함" : "아직")} · 샘플 {(d.IsSampled ? "함" : "아직")}";

    private static List<string> Diff(Recipe a, Recipe b, IReadOnlyDictionary<string, Pool> pools)
    {
        var lines = new List<string>();
        if (a.Name != b.Name) lines.Add($"이름 {a.Name} → {b.Name}");
        if (a.Category != b.Category) lines.Add($"카테고리 {a.Category} → {b.Category}");
        if (!a.Labels.SequenceEqual(b.Labels)) lines.Add($"라벨 {string.Join(", ", a.Labels)} → {string.Join(", ", b.Labels)}");
        if (a.DefaultLineCount != b.DefaultLineCount) lines.Add($"기본 {a.DefaultLineCount}줄 → {b.DefaultLineCount}줄");
        lines.AddRange(RecipeDiff.Slots(a, b, pools));
        return lines;
    }

    private static IEnumerable<string> PoolDiff(IEnumerable<string> ids, IReadOnlyDictionary<string, Pool> before, IReadOnlyDictionary<string, Pool> after)
    {
        foreach (var id in ids)
        {
            var now = after[id].Candidates;
            if (!before.TryGetValue(id, out var old)) yield return $"새 풀 {after[id].Name}({id}): {string.Join(", ", now)}";
            else if (!old.Candidates.SequenceEqual(now))
                yield return $"풀 {after[id].Name}({id}): {string.Join(" ", old.Candidates.Except(now).Select(t => "-" + t).Concat(now.Except(old.Candidates).Select(t => "+" + t)))}";
        }
    }
}
