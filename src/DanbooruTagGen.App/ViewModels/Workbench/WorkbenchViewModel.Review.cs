using System.IO;
using DanbooruTagGen.App.Services;
using DanbooruTagGen.App.ViewModels.Fixing;
using DanbooruTagGen.App.Views.Workbench;
using DanbooruTagGen.Core.Models;
using DanbooruTagGen.Core.Workbench;
using DanbooruTagGen.Core.Workbench.Reading;
using DanbooruTagGen.Core.Workbench.Writing;
using DanbooruTagGen.Llm;

namespace DanbooruTagGen.App.ViewModels.Workbench;

/// <summary>문장 확인 창의 고치기 줄이 맡기는 일(설계 2026-12-22): 다시 받기는 그 그림을 같은 질문으로(이어지는 작품은 지금 고른 첫 전제를 맥락으로),
/// 말로 고치기는 문장 만들기의 다듬기 뒤 분석과 같은 거름(<see cref="LineFinish"/>). 전제 줄은 다시 받기 대신 창의 [후보 더 받기].
/// 다시 받을 모델은 창에서 고른다(설계 2026-12-23): 글 모델은 읽은 내용으로, JoyCaption은 원본 그림을 다시 보고, 둘 다면 나란히
/// (JoyCaption 먼저, 끝에 글 모델이 JoyCaption 문장의 뜻을 옮긴다 — 설계 2026-12-24).
/// 문장 쓸 때 그림도 보고 받은 줄이면 글 모델도 처음처럼 그 그림을 함께 본다.</summary>
public sealed partial class WorkbenchViewModel
{
    /// <param name="Received">앱이 고친 줄이면 고치기 전에 받은 줄(<see cref="SentenceReading.MendAsync"/>).</param>
    /// <param name="Owned">고친 쪽이 캐릭터 몫으로 던 것 — 받은 문장에서 무엇을 고쳤는지 알릴 때 같은 기준으로 잰다.</param>
    private sealed record Answer(SceneLine? Line, SceneLine? Received = null, CharacterOwned Owned = default);

    private const string CaptionName = "JoyCaption";

