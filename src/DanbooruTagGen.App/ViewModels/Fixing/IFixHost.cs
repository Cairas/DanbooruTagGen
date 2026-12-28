using DanbooruTagGen.Core.Workbench.Reading;

namespace DanbooruTagGen.App.ViewModels.Fixing;

/// <summary>여러 줄을 동시에 보낼 때 줄 하나의 말로 고치기(설계 2026-12-25 B): <see cref="Cost"/>는 문맥에서 차지할 어림 토큰(동시 개수를 정한다),
/// <see cref="Run"/>은 받은 대화 통로로 고친다 — 화면 스레드가 아닌 곳에서 돌아도 되게 맥락은 미리 모아 두었다.</summary>
public sealed record PreparedFix(int Cost, Func<ILlmChat, CancellationToken, Task<FixReply>> Run);

/// <summary>말로 고치기를 묶어 보낼 수 있는 쪽([모두에 요청]이 세션 한 번 사용 안에서 여러 줄을 동시에 보낸다).</summary>
public interface IBatchFixHost : IFixHost
{
    /// <summary>화면 스레드에서 부른다. 묶을 수 없는 줄이면 null(그때는 하나씩 보낸다).</summary>
    PreparedFix? PrepareRefine(FixRowViewModel row, string instruction);
}

/// <summary>모델이 준 답 하나. <see cref="En"/>이 null이거나 비면 실패 — <see cref="Message"/>(한국어 한 줄)를 보이고 원래 문장을 둔다.
/// 성공이어도 <see cref="Message"/>가 있으면 그것을 보인다(덜어 낸 것 등). <see cref="Payload"/>는 판에 함께 둘 것.</summary>
public sealed record FixReply(string? En, string Ko, string? Message, object? Payload = null)
{
    public static FixReply Failed(string message) => new(null, "", message);

    /// <summary>모델을 쓰지 못한 실패(켜지 못함 · 메모리 부족 · 꺼짐 · 오류). 여러 줄 일은 여기서 멈춘다 — 줄마다 다시 켜려 들지 않게(설계 2026-12-26 G).</summary>
    public bool ModelFailed { get; init; }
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

/// <summary>[남자 빼고 고치기]를 그 그림의 설명으로 맡는 쪽(설계 2026-12-25 D) — 문장만 보고 다듬으면 짧아지고 표현이 바뀌었다.
/// 맡지 못하는 줄(<see cref="CanDropMan"/> 거짓)은 정해진 지시로 말로 고친다.</summary>
public interface IDropManHost : IFixHost
{
    /// <summary>이 줄의 그림 설명이 있어 남자를 뺄 수 있나.</summary>
    bool CanDropMan(FixRowViewModel row);

    /// <summary>남자만 뺀 문장(<see cref="FixReply.En"/>)과 뜻. 남자가 남으면 실패 답.</summary>
    Task<FixReply> DropManAsync(FixRowViewModel row, CancellationToken ct);
}

/// <summary>[문제 고치기]를 맡는 쪽(설계 2026-12-26 F): 그 줄의 ⚠ 문제를 모두 짚어 그 곳만 고친다 — 그 그림의 설명과(원본이 있으면 그림도).</summary>
public interface IProblemFixHost : IFixHost
{
    /// <summary>이 줄의 그림 설명이 있어 고칠 수 있나.</summary>
    bool CanFixProblems(FixRowViewModel row);

    /// <summary>문제를 고친 문장과 뜻. 문제를 줄인 답이 없으면 실패 답. 아직 남은 문제 · 그림을 못 실었음은 <see cref="FixReply.Message"/>에.</summary>
    Task<FixReply> FixProblemsAsync(FixRowViewModel row, CancellationToken ct);

    /// <summary>[문제 있는 줄 모두 고치기](설계 2026-12-26 G): 원본 그림을 실어 고칠 줄인가 — 그런 줄은 그림 읽기 차림에서 하나씩 <see cref="FixProblemsAsync"/>로.</summary>
    bool FixesWithPicture(FixRowViewModel row);

    /// <summary>흐릿한 줄(추측 · 추상 말)이라 JoyCaption이 원본 그림을 다시 보고 받는가(2026-12-29 AF) — 그런 줄은 JoyCaption 차림에서 하나씩
    /// <see cref="FixProblemsAsync"/>로, 뜻은 받지 않는다(모두 고치기는 끝에 글 모델이 뜻을 받는다).</summary>
    bool FixesWithCaption(FixRowViewModel row);

    /// <summary>그림 없이(설명만으로) 고칠 줄을 다른 줄과 함께 보낼 준비. 화면 스레드에서, 그 줄을 보내기 바로 전에 부른다(그사이 손으로 고친 글로 묻게).
    /// 답은 <see cref="FixProblemsAsync"/>와 같다. 고칠 문제가 없거나 맡지 못하는 줄이면 null.</summary>
    PreparedFix? PrepareFixProblems(FixRowViewModel row);
}

/// <summary>[다시 받기]에 쓸 모델(설계 2026-12-23): 글 모델(읽은 내용으로) · JoyCaption(원본 그림을 다시 봄) · 둘 다(나란히 받아 고름).</summary>
public enum RetryModel { Writer, Caption, Both }

/// <summary>고치기 창(<c>FixDialog</c>)의 "다시 받을 모델" 칸(2026-12-29 AF): 고를 것 · 처음 값 · 고르면 알릴 곳(맡은 쪽에 알리고 기억).</summary>
public sealed record RetryChoice(IReadOnlyList<RetryOption> Options, RetryModel First, Action<RetryModel> Changed);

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

/// <summary>문장 확인 창의 여러 줄 일을 묶어 보낼 수 있는 쪽(설계 2026-12-26 H): 말로 고치기(<see cref="IBatchFixHost"/>)처럼 다시 받기 · 뜻 받기도
/// 그림 없이 묻는 줄은 다른 줄과 함께 보낸다. 준비는 화면 스레드에서, 그 줄을 보내기 바로 전에 부른다(그사이 손으로 고친 글로 묻게).
/// 답은 하나씩 할 때(<see cref="IRetryModelHost.RetryWithAsync"/> · <see cref="IFixHost.KoreanAsync"/>)와 같다.</summary>
public interface IBatchReviewHost : IBatchFixHost
{
    /// <summary>이 줄을 그 모델(<see cref="RetryModel.Writer"/> · <see cref="RetryModel.Caption"/>)로 다시 받을 때 그림 없이 물어 함께 보낼 수 있나 —
    /// 그림을 싣는 줄(JoyCaption · 문장 쓸 때 그림도 보고 받은 줄)은 그림 읽기 차림에서 하나씩.</summary>
    bool RetriesTogether(FixRowViewModel row, RetryModel model);

    /// <summary>함께 보낼 다시 받기 하나. 함께 보낼 수 없는 줄이면 null.</summary>
    PreparedFix? PrepareRetry(FixRowViewModel row, RetryModel model);

    /// <summary>글 하나의 뜻 받기(<see cref="FixReply.Ko"/>만 — 글 모델에게).</summary>
    PreparedFix PrepareKorean(string en);
}
