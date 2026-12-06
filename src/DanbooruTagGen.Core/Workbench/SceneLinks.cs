using DanbooruTagGen.Core.Models;

namespace DanbooruTagGen.Core.Workbench;

/// <summary>장면 카드 ↔ 이미지 연결 찾기.</summary>
public static class SceneLinks
{
    /// <summary>연결된 카드. 대안 슬롯 순번 → 인덱스가 범위 안이고 라벨이 같으면 그것, 아니면 라벨이 유일하게 같은 그룹.
    /// 둘 다 아니면 null("연결 없음") — 엉뚱한 카드에 붙이는 것보다 못 찾았다고 보이는 편이 낫다.</summary>
    public static AlternativeGroup? Resolve(Recipe recipe, SceneLink link)
    {
        var alt = recipe.Slots.OfType<AlternativeSlot>().ElementAtOrDefault(link.AltOrdinal);
        if (alt is null || link.AltOrdinal < 0) return null;
        if (link.GroupIndex >= 0 && link.GroupIndex < alt.Groups.Count && alt.Groups[link.GroupIndex].Label == link.GroupLabel)
            return alt.Groups[link.GroupIndex];
        var same = alt.Groups.Where(g => g.Label == link.GroupLabel).Take(2).ToList();
        return same.Count == 1 ? same[0] : null;
    }

    /// <summary>작업대에서 카드 이름을 바꾸면 연결의 라벨도 바꾼다(안 바꾸면 다음에 열 때 "연결 없음"이 된다).</summary>
    public static void OnGroupRenamed(WorkbenchMeta meta, int altOrdinal, int groupIndex, string newLabel)
    {
        for (int i = 0; i < meta.SceneLinks.Count; i++)
        {
            var l = meta.SceneLinks[i];
            if (l.AltOrdinal == altOrdinal && l.GroupIndex == groupIndex) meta.SceneLinks[i] = l with { GroupLabel = newLabel };
        }
    }

    /// <summary>어느 카드에도 연결되지 않은 이미지(연결이 없거나, 있어도 못 찾음). 경고 줄의 "연결 없는 이미지"다.</summary>
    public static IReadOnlyList<AnalyzedImage> Orphans(Recipe recipe, WorkbenchMeta meta) =>
        meta.Images.Where(img => !meta.SceneLinks.Any(l => l.ImageId == img.Id && Resolve(recipe, l) is not null)).ToList();
}
