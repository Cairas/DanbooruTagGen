using DanbooruTagGen.Core.Models;

namespace DanbooruTagGen.Core.Workbench;

/// <summary>작업대 변주 축을 공용 풀로 저장(사용자 승인 2026-12-09): 표정 · 숨 · 빛처럼 컨셉과 상관없는 축을 다른 컨셉에서
/// [+ 축 추가 ▾ › 풀로 만들기…]로 다시 쓰려고. 축은 그대로 둔다(레시피를 말없이 바꾸지 않는다).</summary>
public static class AxisToPool
{
    /// <summary>축이 직접 가진 후보로 새 풀을 만든다 — 붙은 풀은 이미 공용이라 넣지 않는다. 원문 · 순서 그대로.
    /// 이름이 비면 축 이름(그것도 비면 "풀"), 이미 있는 풀 이름이면 " 2", " 3"…을 붙인다. 자기 후보가 없으면 null.</summary>
    public static Pool? Make(RandomPoolSlot axis, string name, IEnumerable<Pool> existing)
    {
        if (axis.Tags.Count == 0) return null;
        var baseName = !string.IsNullOrWhiteSpace(name) ? name.Trim()
                     : !string.IsNullOrWhiteSpace(axis.Label) ? axis.Label.Trim()
                     : "풀";
        var taken = existing.Select(p => p.Name.Trim()).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var unique = baseName;
        for (int n = 2; taken.Contains(unique); n++) unique = $"{baseName} {n}";
        var pool = new Pool { Name = unique };
        foreach (var t in axis.Tags) pool.Candidates.Add(t);
        return pool;
    }
}
