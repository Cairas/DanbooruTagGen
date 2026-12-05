using System.ComponentModel;
using System.Text;
using DanbooruTagGen.Mcp.Services;
using ModelContextProtocol.Server;

namespace DanbooruTagGen.Mcp.Tools;

[McpServerToolType]
public sealed class OutputTools(Library library, SampleRunner samples, Reply reply)
{
    [McpServerTool(Name = "sample", ReadOnly = true), Description("레시피에서 실제 줄을 뽑아 본다(앱 생성 조건 그대로, 파일로 쓰지 않음). 시드를 주면 같은 줄이 다시 나온다.")]
    public string Sample(string id, int lines = 10, int? seed = null)
    {
        var lib = library.Get();
        var r = library.Find(id).Recipe;
        var (result, used) = samples.Run(r, lib.Pools, lib, lines, seed);
        return reply.Build("sample", Render($"{r.Id} {r.Name}", result, used, lines, CheckRunner.HookNote(lib)));
    }

    internal static string Render(string title, Core.Generation.GenerationResult result, int seed, int requested, string? note = null)
    {
        var sb = new StringBuilder();
        sb.AppendLine($"{title} · {result.Lines.Count}줄{(result.Lines.Count < requested ? $"(요청 {requested}줄 — 서로 다른 줄이 바닥남)" : "")} · 시드 {seed}");
        foreach (var w in result.Warnings) sb.AppendLine("⚠ " + w);
        if (result.Conflicts.Count > 0) sb.AppendLine($"⚠ 모순이 남은 줄 {result.Conflicts.Count}개");
        for (int i = 0; i < result.Lines.Count; i++) sb.AppendLine($"{i + 1}. {result.Lines[i]}");
        if (note != null) sb.AppendLine(note);
        return sb.ToString();
    }
}
