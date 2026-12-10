namespace DanbooruTagGen.Core.Meaning;

/// <summary>모델에 넣을 글. Qwen3-Embedding은 질문 쪽에 할 일을 적은 지시문을 붙이고 문서 쪽은 그대로 둔다.
/// 같은 뜻 비교는 양쪽이 같은 자리라 둘 다 같은 지시문을 붙인다(실측 2026-12-11: 같은 뜻 0.78~0.82, 다른 뜻 0.48~0.55).</summary>
public static class MeaningText
{
    public const string ComparePrefix = "Instruct: Retrieve text with the same meaning\nQuery:";
    public const string QueryPrefix = "Instruct: Given a Korean description of an anime picture, retrieve the matching Danbooru tag\nQuery:";

    public static string For(MeaningKind kind, string text) => kind switch
    {
        MeaningKind.Compare => ComparePrefix + text,
        MeaningKind.Query => QueryPrefix + text,
        _ => text,
    };
}
