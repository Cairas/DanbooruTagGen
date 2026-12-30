namespace DanbooruTagGen.Core.Workbench.Reading;

/// <summary>지난 문장 분석에서 받은 것 — 확인 창을 모델 없이 다시 열려고(사용자 요청 2026-12-22). 창을 닫을 때(넣기 · 취소) 창의 지금 글로 바뀐다.
/// 되돌리기와 상관없이 남는다(<see cref="WorkbenchDocument"/>가 찍지 않고 이어 간다 — 그림을 읽은 결과처럼). 새로 분석하면 바뀐다.</summary>
/// <param name="Lines">이미지 Id → 장면 문장. 받지 못한 그림은 빈 문장.</param>
/// <param name="LinesPremise">장면 문장을 쓸 때 맥락으로 준 전제.</param>
public sealed record SavedAnalysis(ImagesKind Kind, DateTime At, StoryFacts? Facts, IReadOnlyList<PremiseCandidate> Premises,
    IReadOnlyDictionary<string, SceneLine> Lines, string LinesPremise)
{
    /// <summary>사람이 고치거나 다시 받은 줄(넣을 때 사람이 고친 것으로 표시한다 — 창을 닫았다 열어도).</summary>
    public IReadOnlyList<string> Edited { get; init; } = [];

    /// <summary>JoyCaption만으로 받은 결과(다시 열어도 [다시 받기]는 JoyCaption이, 읽은 내용 없는 그림도 줄을 남긴다). 예전 파일은 거짓.</summary>
    public bool Direct { get; init; }

    /// <summary>문장 쓸 때 그림도 보고 받은 결과(다시 열어도 글 모델의 [다시 받기]가 그 그림을 함께 본다). 예전 파일은 거짓.</summary>
    public bool Seen { get; init; }

    /// <summary>그림과 맞대보기(설계 2026-12-26 E)가 짚은 곳: 그림 Id → 그 줄에서 그림에 없다고 한 말. 다시 열어도 지금 글에 남은 것만 확인할 것으로 보인다.
    /// 맞대보지 않았거나 예전 파일이면 비어 있다.</summary>
    public IReadOnlyDictionary<string, IReadOnlyList<string>> Unseen { get; init; } = new Dictionary<string, IReadOnlyList<string>>(StringComparer.Ordinal);

    /// <summary>그림과 맞대보기가 짚은 글에 빠진 것(설계 2026-12-30 AL): 그림 Id → 그 그림에 있는데 줄이 말하지 않은 것. 다시 열어도 지금 글에 아직 빠진 것만 보인다.
    /// 맞대보지 않았거나 예전 파일이면 비어 있다.</summary>
    public IReadOnlyDictionary<string, IReadOnlyList<string>> LeftOut { get; init; } = new Dictionary<string, IReadOnlyList<string>>(StringComparer.Ordinal);
}