    /// <param name="direct">JoyCaption만으로 받은 줄: 처음 고른 모델이 JoyCaption(그 그림을 다시 본다).</param>
    /// <param name="seen">문장 쓸 때 그림도 보고 받은 줄: 글 모델로 다시 받을 때도 그 그림을 싣는다(<see cref="SeenRetryAsync"/>).</param>
    private sealed class ReviewFixHost(WorkbenchViewModel owner, FixSession session, Dictionary<string, PageNote> pages, bool story, bool direct = false, bool seen = false)
        : IRetryModelHost, IDropManHost, IProblemFixHost, IBatchReviewHost
    {
        private readonly Dictionary<string, bool> _hasFile = new(StringComparer.Ordinal);
        private Dictionary<string, string?>? _sources;

        public FixSession Session => session;

        public bool Direct => direct;

        public bool Seen => seen;

        /// <summary>그림과 맞대보기가 짚은 곳(그림 Id → 말, 설계 2026-12-26 E) — [문제 고치기]가 글에 남은 것을 함께 고친다.</summary>
        public IReadOnlyDictionary<string, IReadOnlyList<string>> Unseen { get; init; } = new Dictionary<string, IReadOnlyList<string>>(StringComparer.Ordinal);

        /// <summary>그림과 맞대보기가 짚은 글에 빠진 것(그림 Id → 말, 설계 2026-12-30 AL) — [문제 고치기]가 아직 빠진 것을 더한다.</summary>
        public IReadOnlyDictionary<string, IReadOnlyList<string>> LeftOut { get; init; } = new Dictionary<string, IReadOnlyList<string>>(StringComparer.Ordinal);

        public RetryModel Model { get; set; } = direct ? RetryModel.Caption : RetryModel.Writer;

        public string NameOf(RetryModel model) => model == RetryModel.Caption ? CaptionName : owner._llm.Writer.Name;

        /// <summary>그 그림의 읽은 내용을 고쳤다 — 다음 [다시 받기]는 새 내용으로.</summary>
        public void SetPage(PageNote page) => pages[page.ImageId] = page;

        /// <summary>전제 줄의 <see cref="FixRowViewModel.Key"/>.</summary>
        public static readonly object PremiseKey = new();

        /// <summary>다시 받을 때 맥락으로 줄 전제(이어지는 작품). 창이 정한다.</summary>
        public Func<string> Premise { get; set; } = () => "";

        public bool CanRetry(FixRowViewModel row) => CanRetryWith(row, Model);

        /// <summary>글 모델: 읽은 내용이 있는 그림(이어지는 작품은 장면 설명이 비어도 대사 · 전제로). JoyCaption: 원본 파일이 있는 그림. 전제 줄은 아니다.</summary>
        public bool CanRetryWith(FixRowViewModel row, RetryModel model) => row.Key is string id && model switch
        {
            RetryModel.Writer => pages.TryGetValue(id, out var page) && (story || !string.IsNullOrWhiteSpace(page.Reading.Scene)),
            RetryModel.Caption => HasFile(id),
            _ => CanRetryWith(row, RetryModel.Writer) || CanRetryWith(row, RetryModel.Caption),
        };

        public bool CanRefine(FixRowViewModel row) => true;

        public Task<FixReply> RetryAsync(FixRowViewModel row, CancellationToken ct) =>
            RetryWithAsync(row, Model == RetryModel.Caption ? RetryModel.Caption : RetryModel.Writer, ct);

        /// <summary>다시 받기(설계 2026-12-26 F): 글 모델로 받은 줄은 처음 분석처럼 고른 종류(<see cref="LlmService.AutoMend"/>)를 앱이 고친다 —
        /// JoyCaption이 받은 줄과 JoyCaption만으로 받은 창(고칠 것을 고르지 않음)은 고치지 않는다. 받은 뒤 아직 남은 문제는 알린다(<see cref="WithLeft"/>).</summary>
        public async Task<FixReply> RetryWithAsync(FixRowViewModel row, RetryModel model, CancellationToken ct)
        {
            if (row.Key is not string id) return FixReply.Failed("이 줄은 다시 받을 수 없습니다.");
            FixReply reply;
            if (model == RetryModel.Caption) reply = await owner.DirectRetryAsync(session, id, row.En, ct);
            else
            {
                if (!CanRetryWith(row, RetryModel.Writer) || !pages.TryGetValue(id, out var page))
                    return FixReply.Failed("이 그림은 읽은 내용이 없어 글 모델로는 다시 받을 수 없습니다(JoyCaption은 원본 그림을 다시 봅니다).");
                var premise = story ? Premise() : "";
                reply = seen ? await owner.SeenRetryAsync(session, page, story, premise, row.En, ct, mend: !direct)
                    : await RetryLineAsync(session, owner.Reader, page, story, premise, row.En, ct, mend: !direct);
            }
            return owner.WithLeft(reply, id, Unseen.GetValueOrDefault(id));
        }

        /// <summary>원본 파일이 있나(창이 열려 있는 동안 그림마다 한 번만 본다 — 줄 버튼이 자주 묻는다).</summary>
        private bool HasFile(string id)
        {
            if (_hasFile.TryGetValue(id, out bool has)) return has;
            _sources ??= owner.Document.Meta.Images.GroupBy(i => i.Id, StringComparer.Ordinal).ToDictionary(g => g.Key, g => g.First().SourcePath, StringComparer.Ordinal);
            has = _sources.GetValueOrDefault(id) is { } path && File.Exists(path);
            _hasFile[id] = has;
            return has;
        }

        public Task<FixReply> RefineAsync(FixRowViewModel row, string instruction, CancellationToken ct)
        {
            var (target, request, most) = RefineTarget(row);
            return owner.RefineLineAsync(session, target, row, instruction, request, stripLooks: true, most, ct, NowOnce);
        }

        /// <summary>[고른 줄 고치기]가 함께 보낼 말로 고치기 하나(설계 2026-12-26 H) — 답은 <see cref="RefineAsync"/>와 같다.</summary>
        public PreparedFix PrepareRefine(FixRowViewModel row, string instruction)
        {
            var (target, request, most) = RefineTarget(row);
            return owner.PrepareRefineLine(target, row, instruction, request, stripLooks: true, most, NowOnce);
        }

        /// <summary>이 창의 말로 고치기가 함께 쓰는 지금 값(컨셉 바탕 — 줄마다 그림을 다시 훑지 않게). 창이 열린 동안 컨셉의 축 · 옷 고르기는 바뀌지 않는다.</summary>
        private PartsNow NowOnce => _now ??= owner.Now();

        private PartsNow? _now;

        /// <summary>말로 고치기의 맥락(전제 줄이면 전제, 카드에 이어진 그림이면 그 카드) · 묻는 것 · 낱말 한도.</summary>
        private (WriterTarget Target, string Request, int MostWords) RefineTarget(FixRowViewModel row)
        {
            bool premise = ReferenceEquals(row.Key, PremiseKey);
            WriterTarget target = premise ? new WriteToPremise() : owner.CardOf(row.Key as string) is { } card ? new WriteToCard(card) : new WriteToNewAxis();
            var size = owner._llm.SceneLength;
            return (target, premise ? "the premise of the story, one sentence" : ReadingPrompts.SceneRequest(story, size), premise ? PremiseMostWords : size.MostWords());
        }

        /// <summary>글 모델로 받는 줄이고 그림을 싣지 않는다(그림도 보고 받은 줄은 원본이 없을 때만 — 그때는 묘사만으로 받고 알린다).</summary>
        public bool RetriesTogether(FixRowViewModel row, RetryModel model) =>
            model == RetryModel.Writer && CanRetryWith(row, RetryModel.Writer) && (!seen || !HasFile((string)row.Key!));

        public PreparedFix? PrepareRetry(FixRowViewModel row, RetryModel model) =>
            RetriesTogether(row, model) && pages.TryGetValue((string)row.Key!, out var page)
                ? owner.PrepareRetryLine(page, story, story ? Premise() : "", row.En, mend: !direct, Unseen.GetValueOrDefault(page.ImageId), seen ? MissingSource(page.Name) : null)
                : null;

        public PreparedFix PrepareKorean(string en) => owner.PrepareKorean(en);

        public Task<FixReply> KoreanAsync(FixRowViewModel row, CancellationToken ct) => owner.KoreanOf(session, row.En, ct);

        public Task<FixReply> KoreanOfAsync(string en, CancellationToken ct) => owner.KoreanOf(session, en, ct);

        /// <summary>그 그림의 읽은 내용이 있는 줄(전제 줄은 아니다).</summary>
        public bool CanDropMan(FixRowViewModel row) => row.Key is string id && pages.ContainsKey(id);

        public bool CanFixProblems(FixRowViewModel row) => CanDropMan(row);

        /// <summary>흐릿한 줄은 JoyCaption이 원본 그림을 다시 본다(<see cref="FixesWithCaption"/>, 2026-12-29 AF). 받은 줄에 남은 문제는 알린다.</summary>
        public async Task<FixReply> FixProblemsAsync(FixRowViewModel row, CancellationToken ct)
        {
            if (row.Key is not string id || !pages.TryGetValue(id, out var page))
                return FixReply.Failed("이 줄은 그림 설명이 없어 고칠 수 없습니다 — 말로 고치거나 손으로 고치세요.");
            if (!FixesWithCaption(row)) return await owner.FixProblemsAsync(session, page, story, Unseen.GetValueOrDefault(id), LeftOut.GetValueOrDefault(id), row.En, ct);
            var reply = CaptionNoted(await owner.DirectRetryAsync(session, id, row.En, ct));
            if (reply.En is { Length: > 0 } en) _captionSaw.Add(en.Trim());
            return owner.WithLeft(reply, id, Unseen.GetValueOrDefault(id));
        }

        /// <summary>JoyCaption이 다시 보고 준 문장 — 그 답에도 흐릿한 말이 남았으면 다음 [문제 고치기]는 알림대로 글 모델이 그 곳만 고친다
        /// (JoyCaption이 또 통째로 받지 않게).</summary>
        private readonly HashSet<string> _captionSaw = new(StringComparer.Ordinal);

        /// <summary>원본 파일이 있는 그림의 줄(못 열면 한 줄씩 고칠 때처럼 설명만으로 고치고 알린다).</summary>
        public bool FixesWithPicture(FixRowViewModel row) => CanFixProblems(row) && HasFile((string)row.Key!);

        private bool? _bothReady;

        /// <summary>두 모델을 받아 두었는지는 창마다 한 번 본다(파일을 본다 — 모두 고치기가 줄마다 묻는다).</summary>
        public bool FixesWithCaption(FixRowViewModel row) =>
            row.Key is string id && pages.ContainsKey(id) && !_captionSaw.Contains(row.En.Trim())
            && WorkbenchViewModel.FixesWithCaption(story, () => _bothReady ??= owner.RetryModelsReady, () => HasFile(id), row.En);

        public PreparedFix? PrepareFixProblems(FixRowViewModel row) =>
            row.Key is string id && pages.TryGetValue(id, out var page) && !FixesWithCaption(row)
                ? owner.PrepareFixProblems(page, story, Unseen.GetValueOrDefault(id), LeftOut.GetValueOrDefault(id), row.En) : null;

        public Task<FixReply> DropManAsync(FixRowViewModel row, CancellationToken ct) =>
            row.Key is string id && pages.TryGetValue(id, out var page) ? owner.DropManAsync(session, page, story, seen, row.En, ct)
                : Task.FromResult(FixReply.Failed("이 줄은 그림 설명이 없어 남자를 뺄 수 없습니다 — 말로 고치거나 손으로 고치세요."));
    }

