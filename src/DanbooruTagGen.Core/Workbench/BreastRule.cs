using DanbooruTagGen.Core.Generation;

namespace DanbooruTagGen.Core.Workbench;

/// <summary>가슴 크기·breasts 판단(사용자 결정 2026-12-06). 가슴을 직접 다루는 장면이 고정 기준 이상의 이미지에 나오면 가슴 컨셉으로 보고,
/// 이미지마다 가장 확실한(점수가 높은) 크기 하나만 그 장면에 둔다 — 태거는 한 이미지에 크기 둘을 같이 내는 일이 많다.
/// 가슴 컨셉이 아니면 크기와 breasts는 캐릭터 체형이라 뺀다(사용자가 제외 칸에서 끌어올 수 있다).</summary>
public sealed class BreastRule
{
    public static readonly IReadOnlyList<string> SizeTags =
        ["flat_chest", "small_breasts", "medium_breasts", "large_breasts", "huge_breasts", "gigantic_breasts"];

    public const string BreastsTag = "breasts";

    /// <summary>가슴을 직접 다루는 장면(태거 어휘의 이름). 노출(nipples 등)은 벗은 장면마다 나오므로 넣지 않는다.</summary>
    public static readonly IReadOnlyList<string> FocusTags =
    [
        "paizuri", "after_paizuri", "cooperative_paizuri", "paizuri_under_clothes", "perpendicular_paizuri", "straddling_paizuri",
        "paizuri_invitation", "between_breasts", "penis_to_breast", "cum_on_breasts",
        "grabbing_another's_breast", "grabbing_own_breast", "guided_breast_grab", "hands_on_own_breasts",
        "breast_press", "breasts_squeezed_together", "breast_smother", "face_to_breasts", "head_between_breasts", "breast_focus",
        "breast_sucking", "licking_nipple", "nipple_stimulation", "nipple_tweak", "nipple_pull", "tweaking_own_nipple",
        "nipple_clamps", "vibrator_on_nipple", "breast_bondage",
        "lactation", "breast_milk", "breastfeeding", "projectile_lactation", "breast_expansion", "bouncing_breasts",
    ];

    public const string NotMostCertainReason = "이미지마다 더 확실한 가슴 크기가 있음 → 제외";

    private static readonly HashSet<string> SizeKeys = new(SizeTags, StringComparer.Ordinal);
    private static readonly HashSet<string> FocusKeys = new(FocusTags, StringComparer.Ordinal);

    private readonly Dictionary<string, string> _bestSize = new(StringComparer.Ordinal);

    public BreastRule(IReadOnlyList<AnalyzedImage> images, SplitSettings settings)
    {
        Total = images.Count;
        foreach (var img in images)
        {
            string? best = null;
            float bestScore = 0;
            bool focus = false;
            foreach (var (tag, score) in img.General)
            {
                if (score <= settings.Threshold) continue;
                var key = TagKey.KeyOf(tag);
                if (FocusKeys.Contains(key)) focus = true;
                else if (SizeKeys.Contains(key) && score > bestScore) { best = tag; bestScore = score; }
            }
            if (focus) FocusImages++;
            if (best is not null) _bestSize[img.Id] = best;
        }
        IsConcept = Total > 0 && FocusImages >= WorkbenchRules.FixedMinCount(Total, settings.FixedRatio);
    }

    public int Total { get; }

    /// <summary>가슴을 직접 다루는 장면이 나온 이미지 수.</summary>
    public int FocusImages { get; }

    /// <summary>가슴 장면이 고정 기준(<see cref="WorkbenchRules.FixedMinCount"/>) 이상인가.</summary>
    public bool IsConcept { get; }

    public string NotConceptReason => $"가슴 장면 {FocusImages}/{Total}장 · 가슴 컨셉 아님 → 제외";

    /// <summary>이 규칙이 다루는 태그(크기 또는 breasts)인가. <paramref name="key"/> = <see cref="TagKey.KeyOf"/>.</summary>
    public static bool Covers(string key) => key == BreastsTag || SizeKeys.Contains(key);

    public static bool IsSize(string key) => SizeKeys.Contains(key);

    /// <summary>그 이미지에서 점수가 가장 높은 크기 태그(분석 결과의 이름 그대로). 없으면 null.</summary>
    public string? BestSizeOf(string imageId) => _bestSize.GetValueOrDefault(imageId);
}
