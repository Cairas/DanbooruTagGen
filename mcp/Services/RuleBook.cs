using System.Globalization;
using System.Text;

namespace DanbooruTagGen.Mcp.Services;

/// <summary>룰 조각 하나. Local이면 AppData(제작 원칙), 아니면 저장소에 추적되는 운영 룰.</summary>
public sealed record Rule(string Id, string Title, string Stage, string Text, bool Local);

/// <summary>운영 룰(실행본 옆 rules/)과 로컬 룰(AppData). 단계별로 필요한 조각만 꺼내 준다.</summary>
public sealed class RuleBook(McpPaths paths, WriteGate gate)
{
    public static IReadOnlyList<string> Stages { get; } = ["core", "flow", "talk", "design", "format", "verify", "safety"];
    /// <summary>글자 두 개씩 겹치는 비율이 이보다 크면 비슷한 룰로 본다.</summary>
    private const double SimilarThreshold = 0.3;

    /// <summary>서버 안내문. 클라이언트가 2,000자 남짓에서 자르므로 이 파일만 짧게 유지한다.</summary>
    public string Core => Tracked().Single(r => r.Stage == "core").Text;

    public IReadOnlyList<Rule> All() => [.. Tracked(), .. LocalRules()];

    public IReadOnlyList<Rule> For(string stage)
    {
        RequireStage(stage);
        return All().Where(r => r.Stage == stage).ToList();
    }

    public Rule? Get(string id) => All().FirstOrDefault(r => r.Id == id);

    /// <summary>모든 낱말이 제목이나 본문에 있는 룰. 제목에 걸린 것이 먼저.</summary>
    public IReadOnlyList<Rule> Search(string query)
    {
        var words = query.Split(' ', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        if (words.Length == 0) return [];
        return All()
            .Where(r => words.All(w => Has(r.Title, w) || Has(r.Text, w)))
            .OrderByDescending(r => words.Count(w => Has(r.Title, w))).ToList();

        static bool Has(string text, string word) => text.Contains(word, StringComparison.OrdinalIgnoreCase);
    }

    public IReadOnlyList<Rule> Similar(string text)
    {
        var mine = Bigrams(text);
        return All().Select(r => (Rule: r, Score: Overlap(mine, Bigrams(r.Title + " " + r.Text))))
            .Where(x => x.Score >= SimilarThreshold).OrderByDescending(x => x.Score).Select(x => x.Rule).Take(3).ToList();
    }

    /// <summary>새 룰은 로컬에만 쌓인다. 비슷한 룰이 있으면 먼저 보여 준다 — 같은 말이 여러 벌로 갈라지지 않게.</summary>
    public Rule Add(string title, string stage, string text, string reason, bool force)
    {
        RequireStage(stage);
        if (stage == "core") throw new ToolError("core 룰은 저장소 파일(mcp/rules/00-core.md)에서만 고칩니다.");
        if (string.IsNullOrWhiteSpace(title) || string.IsNullOrWhiteSpace(text)) throw new ToolError("제목과 본문이 필요합니다.");
        if (!force && Similar(title + " " + text) is { Count: > 0 } similar)
            throw new ToolError("비슷한 룰이 있습니다. 읽어 보고 그래도 따로 둘 때만 force로 추가하세요:\n"
                                + string.Join("\n", similar.Select(r => $"  {r.Id}  [{r.Stage}] {r.Title}")));
        var now = DateTime.Now;
        var id = $"rule-{now.ToString("yyyyMMdd-HHmmss", CultureInfo.InvariantCulture)}-{Guid.NewGuid().ToString("N")[..4]}";
        return WriteLocal(id, title, stage, text, now, "사용자", reason);
    }

    internal Rule WriteLocal(string id, string title, string stage, string text, DateTime date, string source, string reason)
    {
        gate.WriteText(Path.Combine(paths.Sub("rules"), id + ".md"),
            $"---\ntitle: {OneLine(title)}\nstage: {stage}\ndate: {date.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture)}\n"
            + $"source: {OneLine(source)}\nreason: {OneLine(reason)}\n---\n{text.ReplaceLineEndings("\n").Trim()}\n");
        return new Rule(id, OneLine(title), stage, text, true);
    }

    private static void RequireStage(string stage)
    {
        if (!Stages.Contains(stage)) throw new ToolError($"단계 '{stage}'는 없습니다. {string.Join(", ", Stages)} 중 하나입니다.");
    }

    private static List<Rule> Tracked() => ReadDir(Path.Combine(AppContext.BaseDirectory, "rules"), local: false);
    private List<Rule> LocalRules() => ReadDir(paths.Sub("rules"), local: true);

    private static List<Rule> ReadDir(string dir, bool local)
    {
        if (!Directory.Exists(dir)) return [];
        var list = new List<Rule>();
        foreach (var file in Directory.EnumerateFiles(dir, "*.md").OrderBy(f => f, StringComparer.OrdinalIgnoreCase))
        {
            var lines = File.ReadAllText(file, Encoding.UTF8).ReplaceLineEndings("\n").Split('\n');
            if (lines[0] != "---") continue;
            int end = Array.IndexOf(lines, "---", 1);
            if (end < 0) continue;
            var head = lines[1..end].Select(l => l.Split(':', 2)).Where(p => p.Length == 2).ToDictionary(p => p[0].Trim(), p => p[1].Trim());
            if (!head.TryGetValue("stage", out var stage) || !Stages.Contains(stage)) continue;
            var body = string.Join("\n", lines[(end + 1)..]).Trim();
            var id = Path.GetFileNameWithoutExtension(file);
            var title = head.GetValueOrDefault("title") ?? lines.FirstOrDefault(l => l.StartsWith("# "))?[2..].Trim() ?? id;
            list.Add(new Rule(id, title, stage, body, local));
        }
        return list;
    }

    private static string OneLine(string s) => s.ReplaceLineEndings(" ").Trim();

    private static HashSet<string> Bigrams(string s)
    {
        var chars = s.Where(char.IsLetterOrDigit).ToArray();
        return Enumerable.Range(0, Math.Max(0, chars.Length - 1)).Select(i => new string(chars, i, 2)).ToHashSet();
    }

    private static double Overlap(HashSet<string> a, HashSet<string> b) =>
        a.Count == 0 || b.Count == 0 ? 0 : (double)a.Count(b.Contains) / Math.Min(a.Count, b.Count) * Math.Min(1, 2.0 * Math.Min(a.Count, b.Count) / Math.Max(a.Count, b.Count));
}
