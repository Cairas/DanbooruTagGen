using System.Globalization;
using DanbooruTagGen.Core.Generation;

namespace DanbooruTagGen.Core.Workbench.Writing;

public enum StrengthChange { Up, Down, Set, Clear }

/// <summary>후보 하나의 바뀜(되돌리기에도 쓴다).</summary>
public sealed record StrengthEdit(int Index, string Old, string New);

/// <summary><see cref="Skipped"/>: 세기를 하나로 정할 수 없거나(묶음 · 범위) 바꾸면 같은 후보가 둘이 되는 것,
/// <see cref="AtLimit"/>: 이미 그 값이거나 끝이라 그대로인 것.</summary>
public sealed record StrengthPlan(IReadOnlyList<StrengthEdit> Edits, int Skipped, int AtLimit);

/// <summary>후보 여럿의 세기(강조 가중치)를 한 번에(설계 2026-12-12). 문장은 <see cref="SentenceStrength"/>와 같은 규칙이고,
/// 여기서는 태그 하나도 다룬다(<c>smile</c> → <c>(smile:1.2)</c>). 자주도 접두(<c>N::</c>)와 동반 태그는 그대로 둔다.</summary>
public static class BulkStrength
{
    /// <summary>후보의 세기. 하나로 정할 수 없으면 null.</summary>
    public static double? Of(string raw) => SentenceStrength.Of(raw) ?? FindTag(raw)?.Weight;

    /// <summary>세기를 바꾼 원문. 1이면 뜻이 그대로일 때만 괄호를 벗긴다. 하나로 정할 수 없으면 null.</summary>
    public static string? With(string raw, double weight)
    {
        var weighted = SentenceStrength.Of(raw) is not null ? SentenceStrength.With(raw, weight)
            : FindTag(raw) is { } tag ? $"{tag.Prefix}({tag.Text}:{SentenceStrength.Format(weight)})"
            : null;
        if (weighted is null || !SameMeaning(raw, weighted)) return null;
        if (weight != 1) return weighted;
        var bare = weighted.Replace(":1)", ")", StringComparison.Ordinal);
        int open = bare.IndexOf('('), close = bare.LastIndexOf(')');
        if (open < 0 || close != bare.Length - 1) return weighted;   // 뒤에 동반 태그가 있다
        bare = bare[..open] + bare[(open + 1)..close];
        return SameMeaning(raw, bare) ? bare : weighted;
    }

    /// <param name="picked">바꿀 후보 번호. null이면 전부.</param>
    /// <param name="value"><see cref="StrengthChange.Set"/>일 때의 값.</param>
    public static StrengthPlan Plan(IReadOnlyList<string> raws, IReadOnlyCollection<int>? picked, StrengthChange change, double value = 1)
    {
        var now = raws.ToList();
        var edits = new List<StrengthEdit>();
        int skipped = 0, same = 0;
        foreach (int i in (picked ?? Enumerable.Range(0, raws.Count).ToList()).Where(i => i >= 0 && i < raws.Count).OrderBy(i => i))
        {
            if (Of(now[i]) is not { } weight) { skipped++; continue; }
            var target = change switch
            {
                StrengthChange.Up => Stepped(weight, +0.1),
                StrengthChange.Down => Stepped(weight, -0.1),
                StrengthChange.Set => value,
                _ => 1.0,
            };
            if (target == weight && change != StrengthChange.Clear) { same++; continue; }
            if (With(now[i], target) is not { } edited) { skipped++; continue; }
            if (edited == now[i]) { same++; continue; }
            if (now.Contains(edited)) { skipped++; continue; }
            edits.Add(new StrengthEdit(i, now[i], edited));
            now[i] = edited;
        }
        return new StrengthPlan(edits, skipped, same);
    }

    /// <summary>장면 카드 · 고정 줄처럼 문장과 태그가 섞인 자리에서 바꿀 번호: 문장만, <paramref name="withTags"/>면 태그도.</summary>
    public static IReadOnlyList<int> Targets(IReadOnlyList<string> raws, bool withTags) =>
        Enumerable.Range(0, raws.Count).Where(i => withTags || BundleTags.IsSentence(raws[i])).ToList();

