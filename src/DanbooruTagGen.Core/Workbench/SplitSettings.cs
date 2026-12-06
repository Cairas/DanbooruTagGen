namespace DanbooruTagGen.Core.Workbench;

/// <summary>분석 결과를 나누는 기준. <paramref name="FixedRatio"/> = 몇 장 중 몇 장 이상에 나와야 고정인지,
/// <paramref name="Threshold"/> = 이 확신도를 **넘는** 태그만 본다(공식 wd-tagger와 같은 엄격한 &gt;).</summary>
public sealed record SplitSettings(double FixedRatio = 0.5, float Threshold = 0.35f);
