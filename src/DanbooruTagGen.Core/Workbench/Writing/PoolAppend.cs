using DanbooruTagGen.Core.Models;

namespace DanbooruTagGen.Core.Workbench.Writing;

/// <summary>공용 풀에 이어서 추가(사용자 요청 2026-12-12). 늘 뒤에 붙이고 덮어쓰지 않는다. 풀은 레시피의 되돌리기에 들지 않으므로
/// 넣은 것을 돌려줘 창이 [방금 추가한 것 빼기]를 할 수 있게 한다.</summary>
public static class PoolAppend
{
    /// <summary>같은 글이 이미 있는 것은 건너뛴다(세기가 달라도). 실제로 넣은 원문을 돌려준다.</summary>
    public static IReadOnlyList<string> Add(Pool pool, IReadOnlyList<string> sentences, double weight) =>
        SentenceInsert.Append(pool.Candidates, sentences.Select(Reading.SentenceGuard.Clean).Where(t => t.Length > 0).Distinct(StringComparer.Ordinal).ToList(), weight);

    /// <summary>넣은 그대로 남아 있는 것만 뺀다 — 그사이 고친 것은 사용자의 것이다. 뺀 개수를 돌려준다.</summary>
    public static int Remove(Pool pool, IReadOnlyList<string> placed)
    {
        int removed = 0;
        foreach (var raw in placed)
            if (pool.Candidates.Remove(raw)) removed++;
        return removed;
    }

    /// <summary>후보가 같은 새 풀 "이름 (내 것)"(있으면 번호). 프로그램이 준 풀은 갱신 때 덮이므로 고치기 전에 쓴다.</summary>
    public static Pool CopyOf(Pool pool, IEnumerable<Pool> existing)
    {
        var taken = existing.Select(p => p.Name.Trim()).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var baseName = pool.Name.Trim() + " (내 것)";
        var name = baseName;
        for (int n = 2; taken.Contains(name); n++) name = $"{baseName} {n}";
        var copy = new Pool { Name = name };
        foreach (var c in pool.Candidates) copy.Candidates.Add(c);
        return copy;
    }
}
