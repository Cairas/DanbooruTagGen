namespace DanbooruTagGen.Core.Meaning;

/// <summary>뜻 비교에 넣는 글의 종류. 같은 뜻 비교는 양쪽에 같은 지시문을, 검색은 질문에만 지시문을 붙인다(<see cref="MeaningText"/>).</summary>
public enum MeaningKind { Compare, Query, Document }

/// <summary>글을 뜻 벡터로 바꾼다(설계 2026-12-11: 작은 뜻 비교 모델을 CPU에서). 벡터는 정규화돼 있어 내적이 곧 코사인이다.
/// 모델이 없거나 실패하면 null — 부르는 쪽은 그 기능만 예전 방식(낱말 겹침 · 글자 검색)으로 한다.</summary>
public interface IMeaning
{
    Task<IReadOnlyList<float[]>?> EmbedAsync(IReadOnlyList<string> texts, MeaningKind kind, CancellationToken ct);
}
