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

/// <summary>[다시 받기]에 쓸 모델(설계 2026-12-23): 글 모델(읽은 내용으로) · JoyCaption(원본 그림을 다시 봄) · 둘 다(나란히 받아 고름).</summary>
public enum RetryModel { Writer, Caption, Both }

/// <summary>고르기 칸의 한 줄. <see cref="Name"/>은 진행 글 · 고를 문장의 제목에도 쓴다.</summary>
public sealed record RetryOption(RetryModel Model, string Name, string Note)
{
    public override string ToString() => Note.Length > 0 ? $"{Name} — {Note}" : Name;
}

/// <summary>둘 다 받기의 고를 문장 하나: 어느 모델이 준 것인지, 문장과 뜻, 받지 못했으면 그 까닭(<see cref="Failure"/>).</summary>
public sealed record FixChoice(RetryModel Model, string Label, string? En, string Ko, string? Failure)
{
    public bool CanPick => En is { Length: > 0 };

    public static FixChoice Of(RetryModel model, string label, FixReply reply) =>
        reply.En?.Trim() is { Length: > 0 } en ? new(model, label, en, reply.Ko, null) : new(model, label, null, "", reply.Message ?? "받지 못했습니다.");
}

/// <summary>다시 받을 모델을 고를 수 있는 쪽(문장 확인 창). 둘 다면 줄이 모델 하나씩 두 번 받아 나란히 보인다 — 여기서는 모델 하나씩만 받는다.
/// JoyCaption 문장은 영어만 오므로 둘 다 받기 끝에 글 모델이 뜻을 옮긴다(<see cref="KoreanOfAsync"/>, 설계 2026-12-24).</summary>
public interface IRetryModelHost : IFixHost
{
    /// <summary>지금 고른 모델.</summary>
    RetryModel Model { get; }

    /// <summary>모델 이름(<see cref="RetryModel.Writer"/> · <see cref="RetryModel.Caption"/>).</summary>
    string NameOf(RetryModel model);

    /// <summary>이 줄을 그 모델로 다시 받을 수 있나. <see cref="RetryModel.Both"/>면 어느 하나라도.</summary>
    bool CanRetryWith(FixRowViewModel row, RetryModel model);

    /// <summary>그 모델 하나(<see cref="RetryModel.Writer"/> · <see cref="RetryModel.Caption"/>)로 다시 받는다.</summary>
    Task<FixReply> RetryWithAsync(FixRowViewModel row, RetryModel model, CancellationToken ct);

    /// <summary>글 하나의 한국어 뜻(<see cref="FixReply.Ko"/>) — 고를 문장(지금 문장이 아닌 것)에 쓴다. 글 모델이 옮긴다.</summary>
    Task<FixReply> KoreanOfAsync(string en, CancellationToken ct);
}
