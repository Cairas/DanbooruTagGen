using DanbooruTagGen.Core.Models;
using DanbooruTagGen.Core.Workbench.Reading;

namespace DanbooruTagGen.Core.Workbench.Writing;

/// <summary>컨셉 바탕(설계 2026-12-29 AG — 사용자: "그림 ref일 경우는 base 표현이 있을 거고, 처음부터 자연어로 제작할 때 base 표현이 존재하잖아, 그걸 구별해서").
/// <see cref="Owned"/>: 켜진 축이 맡은 시각 칸과 빼기로 고른 옷 · 소품(<see cref="WorkbenchWarnings.SentenceElsewhere(Recipe, ConceptParts, WorkbenchContext, IReadOnlyCollection{RandomPoolSlot}?)"/>) —
/// 축 · 공용 풀에 쓸 때는 지금 쓰는 축(<see cref="AxesBeingWritten"/>)을 뺀 것. <see cref="PictureCards"/> · <see cref="WrittenCards"/>: 켜진 카드 중 그림이 이어진 것과 나머지.
/// 문장 만들기 · 고치기 · 표현 제안이 이것을 보고 맡은 칸을 쓰지 않고, 그림 바탕이면 축에 장면이 비워 둔 것만 더한다.</summary>
public sealed record ConceptBase(Elsewhere Owned, int PictureCards, int WrittenCards)
{
    public static ConceptBase None { get; } = new(Elsewhere.None, 0, 0);

    /// <summary>그림 바탕: 그림 카드가 있고 글 카드보다 적지 않다. 그림에서 온 장면은 자세 · 구도 · 옷 · 장소를 자세히 정한다.</summary>
    public bool FromPictures => PictureCards > 0 && PictureCards >= WrittenCards;

    /// <summary>켜진 묶음의 켜진 카드(비중 &gt; 0, 내용 있음)를 그림이 이어진 것과 나머지로 센다. 그림이 여러 장 이어진 카드도 한 장이다.</summary>
    public static (int Pictures, int Written) CountCards(Recipe recipe, WorkbenchMeta meta)
    {
        var linked = meta.SceneLinks.Select(l => SceneLinks.Resolve(recipe, l)).OfType<AlternativeGroup>()
            .ToHashSet(ReferenceEqualityComparer.Instance);
        int pictures = 0, written = 0;
        foreach (var card in recipe.Slots.OfType<AlternativeSlot>().Where(b => b.IsEnabled).SelectMany(b => b.Groups))
        {
            if (card.Weight <= 0 || card.Tags.Count == 0) continue;
            if (linked.Contains(card)) pictures++;
            else written++;
        }
        return (pictures, written);
    }

    /// <summary>지금 문장을 쓰는 축 — 맡은 칸에서 뺀다: 축 자리면 그 축, 공용 풀 자리면 이 컨셉에서 그 풀을 쓰는 축(<see cref="RandomPoolSlot.PoolId"/> ·
    /// <see cref="RandomPoolSlot.ExtraPoolIds"/>) — 표정 축이 쓰는 풀에 표정을 더하는데 표정 칸을 맡았다고 막지 않게. 그 밖의 자리는 없음.</summary>
    public static IReadOnlyList<RandomPoolSlot> AxesBeingWritten(Recipe recipe, WriterTarget? target) => target switch
    {
        WriteToAxis axis => [axis.Axis],
        WriteToPool pool => recipe.Slots.OfType<RandomPoolSlot>().Where(s => s.PoolId == pool.Pool.Id || s.ExtraPoolIds.Contains(pool.Pool.Id)).ToList(),
        _ => [],
    };

    /// <summary>[표현 제안…]의 상태 줄에 붙일 한 줄: 무엇을 기준으로 제안했는지. 카드도 맡은 칸도 없으면 빈 문자열.</summary>
    public string Describe()
    {
        var parts = new List<string>(2);
        if (FromPictures) parts.Add($"그림에서 온 장면 {PictureCards}장 기준 — 그림이 정한 자세 · 구도는 건드리지 않는 제안입니다.");
        else if (PictureCards + WrittenCards > 0) parts.Add($"글로 쓴 장면 기준(글 {WrittenCards}장 · 그림 {PictureCards}장) 제안입니다.");
        if (OwnedKo(Owned) is { Length: > 0 } owned) parts.Add($"이미 다른 곳에서 고르는 것({owned})은 제안하지 않습니다.");
        return string.Join(" ", parts);
    }

    /// <summary>맡은 칸의 한국어 이름(" · "로 이음). 없으면 빈 문자열.</summary>
    public static string OwnedKo(Elsewhere owned) => string.Join(" · ", Parts.Where(p => owned.HasFlag(p.Flag)).Select(p => p.Ko));

    private static readonly (Elsewhere Flag, string Ko)[] Parts =
    [
        (Elsewhere.Expression, "표정"),
        (Elsewhere.Viewpoint, "구도 · 카메라"),
        (Elsewhere.Pose, "자세"),
        (Elsewhere.Position, "체위"),
        (Elsewhere.Clothing, "옷"),
        (Elsewhere.Props, "소품"),
    ];
}