    /// <summary>[남자 빼고 고치기](설계 2026-12-25 D): 그 그림의 설명과(그림도 보고 받은 줄이면 처음처럼 그 그림도) 남자만 뺀다. 남자가 남으면 원래 문장을 둔다.
    /// 많이 짧아졌거나(<see cref="SentenceReading.DropShare"/> 미만) 뜻을 못 받았거나 그림을 싣지 못했으면 알린다.</summary>
    private async Task<FixReply> DropManAsync(FixSession session, PageNote page, bool story, bool seen, string en, CancellationToken ct)
    {
        var missed = new List<string>();
        var jpeg = seen ? await JpegOf(missed, LinePictureSide)(page, ct) : null;
        async Task<Answer> Work(ILlmChat chat, CancellationToken token) => new(await NewReader(chat).DropManAsync(page, en, story, token, jpeg));
        var call = jpeg is null ? await session.TextAsync(Work, ct) : await session.PagesAsync(Work, ct);
        if (call.Value is not { } answer) return FixReply.Failed(call.Error ?? "받지 못했습니다 — 원래 문장을 둡니다.") with { ModelFailed = true };
        if (answer.Line is not { En.Length: > 0 } line)
            return FixReply.Failed("남자를 빼지 못했습니다(답에 남자가 남음) — 원래 문장을 둡니다. 말로 고치기로 다시 해 볼 수 있습니다.");
        static int Words(string s) => s.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries).Length;
        var notes = new List<string>();
        if (Words(line.En) < Math.Ceiling(Words(en) * SentenceReading.DropShare)) notes.Add("처음보다 많이 짧아졌습니다");
        if (seen && jpeg is null && missed.Count > 0) notes.Add($"그림을 싣지 못해 설명만으로 고쳤습니다({missed[0]})");
        if (line.Ko.Length == 0) notes.Add("뜻은 [뜻 받기]로");
        return new FixReply(line.En, line.Ko, notes.Count == 0 ? null : $"남자를 뺐습니다 — {string.Join(", ", notes)}. 앞 문장은 ↶로.");
    }

    /// <summary>[문제 고치기] 한 줄(설계 2026-12-26 F · G): 화면 스레드에서 그 그림 · 지금 문제 · 묻는 쪽을 모아 둔다. 보내기와 답 다듬기는 다른 스레드에서도 돈다.</summary>
    private sealed record ProblemJob(PageNote Page, string En, LineProblems Problems, AnalyzedImage? Image, bool Story, CharacterOwned Owned, Func<ILlmChat, SentenceReading> Reader)
    {
        /// <summary>지금 글에 아직 빠진 것(설계 2026-12-30 AL) — 문제를 고친 뒤(고칠 것이 없으면 처음 글에) 더한다.</summary>
        public IReadOnlyList<string> LeftOut { get; init; } = [];

        /// <param name="missed">그림을 싣지 못한 까닭(<paramref name="jpeg"/>가 없을 때 알린다 — 비면 그림 없이 물은 것).</param>
        public async Task<FixReply> RunAsync(ILlmChat chat, byte[]? jpeg, IReadOnlyList<string> missed, CancellationToken ct)
        {
            var reader = Reader(chat);
            var done = Problems.Any ? await reader.FixProblemsAsync(Page, En, Problems, Image, Story, jpeg, ct).ConfigureAwait(false) : null;
            if (LeftOut.Count == 0) return ProblemReply(done, jpeg is not null, missed);
            var from = done?.Line?.En ?? En;
            var added = await reader.AddLeftOutAsync(Page, from, LeftOut, Story, jpeg, ct).ConfigureAwait(false);
            return LeftOutReply(done is null ? null : ProblemReply(done, jpeg is not null, missed), added, LeftOut, jpeg is not null, missed);
        }
    }

    /// <summary>[문제 고치기]가 글에 빠진 것을 더한 뒤의 답(설계 2026-12-30 AL): <paramref name="fixedReply"/>는 문제를 고친 답(고칠 문제가 없었으면 null),
    /// <paramref name="added"/>는 더한 줄(못 더했으면 null). 아직 빠진 것 · 그림 없이 더했음 · 뜻을 못 받았음을 알린다.</summary>
    private static FixReply LeftOutReply(FixReply? fixedReply, SceneLine? added, IReadOnlyList<string> leftOut, bool picture, IReadOnlyList<string> missed)
    {
        bool problemsFixed = fixedReply is { En.Length: > 0 };
        if (added is null)
            return fixedReply is null
                ? FixReply.Failed("글에 빠진 것을 더한 답을 받지 못했습니다(빠진 것이 늘지 않았거나 글이 줄었음) — 원래 문장을 둡니다. 말로 고치기로 더해 보세요.")
                : fixedReply with { Message = $"{fixedReply.Message} 글에 빠진 것은 더하지 못했습니다." };
        var notes = new List<string>();
        if (PictureCheck.StillLeftOut(added.En, leftOut) is { Count: > 0 } still) notes.Add("아직 빠짐: " + string.Join(" · ", still.Select(s => $"'{s}'")));
        if (!picture) notes.Add(missed.Count > 0 ? $"그림을 싣지 못해 설명만으로 더했습니다({missed[0]})" : "그림 없이 설명만으로 더했습니다");
        if (added.Ko.Length == 0) notes.Add("뜻은 [뜻 받기]로");
        const string back = " 앞 문장은 ↶로 돌아갑니다.";
        // 문제를 고친 답의 알림(남은 것 · 앱이 뺀 곳)은 그대로 두고 더한 것을 잇는다. 못 고쳤으면 그 까닭(첫 마디)만
        string head = problemsFixed ? $"{fixedReply!.Message?.Replace(back, "").TrimEnd('.')} · 글에 빠진 것도 더했습니다"
            : fixedReply is null ? "글에 빠진 것을 더했습니다"
            : $"글에 빠진 것은 더했지만 {fixedReply.Message?.Split(" — ")[0]}";
        return new FixReply(added.En, added.Ko, $"{head}{(notes.Count > 0 ? " — " + string.Join(", ", notes) : "")}." + back);
    }

    /// <summary>그 줄의 지금 문제(<see cref="LineProblems"/> — ⚠와 같은 판단)와 아직 빠진 것(<paramref name="leftOut"/> 가운데 글에 없는 것). 둘 다 없으면 null.
    /// 켜진 축이 고르는 칸(<see cref="WorkbenchWarnings.VisualElsewhere"/>)은 고친 문장에도 쓰지 말라고 한다(설계 2026-12-27 P — 처음 문장처럼).</summary>
    private ProblemJob? ProblemJobOf(PageNote page, bool story, IReadOnlyList<string>? unseen, IReadOnlyList<string>? leftOut, string en)
    {
        var image = Document.Meta.Images.FirstOrDefault(i => i.Id == page.ImageId);
        var now = Now();
        var problems = LineProblems.Of(en, image, unseen, _llm.SceneLength, now.Owned);
        var still = leftOut is { Count: > 0 } && en.Trim().Length > 0 ? PictureCheck.StillLeftOut(en, leftOut) : [];
        return problems.Any || still.Count > 0
            ? new ProblemJob(page, en, problems, image, story, now.Owned, ReaderOf(SentenceElsewhere(now), now: now)) { LeftOut = still }
            : null;
    }

    /// <summary>[문제 고치기](설계 2026-12-26 F): 그 줄의 지금 문제를 모두 짚어 그 곳만 고친다. 글에 빠진 것이 있으면 그 뒤에 더한다(설계 2026-12-30 AL).
    /// 원본 그림이 열리면 그림도 싣는다(그림 단계). 못 열면 설명만으로 고치고 알린다. 아직 남은 문제 · 뜻을 못 받았음도 알린다.</summary>
    private async Task<FixReply> FixProblemsAsync(FixSession session, PageNote page, bool story, IReadOnlyList<string>? unseen, IReadOnlyList<string>? leftOut, string en,
        CancellationToken ct)
    {
        if (ProblemJobOf(page, story, unseen, leftOut, en) is not { } job) return FixReply.Failed(NothingToFix);
        var missed = new List<string>();
        var jpeg = await JpegOf(missed, LinePictureSide)(page, ct);
        Task<FixReply> Work(ILlmChat chat, CancellationToken token) => job.RunAsync(chat, jpeg, missed, token);
        var call = jpeg is null ? await session.TextAsync(Work, ct) : await session.PagesAsync(Work, ct);
        return call.Value ?? FixReply.Failed(call.Error ?? "받지 못했습니다 — 원래 문장을 둡니다.") with { ModelFailed = true };
    }

    /// <summary>[문제 있는 줄 모두 고치기](설계 2026-12-26 G)의 그림 없는 줄: 다른 줄과 함께 보낼 준비. 알림은 한 줄씩 고칠 때와 같다(원본 파일이 없어 설명만으로).</summary>
    private PreparedFix? PrepareFixProblems(PageNote page, bool story, IReadOnlyList<string>? unseen, IReadOnlyList<string>? leftOut, string en)
    {
        if (ProblemJobOf(page, story, unseen, leftOut, en) is not { } job) return null;
        IReadOnlyList<string> missed = [MissingSource(page.Name)];
        var cast = job.Image is { } image ? PictureCast.Of(image) : PictureCast.Unknown;
        int cost = Math.Max(job.Problems.Any ? SentenceReading.FixProblemsCost(page, job.En, job.Problems, story, cast, _llm.SceneLength, job.Owned) : 0,
            job.LeftOut.Count > 0 ? SentenceReading.AddLeftOutCost(page, job.En, job.LeftOut, story, cast, _llm.SceneLength, job.Owned) : 0);
        return new PreparedFix(cost, (chat, token) => job.RunAsync(chat, null, missed, token));
    }

    /// <summary>[문제 고치기]의 답을 줄에(설계 2026-12-26 F · 2026-12-27): 다 고침 · 일부 고침(남은 것과 더 줄이지 못한 까닭) · 못 받음(물은 수와 까닭) ·
    /// 앱이 뺀 곳(<see cref="ProblemFix.Cut"/> — 설계 2026-12-27 P).</summary>
    private static FixReply ProblemReply(ProblemFix? done, bool picture, IReadOnlyList<string> missed)
    {
        if (done is null) return FixReply.Failed(NothingToFix);
        if (done.Line is not { } line)
            return FixReply.Failed($"문제를 줄인 답을 받지 못했습니다({done.Asks}번 물음 · {MissText(done)}) — 원래 문장을 둡니다. [읽은 내용]에서 그림 설명을 고치거나 말로 고쳐 보세요.");
        var notes = new List<string>();
        if (done.Left.Any) notes.Add($"아직 남음: {string.Join(" · ", done.Left.Names)}({done.Asks}번 물어 더 줄이지 못함{(done.Miss == FixMiss.None ? "" : " · " + MissText(done))})");
        if (done.Cut > 0) notes.Add($"끝내 못 고친 곳 {done.Cut}군데는 앱이 그 부분을 뺐습니다");
        if (done.Shrunk is { } shrunk) notes.Add($"글이 {shrunk.From}→{shrunk.To}낱말로 짧아졌습니다(길게 쓴 답을 받지 못함 — [다시 받기] · 말로 고치기로 늘릴 수 있음)");
        if (!picture) notes.Add(missed.Count > 0 ? $"그림을 싣지 못해 설명만으로 고쳤습니다({missed[0]})" : "그림 없이 설명만으로 고쳤습니다");
        if (line.Ko.Length == 0) notes.Add("뜻은 [뜻 받기]로");
        return new FixReply(line.En, line.Ko,
            $"{(done.Left.Any ? "일부 고쳤습니다" : "문제를 고쳤습니다")}{(notes.Count > 0 ? " — " + string.Join(", ", notes) : "")}. 앞 문장은 ↶로 돌아갑니다.");
    }

    /// <summary>고친 답을 받지 않은 까닭(<see cref="FixMiss"/>)의 짧은 말.</summary>
    private static string MissText(ProblemFix done) => done.Miss switch
    {
        FixMiss.Unreadable => "답을 읽지 못함",
        FixMiss.Blocked => BlockedText(done.Blocked ?? []),
        FixMiss.Same => "같은 문장을 돌려줌",
        FixMiss.Short => "너무 짧아짐",
        FixMiss.NotFewer => "문제가 줄지 않거나 다른 문제가 생김",
        _ => "더 줄인 답이 없음",
    };

    /// <summary>버린 답의 못 쓰는 낱말(알림용): "못 쓰는 낱말 'a', 'b'".</summary>
    internal static string BlockedText(IReadOnlyList<string> words) => "못 쓰는 낱말 " + string.Join(", ", words.Select(w => $"'{w}'"));

    /// <summary>흐릿한 줄을 JoyCaption이 다시 본 답의 알림 머리(2026-12-29 AF).</summary>
    internal const string VagueCaptionNote = "흐릿해서 JoyCaption이 그림을 다시 봤습니다";

    /// <summary>JoyCaption이 받은 줄은 뜻이 없다 — [뜻 받기] 안내. 모두 고치기는 끝에 뜻을 받고 이 안내를 뺀다.</summary>
    internal const string MeaningLaterNote = " — 뜻은 [뜻 받기]로";

    /// <summary>[문제 고치기]를 JoyCaption이 맡나(2026-12-29 AF, 사용자: "명확하게 표현을 못할 때 그때 제일 JoyCaption으로 받고 싶었어"):
    /// 이야기 창이 아니고(이어지는 작품은 전제 · 대사로 묻는다), 추측 · 추상 말이 있고(<see cref="LineIssues.HasVague"/>), 두 모델을 받아 두었고,
    /// 원본 그림이 있다. 싼 것부터 본다.</summary>
    internal static bool FixesWithCaption(bool story, Func<bool> ready, Func<bool> hasFile, string en) =>
        !story && LineIssues.HasVague(en) && ready() && hasFile();

    /// <summary>JoyCaption이 다시 본 답에 그 까닭을 단다. 받지 못했으면 그 까닭 앞에.</summary>
    private static FixReply CaptionNoted(FixReply reply) => reply.En is { Length: > 0 }
        ? reply with { Message = $"{VagueCaptionNote}{(reply.Ko.Length == 0 ? MeaningLaterNote : "")}. 앞 문장은 ↶로 돌아갑니다." }
        : reply with { Message = $"흐릿해서 JoyCaption에게 그림을 다시 보게 했으나 {reply.Message}" };

    /// <summary>[문제 고치기]가 고칠 것이 없을 때의 알림.</summary>
    internal const string NothingToFix = "고칠 문제가 없습니다 — '문장을 만들지 못함 · 너무 짧음 · 똑같음'은 [다시 받기]로 받으세요.";

    /// <summary>점검용: 글 모델과 JoyCaption을 둘 다 받아 두었다고 볼지(null이면 실제로 본다).</summary>
    internal bool? RetryModelsReadyOverride { get; set; }

    private bool RetryModelsReady => RetryModelsReadyOverride ?? (_llm.IsReady(_llm.Writer) && _llm.IsReady(LlmModels.JoyCaption));

    /// <summary>다시 받을 모델의 처음 값: 기억한 것, 없거나 모르는 값이면 받은 방식대로(JoyCaption만이면 JoyCaption).</summary>
    internal static RetryModel FirstRetryModel(string? remembered, bool direct) => remembered switch
    {
        "writer" => RetryModel.Writer,
        "caption" => RetryModel.Caption,
        "both" => RetryModel.Both,
        _ => direct ? RetryModel.Caption : RetryModel.Writer,
    };

    private static string Remembered(RetryModel model) => model switch { RetryModel.Writer => "writer", RetryModel.Caption => "caption", _ => "both" };

    /// <summary>문장 확인 창에 "다시 받을 모델"을 붙인다 — 글 모델과 JoyCaption을 둘 다 받아 둔 때만(아니면 받은 방식 그대로).
    /// 고르면 줄들이 함께 쓰는 <paramref name="host"/>에 알리고 기억한다.</summary>
    private ReviewSetup WithRetryChoice(ReviewSetup setup, ReviewFixHost host)
    {
        if (!RetryModelsReady) return setup;
        host.Model = FirstRetryModel(_llm.RetryModel, host.Direct);
        return setup with
        {
            RetryOptions =
            [
                new(RetryModel.Writer, _llm.Writer.Name, host.Seen ? "읽은 내용과 그림으로" : "읽은 내용으로"),
                new(RetryModel.Caption, CaptionName, "원본 그림을 다시 봄"),
                new(RetryModel.Both, "둘 다", "나란히 받아 고르기"),
            ],
            RetryModel = host.Model,
            RetryModelChanged = model =>
            {
                host.Model = model;
                _llm.RetryModel = Remembered(model);
            },
        };
    }

    /// <summary>[다시 받기] 공통: 그 그림을 같은 질문으로(이어지는 작품이면 <paramref name="premise"/>를 맥락으로), 앞 문장과 다르게.
    /// <paramref name="readerOf"/>: 처음 문장과 같은 조건(빼는 칸 · 카드 태그)으로 묻는 쪽(<see cref="Reader"/>).
    /// <paramref name="jpeg"/>: 그 그림 — 있으면 실어서 그림을 싣는 차림에서 묻는다(없으면 글 차림).
    /// <paramref name="mend"/>: 받은 줄에 고른 종류의 문제가 남았으면 같은 모델이 바로 고친다(<see cref="SentenceReading.MendAsync"/> — 처음 분석의 자동 다듬기와 같게).</summary>
    private static async Task<FixReply> RetryLineAsync(FixSession session, Func<ILlmChat, SentenceReading> readerOf, PageNote page, bool story, string premise, string previous,
        CancellationToken ct, byte[]? jpeg = null, bool mend = false)
    {
        var work = RetryWork(readerOf, page, story, premise, previous, jpeg, mend);
        return LineReply(jpeg is null ? await session.TextAsync(work, ct) : await session.PagesAsync(work, ct));
    }

    /// <summary>[다시 받기] 한 번에 묻는 것(받고, <paramref name="mend"/>면 바로 고친다) — 하나씩 받을 때와 함께 보낼 때가 같다.</summary>
    private static Func<ILlmChat, CancellationToken, Task<Answer>> RetryWork(Func<ILlmChat, SentenceReading> readerOf, PageNote page, bool story, string premise, string previous,
        byte[]? jpeg, bool mend) => async (chat, token) =>
    {
        var reader = readerOf(chat);
        var line = story ? await reader.RetryLineAsync(premise, page, previous, token, jpeg) : await reader.RetryPictureLineAsync(page, previous, token, jpeg);
        if (!mend || line is not { NudeOrSex: true, En.Length: > 0 }) return new Answer(line);
        return await reader.MendAsync(page, line, story, token) is { En.Length: > 0 } mended ? new Answer(mended, line, reader.Owned) : new Answer(line);
    };

    /// <summary>여러 줄 [다시 받기](설계 2026-12-26 H)의 그림 없이 묻는 줄: 화면 스레드에서 묻는 쪽 · 앞 문장 · 그 그림을 모아 둔다. 답과 알림은 하나씩 받을 때와 같다.
    /// <paramref name="missing"/>: 그림도 보고 받은 줄인데 원본이 없는 그림의 까닭(하나씩 받을 때처럼 알림에 붙인다).</summary>
    private PreparedFix PrepareRetryLine(PageNote page, bool story, string premise, string previous, bool mend, IReadOnlyList<string>? unseen, string? missing)
    {
        var now = Now();
        var readerOf = LineReaderOf(now);
        var image = Document.Meta.Images.FirstOrDefault(i => i.Id == page.ImageId);
        var size = _llm.SceneLength;
        var owned = now.Owned;
        var work = RetryWork(readerOf, page, story, premise, previous, jpeg: null, mend);
        return new PreparedFix(readerOf(CostOnly.Chat).RetryCost(page, story, premise, previous), async (chat, token) =>
        {
            var reply = AnswerReply(await work(chat, token).ConfigureAwait(false));
            return WithLeft(missing is null ? reply : WithMissed(reply, missing), image, unseen, size, owned);
        });
    }

    /// <summary>크기 어림(<see cref="SentenceReading.RetryCost"/>)에만 쓰는 대화 통로 — 묻지 않는다.</summary>
    private sealed class CostOnly : ILlmChat
    {
        public static readonly CostOnly Chat = new();

        public Task<ChatReply> AskAsync(ChatAsk ask, CancellationToken ct) => throw new InvalidOperationException("크기 어림용 — 묻지 않습니다.");
    }

    /// <summary>뜻 받기 하나를 준비한다(여러 줄을 함께 — 설계 2026-12-26 H). 답은 <see cref="KoreanOf"/>와 같다.</summary>
    private PreparedFix PrepareKorean(string en)
    {
        var readerOf = ReaderOf();
        return new PreparedFix(SentenceReading.KoreanCost(en), async (chat, token) => KoreanReply(await readerOf(chat).KoreanAsync(en, token).ConfigureAwait(false)));
    }

    /// <summary>다시 받은 줄에 아직 남은 문제(<see cref="LineProblems"/> — ⚠와 같은 판단)를 알림 끝에 붙인다: [문제 고치기]로 그 곳만 고칠 수 있다고.
    /// 받지 못한 답 · 남은 것이 없는 답은 그대로.</summary>
    private FixReply WithLeft(FixReply reply, string imageId, IReadOnlyList<string>? unseen) =>
        WithLeft(reply, Document.Meta.Images.FirstOrDefault(i => i.Id == imageId), unseen, _llm.SceneLength, Owned());

    /// <inheritdoc cref="WithLeft(FixReply, string, IReadOnlyList{string}?)"/>
    /// <param name="size">장면 문장 길이(너무 긴 글의 한도 — 화면 스레드에서 잡아 둔 것).</param>
    /// <param name="owned">캐릭터 몫으로 덜 것(<see cref="Owned"/> — 화면 스레드에서 잡아 둔 것).</param>
    private static FixReply WithLeft(FixReply reply, AnalyzedImage? image, IReadOnlyList<string>? unseen, SceneLength size, CharacterOwned owned)
    {
        if (reply.En is not { Length: > 0 } en) return reply;
        var left = LineProblems.Of(en, image, unseen, size, owned);
        if (!left.Any) return reply;
        return reply with { Message = $"{reply.Message ?? FixRowViewModel.RetriedMessage} 아직 남음: {string.Join(" · ", left.Names)} — [문제 고치기]로 그 곳만 고칠 수 있습니다." };
    }

    /// <summary>그림도 보고 받은 줄의 [다시 받기](글 모델): 처음처럼 그 그림(긴 변 <see cref="LinePictureSide"/>)을 싣는다.
    /// 원본이 없거나 열리지 않으면 묘사만으로 받고 그 까닭을 알린다.</summary>
    private async Task<FixReply> SeenRetryAsync(FixSession session, PageNote page, bool story, string premise, string previous, CancellationToken ct, bool mend = false)
    {
        var missed = new List<string>();
        var jpeg = await JpegOf(missed, LinePictureSide)(page, ct);
        var reply = await RetryLineAsync(session, Reader, page, story, premise, previous, ct, jpeg, mend);
        return jpeg is not null || missed.Count == 0 ? reply : WithMissed(reply, missed[0]);
    }

    /// <summary>그림도 보고 받은 줄을 그림 없이 받았다 — 그 까닭(<paramref name="missed"/>)을 알림에. 받지 못한 답은 그대로.</summary>
    private static FixReply WithMissed(FixReply reply, string missed)
    {
        if (reply.En is not { Length: > 0 }) return reply;
        var note = $"그림을 싣지 못해 묘사만으로 받았습니다({missed})";
        // 앱이 고쳤다는 알림이 있으면 지우지 않고 뒤에 덧붙인다
        return reply with { Message = reply.Message is { } said ? $"{said} {note}." : $"새로 받았습니다 — {note}. 앞 문장은 ↶로 돌아갑니다." };
    }

    /// <summary>JoyCaption만의 [다시 받기]: 그 그림의 원본을 JoyCaption이 더 뜨겁게 다시 보고 문장 하나(앞 문장 <paramref name="previous"/>과 같거나 많이 짧으면 한 번 더).</summary>
    internal async Task<FixReply> DirectRetryAsync(FixSession session, string imageId, string previous, CancellationToken ct)
    {
        if (Document.Meta.Images.FirstOrDefault(i => i.Id == imageId)?.SourcePath is not { } path || !File.Exists(path))
            return FixReply.Failed("원본 파일이 없어 다시 받을 수 없습니다 — 원래 문장을 둡니다.");
        byte[] jpeg;
        try { jpeg = await Task.Run(() => ImageLoader.EncodeJpeg(path), ct); }
        catch (ImageLoadException ex) { return FixReply.Failed($"{ex.Reason} — 원래 문장을 둡니다."); }
        var cast = CastOf(imageId);
        var now = Now();
        var readerOf = ReaderOf(SentenceElsewhere(now), now: now);   // 켜진 축(O) — 화면 스레드에서 모아 둔다
        var call = await session.CaptionAsync(async (chat, token) =>
        {
            var reader = readerOf(chat);
            return new Answer(await reader.CaptionLineAsync(jpeg, again: true, token, previous, cast, reader.CaptionTagsFor(imageId)));
        }, ct);
        return LineReply(call);
    }

    /// <summary>다시 받은 줄을 고치기 줄의 답으로.</summary>
    private static FixReply LineReply(Views.Workbench.WriterCall<Answer> call) =>
        call.Value is { } answer ? AnswerReply(answer) : FixReply.Failed(call.Error ?? "받지 못했습니다 — 원래 문장을 둡니다.") with { ModelFailed = true };

    private static FixReply AnswerReply(Answer answer)
    {
        return answer.Line switch
        {
            null => FixReply.Failed("모델의 답을 읽지 못했습니다 — 원래 문장을 둡니다."),
            { NudeOrSex: false } => FixReply.Failed("이야기 쪽이라고 답했습니다 — 원래 문장을 둡니다."),
            // 사용자가 본 "알림에 못 쓰는 낱말이 안 나왔다"(2026-12-27): 버린 답의 그 낱말을 말한다
            { En.Length: 0, Blocked: { Count: > 0 } words } => FixReply.Failed($"쓸 문장을 받지 못했습니다({BlockedText(words)}) — 원래 문장을 둡니다. 다시 받거나 [말로 고치기]로 그 낱말 없이 써 달라고 해 보세요."),
            { En.Length: 0 } => FixReply.Failed("쓸 문장을 받지 못했습니다(빈 문장이 옴) — 원래 문장을 둡니다."),
            var line => new FixReply(line.En, line.Ko, answer.Received is { } received ? RetryMendedMessage(received.En, answer.Owned, noMeaning: line.Ko.Length == 0) : null),
        };
    }

    /// <summary>다시 받아 앱이 고친 줄의 알림: 받은 문장에서 무엇을 고쳤는지 · ↶ · 뜻을 못 받았으면 [뜻 받기].</summary>
    private static string RetryMendedMessage(string receivedEn, CharacterOwned owned, bool noMeaning)
    {
        var what = IssueNames(LineIssues.Of(receivedEn, owned));
        return $"새로 받아 앱이 고쳤습니다{(what.Count > 0 ? $"({string.Join(" · ", what)})" : "")} — 앞 문장은 ↶로 돌아갑니다." + (noMeaning ? " 뜻은 [뜻 받기]로." : "");
    }

    /// <summary>말로 고치기가 받는 전제의 낱말 한도 — 전제는 40낱말까지 묻는다(<see cref="ReadingPrompts"/>). 장면 문장은 고른 길이의 한도(<see cref="SceneLengths.MostWords"/>).</summary>
    internal const int PremiseMostWords = 50;

    /// <summary>말로 고치기 공통: 문장 만들기의 다듬기(<paramref name="target"/>의 맥락으로). 그림에서 나온 문장이면(<paramref name="stripLooks"/>)
    /// 분석과 같은 거름(<see cref="LineFinish"/> — 생김새를 뺀다), 아니면 가중치 문법을 깨는 글자와 못 쓰는 낱말만 고친다.
    /// <paramref name="maxWords"/>: 고친 글이 이보다 길면 버린다(장면 문장 · 전제는 카드 문장보다 길다).</summary>
    /// <param name="now">여러 줄을 준비할 때 한 번 잡아 둔 값(컨셉 바탕의 짐작 — <see cref="BaseFor"/>).</param>
    private async Task<FixReply> RefineLineAsync(FixSession session, WriterTarget target, FixRowViewModel row, string instruction, string request, bool stripLooks,
        int maxWords, CancellationToken ct, PartsNow? now = null)
    {
        var prepared = PrepareRefineLine(target, row, instruction, request, stripLooks, maxWords, now);
        var call = await session.TextAsync(prepared.Run, ct);
        return call.Value ?? FixReply.Failed(call.Error ?? "고치지 못했습니다 — 원래 문장을 둡니다.") with { ModelFailed = true };
    }

    /// <summary>말로 고치기 하나를 준비한다(화면 스레드): 맥락 · 원문을 지금 모아 두고, 보내기와 답 다듬기는 받은 대화 통로로(다른 스레드에서도).</summary>
    private PreparedFix PrepareRefineLine(WriterTarget target, FixRowViewModel row, string instruction, string request, bool stripLooks, int maxWords,
        PartsNow? now = null)
    {
        var ctx = WriterContextFor(target, showConcept: true, now);   // 컨셉 바탕(설계 2026-12-29 AG) — 맡은 칸은 시키지 않으면 쓰지 않는다
        var original = new WriterCandidate(row.En.Trim(), row.Current.Ko);
        return new PreparedFix(SentenceWriter.RefineCost(original, instruction, request, ctx, maxWords), async (chat, token) =>
            RefineReply(await new SentenceWriter(chat, WriterLog.Append, null).RefineAsync(original, instruction, request, ctx, maxWords, token).ConfigureAwait(false), stripLooks));
    }

    private static FixReply RefineReply(RefineResult result, bool stripLooks)
    {
        if (result is not { Outcome: RefineOutcome.Changed, Candidate: { } changed }) return FixReply.Failed(WriterReport.Refine(result));
        var en = stripLooks ? LineFinish.En(changed.En) : SentenceGuard.Repair(SentenceGuard.Clean(changed.En));
        var ko = stripLooks ? LineFinish.Ko(changed.Ko) : SentenceGuard.Repair(SentenceGuard.Clean(changed.Ko)) ?? "";
        // 문장 만들기의 다듬기가 모델이 새로 넣은 생김새를 덜었다(원문에 있던 것은 둔다) — 조용히 바꾸지 않게 알린다
        return en is { Length: > 0 }
            ? new FixReply(en, ko, changed.LooksTrimmed ? "고쳤습니다 — 모델이 넣은 여자의 생김새는 덜어 냈습니다(캐릭터 쪽에서 정함)." : null)
            : FixReply.Failed("고친 문장에 못 쓰는 낱말이 있어 버렸습니다 — 원래 문장을 둡니다.");
    }

    /// <summary>그림에 연결된 첫 장면 카드. 없으면 null.</summary>
    private AlternativeGroup? CardOf(string? imageId) =>
        imageId is null ? null : Document.Meta.SceneLinks.Where(l => l.ImageId == imageId).Select(l => SceneLinks.Resolve(Document.Recipe, l)).OfType<AlternativeGroup>().FirstOrDefault();
}
