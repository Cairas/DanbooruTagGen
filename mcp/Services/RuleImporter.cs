using System.Text.RegularExpressions;

namespace DanbooruTagGen.Mcp.Services;

public sealed record ImportReport(int Imported, IReadOnlyDictionary<string, string> Excluded, IReadOnlyList<string> Duplicates);

/// <summary>로컬 제작 문서(guide.md, docs/)를 제목 단위로 쪼개 로컬 룰로 옮긴다. 본문은 원문 그대로 두고 원본 문서는 고치지 않는다.
/// 없어진 기능을 시키는 조각은 빼고 무엇을 왜 뺐는지 남긴다 — 그대로 주면 에이전트가 없는 도구를 쓰려 든다.</summary>
public sealed partial class RuleImporter(McpPaths paths, WriteGate gate)
{
    private const string Prefix = "import-";
    private static readonly string[] DeadMarkers = ["anima-phrases.csv", "AnimaPhraseBook", "anima_phrase_scan", "_TempSampleDump"];

    public ImportReport Run(bool force)
    {
        var repo = paths.RequireRepo();
        var sections = new List<Section>();
        sections.AddRange(Read(Path.Combine(repo, "guide.md"), GuideStage));
        sections.AddRange(Read(Path.Combine(repo, "docs", "concept-creation-workflow.md"), WorkflowStage));
        sections.AddRange(Read(Path.Combine(repo, "docs", "tag-reasoning.md"), _ => "design"));
        if (sections.Count == 0) throw new ToolError("옮길 문서(guide.md, docs)가 없습니다.");

        var dir = paths.Sub("rules");
        var existing = Directory.Exists(dir) ? Directory.GetFiles(dir, Prefix + "*.md") : [];
        if (existing.Length > 0 && !force) throw new ToolError($"이미 옮긴 룰이 {existing.Length}개 있습니다. 다시 옮기려면 --force (직접 추가한 룰은 그대로 둡니다).");

        var excluded = new Dictionary<string, string>();
        var duplicates = new List<string>();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var keep = new List<Section>();
        foreach (var s in sections)
        {
            if (DeadMarkers.Where(m => s.Title.Contains(m) || s.Text.Contains(m)).ToList() is { Count: > 0 } dead)
                excluded[s.Title] = $"{s.Source}: 없어진 기능 {string.Join(", ", dead)}";
            else if (!seen.Add(NormalizeTitle(s.Title)))
                duplicates.Add(s.Title);
            else
                keep.Add(s);
        }

        foreach (var file in existing) gate.Delete(file);
        var book = new RuleBook(paths, gate);
        for (int i = 0; i < keep.Count; i++)
            book.WriteLocal($"{Prefix}{i + 1:000}", keep[i].Title, keep[i].Stage, keep[i].Text, DateTime.Now, keep[i].Source, "제작 문서에서 옮김");
        gate.WriteText(Path.Combine(paths.Sub("reports"), "import-excluded.md"),
            $"# 옮기지 않은 조각\n\n## 없어진 기능 ({excluded.Count})\n" + string.Join("\n", excluded.Select(e => $"- {e.Key} — {e.Value}"))
            + $"\n\n## 앞 문서와 제목이 겹침 ({duplicates.Count})\n" + string.Join("\n", duplicates.Select(d => $"- {d}")) + "\n");
        return new ImportReport(keep.Count, excluded, duplicates);
    }

    private sealed record Section(string Title, string Stage, string Text, string Source);

    private static string? GuideStage(string chapter) => ChapterNumber().Match(chapter).Groups[1].Value switch
    {
        "7" => "flow", "8" => "verify", "9" => "design", "11" => "verify", _ => null,
    };

    private static string? WorkflowStage(string chapter) =>
        chapter.Contains("워크플로우") || chapter.Contains("왜 이런 절차") ? "flow" : chapter.Contains("검증 체인") ? "verify" : "design";

    /// <param name="stageOf">장 제목("## …", 없으면 "")을 단계로. null이면 그 장은 옮기지 않는다.</param>
    private static IEnumerable<Section> Read(string file, Func<string, string?> stageOf)
    {
        if (!File.Exists(file)) yield break;
        string chapter = "", title = "";
        var body = new List<string>();
        bool fenced = false;
        var source = Path.GetFileName(file);

        foreach (var line in File.ReadAllText(file).ReplaceLineEndings("\n").Split('\n').Append("## "))
        {
            if (line.TrimStart().StartsWith("```")) fenced = !fenced;
            bool heading = !fenced && HeadingLine().IsMatch(line);
            if (!heading) { body.Add(line); continue; }

            var text = string.Join("\n", body).Trim('\n', ' ').TrimEnd();
            if (text.EndsWith("\n---")) text = text[..^4].TrimEnd();
            if (title.Length > 0 && text.Length > 0 && text != "---" && stageOf(chapter) is { } stage)
                yield return new Section(title, stage, text, source);
            title = line.TrimStart('#').Trim();
            if (line.StartsWith("## ")) chapter = title;
            if (line.StartsWith("# ")) title = "";
            body.Clear();
        }
    }

    /// <summary>끝의 날짜 괄호와 앞 번호를 뗀 제목 — 같은 원칙이 두 문서에 날짜만 다르게 적힌 경우를 알아본다.</summary>
    private static string NormalizeTitle(string title) =>
        LeadingNumber().Replace(TrailingParen().Replace(title, ""), "").Trim();

    [GeneratedRegex(@"^#{1,3} ")] private static partial Regex HeadingLine();
    [GeneratedRegex(@"^(\d+)\.")] private static partial Regex ChapterNumber();
    [GeneratedRegex(@"\s*\([^)]*\d{4}-\d{2}-\d{2}[^)]*\)\s*$")] private static partial Regex TrailingParen();
    [GeneratedRegex(@"^\d+(-\d+)?[.)]\s*")] private static partial Regex LeadingNumber();
}
