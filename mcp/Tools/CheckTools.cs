using System.ComponentModel;
using System.Text;
using DanbooruTagGen.Core.Generation;
using DanbooruTagGen.Core.Output;
using DanbooruTagGen.Mcp.Services;
using ModelContextProtocol.Server;

namespace DanbooruTagGen.Mcp.Tools;

[McpServerToolType]
public sealed class CheckTools(Library library, CheckRunner checks, Reply reply)
{
    private const int MaxStatLines = 50_000;

    [McpServerTool(Name = "check", ReadOnly = true), Description("레시피 점검(없는 태그·상대 없음·문법·모순·조합·길이·등장률). ids로 하나 이상, all이면 전체를 손볼 것 많은 순으로.")]
    public string Check(string[]? ids = null, bool all = false, [Description("등장률까지(느림). ids일 때 기본 켬")] bool? deep = null)
    {
        var lib = library.Get();
        if (all) return reply.Build("check", All(lib, deep ?? false));
        if (ids is not { Length: > 0 }) throw new ToolError("ids를 주거나 all을 켜세요.");
        var sb = new StringBuilder();
        foreach (var e in ids.Select(library.Find).DistinctBy(e => e.Recipe.Id))
        {
            var report = checks.Report(e.Recipe, lib.Pools, lib, deep ?? true);
            sb.AppendLine($"{e.Recipe.Id}  {e.Recipe.Name} — {Verdict(report)}").AppendLine(report.Text).AppendLine();
        }
        if (CheckRunner.HookNote(lib) is { } note) sb.AppendLine(note);
        return reply.Build("check", sb.ToString(), detail: true);
    }

    [McpServerTool(Name = "stats", ReadOnly = true), Description("등장률: ALT 그룹·풀 후보마다 명목 대비 실제로 나오는 비율. 어긋남이 큰 순.")]
    public string Stats(string id, int lines = 5000, int top = 20)
    {
        if (lines is < 100 or > MaxStatLines) throw new ToolError($"줄 수는 100~{MaxStatLines}입니다.");
        var lib = library.Get();
        var r = library.Find(id).Recipe;
        var s = checks.PickRates(r, lib.Pools, lib, lines);
        var sb = new StringBuilder();
        sb.AppendLine($"{r.Id} {r.Name} · {s.Lines}줄 · 재추첨 평균 {s.AverageRetries:0.00}회 · 모순 남은 줄 {s.LeftoverConflictLinePercent:0.0}%");
        sb.AppendLine("편차 / 명목% / 실측% / 가중치");
        foreach (var x in s.Rows.Take(top))
            sb.AppendLine($"{x.Delta:+0.0;-0.0;0.0} / {x.NominalPercent:0.0} / {x.ObservedPercent:0.0} / {x.Weight}  {x.SlotLabel} / {TextCut.Cut(x.Item, 80)}");
        return reply.Build("stats", sb.ToString());
    }

    [McpServerTool(Name = "variety", ReadOnly = true), Description("다양성: 매 줄이 서로 다른 그림이 되는가(MAJOR 축 조합 수, 슬롯별 역할과 가짓수).")]
    public string Variety(string[] ids)
    {
        var lib = library.Get();
        var sb = new StringBuilder();
        foreach (var r in ids.Select(i => library.Find(i).Recipe).DistinctBy(r => r.Id))
        {
            long major = VarietyAnalyzer.ComputeMajorCombinations(r, lib.Pools);
            sb.AppendLine($"{r.Id} {r.Name} · MAJOR 조합 {RecipeProfileText.Combos(major)}{(major < VarietyAnalyzer.Threshold ? $" ⚠ 기준 {VarietyAnalyzer.Threshold} 미만" : "")}");
            foreach (var s in r.Slots.Where(s => s.IsEnabled))
                sb.AppendLine($"  {SlotRoleClassifier.Classify(s)} {s.Label}: {RecipeProfileText.Combos(VarietyAnalyzer.SlotCardinality(s, lib.Pools))}가지");
        }
        return reply.Build("variety", sb.ToString());
    }

    [McpServerTool(Name = "length", ReadOnly = true), Description("줄 길이: 실제 토크나이저로 잰 IL(CLIP)·Anima(Qwen) 토큰 수.")]
    public string Length(string[] ids)
    {
        var lib = library.Get();
        return reply.Build("length", string.Join("\n", ids.Select(i => library.Find(i).Recipe).DistinctBy(r => r.Id)
            .Select(r => $"{r.Id} {r.Name}: {RecipeProfileText.ModelLengthsLine(checks.Profile(r, lib.Pools, lib).ModelLengths)} (품질 태그 제외)")));
    }

    private string All(LibrarySnapshot lib, bool deep)
    {
        _ = library.Tags;   // 병렬로 들어가기 전에 한 번만 읽는다
        var rows = new (RecipeEntry Entry, CheckReport Report)[lib.Recipes.Count];
        Parallel.For(0, rows.Length, i => rows[i] = (lib.Recipes[i], checks.Report(lib.Recipes[i].Recipe, lib.Pools, lib, deep)));
        var ordered = rows.OrderByDescending(r => r.Report.Summary?.MustFix ?? int.MaxValue).ThenBy(r => r.Entry.Recipe.Id, StringComparer.Ordinal).ToList();
        int bad = ordered.Count(r => r.Report.Summary is not { MustFix: 0 });
        var sb = new StringBuilder();
        sb.AppendLine($"전체 {rows.Length}개 · 손볼 것 있는 레시피 {bad}개");
        foreach (var (entry, report) in ordered.Where(r => r.Report.Summary is not { MustFix: 0 }))
            sb.AppendLine($"{entry.Recipe.Id}  {entry.Recipe.Name} — {Verdict(report)}");
        return sb.ToString();
    }

    private static string Verdict(CheckReport r) => r.Summary is not { } s ? "생성 불가: " + r.Error
        : $"손볼 것 {s.MustFix}건 (검증 {s.ValidationIssues} · 항상 모순 {s.DefiniteConflicts} · 조합 빠듯 {(s.Profile.IsTight ? 1 : 0)} · 안 나옴 {s.NeverAppearingItems}) · 가끔 모순 {s.PossibleConflicts} · 참고 {s.Advisories}";
}
