namespace DanbooruTagGen.Core.Workbench.Reading;

/// <summary>로컬 언어 모델에 묻는 한 번. 답은 JSON으로 받는다(<see cref="ILlmChat"/> 구현이 JSON 모드로 요청한다).
/// <paramref name="Jpeg"/>가 있으면 글 다음에 그림을 붙인다(<see cref="ImageFirst"/>면 글 앞에). <paramref name="JsonSchema"/>가 있으면 답을 그 모양으로 묶어 달라고 한다
/// (서버가 못 받으면 구현이 JSON 모드로 물러난다). <paramref name="Plain"/>이면 답을 그냥 글로 받고 그림을 글 앞에 둔다(그림 설명 모델 JoyCaption).</summary>
public sealed record ChatAsk(string? System, string User, byte[]? Jpeg, double Temperature, int MaxTokens, string? JsonSchema = null, bool Plain = false)
{
    /// <summary>후보 폭(top_p — 가능성 합). null이면 보내지 않는다(서버 기본값).</summary>
    public double? TopP { get; init; }

    /// <summary>후보 폭(top_k — 후보 수). null이면 보내지 않는다(서버 기본값).</summary>
    public int? TopK { get; init; }

    /// <summary>그림을 글 앞에 둔다(그림대로 보강, 설계 2026-12-25). <see cref="Plain"/>이면 이 값과 상관없이 언제나 앞이다.</summary>
    public bool ImageFirst { get; init; }
}

/// <summary>모델의 답. <paramref name="FinishReason"/>이 "length"면 최대 토큰에서 잘린 것이다(같은 말을 되풀이하다 잘린 경우가 많다).</summary>
public sealed record ChatReply(string Content, string? FinishReason);

/// <summary>문장 분석이 모델에 묻는 통로. 실제 구현은 llama.cpp 서버 클라이언트(DanbooruTagGen.Llm), 시험에서는 가짜.</summary>
public interface ILlmChat
{
    Task<ChatReply> AskAsync(ChatAsk ask, CancellationToken ct);
}
