namespace DanbooruTagGen.App.ViewModels.Fixing;

/// <summary>모델이 준 답 하나. <see cref="En"/>이 null이거나 비면 실패 — <see cref="Message"/>(한국어 한 줄)를 보이고 원래 문장을 둔다.
/// 성공이어도 <see cref="Message"/>가 있으면 그것을 보인다(덜어 낸 것 등). <see cref="Payload"/>는 판에 함께 둘 것.</summary>
public sealed record FixReply(string? En, string Ko, string? Message, object? Payload = null)
{
    public static FixReply Failed(string message) => new(null, "", message);
}

/// <summary>고치기 줄이 바깥에 맡기는 일. 어느 자리의 문장인지는 줄의 <see cref="FixRowViewModel.Key"/>로 안다.</summary>
public interface IFixHost
{
    /// <summary>[다시 받기]를 보일까(같은 질문을 다시 할 수 있나).</summary>
    bool CanRetry(FixRowViewModel row);

    /// <summary>"말로 고치기"를 보일까.</summary>
    bool CanRefine(FixRowViewModel row);

    Task<FixReply> RetryAsync(FixRowViewModel row, CancellationToken ct);

    Task<FixReply> RefineAsync(FixRowViewModel row, string instruction, CancellationToken ct);

    /// <summary>지금 문장의 한국어 뜻(<see cref="FixReply.Ko"/>).</summary>
    Task<FixReply> KoreanAsync(FixRowViewModel row, CancellationToken ct);
}
