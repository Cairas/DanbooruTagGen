using DanbooruTagGen.App.Services;
using DanbooruTagGen.App.ViewModels.Fixing;
using DanbooruTagGen.Core.Models;
using DanbooruTagGen.Core.Workbench;
using DanbooruTagGen.Core.Workbench.Reading;
using DanbooruTagGen.Core.Workbench.Writing;

namespace DanbooruTagGen.App.ViewModels.Workbench;

/// <summary>문장 확인 창의 고치기 줄이 맡기는 일(설계 2026-12-22): 다시 받기는 그 그림을 같은 질문으로(이어지는 작품은 지금 고른 첫 전제를 맥락으로),
/// 말로 고치기는 문장 만들기의 다듬기 뒤 분석과 같은 거름(<see cref="LineFinish"/>). 전제 줄은 다시 받기 대신 창의 [후보 더 받기].</summary>
public sealed partial class WorkbenchViewModel
{
    private sealed record Answer(SceneLine? Line);

    private sealed class ReviewFixHost(WorkbenchViewModel owner, FixSession session, IReadOnlyDictionary<string, PageNote> pages, bool story, bool expressionElsewhere)
        : IFixHost
    {
        /// <summary>전제 줄의 <see cref="FixRowViewModel.Key"/>.</summary>
        public static readonly object PremiseKey = new();

        /// <summary>다시 받을 때 맥락으로 줄 전제(이어지는 작품). 창이 정한다.</summary>
        public Func<string> Premise { get; set; } = () => "";

        public bool CanRetry(FixRowViewModel row) => row.Key is string id && pages.ContainsKey(id);

        public bool CanRefine(FixRowViewModel row) => true;

        public async Task<FixReply> RetryAsync(FixRowViewModel row, CancellationToken ct)
        {
            if (row.Key is not string id || !pages.TryGetValue(id, out var page)) return FixReply.Failed("이 그림은 읽은 내용이 없어 다시 받을 수 없습니다.");
            var previous = row.En;
            var premise = story ? Premise() : "";
            var call = await session.TextAsync(async (chat, token) =>
            {
                var reader = new SentenceReading(chat) { ExpressionElsewhere = expressionElsewhere };
                return new Answer(story ? await reader.RetryLineAsync(premise, page, previous, token) : await reader.RetryPictureLineAsync(page, previous, token));
            }, ct);
            if (call.Value is not { } answer) return FixReply.Failed(call.Error ?? "받지 못했습니다 — 원래 문장을 둡니다.");
            return answer.Line switch
            {
                null => FixReply.Failed("모델의 답을 읽지 못했습니다 — 원래 문장을 둡니다."),
                { NudeOrSex: false } => FixReply.Failed("이야기 쪽이라고 답했습니다 — 원래 문장을 둡니다."),
                { En.Length: 0 } => FixReply.Failed("쓸 문장을 받지 못했습니다(못 쓰는 낱말 등) — 원래 문장을 둡니다."),
                var line => new FixReply(line.En, line.Ko, null),
            };
        }

        public async Task<FixReply> RefineAsync(FixRowViewModel row, string instruction, CancellationToken ct)
        {
            bool premise = ReferenceEquals(row.Key, PremiseKey);
            WriterTarget target = premise ? new WriteToPremise() : owner.CardOf(row.Key as string) is { } card ? new WriteToCard(card) : new WriteToNewAxis();
            var ctx = WriterContexts.For(owner.Document.Recipe, target, showConcept: true);
            var original = new WriterCandidate(row.En.Trim(), row.Current.Ko);
            var request = premise ? "the premise of the story, one sentence" : "one sentence describing this picture's scene";
            var call = await session.TextAsync((chat, token) => new SentenceWriter(chat, WriterLog.Append, null).RefineAsync(original, instruction, request, ctx, token), ct);
            if (call.Value is not { } result) return FixReply.Failed(call.Error ?? "고치지 못했습니다 — 원래 문장을 둡니다.");
            if (result is not { Outcome: RefineOutcome.Changed, Candidate: { } changed }) return FixReply.Failed(WriterReport.Refine(result));
            return LineFinish.En(changed.En) is { Length: > 0 } en
                ? new FixReply(en, LineFinish.Ko(changed.Ko), null)
                : FixReply.Failed("고친 문장에 못 쓰는 낱말이 있어 버렸습니다 — 원래 문장을 둡니다.");
        }

        public async Task<FixReply> KoreanAsync(FixRowViewModel row, CancellationToken ct)
        {
            var en = row.En;
            var call = await session.TextAsync((chat, token) => new SentenceReading(chat).KoreanAsync(en, token), ct);
            return call.Value is { Length: > 0 } ko ? new FixReply(null, ko, null) : FixReply.Failed(call.Error ?? "뜻을 받지 못했습니다.");
        }
    }

    /// <summary>그림에 연결된 첫 장면 카드. 없으면 null.</summary>
    private AlternativeGroup? CardOf(string? imageId) =>
        imageId is null ? null : Document.Meta.SceneLinks.Where(l => l.ImageId == imageId).Select(l => SceneLinks.Resolve(Document.Recipe, l)).OfType<AlternativeGroup>().FirstOrDefault();
}
