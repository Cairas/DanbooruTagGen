using System.ComponentModel;
using DanbooruTagGen.Core.Generation;

namespace DanbooruTagGen.Mcp.Services;

/// <summary>conflicts.csv 조작 하나.</summary>
public sealed record ConflictEdit
{
    [Description("add, replace, remove, dedupe(내용이 같은 규칙 줄은 첫 줄만 남긴다 — 라벨은 알림에만 쓰여 보지 않는다. 다른 칸은 비움)")] public string Op { get; init; } = "";
    [Description("replace·remove: 줄 번호(conflict_search가 보여 준 것)")] public int? Line { get; init; }
    [Description("replace·remove: 지금 그 줄에 적힌 내용 그대로")] public string? Expected { get; init; }
    [Description("add·replace: 새 줄. 라벨|태그,태그[|character][|면제 태그], 편 나눔은 a,b vs c,d, 주석은 #")] public string? Text { get; init; }
    [Description("add: 이 라벨의 마지막 줄 뒤에 넣는다(없으면 맨 끝)")] public string? AfterLabel { get; init; }
}

/// <summary>conflicts.csv의 글. 고친 줄 말고는 글자 그대로 둔다(만 줄이 넘는 손으로 쓴 파일이다).</summary>
public sealed partial class ConflictFile
{
    private readonly List<string> _lines;
    private readonly string _newLine;
    private readonly bool _endsWithNewLine;

    private ConflictFile(string text)
    {
        _newLine = text.Contains("\r\n") ? "\r\n" : "\n";
        _endsWithNewLine = text.EndsWith('\n');
        _lines = text.Split('\n').Select(l => l.TrimEnd('\r')).ToList();
        if (_endsWithNewLine) _lines.RemoveAt(_lines.Count - 1);
        if (text.Length == 0) _lines.Clear();
    }

    public static ConflictFile Load(string text) => new(text);

    public string ToText() => string.Join(_newLine, _lines) + (_endsWithNewLine && _lines.Count > 0 ? _newLine : "");

    /// <summary>라벨이나 주석에 낱말이 있거나, 그 태그를 멤버로 가진 줄.</summary>
    public IReadOnlyList<(int Line, string Text)> Search(string query)
    {
        var key = TagKey.Normalize(query);
        return _lines.Select((text, i) => (Line: i + 1, Text: text)).Where(l => Matches(l.Text, query, key)).ToList();
    }

    /// <summary>여러 조작을 한 번에. 줄 번호는 고치기 전 파일 기준이다.</summary>
    public (IReadOnlyList<string> Removed, IReadOnlyList<string> Added) Apply(IReadOnlyList<ConflictEdit> edits)
    {
        List<string> removed = [], added = [];
        var existing = _lines.ToHashSet(StringComparer.Ordinal);
        var replaced = new Dictionary<int, string?>();
        var inserts = new List<(int After, string Text)>();
        foreach (var e in edits)
        {
            switch (e.Op)
            {
                case "add":
                    var text = Valid(e.Text);
                    if (!text.StartsWith('#') && !existing.Add(text)) throw new ToolError($"같은 줄이 이미 있습니다: {TextCut.Cut(text, 120)}");
                    inserts.Add((e.AfterLabel is { } label ? LastLineOf(label) : _lines.Count, text));
                    added.Add(text);
                    break;
                case "replace":
                    replaced[Checked(e, replaced)] = Valid(e.Text);
                    removed.Add(e.Expected!);
                    added.Add(e.Text!.Trim());
                    break;
                case "remove":
                    replaced[Checked(e, replaced)] = null;
                    removed.Add(e.Expected!);
                    break;
                case "dedupe":
                    var twins = Duplicates().Where(i => !replaced.ContainsKey(i)).ToList();
                    if (twins.Count == 0) throw new ToolError("내용이 같은 규칙 줄이 없습니다.");
                    foreach (var i in twins)
                    {
                        replaced[i] = null;
                        removed.Add(_lines[i - 1]);
                    }
                    break;
                default:
                    throw new ToolError($"모르는 조작입니다: '{e.Op}' (add, replace, remove, dedupe)");
            }
        }

        var result = new List<string>(_lines.Count + inserts.Count);
        for (int i = 0; i <= _lines.Count; i++)
        {
            if (i > 0)
            {
                if (!replaced.TryGetValue(i, out var changed)) result.Add(_lines[i - 1]);
                else if (changed != null) result.Add(changed);
            }
            result.AddRange(inserts.Where(x => x.After == i).Select(x => x.Text));
        }
        _lines.Clear();
        _lines.AddRange(result);
        return (removed, added);
    }

