using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Globalization;
using System.Text;
using System.Text.Json;
using DanbooruTagGen.Core.Generation;
using DanbooruTagGen.Core.Models;
using DanbooruTagGen.Mcp.Services;
using ModelContextProtocol.Server;

namespace DanbooruTagGen.Mcp.Tools;

[McpServerToolType]
public sealed class ConflictTools(
    McpPaths paths, Library library, ConflictEditor editor, DraftGate gate, Publisher publisher, ConfirmTokens tokens, WorkLog work, WriteGate files, Reply reply)
{
    private const string EditOp = "conflict";

    [McpServerTool(Name = "conflict_search", ReadOnly = true), Description("모순 규칙(conflicts.csv) 찾기. 라벨·주석의 낱말이나 멤버 태그로. 줄 번호와 원문을 보여 준다.")]
    public string Search(string query, int limit = 20)
    {
        var found = ConflictFile.Load(File.ReadAllText(paths.ConflictsFile)).Search(query);
        return reply.Build("conflict_search", found.Count == 0 ? $"'{query}'에 맞는 규칙이 없습니다."
            : $"{found.Count}개{(found.Count > limit ? $" (앞 {limit}개)" : "")}\n" + string.Join("\n", found.Take(limit).Select(l => $"{l.Line}  {l.Text}")));
    }

    [McpServerTool(Name = "conflict_edit"), Description("모순 규칙을 고친다(넣기·바꾸기·지우기, dedupe는 내용이 같은 규칙 줄을 첫 줄만 남김). token 없이 부르면 미리보기(새로 모순이 되는 레시피)와 확인 번호, token을 주면 적용한다.")]
    public string Edit(ConflictEdit[] edits, [Description("미리보기의 확인 번호")] string? token = null)
    {
        var plan = editor.Plan(edits);
        var payload = RecipeDoc.HashOf(JsonSerializer.Serialize(edits));
        var state = RecipeDoc.HashOf(plan.Change.Before!);
        if (token == null) return reply.Build("conflict_edit", $"{plan.Description}\n확인 번호: {tokens.Issue(EditOp, payload, state)} (10분)");
        tokens.Redeem(token, EditOp, payload, state);
        var batch = publisher.Apply("conflict_edit", [plan.Change], work.Current?.Id);
        work.Touch("conflicts.csv");
        return reply.Build("conflict_edit", $"적용했습니다 (기록 {batch}, undo로 되돌릴 수 있음)\n{plan.Description}");
    }

    [McpServerTool(Name = "impact", ReadOnly = true), Description("풀이나 모순 규칙을 바꾸면 어느 레시피가 어떻게 되는지 미리 본다(쓰지 않음).")]
    public string Impact(string? poolId = null, string[]? addTags = null, string[]? removeTags = null, ConflictEdit[]? conflictEdits = null)
    {
        if (poolId == null && conflictEdits is not { Length: > 0 }) throw new ToolError("poolId나 conflictEdits를 주세요.");
        var sb = new StringBuilder();
        if (poolId != null) sb.AppendLine(PoolImpact(library.FindPool(poolId), addTags ?? [], removeTags ?? []));
        if (conflictEdits is { Length: > 0 }) sb.AppendLine(editor.Plan(conflictEdits).Description);
        return reply.Build("impact", sb.ToString());
    }

    [McpServerTool(Name = "proposal_add"), Description("git 추적 파일(requires.csv, 태그 사전 등)을 고쳐야 할 때 제안으로 남긴다. 실제 파일은 고치지 않는다.")]
    public string Propose([Description("대상 파일 이름")] string file, [Description("바꿀 내용")] string change, [Description("이유")] string reason)
    {
        var safe = new string(file.Select(c => char.IsAsciiLetterOrDigit(c) || c is '.' or '-' or '_' ? c : '_').ToArray()).Trim('.', '_');
        var path = Path.Combine(paths.Sub("proposals"), $"{DateTime.Now.ToString("yyyyMMdd-HHmmss-fff", CultureInfo.InvariantCulture)}-{safe}.md");
        files.WriteText(path, $"# {file}\n\n이유: {reason}\n\n{change}\n");
        return reply.Build("proposal_add", $"제안을 남겼습니다: {path}\n실제 파일은 그대로입니다. 사용자에게 알려 주세요.");
    }

    private string PoolImpact(Pool pool, string[] add, string[] remove)
    {
        var lib = library.Get();
        var missing = remove.Except(pool.Candidates).ToList();
        if (missing.Count > 0) throw new ToolError($"풀 {pool.Name}에 없습니다: {string.Join(", ", missing)}");
        var changed = new Pool { Id = pool.Id, Name = pool.Name, Candidates = new ObservableCollection<string>(pool.Candidates.Except(remove).Concat(add).Distinct()) };
        var after = new Dictionary<string, Pool>(lib.Pools, StringComparer.Ordinal) { [pool.Id] = changed };
        var users = FindTools.UsersOf(pool.Id, lib);
        var issues = gate.PoolImpact([pool.Id], after, lib, null, new HashSet<string>());
        var sb = new StringBuilder();
        sb.AppendLine($"{pool.Name}({pool.Id}) 후보 {pool.Candidates.Count} → {changed.Candidates.Count}개 · 쓰는 레시피 {users.Count}개");
        foreach (var u in users.Take(12)) sb.AppendLine($"  {u.Id}  {u.Name}");
        if (users.Count > 12) sb.AppendLine($"  … 외 {users.Count - 12}개");
        sb.AppendLine(issues.Count == 0 ? "새로 막는 문제 없음" : $"새로 막는 문제 {issues.Count}건");
        foreach (var i in issues) sb.AppendLine("  ✖ " + i.Message);
        foreach (var p in add.SelectMany(TagKey.Split).Where(f => f.IsPhrase && !f.IsImplied)) sb.AppendLine($"  · 자연어: {p.Text}");
        return sb.ToString().TrimEnd();
    }
}
