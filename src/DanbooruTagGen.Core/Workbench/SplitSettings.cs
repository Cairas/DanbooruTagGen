namespace DanbooruTagGen.Core.Workbench;

/// <summary>분석 결과를 나누는 기준. <paramref name="FixedRatio"/> = 몇 장 중 몇 장 이상에 나와야 고정인지,
/// <paramref name="Threshold"/> = 이 확신도를 **넘는** 태그만 본다(공식 wd-tagger와 같은 엄격한 &gt;).
/// <paramref name="Parts"/> = 옷 · 부가 요소를 어떻게 쓸지([문장 분석] 첫 창에서 고른 것). null이면 그때마다 짐작한다(<see cref="ConceptParts.Guess"/>).</summary>
public sealed record SplitSettings(double FixedRatio = 0.5, float Threshold = 0.35f, ConceptParts? Parts = null)
{
    /// <summary>새 컨셉의 기준(설계 2026-12-27 P): 모든 그림에 나온 태그만 고정 — 절반 이상이면 몇 장에만 나온 행위 · 사람 태그가 모든 줄에 붙어
    /// 장면 카드의 그림과 부딪혔다. 이미 있는 컨셉은 저장한 기준 그대로다(처음 값 0.5는 바꾸지 않는다 — 작업대 정보가 없던 레시피가 쓴다).</summary>
    public static SplitSettings NewConcept { get; } = new(FixedRatio: 1.0);
}
