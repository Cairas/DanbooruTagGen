using System.ComponentModel;
using System.Text;
using System.Text.Json;
using DanbooruTagGen.Mcp.Services;
using ModelContextProtocol.Server;

namespace DanbooruTagGen.Mcp.Tools;

[McpServerToolType]
public sealed class StatusTools(McpPaths paths, Library library, WorkLog work, HistoryLog history, Reply reply)
{
    [McpServerTool(Name = "status", ReadOnly = true), Description("지금 상태: 진행 중인 컨셉 작업(합의·기각·다음 할 일), 레시피·풀·규칙 수, 문제. 세션을 시작하거나 대화가 압축된 뒤 가장 먼저 부른다.")]
    public string Status()
    {
        var sb = new StringBuilder();
        if (work.Current is { } w)
        {
            sb.AppendLine(WorkLog.Describe(w));
            sb.AppendLine($"이 단계 룰: rules_get(stage: \"{WorkLog.RuleFor(w.Stage)}\")");
        }
        else
        {
            var open = work.List(includeClosed: false).Count;
            sb.AppendLine(open > 0 ? $"이 세션에서 고른 작업 없음 · 열린 작업 {open}개(work_list)" : "진행 중인 작업 없음. 컨셉 작업이면 work_start, 절차는 rules_get(stage: \"flow\").");
        }
        sb.AppendLine();
        try
        {
            var lib = library.Get();
            int app = lib.Recipes.Count(r => r.Origin == RecipeOrigin.AppOnly);
            sb.AppendLine($"레시피 {lib.Recipes.Count - app}개{(app > 0 ? $"(앱 전용 {app}개 별도)" : "")} · 풀 {lib.BundledPoolIds.Count}개 · 모순 규칙 {lib.Conflicts.Count}개 · 켜진 훅 {lib.Hooks.Count}개");
            sb.AppendLine($"저장소 {paths.RepoRoot} · 앱 출력 {paths.OutputDataDirs.Count}곳{(lib.Settings.DevMode ? " · 앱 개발 모드" : "")}");
            if (lib.Warning != null) sb.AppendLine(lib.Warning);
            foreach (var b in history.Pending().Take(3))
                sb.AppendLine($"⚠ 쓰는 도중 끊긴 반영이 있습니다: {SafetyTools.Line(b)} — undo(batch: '{b.Id}')로 원래대로 돌린 뒤 다시 하세요.");
            if (IsStale()) sb.AppendLine("⚠ 서버 소스가 설치본보다 새롭습니다. mcp/install.cmd를 실행하고 세션을 다시 열어 주세요.");
        }
        catch (ToolError ex) { sb.AppendLine("⚠ " + ex.Message); }
        return reply.Build("status", sb.ToString(), detail: true);
    }

    private bool IsStale()
    {
        if (!File.Exists(paths.ConfigFile)) return false;
        try
        {
            using var doc = JsonDocument.Parse(File.ReadAllText(paths.ConfigFile));
            return doc.RootElement.TryGetProperty("sourceStamp", out var v) && v.TryGetDateTime(out var stamp)
                   && Installer.SourceStamp(paths.RequireRepo()) > stamp.ToUniversalTime();
        }
        catch (Exception ex) when (ex is JsonException or IOException) { return false; }
    }
}