    /// <summary>화면에 보일 글(세기 괄호를 벗긴 것). 벗길 수 없으면 원문.</summary>
    public static string TextOf(string raw) =>
        Of(raw) is not null && SentenceStrength.Wrapped(raw.Trim()) is { } inner ? inner.Text : raw;

    /// <summary>여러 자리의 결과를 하나로(보고용 — 번호는 자리마다 따로다).</summary>
    public static StrengthPlan Sum(IEnumerable<StrengthPlan> plans)
    {
        var all = plans.ToList();
        return new StrengthPlan(all.SelectMany(p => p.Edits).ToList(), all.Sum(p => p.Skipped), all.Sum(p => p.AtLimit));
    }

    /// <summary>결과 한 줄. 건너뛴 것을 숨기지 않는다.</summary>
    public static string Report(StrengthPlan plan)
    {
        var parts = new List<string> { plan.Edits.Count > 0 ? $"세기 {plan.Edits.Count}개 바꿈" : "세기를 바꾼 것이 없습니다" };
        if (plan.Skipped > 0) parts.Add($"{plan.Skipped}개 건너뜀(묶음이거나 바꾸면 같은 후보가 둘이 됨)");
        if (plan.AtLimit > 0) parts.Add($"{plan.AtLimit}개는 이미 그 값이거나 끝({SentenceStrength.Format(SentenceStrength.Min)}~{SentenceStrength.Max:0.0})");
        return string.Join(" · ", parts);
    }

    public static void Apply(IList<string> raws, IReadOnlyList<StrengthEdit> edits)
    {
        foreach (var e in edits) raws[e.Index] = e.New;
    }

    /// <summary>바꾼 그대로 남아 있는 것만 되돌린다(그사이 순서가 바뀌었어도 글로 찾는다). 되돌린 개수를 돌려준다.</summary>
    public static int Undo(IList<string> raws, IReadOnlyList<StrengthEdit> edits)
    {
        int undone = 0;
        foreach (var e in edits.Reverse())
        {
            int i = raws.IndexOf(e.New);
            if (i < 0 || raws.Contains(e.Old)) continue;
            raws[i] = e.Old;
            undone++;
        }
        return undone;
    }

    /// <summary>직접 넣은 값. 범위(0.5~2.0) 밖이나 숫자가 아니면 null.</summary>
    public static double? Parse(string text) =>
        double.TryParse((text ?? "").Trim(), NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out var v)
        && v is >= SentenceStrength.Min and <= SentenceStrength.Max ? Math.Round(v, 2) : null;

    private static double Stepped(double weight, double by) =>
        Math.Clamp(Math.Round(weight + by, 2), SentenceStrength.Min, SentenceStrength.Max);

    private static bool SameMeaning(string a, string b) => TagKey.Keys(a).SequenceEqual(TagKey.Keys(b), StringComparer.Ordinal);

    private readonly record struct Tag(string Prefix, string Text, double Weight);

    /// <summary>조각이 하나뿐인 후보: 맨 것이면 세기 1, <c>(본문:숫자)</c> 한 겹이면 그 숫자.</summary>
    private static Tag? FindTag(string raw)
    {
        raw ??= "";
        var pick = TagKey.ParsePickWeight(raw);
        var body = pick.Explicit ? pick.Body : raw;
        var prefix = raw[..(raw.Length - body.Length)];
        body = body.Trim();
        if (body.Length == 0 || pick.Error is not null || body.Contains(TagKey.ImpliesPrefix, StringComparison.OrdinalIgnoreCase)) return null;
        if (body.Count(c => c == '(') != body.Count(c => c == ')') || TagKey.Split(body).Count != 1) return null;   // 이모티콘 :( 은 감싸면 깨진다
        if (body[0] != '(') return new Tag(prefix, body, 1.0);
        return SentenceStrength.Wrapped(body) is { } inner && !inner.Text.StartsWith('(') ? new Tag(prefix, inner.Text, inner.Weight) : null;
    }
}