    private int Checked(ConflictEdit e, Dictionary<int, string?> replaced)
    {
        int line = e.Line ?? throw new ToolError("line이 필요합니다.");
        if (line < 1 || line > _lines.Count) throw new ToolError($"{line}번째 줄이 없습니다(1~{_lines.Count}).");
        if (e.Expected is null || _lines[line - 1] != e.Expected)
            throw new ToolError($"{line}번째 줄이 예상과 다릅니다. 지금 내용: {TextCut.Cut(_lines[line - 1], 200)}");
        if (replaced.ContainsKey(line)) throw new ToolError($"{line}번째 줄을 두 번 고치려 했습니다.");
        return line;
    }

    /// <summary>앞에 내용이 같은 규칙 줄이 있는 줄들(줄 번호, 1부터). 주석 · 빈 줄 · requires 줄은 보지 않는다.</summary>
    private IEnumerable<int> Duplicates()
    {
        var seen = new HashSet<string>(StringComparer.Ordinal);
        for (int i = 0; i < _lines.Count; i++)
            if (SameRuleKey(_lines[i]) is { } key && !seen.Add(key)) yield return i + 1;
    }

    /// <summary>걸러내는 것이 같으면 같은 키: 라벨은 빼고(알림에만 쓰인다 — 예산 규칙은 라벨 머리의 "@자원:예산"까지), 멤버는 편마다 차례 없이,
    /// 편도 차례 없이, 나머지 칸(범위 · 면제)은 글 그대로. 규칙 줄이 아니면 null.</summary>
    internal static string? SameRuleKey(string line)
    {
        var t = line.Trim();
        if (t.Length == 0 || t.StartsWith('#') || t.StartsWith(RequiresRules.LinePrefix, StringComparison.OrdinalIgnoreCase)) return null;
        var parts = t.Split('|');
        if (parts.Length < 2) return null;
        var label = parts[0].Trim();
        // 예산 규칙은 라벨 머리가 예산이다 — 앱과 같은 꼴로 읽고, 못 읽으면 라벨 전체를 본다(덜 지우는 쪽)
        var head = !label.StartsWith('@') ? "" : BudgetHead().Match(label) is { Success: true } m ? $"@{m.Groups["res"].Value}:{m.Groups["limit"].Value}" : label;
        var cuts = TagKey.IndexesOfTopLevel(parts[1], " vs ");
        var sides = new List<string>();
        int from = 0;
        foreach (var cut in (cuts ?? []).Append(parts[1].Length))
        {
            sides.Add(string.Join(",", TagKey.SplitList(parts[1][from..cut]).Select(m => m.Trim()).Order(StringComparer.Ordinal)));
            from = Math.Min(parts[1].Length, cut + " vs ".Length);
        }
        return string.Join("|", [head, string.Join(" vs ", sides.Order(StringComparer.Ordinal)), .. parts.Skip(2).Select(p => p.Trim())]);
    }

    [System.Text.RegularExpressions.GeneratedRegex(@"^@(?<res>[^\s:|]+)\s*:\s*(?<limit>\S+)")]
    private static partial System.Text.RegularExpressions.Regex BudgetHead();

    private int LastLineOf(string label)
    {
        int i = _lines.FindLastIndex(l => LabelOf(l) == label.Trim());
        return i >= 0 ? i + 1 : throw new ToolError($"라벨 '{label}'인 줄이 없습니다.");
    }

    private static string Valid(string? text)
    {
        var t = text?.Trim() ?? "";
        if (t.Length == 0) throw new ToolError("text가 비었습니다.");
        if (t.Contains('\n') || t.Contains('\r')) throw new ToolError("한 조작에 한 줄만 쓸 수 있습니다.");
        if (t.StartsWith(RequiresRules.LinePrefix, StringComparison.OrdinalIgnoreCase)) throw new ToolError("상대 필요 규칙은 requires.csv(git 추적)라 고치지 않습니다. proposal_add로 남기세요.");
        if (!t.StartsWith('#') && LabelOf(t) is null or "") throw new ToolError($"라벨이 없습니다: {TextCut.Cut(t, 120)} (형식: 라벨|태그,태그)");
        return t;
    }

    private static string? LabelOf(string line) => line.StartsWith('#') ? null : line.IndexOf('|') is var bar and > 0 ? line[..bar].Trim() : null;

    private static bool Matches(string line, string query, string key)
    {
        if (line.StartsWith('#')) return line.Contains(query, StringComparison.OrdinalIgnoreCase);
        var parts = line.Split('|');
        if (parts.Length < 2) return false;
        return parts[0].Contains(query, StringComparison.OrdinalIgnoreCase)
               || parts.Where((_, i) => i is 1 or 3).SelectMany(p => p.Split(" vs ")).SelectMany(TagKey.SplitList)
                   .Any(m => TagKey.KeyOf(m) == key || m.LastIndexOf('=') is var eq and > 0 && TagKey.KeyOf(m[..eq]) == key);
    }
}
