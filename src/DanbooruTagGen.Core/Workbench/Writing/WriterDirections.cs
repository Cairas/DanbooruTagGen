using DanbooruTagGen.Core.Workbench.Reading;

namespace DanbooruTagGen.Core.Workbench.Writing;

/// <summary>퍼뜨리기의 방향 하나. <see cref="Key"/>는 모델 답의 칸 이름, <see cref="Label"/>은 화면 꼬리표, <see cref="Instruction"/>은 모델에게 줄 지시.</summary>
public sealed record WriterDirection(string Key, string Label, string Instruction);

/// <summary>자리 하나의 방향(없으면 null)과 컨셉 바탕 때문에 뺀 방향(설계 2026-12-29 AG).</summary>
public sealed record WriterDirectionPlan(IReadOnlyList<WriterDirection>? Directions, IReadOnlyList<(string Label, string Why)> Skipped)
{
    /// <summary>뺀 방향을 알리는 한 줄(" · "로 이음). 없으면 빈 문자열.</summary>
    public string Note => Skipped.Count == 0 ? "" : "뺀 방향: " + string.Join(" · ", Skipped.Select(s => $"{s.Label}({s.Why})")) + ".";
}

/// <summary>"여러 방향으로" 후보를 받을 때 쓰는 방향 목록(설계 2026-12-08). 후보는 방향마다 하나씩 — 한 방향으로 쏠리지 않게.</summary>
public static class WriterDirections
{
    /// <summary>이웃 장면(새 장면 카드): 씨앗 장면 자체와 그 앞뒤·옆.</summary>
    public static IReadOnlyList<WriterDirection> Neighbors { get; } = new WriterDirection[]
    {
        new("same", "그대로", "the requested scene itself, as the request describes it"),
        new("before", "직전", "the moment just before the requested scene"),
        new("after", "직후", "the moment just after the requested scene"),
        new("place", "다른 장소", "the same kind of moment in a different place"),
        new("pose", "다른 자세", "the same moment with a clearly different body position"),
        new("reaction", "다른 반응", "the same moment with a different feeling or attitude shown in the face and body"),
    };

    /// <summary>같은 순간(장면 넓히기 · 변주 축): 장면은 그대로 두고 한 가지만 바꾼다.</summary>
    public static IReadOnlyList<WriterDirection> Moment { get; } = new WriterDirection[]
    {
        new("face", "표정·시선", "change only the facial expression and where the eyes look"),
        new("body", "몸의 반응", "change only how the body reacts: skin, sweat, trembling, breathing or muscle tension"),
        new("pose_detail", "자세 디테일", "keep the pose but change a detail of the hands, arms, legs, back or head"),
        new("camera", "구도·카메라", "change only the camera angle, distance or framing"),
        new("surroundings", "주변 디테일", "change only the light or a small detail of the surroundings that is already there"),
    };

    /// <summary>자리마다 쓸 방향. 전제와 "장면 카드에 문장 더하기"는 한 방향이라 null.</summary>
    public static IReadOnlyList<WriterDirection>? For(WriterTarget target) => target switch
    {
        WriteToNewCard => Neighbors,
        WriteToAxis or WriteToNewAxis or WriteToPool or SpreadCard => Moment,
        _ => null,
    };

    /// <summary>바탕에 맞춘 방향(설계 2026-12-29 AG): 맡은 칸을 바꾸는 방향은 뺀다 — 그 칸은 축이 고르니 한 줄에서 부딪힌다.
    /// 축 자리이고 그림 바탕이면 구도 · 자세 디테일도 뺀다(그림 장면이 정한다 — 형제 카드는 그 카드의 변형이라 남긴다).
    /// 다 빼도 몸의 반응 · 주변 디테일(새 장면이면 그대로 · 직전 · 직후 · 다른 장소)은 남는다.</summary>
    public static IReadOnlyList<WriterDirection>? For(WriterTarget target, ConceptBase basis)
    {
        if (For(target) is not { } all) return null;
        var skipped = Skipped(target, basis);
        return skipped.Count == 0 ? all : all.Where(d => !skipped.Any(s => s.Label == d.Label)).ToList();
    }

    /// <summary>뺀 방향과 까닭(창의 상태 줄이 보인다). 빼는 것이 없으면 빈 목록.</summary>
    public static IReadOnlyList<(string Label, string Why)> Skipped(WriterTarget target, ConceptBase basis)
    {
        if (For(target) is not { } all) return [];
        var owned = basis.Owned;
        bool pictures = basis.FromPictures && target is WriteToAxis or WriteToNewAxis or WriteToPool;
        var skipped = new List<(string, string)>();
        foreach (var d in all)
        {
            string? why = d.Key switch
            {
                "face" or "reaction" when owned.HasFlag(Elsewhere.Expression) => "켜진 표정 축이 정함",
                "camera" when owned.HasFlag(Elsewhere.Viewpoint) => "켜진 시점 축이 정함",
                "camera" when pictures => PictureWhy,
                "pose" or "pose_detail" when PoseAxes(owned) is { } axes => $"켜진 {axes} 축이 정함",
                "pose_detail" when pictures => PictureWhy,
                _ => null,
            };
            if (why is not null) skipped.Add((d.Label, why));
        }
        return skipped;
    }

    private const string PictureWhy = "그림에서 온 장면이 정함";

    private static string? PoseAxes(Elsewhere owned) => (owned.HasFlag(Elsewhere.Pose), owned.HasFlag(Elsewhere.Position)) switch
    {
        (true, true) => "자세 · 체위",
        (true, false) => "자세",
        (false, true) => "체위",
        _ => null,
    };
}
