using System.Text;
using DanbooruTagGen.Core.Generation;

namespace DanbooruTagGen.Mcp.Services;

public sealed record ConflictPlan(FileChange Change, string Description);

/// <summary>모순 규칙 수정의 계획과 영향. 바뀐 규칙만 따로 돌려 본다 — 규칙은 서로 독립이라 새 모순은 새로 넣거나 바꾼 줄에서만 생기고,
/// 만 개 가까운 전체 규칙을 레시피마다 두 번 돌릴 필요가 없다.</summary>
public sealed class ConflictEditor(McpPaths paths, WriteGate gate, Library library)
{
    public ConflictPlan Plan(IReadOnlyList<ConflictEdit> edits)
    {
        if (edits.Count == 0) throw new ToolError("할 조작이 없습니다.");
        var before = File.Exists(paths.ConflictsFile) ? File.ReadAllText(paths.ConflictsFile) : "";
        var file = ConflictFile.Load(before);
        var (removed, added) = file.Apply(edits);
        foreach (var line in added.Where(l => !l.StartsWith('#')))
            if (Rules([line]).Count != 1) throw new ToolError($"규칙으로 읽히지 않는 줄입니다: {TextCut.Cut(line, 160)} (형식: 라벨|태그,태그 — 멤버 둘 이상, 편끼리 겹치지 않게, 예산은 정수)");
        var after = file.ToText();
        var head = edits.Any(e => e.Op == "dedupe")
            ? $"내용이 같은 규칙 줄은 첫 줄만 남깁니다 — 지우는 줄 {removed.Count}개. 라벨은 알림에만 쓰여 걸러내는 것은 그대로입니다.\n" : "";
        return new ConflictPlan(new FileChange(FileChange.Conflicts, "conflicts.csv", FileChange.ConflictsPath, before, after), head + Describe(removed, added));
    }

    /// <summary>미리보기에 그대로 보일 줄 수(지우는 · 넣는 줄 각각). 넘으면 수만.</summary>
    internal const int ShownLines = 15;

    private string Describe(IReadOnlyList<string> removed, IReadOnlyList<string> added)
    {
        ConflictRules old = Rules(removed), now = Rules(added);
        var lib = library.Get();
        var rows = new (string Id, string Name, List<RecipeConflict> Definite, int Possible)[lib.Recipes.Count];
        Parallel.For(0, rows.Length, i =>
        {
            var r = lib.Recipes[i].Recipe;
            var slots = SlotSpec.FromSlots(r.Slots, lib.Pools);
            var had = old.AnalyzeRecipe(slots).Select(Key).ToHashSet();
            var fresh = now.AnalyzeRecipe(slots).Where(c => !had.Contains(Key(c))).ToList();
            rows[i] = (r.Id, r.Name, fresh.Where(c => c.Severity == ConflictSeverity.Definite).ToList(), fresh.Count(c => c.Severity == ConflictSeverity.Possible));
        });

        var sb = new StringBuilder();
        foreach (var l in removed.Take(ShownLines)) sb.AppendLine("- " + TextCut.Cut(l, 160));
        if (removed.Count > ShownLines) sb.AppendLine($"- … 외 {removed.Count - ShownLines}줄");
        foreach (var l in added.Take(ShownLines)) sb.AppendLine("+ " + TextCut.Cut(l, 160));
        if (added.Count > ShownLines) sb.AppendLine($"+ … 외 {added.Count - ShownLines}줄");
        var definite = rows.Where(r => r.Definite.Count > 0).ToList();
        sb.AppendLine($"새로 항상 모순이 되는 레시피 {definite.Count}개");
        foreach (var r in definite.Take(10))
            sb.AppendLine($"  {r.Id}  {r.Name}: {string.Join(" · ", r.Definite.Take(3).Select(c => $"{c.Label}({string.Join(" + ", c.Tags)})"))}");
        var possible = rows.Where(r => r.Possible > 0).OrderByDescending(r => r.Possible).ToList();
        sb.AppendLine($"가끔 모순이 늘어나는 레시피 {possible.Count}개(생성할 때 재추첨으로 피함)");
        foreach (var r in possible.Take(5)) sb.AppendLine($"  {r.Id}  {r.Name}: {r.Possible}건");

        var markers = lib.Recipes.SelectMany(r => r.Recipe.Slots).SelectMany(RecipeText.Inline).Concat(lib.Pools.Values.SelectMany(p => p.Candidates))
            .Where(s => s.Contains(TagKey.ImpliesPrefix, StringComparison.OrdinalIgnoreCase)).SelectMany(TagKey.Split).Where(f => f.IsImplied).Select(f => f.Key).ToHashSet(StringComparer.Ordinal);
        var unknown = now.Groups.SelectMany(g => g.Tags.Concat(g.Except ?? [])).Where(m => !TagKey.Split(m).Any(f => f.IsPhrase))
            .Select(TagKey.KeyOf).Distinct().Where(k => !markers.Contains(k) && library.Tags.Lookup(k) is null).ToList();
        if (unknown.Count > 0) sb.AppendLine($"⚠ 사전에 없는 멤버(오타이거나 아직 안 쓰는 표식): {string.Join(", ", unknown)}");
        return sb.ToString().TrimEnd();
    }

    private static (ConflictSeverity, string, string) Key(RecipeConflict c) => (c.Severity, c.Label, string.Join(",", c.Tags.Order(StringComparer.Ordinal)));

    /// <summary>줄들을 앱과 같은 파서로 읽는다(파서가 파일만 받아 임시 파일을 거친다).</summary>
    private ConflictRules Rules(IReadOnlyList<string> lines)
    {
        if (lines.Count == 0) return ConflictRules.Empty;
        var file = Path.Combine(paths.Sub("tmp"), Guid.NewGuid().ToString("N") + ".csv");
        gate.WriteText(file, string.Join("\n", lines) + "\n");
        try { return ConflictRules.LoadFromFile(file); }
        finally { gate.Delete(file); }
    }
}
