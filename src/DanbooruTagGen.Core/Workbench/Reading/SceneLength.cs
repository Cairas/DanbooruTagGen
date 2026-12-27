namespace DanbooruTagGen.Core.Workbench.Reading;

/// <summary>장면 문장 길이(설계 2026-12-27 N): 사용자가 본 "고치면 글이 너무 짧다 · 그림을 60%쯤만 따른다".
/// <see cref="Short"/>은 예전 질문 그대로(짧은 문장 2~3개 — 견주기용), <see cref="Detailed"/> · <see cref="Full"/>은 더 길게,
/// 구도 → 자세 → 다른 사람 → 손 → 옷 → 장소 차례로 위치 말과 함께 묻는다(Anima 안내: 첫 문장은 사람을 그림 안에 두고, 사람마다 한 문장).
/// 그림 모델 쪽 한도는 넉넉하다(T5 512토큰, 영어 1낱말 ≈ 1.1토큰) — 길이는 정확도와 문장 세기로 고른다.
/// O(2026-12-27, 사용자: "구도랑 신체 부분을 좀 세세하게 나누어서"): 자세를 부위마다(몸 전체 · 가슴과 골반 방향 · 머리 · 팔 · 다리 · 무게) 묻게 되어
/// 자세히 100 → 120낱말(4~6문장), 아주 자세히 140 → 170낱말(5~8문장). 짧게는 그대로.</summary>
public enum SceneLength { Short = 0, Detailed = 1, Full = 2 }

public static class SceneLengths
{
    /// <summary>처음 값. 아주 길면 덜 따른다는 보고가 있어(Anima 사용기 · DetailMaster) 가운데를 둔다.</summary>
    public const SceneLength Default = SceneLength.Detailed;

    /// <summary>모든 문장을 합친 낱말 한도. 이어지는 작품(<paramref name="story"/>)은 전제가 따로 있어 10낱말 적다.</summary>
    public static int Words(this SceneLength size, bool story) => Picture(size) - (story ? 10 : 0);

    /// <summary>이보다 길면 "너무 김"으로 짚는다(한도 + 20 — 말로 고치기도 이만큼까지 받는다).</summary>
    public static int MostWords(this SceneLength size) => Picture(size) + 20;

    /// <summary>질문에 쓸 문장 수("2 or 3" 등). 한 문장은 늘 <see cref="ReadingPrompts.SentenceWords"/>낱말 이하.</summary>
    public static string Sentences(this SceneLength size) => Known(size) switch
    {
        SceneLength.Short => "2 or 3",
        SceneLength.Full => "5 to 8",
        _ => "4 to 6",
    };

    /// <summary>설정 파일의 모르는 값은 처음 값으로.</summary>
    public static SceneLength Known(SceneLength size) => Enum.IsDefined(size) ? size : Default;

    private static int Picture(SceneLength size) => Known(size) switch
    {
        SceneLength.Short => 60,
        SceneLength.Full => 170,
        _ => 120,
    };
}
