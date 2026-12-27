using System.Text.RegularExpressions;

namespace DanbooruTagGen.Core.Workbench.Reading;

/// <summary>장면 문장을 문장 조각으로 나누고 잇는다(설계 2026-12-27 P). [문제 고치기]가 문제 있는 문장만 다시 쓰게 하고 나머지 문장은 글자 그대로 둔다 —
/// 글 전체를 다시 쓰게 하면 고칠 곳은 하나인데 다른 문장에 새 문제가 끼거나 글이 줄어 답을 버렸다(사용자가 본 "문제를 줄인 답을 받지 못했습니다", 2026-12-27).</summary>
public static partial class SentencePieces
{
    // 문장 끝(. ! ?, 닫는 따옴표 · 괄호까지) 뒤의 빈칸. 빈칸이 없는 1.5 같은 수는 나누지 않는다.
    [GeneratedRegex(@"(?<=[.!?][""'’”)\]]?)\s+(?=\S)")]
    private static partial Regex Boundary();

    // 마디의 경계: 쉼표 · 쌍반점 · 빈칸을 둔 줄표.
    [GeneratedRegex(@"\s*(?:[,;]|\s[—–-]\s)\s*")]
    private static partial Regex ClauseMark();

    [GeneratedRegex(@"[.!?][""'’”)\]]?$")]
    private static partial Regex Ending();

    /// <summary>문장 조각들(앞뒤 빈칸을 떼고, 빈 것은 뺀다). 문장 끝이 없으면 한 조각.</summary>
    public static IReadOnlyList<string> Of(string text) =>
        Boundary().Split((text ?? "").Trim()).Select(s => s.Trim()).Where(s => s.Length > 0).ToList();

    /// <summary>조각들을 빈칸 하나로 잇는다. 빈 조각(뺀 문장)은 건너뛴다.</summary>
    public static string Join(IEnumerable<string> pieces) => string.Join(" ", pieces.Select(p => p.Trim()).Where(p => p.Length > 0));

    /// <summary>다시 받은 문장이 문장 끝 없이 왔으면 마침표를 붙인다 — 다음 문장과 이어 붙지 않게. 빈 글은 그대로.</summary>
    public static string Ended(string piece)
    {
        var trimmed = (piece ?? "").Trim();
        return trimmed.Length == 0 || Ending().IsMatch(trimmed) ? trimmed : trimmed + ".";
    }

    /// <summary>앱이 고치지 못한 곳을 뺀다: <paramref name="piece"/>에서 <paramref name="words"/>(문제 낱말 · 그림에 없다고 짚은 곳) 가운데 하나라도 든 마디(쉼표 · 쌍반점으로 나뉜 곳)를 뺀다.
    /// 첫 마디(주절)에 들어 있으면 문장째 뺀다(빈 글) — 주절을 빼고 남은 마디는 문장이 되지 못한다. 든 곳이 없으면 그대로.
    /// 낱말은 낱말 전체로만 맞춘다(knot에 not이 있다). 대소문자 · 띄어쓰기는 가리지 않는다.</summary>
    public static string Cut(string piece, IReadOnlyList<string> words)
    {
        var finders = words.Select(Finder).OfType<Regex>().ToList();
        if (finders.Count == 0 || !finders.Any(f => f.IsMatch(piece))) return piece;
        var marks = ClauseMark().Matches(piece);
        // 마디: [시작, 끝) — 앞 마디의 경계(쉼표 등)는 그 마디에 붙여, 마디를 빼면 그 경계도 같이 빠지게 한다
        var clauses = new List<(int Start, int End)>();
        int start = 0;
        foreach (Match m in marks)
        {
            clauses.Add((start, m.Index));
            start = m.Index;
        }
        clauses.Add((start, piece.Length));
        bool Has((int Start, int End) c) => finders.Any(f => f.IsMatch(piece[c.Start..c.End]));
        if (Has(clauses[0])) return "";
        var kept = string.Concat(clauses.Where(c => !Has(c)).Select(c => piece[c.Start..c.End])).TrimEnd();
        var ending = Ending().Match(piece.TrimEnd());
        kept = kept.TrimEnd(',', ';', ' ', '—', '–', '-');
        if (ending.Success && !Ending().IsMatch(kept)) kept += ending.Value[..1];
        return kept;
    }

    private static Regex? Finder(string phrase)
    {
        var parts = (phrase ?? "").Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
        return parts.Length == 0 ? null
            : new Regex(@"(?<![\w'-])" + string.Join(@"\s+", parts.Select(Regex.Escape)) + @"(?![\w'-])", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
    }
}
