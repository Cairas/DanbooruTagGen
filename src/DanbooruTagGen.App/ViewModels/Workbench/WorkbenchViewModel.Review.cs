using System.IO;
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

    /// <param name="direct">JoyCaption만으로 받은 줄: [다시 받기]는 JoyCaption이 그 그림을 다시 본다.</param>
    private sealed class ReviewFixHost(WorkbenchViewModel owner, FixSession session, Dictionary<string, PageNote> pages, bool story, bool direct = false)
        : IFixHost
    {
        public FixSession Session => session;

        /// <summary>그 그림의 읽은 내용을 고쳤다 — 다음 [다시 받기]는 새 내용으로.</summary>
        public void SetPage(PageNote page) => pages[page.ImageId] = page;

        /// <summary>전제 줄의 <see cref="FixRowViewModel.Key"/>.</summary>
        public static readonly object PremiseKey = new();

        /// <summary>다시 받을 때 맥락으로 줄 전제(이어지는 작품). 창이 정한다.</summary>
        public Func<string> Premise { get; set; } = () => "";

        public bool CanRetry(FixRowViewModel row) => row.Key is string id && pages.ContainsKey(id);

        public bool CanRefine(FixRowViewModel row) => true;

        public Task<FixReply> RetryAsync(FixRowViewModel row, CancellationToken ct)
        {
            if (row.Key is not string id || !pages.TryGetValue(id, out var page)) return Task.FromResult(FixReply.Failed("이 그림은 읽은 내용이 없어 다시 받을 수 없습니다."));
            if (direct) return owner.DirectRetryAsync(session, id, row.En, ct);
            return RetryLineAsync(session, owner.Reader, page, story, story ? Premise() : "", row.En, ct);
        }

        public Task<FixReply> RefineAsync(FixRowViewModel row, string instruction, CancellationToken ct)
        {
            bool premise = ReferenceEquals(row.Key, PremiseKey);
            WriterTarget target = premise ? new WriteToPremise() : owner.CardOf(row.Key as string) is { } card ? new WriteToCard(card) : new WriteToNewAxis();
            var request = premise ? "the premise of the story, one sentence" : "one sentence describing this picture's scene";
            return owner.RefineLineAsync(session, target, row, instruction, request, stripLooks: true, ct);
        }

        public Task<FixReply> KoreanAsync(FixRowViewModel row, CancellationToken ct) => KoreanOf(session, row.En, ct);
    }

    /// <summary>[다시 받기] 공통: 그 그림을 같은 질문으로(이어지는 작품이면 <paramref name="premise"/>를 맥락으로), 앞 문장과 다르게.
    /// <paramref name="readerOf"/>: 처음 문장과 같은 조건(빼는 칸 · 카드 태그)으로 묻는 쪽(<see cref="Reader"/>).</summary>
    private static async Task<FixReply> RetryLineAsync(FixSession session, Func<ILlmChat, SentenceReading> readerOf, PageNote page, bool story, string premise, string previous, CancellationToken ct)
    {
        var call = await session.TextAsync(async (chat, token) =>
        {
            var reader = readerOf(chat);
            return new Answer(story ? await reader.RetryLineAsync(premise, page, previous, token) : await reader.RetryPictureLineAsync(page, previous, token));
        }, ct);
        return LineReply(call);
    }

    /// <summary>JoyCaption만의 [다시 받기]: 그 그림의 원본을 JoyCaption이 더 뜨겁게 다시 보고 문장 하나(앞 문장 <paramref name="previous"/>과 같거나 많이 짧으면 한 번 더).</summary>
    private async Task<FixReply> DirectRetryAsync(FixSession session, string imageId, string previous, CancellationToken ct)
    {
        if (Document.Meta.Images.FirstOrDefault(i => i.Id == imageId)?.SourcePath is not { } path || !File.Exists(path))
            return FixReply.Failed("원본 파일이 없어 다시 받을 수 없습니다 — 원래 문장을 둡니다.");
        byte[] jpeg;
        try { jpeg = await Task.Run(() => ImageLoader.EncodeJpeg(path), ct); }
        catch (ImageLoadException ex) { return FixReply.Failed($"{ex.Reason} — 원래 문장을 둡니다."); }
        var call = await session.CaptionAsync(async (chat, token) =>
            new Answer(await new SentenceReading(chat) { Log = LogUnreadable }.CaptionLineAsync(jpeg, again: true, token, previous)), ct);
        return LineReply(call);
    }

    /// <summary>다시 받은 줄을 고치기 줄의 답으로.</summary>
    private static FixReply LineReply(Views.Workbench.WriterCall<Answer> call)
    {
        if (call.Value is not { } answer) return FixReply.Failed(call.Error ?? "받지 못했습니다 — 원래 문장을 둡니다.");
        return answer.Line switch
        {
            null => FixReply.Failed("모델의 답을 읽지 못했습니다 — 원래 문장을 둡니다."),
            { NudeOrSex: false } => FixReply.Failed("이야기 쪽이라고 답했습니다 — 원래 문장을 둡니다."),
            { En.Length: 0 } => FixReply.Failed("쓸 문장을 받지 못했습니다(못 쓰는 낱말 등) — 원래 문장을 둡니다."),
            var line => new FixReply(line.En, line.Ko, null),
        };
    }

    /// <summary>말로 고치기 공통: 문장 만들기의 다듬기(<paramref name="target"/>의 맥락으로). 그림에서 나온 문장이면(<paramref name="stripLooks"/>)
    /// 분석과 같은 거름(<see cref="LineFinish"/> — 생김새를 뺀다), 아니면 가중치 문법을 깨는 글자와 못 쓰는 낱말만 고친다.</summary>
    private async Task<FixReply> RefineLineAsync(FixSession session, WriterTarget target, FixRowViewModel row, string instruction, string request, bool stripLooks, CancellationToken ct)
    {
        var ctx = WriterContexts.For(Document.Recipe, target, showConcept: true);
        var original = new WriterCandidate(row.En.Trim(), row.Current.Ko);
        var call = await session.TextAsync((chat, token) => new SentenceWriter(chat, WriterLog.Append, null).RefineAsync(original, instruction, request, ctx, token), ct);
        if (call.Value is not { } result) return FixReply.Failed(call.Error ?? "고치지 못했습니다 — 원래 문장을 둡니다.");
        if (result is not { Outcome: RefineOutcome.Changed, Candidate: { } changed }) return FixReply.Failed(WriterReport.Refine(result));
        var en = stripLooks ? LineFinish.En(changed.En) : SentenceGuard.Repair(SentenceGuard.Clean(changed.En));
        var ko = stripLooks ? LineFinish.Ko(changed.Ko) : SentenceGuard.Repair(SentenceGuard.Clean(changed.Ko)) ?? "";
        return en is { Length: > 0 }
            ? new FixReply(en, ko, null)
            : FixReply.Failed("고친 문장에 못 쓰는 낱말이 있어 버렸습니다 — 원래 문장을 둡니다.");
    }

    /// <summary>그림에 연결된 첫 장면 카드. 없으면 null.</summary>
    private AlternativeGroup? CardOf(string? imageId) =>
        imageId is null ? null : Document.Meta.SceneLinks.Where(l => l.ImageId == imageId).Select(l => SceneLinks.Resolve(Document.Recipe, l)).OfType<AlternativeGroup>().FirstOrDefault();
}
