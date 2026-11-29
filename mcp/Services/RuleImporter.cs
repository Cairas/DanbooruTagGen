using System.Text.RegularExpressions;

namespace DanbooruTagGen.Mcp.Services;

/// <param name="Excluded">통째로 뺀 조각(제목 — 이유).</param>
/// <param name="Trimmed">일부 문단만 뺀 조각(제목 — 이유: 뺀 글 앞부분).</param>
public sealed record ImportReport(int Imported, IReadOnlyList<string> Excluded, IReadOnlyList<string> Trimmed, IReadOnlyList<string> Duplicates);

/// <summary>로컬 제작 문서(guide.md, docs/)를 제목 단위로 쪼개 로컬 룰로 옮긴다. 남긴 글은 원문 그대로이고 원본 문서는 고치지 않는다.
/// <para>없어진 기능과 서버로 대체된 절차(직접 스크립트로 고치기 등)를 시키는 문단은 뺀다 — 그대로 주면 에이전트가 없는 도구를
/// 쓰거나 서버를 우회한다. 한 번 언급됐다고 조각을 통째로 버리면 원칙까지 잃으므로 문단·목록 항목 단위로 뺀다.</para></summary>
public sealed partial class RuleImporter(McpPaths paths, WriteGate gate)
{
    private const string Prefix = "import-";
    /// <summary>문단을 빼고 남은 글이 이보다 짧으면 조각을 통째로 뺀다.</summary>
    private const int MinLeft = 20;

    private static readonly string[] Dead =
    [
        "anima-phrases.csv", "AnimaPhraseBook", "AnimaFormat", "anima_phrase_scan", "_anima_missing", "anima-only:", "anima-mute:",
        "Anima 출력", "Anima 모드", "Anima 형식", "Anima 조각", "Anima 문장", "_TempSampleDump",
    ];

    private static readonly string[] Replaced = ["python tools/", "dotnet test", "json.dump", "프리셋 갱신", "```python", "```csharp"];
    private static readonly string[] ReplacedTitles = ["2) 데이터 수정", "3) 모순 스캔", "3-3) Anima 조각 스캔", "4) 테스트", "5) 실제 샘플 생성", "6) 사용자 안내"];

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

        List<string> excluded = [], trimmed = [], duplicates = [];
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var cutTitles = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var keep = new List<Section>();
        foreach (var s in sections)
        {
            if (ReplacedTitles.Contains(s.Title))
            {
                excluded.Add($"{s.Title} — {s.Source}: 서버가 대신하는 절차 ({Head(s.Text)})");
                continue;
            }
            var (text, removed) = Trim(s.Text);
            if (text.Length < MinLeft && removed.Count > 0)
                excluded.Add($"{s.Title} — {s.Source}: {string.Join(" / ", removed)}");
            // 앞 문서 것이 문단을 잃었으면 뒤 문서 것도 남긴다 — 거기에만 있는 원칙이 같이 사라지지 않게.
            else if (!seen.Add(NormalizeTitle(s.Title)) && !cutTitles.Contains(NormalizeTitle(s.Title)))
                duplicates.Add(s.Title);
            else
            {
                keep.Add(s with { Text = text });
                if (removed.Count > 0) cutTitles.Add(NormalizeTitle(s.Title));
                trimmed.AddRange(removed.Select(r => $"{s.Title} — {s.Source}: {r}"));
            }
        }

        foreach (var file in existing) gate.Delete(file);
        var book = new RuleBook(paths, gate);
        for (int i = 0; i < keep.Count; i++)
            book.WriteLocal($"{Prefix}{i + 1:000}", keep[i].Title, keep[i].Stage, keep[i].Text, DateTime.Now, keep[i].Source, "제작 문서에서 옮김");
        gate.WriteText(Path.Combine(paths.Sub("reports"), "import-excluded.md"),
            "# 옮기지 않은 것\n" + List("통째로 뺀 조각", excluded) + List("일부 문단만 뺀 조각", trimmed) + List("앞 문서와 제목이 겹쳐 뺀 조각", duplicates));
        return new ImportReport(keep.Count, excluded, trimmed, duplicates);

        static string List(string title, List<string> items) => $"\n## {title} ({items.Count})\n" + string.Concat(items.Select(i => $"- {i}\n"));
    }

    private sealed record Section(string Title, string Stage, string Text, string Source);

    /// <summary>없어진 기능·대체된 절차를 담은 문단과 목록 항목을 뺀다. 빠지는 코드 바로 앞의 "…:" 안내 문단도 같이 뺀다.</summary>
    private static (string Text, List<string> Removed) Trim(string text)
    {
        var blocks = Blocks(text);
        var removed = new List<string>();
        var drop = new bool[blocks.Count];
        for (int i = blocks.Count - 1; i >= 0; i--)
        {
            var body = blocks[i].Text;
            if (body.Length == 0) continue;
            var dead = Dead.FirstOrDefault(body.Contains);
            var replaced = Replaced.FirstOrDefault(body.Contains);
            drop[i] = dead != null || replaced != null;
            if (!drop[i] && body.TrimEnd().EndsWith(':'))
            {
                int next = i + 1;
                while (next < blocks.Count && blocks[next].Text.Length == 0) next++;
                drop[i] = next < blocks.Count && drop[next] && blocks[next].Text.StartsWith("```");
            }
            if (drop[i]) removed.Insert(0, $"{(dead != null ? $"없어진 기능 {dead}" : "서버가 대신하는 절차")}: {Head(body)}");
        }
        if (removed.Count == 0) return (text, removed);
        var left = string.Join("\n", blocks.Where((_, i) => !drop[i]).Select(b => b.Text));
        return (ExtraBlankLines().Replace(left, "\n\n").Trim(), removed);
    }

    private sealed record Block(string Text);

    /// <summary>문단·목록 항목(들여쓴 이어지는 줄 포함)·코드 블록 단위로 나눈다. 빈 줄은 빈 블록이다.</summary>
    private static List<Block> Blocks(string text)
    {
        var blocks = new List<Block>();
        var current = new List<string>();
        bool fenced = false;
        void Flush()
        {
            if (current.Count > 0) blocks.Add(new Block(string.Join("\n", current)));
            current.Clear();
        }
        foreach (var line in text.Split('\n'))
        {
            bool fence = line.TrimStart().StartsWith("```");
            if (fenced)
            {
                current.Add(line);
                if (fence) { fenced = false; Flush(); }
                continue;
            }
            if (fence)
            {
                Flush();
                fenced = true;
                current.Add(line);
            }
            else if (line.Trim().Length == 0)
            {
                Flush();
                blocks.Add(new Block(""));
            }
            else
            {
                if (ListItem().IsMatch(line)) Flush();
                current.Add(line);
            }
        }
        Flush();
        return blocks;
    }

    private static string Head(string text) => TextCut.Cut(text.ReplaceLineEndings(" ").Trim(), 80);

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
    [GeneratedRegex(@"^\s{0,3}([-*]|\d+\.)\s")] private static partial Regex ListItem();
    [GeneratedRegex(@"\n{3,}")] private static partial Regex ExtraBlankLines();
}
