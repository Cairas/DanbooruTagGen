namespace DanbooruTagGen.Core.Workbench.Reading;

/// <summary>레시피의 켜진 변주 축이 맡은 시각 칸. 그 칸은 줄마다 거기서 고르니 장면 문장에는 쓰지 말라고 한다(한 줄에서 부딪힌다).
/// 그림 읽기 묘사에는 다 적는다 — 읽기는 레시피와 상관없이 남기는 기록이다.
/// <see cref="Clothing"/> · <see cref="Props"/>는 옷 · 부가 요소를 빼기로 고른 것(<see cref="ConceptParts"/> — 축이 있으면 그렇게 짐작한다).</summary>
[Flags]
public enum Elsewhere
{
    None = 0,
    Expression = 1,
    Viewpoint = 2,
    Pose = 4,
    Position = 8,
    /// <summary>옷 · 장신구는 다른 데서(옷 축 · 캐릭터 쪽) — 문장은 벗은 정도만.</summary>
    Clothing = 16,
    /// <summary>소품 · 도구 · 몸 장식은 다른 데서 — 문장에 쓰지 않는다.</summary>
    Props = 32,
}
