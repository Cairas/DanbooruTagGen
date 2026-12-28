namespace DanbooruTagGen.Core.Workbench.Reading;

/// <summary>문장에서 캐릭터 몫으로 덜 것(설계 2026-12-28 R). <see cref="Clothing"/>: 컨셉의 옷이 빼기라 옷은 캐릭터 쪽에서 정한다 —
/// 참고 그림 캐릭터의 옷이 문장에 남으면 그 옷이 그려진다. <see cref="BreastSize"/>: 가슴 컨셉이 아니라 가슴 크기도 캐릭터 쪽 몸이다.
/// 기본값(둘 다 거짓)이면 지금과 같다 — 사용자가 직접 쓴 문장 · 두 쪽을 모르는 곳은 기본값을 쓴다.</summary>
public readonly record struct CharacterOwned(bool Clothing, bool BreastSize)
{
    /// <summary>옷을 덜어도 남길 걸친 것 — 컨셉 태그에 가면 · 헤드폰이 있으면(<see cref="ClothingWords.KeepOf"/>, 2026-12-29 AF).</summary>
    public WornKeep Keep { get; init; }
}
