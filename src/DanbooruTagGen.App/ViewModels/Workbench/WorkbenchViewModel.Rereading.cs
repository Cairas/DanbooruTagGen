using System.IO;
using System.Runtime.ExceptionServices;
using System.Windows;
using CommunityToolkit.Mvvm.Input;
using DanbooruTagGen.App.Services;
using DanbooruTagGen.App.ViewModels.Fixing;
using DanbooruTagGen.App.Views.Fixing;
using DanbooruTagGen.App.Views.Workbench;
using DanbooruTagGen.Core.Fixing;
using DanbooruTagGen.Core.Models;
using DanbooruTagGen.Core.Workbench;
using DanbooruTagGen.Core.Workbench.Reading;
using DanbooruTagGen.Core.Workbench.Writing;
using DanbooruTagGen.Llm;

namespace DanbooruTagGen.App.ViewModels.Workbench;

/// <summary>그림에서 읽은 내용 보기 · 고치기 · 다시 읽기, 그 그림의 문장 다시 만들기(설계 2026-12-22).
/// 카드 ⋯ [읽은 내용 보기 · 고치기…] → <see cref="ReadingWindow"/>(저장하면 되돌리기 한 번). 여러 장 고르기 줄의 [그림 다시 읽기] · [문장 다시 만들기].
/// 문장 확인 창의 줄마다 [읽은 내용].</summary>
public sealed partial class WorkbenchViewModel
{
    /// <summary>[문장 다시 만들기]로 여러 장을 받을 때 한 요청에 묻는 그림 수 — 요청 하나의 제한 시간(90초) 안에 끝나게.</summary>
    private const int RemakeChunk = 8;

    private sealed record PageAnswer(ImageReading? Reading);

    private sealed record CaptionAnswer(CaptionResult? Caption);

    private sealed record LinesAnswer(IReadOnlyList<SceneLine?> Lines, SceneLine?[] Mended);

    /// <summary>다시 쓰기(문장 다시 만들기 · 칩 [고치기…]의 다시 받기 · 문장 확인 창)가 따르는 읽기 방식 — 첫 창에서 고른 것(설계 2026-12-25).
    /// 글 = 읽은 내용으로, 그림도 보기 = 글 모델이 그 그림도 함께, JoyCaption만 = JoyCaption이 원본을 보고.</summary>
    internal enum RewriteWay { Text, Seen, Direct }

    internal RewriteWay CurrentRewriteWay => _llm.Direct ? RewriteWay.Direct : QwenWay;

    /// <summary>글 모델로 다시 쓸 때의 방식(그림도 보기 설정대로).</summary>
    private RewriteWay QwenWay => _llm.LinesSeePicture ? RewriteWay.Seen : RewriteWay.Text;

    /// <summary>[문장 다시 만들기] 고르기에서 첫 창의 방식에 붙이는 말.</summary>
    internal const string CurrentWayMark = " (지금 방식)";

    /// <summary>[문장 다시 만들기]의 방식 고르기(2026-12-29 AF): 두 모델을 받아 두었을 때만 글 모델(그림도 보기 설정대로) · JoyCaption 둘, 첫 창의 방식에 표시.
    /// 하나만이면 빈 목록 — 버튼이 지금처럼 바로 첫 창의 방식으로 만든다.</summary>
    internal IReadOnlyList<(RewriteWay Way, string Text)> RemakeChoices()
    {
        if (!RetryModelsReady) return [];
        var (now, qwen) = (CurrentRewriteWay, QwenWay);
        return
        [
            (qwen, $"{_llm.Writer.Name}으로 — {(qwen == RewriteWay.Seen ? "읽은 내용과 그림으로" : "읽은 내용으로")}" + (now != RewriteWay.Direct ? CurrentWayMark : "")),
            (RewriteWay.Direct, $"{CaptionName}으로 — 원본 그림을 다시 봄" + (now == RewriteWay.Direct ? CurrentWayMark : "")),
        ];
    }

    /// <summary>[문장 다시 만들기] 확인 창 제목(고른 방식을 붙인다).</summary>
    internal static string RemakeTitle(int count, RewriteWay way) =>
        $"문장 다시 만들기 — 고른 카드 {count}장" + way switch { RewriteWay.Direct => " · JoyCaption", RewriteWay.Seen => " · 그림도 보며", _ => "" };

    /// <summary>묶음 안에서 센 수에 묶음 시작 수를 더해 알린다.</summary>
    private sealed class Offset(IProgress<int> inner, int start) : IProgress<int>
    {
        public void Report(int value) => inner.Report(start + value);
    }

    /// <summary>읽은 내용 창의 장면 설명 줄이 맡기는 일: [다시 읽기]는 그 그림을 다시(더 뜨겁게), 메모 붙여 다시 읽기는 메모를 태그보다 믿게 해서.
    /// 그림 묘사를 켜 두었으면 [다시 읽기]는 고른 묘사 모델(JoyCaption · ToriiGate)이 장면만 다시 묘사한다(메모는 그 모델이 따르지 못해 고른 모델이 전체를 읽는다).
    /// 답의 Payload는 새로 읽은 내용 전체 — 창이 이야기 · 그림 속 글 칸을 채운다. 뜻은 비워 둔다(창의 [뜻 받기]가 옮긴다).</summary>
    private sealed class ReadingFixHost(WorkbenchViewModel owner, FixSession session, AnalyzedImage image) : IFixHost
    {
        public bool CanRetry(FixRowViewModel row) => owner.CannotRead(image) is null;

        public bool CanRefine(FixRowViewModel row) => CanRetry(row);

        public Task<FixReply> RetryAsync(FixRowViewModel row, CancellationToken ct) => ReadAsync(null, again: row.Current.En.Trim().Length > 0, ct);

        public Task<FixReply> RefineAsync(FixRowViewModel row, string instruction, CancellationToken ct) => ReadAsync(instruction, again: false, ct);

        public Task<FixReply> KoreanAsync(FixRowViewModel row, CancellationToken ct) => owner.KoreanOf(session, row.En, ct);

        private async Task<FixReply> ReadAsync(string? note, bool again, CancellationToken ct)
        {
            if (owner.CannotRead(image) is { } why) return FixReply.Failed(why);
            var describer = owner._llm.CaptionModel;
            bool describe = note is null && owner._llm.Caption;
            byte[] jpeg;
            try { jpeg = await Task.Run(() => describe ? ImageLoader.EncodeJpeg(image.SourcePath!, DescribeSide(describer.Id)) : ImageLoader.EncodeJpeg(image.SourcePath!), ct); }
            catch (ImageLoadException ex) { return FixReply.Failed($"그림을 열지 못했습니다 — {ex.Reason}"); }
            if (describe) return await DescribeAsync(jpeg, describer, ct);
            var hints = owner.HintsOf(image);
            var model = owner._llm.Writer.Id;
            var call = await session.PagesAsync(async (chat, token) => new PageAnswer(await owner.NewReader(chat).ReadPageAsync(jpeg, hints, token, note, again)), ct);
            if (call.Value is not { } answer) return FixReply.Failed(call.Error ?? "읽지 못했습니다 — 지금 내용을 둡니다.");
            if (answer.Reading is not { } reading) return FixReply.Failed("모델의 답을 읽지 못했습니다 — 지금 내용을 둡니다.");
            if (reading.Scene.Trim().Length == 0) return FixReply.Failed("장면 설명 없이 답했습니다(표지 · 글만 있는 쪽 등) — 지금 내용을 둡니다.");
            reading.ReadBy = reading.DescribedBy = model;
            reading.DescribedAs = owner._llm.SceneLength;
            return new FixReply(reading.Scene, "", reading.AdultFixed ? "새로 읽었습니다 — 못 쓰는 낱말은 고쳐 넣었습니다. 앞 판은 ↶로." : null, reading);
        }

        /// <summary>고른 묘사 모델(<paramref name="describer"/>)이 장면만 다시 묘사한다. 대사 · 이야기 · 쪽 종류는 지금 기록 그대로.</summary>
        private async Task<FixReply> DescribeAsync(byte[] jpeg, LlmModelSpec describer, CancellationToken ct)
        {
            var cast = PictureCast.Of(image);
            var call = await session.CaptionAsync(async (chat, token) => {
                var reader = owner.NewReader(chat, describer: describer.Id);
                return new CaptionAnswer(await reader.DescribeAsync(jpeg, token, cast, reader.CaptionTagsFor(image.Id)));
            }, ct, describer);
            if (call.Value is not { } answer) return FixReply.Failed(call.Error ?? "묘사를 받지 못했습니다 — 지금 내용을 둡니다.");
            if (answer.Caption is not { } caption) return FixReply.Failed("그림 묘사 모델의 답을 받지 못했습니다 — 지금 내용을 둡니다.");
            var reading = image.Reading?.Copy() ?? new ImageReading();
            reading.Scene = caption.Scene;
            reading.SceneKo = "";
            reading.DescribedBy = describer.Id;
            reading.DescribedAs = owner._llm.SceneLength;
            reading.AdultFixed = caption.AdultFixed;
            return new FixReply(caption.Scene, "", caption.AdultFixed ? "새로 묘사했습니다 — 못 쓰는 낱말이 든 문장은 고치거나 뺐습니다. 앞 판은 ↶로." : null, reading);
        }
    }

    /// <summary>뜻 받기(고치기 줄 공통).</summary>
    private async Task<FixReply> KoreanOf(FixSession session, string en, CancellationToken ct)
    {
        var call = await session.TextAsync((chat, token) => NewReader(chat).KoreanAsync(en, token), ct);
        return call.Value is { } ko ? KoreanReply(ko) : FixReply.Failed(call.Error ?? "뜻을 받지 못했습니다.") with { ModelFailed = true };
    }

    /// <summary>받은 뜻을 고치기 줄의 답으로(빈 뜻이면 실패 답).</summary>
    private static FixReply KoreanReply(string ko) => ko.Length > 0 ? new FixReply(null, ko, null) : FixReply.Failed("뜻을 받지 못했습니다.");

    /// <summary>다시 읽을 수 없는 이유. 읽을 수 있으면 null.</summary>
    private string? CannotRead(AnalyzedImage image) =>
        image.SourcePath is not { } path || !File.Exists(path) ? "원본 파일이 없어 다시 읽을 수 없습니다 — 손으로 고칠 수는 있습니다."
        : !_llm.ModelReady ? "언어 모델이 없어 다시 읽을 수 없습니다 — 손으로 고칠 수는 있습니다(모델은 [문장 분석]에서 받습니다)."
        : _llm.Caption && !_llm.IsReady(_llm.CaptionModel) ? $"그림 묘사 모델({_llm.CaptionModel.Name})이 없어 다시 읽을 수 없습니다 — 손으로 고칠 수는 있습니다(모델은 [문장 분석]에서 받습니다)."
        : null;

    /// <summary>그림 읽기에 줄 태그 힌트(캐릭터 생김새는 뺀다).</summary>
    private TagHintGroups HintsOf(AnalyzedImage image)
    {
        var ctx = Context;
        return TagHints.From(image, Document.Meta.Settings.Threshold, tag => TagJudge.IsCharacterLook(tag, ctx.Lookup, ctx.AppearanceKeys));
    }

    private FixSession ReadingSession() =>
        new(_llm, () => Application.Current?.Windows.OfType<ReadingWindow>().FirstOrDefault() ?? OwnerWindow, "읽은 내용");

    /// <summary>카드 ⋯ [읽은 내용 보기 · 고치기…].</summary>
    internal Task OpenCardReadingAsync(int slotIndex, int groupIndex)
    {
        if (slotIndex >= Document.Recipe.Slots.Count || Document.Recipe.Slots[slotIndex] is not AlternativeSlot slot || groupIndex >= slot.Groups.Count)
            return Task.CompletedTask;
        if (LinkOf(slot.Groups[groupIndex]) is not { } link)
        {
            StatusText = "이 카드에는 이어진 그림이 없습니다.";
            return Task.CompletedTask;
        }
        return OpenReadingAsync(link.ImageId);
    }

    /// <summary>읽은 내용 창을 연다. 저장하면 그 그림 기록을 바꾸고(되돌리기 한 번), [저장하고 문장 다시 만들기]면 이어서 그 그림의 문장을 받는다.
    /// 분석이 도는 동안에는 열지 않는다 — 그 분석이 같은 그림의 기록을 덮을 수 있다.</summary>
    internal async Task OpenReadingAsync(string imageId)
    {
        if (IsAnalyzing) { StatusText = AlreadyAnalyzing; return; }
        if (Document.Meta.Images.FirstOrDefault(i => i.Id == imageId) is not { } image) { StatusText = "이 그림의 분석 기록이 없습니다."; return; }
        var recipeId = Document.Recipe.Id;
        await using var session = ReadingSession();
        var (path, fromThumb) = ImageFileOf(imageId);
        var setup = new ReadingSetup(image.DisplayName, path, image.Reading, new ReadingFixHost(this, session, image), _main.FixInstructions)
        {
            CannotRead = CannotRead(image),
            FromThumbnail = fromThumb,
            Session = session,
            RemakeText = HasCard(imageId) ? "저장하고 이 그림의 문장 다시 만들기" : null,
        };
        var result = ReadingWindow.Ask(OwnerWindow, setup);
        if (result is null || _closed || Document.Recipe.Id != recipeId) return;
        SaveReading(imageId, result.Reading);
        if (result.Remake) await RemakeLineAsync(imageId, session);
    }

    /// <summary>고친 읽은 내용을 그림 기록에 넣는다(되돌리기 한 번). 문장은 바꾸지 않는다.</summary>
    internal void SaveReading(string imageId, ImageReading reading)
    {
        if (Document.Meta.Images.FirstOrDefault(i => i.Id == imageId) is not { } image) return;
        StoreReadings(new Dictionary<string, ImageReading> { [imageId] = reading }, undoable: true);
        Commit("읽은 내용 고치기");
        StatusText = $"'{image.DisplayName}'의 읽은 내용을 고쳤습니다." + (HasCard(imageId) ? " 장면 문장은 그대로입니다 — " + RemakeHint(afterReading: false) : "");
    }

    /// <summary>읽은 내용을 바꾼 뒤 장면 문장을 바꾸는 길(안내 끝에 붙인다). JoyCaption만이면 [문장 다시 만들기]는 읽은 내용을 쓰지 않고 원본 그림을 다시 보니
    /// (<see cref="CurrentRewriteWay"/>) 읽은 내용 창의 버튼을 가리킨다. <paramref name="afterReading"/>: 다시 읽기 전에 묻는 말.</summary>
    internal string RemakeHint(bool afterReading) => CurrentRewriteWay == RewriteWay.Direct
        ? "JoyCaption만이라 [문장 다시 만들기]는 읽은 내용을 쓰지 않습니다(원본 그림을 다시 봅니다) — 읽은 내용으로 쓰려면 읽은 내용 창의 [저장하고 이 그림의 문장 다시 만들기]."
        : afterReading ? "바꾸려면 다 읽은 뒤 [문장 다시 만들기]." : "바꾸려면 [문장 다시 만들기].";

    private bool HasCard(string imageId) =>
        Document.Meta.SceneLinks.Any(l => l.ImageId == imageId && SceneLinks.Resolve(Document.Recipe, l) is not null);

    /// <summary>지금 들어 있는 첫 전제(이어지는 작품의 장면 문장 맥락). 없으면 "".</summary>
    private string CurrentPremise() =>
        Document.Meta.AutoSentences.Where(a => a.ImageId is null).Select(a => SentenceStrength.TextOf(a.Text)).FirstOrDefault(t => t is { Length: > 0 }) ?? "";

    /// <summary>그림 하나의 문장을 새로 받아(창을 열자마자) 보이고, [넣기]면 그 그림의 카드에(전 문장 자리, 없으면 맨 앞). 되돌리기 한 번.</summary>
    private async Task RemakeLineAsync(string imageId, FixSession session)
    {
        if (Document.Meta.Images.FirstOrDefault(i => i.Id == imageId) is not { Reading: { } reading } image) return;
        bool story = Document.Meta.ImagesKind == ImagesKind.Story;
        // 읽은 내용으로 받는 일이라 글 모델로 — 그림도 보기면 그 그림도 함께
        var host = new ReviewFixHost(this, session, new Dictionary<string, PageNote>(StringComparer.Ordinal) { [imageId] = new(imageId, image.DisplayName, reading) },
            story, seen: CurrentRewriteWay == RewriteWay.Seen);
        var premise = CurrentPremise();
        host.Premise = () => premise;
        var old = Document.Meta.AutoSentences.FirstOrDefault(a => a.ImageId == imageId);
        var first = old is null ? new FixVersion("", "", FixSource.First) : new FixVersion(SentenceStrength.TextOf(old.Text) ?? old.Text, old.Ko, FixSource.First);
        var row = new FixRowViewModel(first, host, _main.FixInstructions, imageId);
        var note = (old is null ? "이 그림의 문장이 아직 없습니다." : "지금 문장에서 시작합니다.") + " 새 장면 설명으로 받는 중입니다 — 마음에 들 때까지 다시 받거나 고친 뒤 [넣기].";
        var picked = FixDialog.Ask(OwnerWindow, $"문장 다시 만들기 — {image.DisplayName}", row, "넣기", session, note, startRetry: true);
        if (picked is null || _closed) return;
        var en = SentenceGuard.Clean(picked.En);
        if (en.Length == 0 || (old is not null && string.Equals(en, first.En, StringComparison.Ordinal)))
        {
            StatusText = "문장을 그대로 두었습니다.";
            return;
        }
        int placed = SentenceAssembler.PlaceUserLine(Document.Recipe, Document.Meta, imageId, en, picked.Ko, weight: _main.SceneSentenceWeight);
        if (placed == 0) { StatusText = "이 그림에 이어진 장면 카드가 없어 넣지 않았습니다."; return; }
        Commit("문장 다시 만들기");
        StatusText = $"'{image.DisplayName}'의 문장을 바꿨습니다(카드 {placed}장, 다시 분석해도 덮지 않습니다).";
    }

    /// <summary>문장 확인 창의 줄 [읽은 내용]: 같은 모델로 읽은 내용 창을 열고, 저장하면 기록과 그 줄이 쓰는 내용을 바꾼다.
    /// [저장하고 이 줄 다시 받기]면 그 줄을 새 내용으로 다시 받는다 — 읽은 내용을 쓰는 것은 글 모델뿐이라 고른 모델과 상관없이 글 모델로.</summary>
    private void ReviewReading(string imageId, ReviewFixHost host, FixRowViewModel row)
    {
        if (Document.Meta.Images.FirstOrDefault(i => i.Id == imageId) is not { } image) return;
        var owner = Application.Current?.Windows.OfType<SentenceReviewWindow>().FirstOrDefault() ?? OwnerWindow;
        var (path, fromThumb) = ImageFileOf(imageId);
        var setup = new ReadingSetup(image.DisplayName, path, image.Reading, new ReadingFixHost(this, host.Session, image), _main.FixInstructions)
        {
            CannotRead = CannotRead(image),
            FromThumbnail = fromThumb,
            Session = host.Session,
            RemakeText = "저장하고 이 줄 다시 받기",
        };
        if (ReadingWindow.Ask(owner, setup) is not { } result || _closed) return;
        SaveReading(imageId, result.Reading);
        host.SetPage(new PageNote(imageId, image.DisplayName, result.Reading));
        row.Refresh();
        if (result.Remake && !row.IsBusy && row.CanRetryWith(RetryModel.Writer)) _ = row.RetryWithAsync(RetryModel.Writer);
    }

    /// <summary>고른 카드에 이어진 그림(쪽 순서). 한 그림이 여러 카드에 이어져 있어도 한 번.</summary>
    private List<AnalyzedImage> ImagesOfCards(int slotIndex, IReadOnlyList<int> groupIndexes)
    {
        if (slotIndex >= Document.Recipe.Slots.Count || Document.Recipe.Slots[slotIndex] is not AlternativeSlot slot) return [];
        var ids = groupIndexes.Where(g => g >= 0 && g < slot.Groups.Count).Select(g => LinkOf(slot.Groups[g])?.ImageId).OfType<string>().ToHashSet(StringComparer.Ordinal);
        return Document.Meta.Images.Where(i => ids.Contains(i.Id)).OrderBy(i => i.DisplayName, Comparer<string>.Create(PageOrder.Compare)).ToList();
    }

    /// <summary>여러 장 고르기 [그림 다시 읽기].</summary>
    internal Task RereadPickedAsync(int slotIndex, IReadOnlyList<int> groupIndexes) =>
        StartAnalysisWork(() => RereadCoreAsync(ImagesOfCards(slotIndex, groupIndexes)));

    /// <summary>고른 카드의 그림을 다시 읽는다(전에 읽은 그림은 더 뜨겁게). 읽은 것만 기록을 바꾸고 되돌리기 한 번. 문장은 그대로 둔다.</summary>
    private async Task RereadCoreAsync(List<AnalyzedImage> images)
    {
        if (images.Count == 0) { StatusText = "고른 카드에 이어진 그림이 없습니다."; return; }
        var readable = images.Where(i => i.SourcePath is { } p && File.Exists(p)).ToList();
        if (readable.Count == 0) { StatusText = "고른 카드의 원본 파일을 찾지 못해 다시 읽을 수 없습니다."; return; }
        if (!LlmSetupDialog.EnsureReadyForReading(OwnerWindow, _llm, _llm.Caption)) { StatusText = "언어 모델이 준비되지 않아 다시 읽지 않았습니다."; return; }
        int missing = images.Count - readable.Count;
        var question = $"그림 {readable.Count}장을 다시 읽습니다" + (missing > 0 ? $"(원본이 없는 {missing}장은 빼고)" : "") +
                       ".\n\n지금 읽은 내용은 새로 읽은 것으로 바뀝니다(되돌리기 한 번으로 돌아옵니다). 장면 문장은 그대로 둡니다 — " + RemakeHint(afterReading: true);
        if (ChoiceDialog.Ask(OwnerWindow, "그림 다시 읽기", question, cancelIndex: 1, "다시 읽기", "취소") != 0) return;

        var recipeId = Document.Recipe.Id;
        var readings = new Dictionary<string, ImageReading>(StringComparer.Ordinal);
        var failures = new List<string>();
        string? stopped;
        using var cts = new CancellationTokenSource();
        _analysisCts = cts;
        IsAnalyzing = true;
        using var job = _main.Progress.Begin(WorkKind.SentenceReading, "그림 다시 읽기", CancelAnalysisCommand);
        var status = new Progress<string>(s => { AnalysisText = s; job.Phase(s); });
        try
        {
            stopped = await ReadImagesAsync(readable, CurrentMode(), Document.Meta.ImagesKind ?? ImagesKind.Story, again: true, readings, failures, job, status, cts.Token);
        }
        catch (OperationCanceledException) { stopped = "멈췄습니다"; }
        catch (ObjectDisposedException) when (_closed) { stopped = "창을 닫았습니다"; }
        finally
        {
            _analysisCts = null;
            IsAnalyzing = false;
            _hasLooseReadings = false;
            AnalysisText = "";
            job.Dispose();
        }
        if (_closed || Document.Recipe.Id != recipeId) return;
        int stored = StoreReadings(readings, undoable: true);
        if (stored > 0) Commit("그림 다시 읽기");
        StatusText = (stopped is null ? $"그림 {stored}장을 다시 읽었습니다." : $"다시 읽기를 끝내지 못했습니다({stopped}) — 읽은 {stored}장만 바꿨습니다.") +
                     (stored > 0 ? " 장면 문장은 그대로입니다 — " + RemakeHint(afterReading: false) : "");
        ReportFailures(failures);
    }

    /// <summary>여러 장 고르기 [문장 다시 만들기]. <paramref name="way"/>: 고른 방식(<see cref="RemakeChoices"/> — 없으면 첫 창의 방식).</summary>
    internal Task RemakePickedAsync(int slotIndex, IReadOnlyList<int> groupIndexes, RewriteWay? way = null) =>
        StartAnalysisWork(() => RemakeCoreAsync(ImagesOfCards(slotIndex, groupIndexes), way ?? CurrentRewriteWay));

    /// <summary>고른 카드의 그림마다 문장을 새로 받아 문장 확인 창에 보이고, 넣는 것만 그 카드에(되돌리기 한 번). 받는 방식은 <paramref name="way"/>
    /// (고르지 않았으면 첫 창의 방식 — <see cref="CurrentRewriteWay"/>). 이어지는 작품이면 지금 들어 있는 첫 전제를 맥락으로(JoyCaption만은 그림마다 따로). 카드는 켜고 끄지 않는다.</summary>
    private async Task RemakeCoreAsync(List<AnalyzedImage> images, RewriteWay way)
    {
        if (images.Count == 0) { StatusText = "고른 카드에 이어진 그림이 없습니다."; return; }
        var pages = RemakePages(images, way);
        if (pages.Count == 0)
        {
            StatusText = way == RewriteWay.Direct ? "고른 카드의 원본 파일을 찾지 못해 JoyCaption으로 다시 만들 수 없습니다."
                : "고른 카드의 그림을 아직 읽지 않았습니다 — 먼저 [그림 다시 읽기]나 [문장 분석]을 하세요.";
            return;
        }
        if (way == RewriteWay.Direct ? !LlmSetupDialog.EnsureReady(OwnerWindow, _llm, LlmModels.JoyCaption) : !LlmSetupDialog.EnsureReady(OwnerWindow, _llm))
        {
            StatusText = way == RewriteWay.Direct ? "JoyCaption이 준비되지 않아 문장을 만들지 않았습니다." : "언어 모델이 준비되지 않아 문장을 만들지 않았습니다.";
            return;
        }

        var recipeId = Document.Recipe.Id;
        bool story = way != RewriteWay.Direct && Document.Meta.ImagesKind == ImagesKind.Story;
        bool mean = way == RewriteWay.Direct && _llm.IsReady(_llm.Writer);   // JoyCaption 줄의 뜻 — 글 모델을 받아 두었을 때만
        var premise = CurrentPremise();
        var lines = new Dictionary<string, SceneLine>(StringComparer.Ordinal);
        var before = new Dictionary<string, SceneLine>(StringComparer.Ordinal);   // 앱이 고친 줄의 처음 문장
        var failures = new List<string>();
        string? stopped;
        await using var session = ReviewSession();
        using (var cts = new CancellationTokenSource())
        {
            _analysisCts = cts;
            IsAnalyzing = true;
            using var job = _main.Progress.Begin(WorkKind.SentenceReading, "문장 다시 만들기", CancelAnalysisCommand);
            try
            {
                stopped = await RemakeLinesAsync(session, pages, way, story, premise, mean, lines, before, failures, job, cts.Token);
            }
            catch (OperationCanceledException) { stopped = "멈췄습니다"; }
            finally
            {
                _analysisCts = null;
                IsAnalyzing = false;
                AnalysisText = "";
            }
        }
        if (_closed || Document.Recipe.Id != recipeId) return;
        if (lines.Count == 0)
        {
            StatusText = $"문장을 만들지 못했습니다({stopped ?? "결과 없음"}).";
            ReportFailures(failures);
            return;
        }

        var host = ReviewHost(session, pages, story, direct: way == RewriteWay.Direct, seen: way == RewriteWay.Seen);
        host.Premise = () => premise;
        var setup = WithRetryChoice(new ReviewSetup(ReviewRows(lines, host, before), ImageFileOf, Doubts)
        {
            Session = session,
            LinesOnly = true,
            Title = RemakeTitle(lines.Count, way),
        }, host);
        if (SentenceReviewWindow.Ask(OwnerWindow, setup) is not { } choice || _closed || Document.Recipe.Id != recipeId)
        {
            StatusText = "문장을 바꾸지 않았습니다.";
            if (!_closed) ReportFailures(failures);
            return;
        }
        int changed = 0;
        foreach (var (id, line) in choice.Lines)
        {
            if (Document.Meta.AutoSentences.FirstOrDefault(a => a.ImageId == id) is { } old && SentenceStrength.TextOf(old.Text) == line.En) continue;   // 그대로 — 고친 것으로 표시하지 않는다
            if (SentenceAssembler.PlaceUserLine(Document.Recipe, Document.Meta, id, line.En, line.Ko, weight: _main.SceneSentenceWeight) > 0) changed++;
        }
        if (changed > 0) Commit("문장 다시 만들기");
        StatusText = $"그림 {changed}장의 문장을 바꿨습니다(다시 분석해도 덮지 않습니다)." +
                     (stopped is null ? "" : $" 다 받지 못했습니다({stopped}) — 받은 {lines.Count}장만 보였습니다.");
        ReportFailures(failures);
    }

    /// <summary>[문장 다시 만들기]로 받을 그림(받은 순서 그대로): JoyCaption만이면 원본 파일이 있는 그림(읽은 내용이 없으면 빈 읽기 — 확인 창 줄에 쓴다),
    /// 그 밖에는 장면 설명을 읽은 그림.</summary>
    internal List<PageNote> RemakePages(IReadOnlyList<AnalyzedImage> images, RewriteWay way) => way == RewriteWay.Direct
        ? images.Where(i => i.SourcePath is { } p && File.Exists(p)).Select(i => new PageNote(i.Id, i.DisplayName, i.Reading ?? new ImageReading())).ToList()
        : images.Where(i => i.Reading is { Scene.Length: > 0 }).Select(i => new PageNote(i.Id, i.DisplayName, i.Reading!)).ToList();

    /// <summary>[문장 다시 만들기]의 받기: <see cref="RemakeChunk"/>장씩(요청 하나의 제한 시간 안에) <paramref name="way"/>대로.
    /// 글 = 읽은 내용으로 쓰고 다듬는다(처음 분석과 같이). 그림도 보기 = 그 그림을 실어 쓰고 하나씩 다듬는다(그림을 싣는 서버는 처리 칸이 하나 —
    /// 원본이 없으면 묘사만으로 쓰고 <paramref name="failures"/>에). JoyCaption만 = 원본을 보고 바로 쓴다(다듬지 않는다) — <paramref name="mean"/>이면
    /// 다 받은 뒤 글 모델이 뜻을 옮긴다(못 하면 뜻 없이, <paramref name="failures"/>에 한 줄).
    /// 받은 줄은 <paramref name="lines"/>에(못 받은 줄은 빈 문장), 앱이 고친 줄의 처음 문장은 <paramref name="before"/>에. 멈춘 까닭(끝까지면 null), 취소는 예외로.</summary>
    internal async Task<string?> RemakeLinesAsync(FixSession session, IReadOnlyList<PageNote> pages, RewriteWay way, bool story, string premise, bool mean,
        Dictionary<string, SceneLine> lines, Dictionary<string, SceneLine> before, List<string> failures, WorkJobViewModel job, CancellationToken ct)
    {
        var progress = LineProgress(pages.Count, job);
        var pictureOf = way == RewriteWay.Direct ? JpegOf(failures) : JpegOf(failures, LinePictureSide, "(그림 없이 묘사만으로 썼습니다)");
        // JoyCaption만도 처음 분석(DirectLinesAsync)처럼 켜진 축 · 빼기로 고른 옷 · 부가 요소를 쓰지 않게 한다 — 전에는 다시 만들기에서만 빠져 있었다
        var elsewhere = SentenceElsewhere();
        for (int at = 0; at < pages.Count; at += RemakeChunk)
        {
            var chunk = pages.Skip(at).Take(RemakeChunk).ToList();
            var done = new Offset(progress, at);
            var call = way switch
            {
                RewriteWay.Direct => await session.CaptionAsync(async (chat, token) =>
                {
                    var answers = new LineAnswers(chunk.Count);
                    await NewReader(chat, elsewhere).CaptionLinesAsync(chunk, pictureOf, answers, done, token);
                    // 서버가 멎어 그만 물었다 — 글 쪽(받은 것만 돌려받는 질문)과 같이 이 묶음은 못 받은 것으로 하고 까닭을 알린다
                    if (answers is { GaveUp: true, LastError: { } error }) ExceptionDispatchInfo.Throw(error);
                    return new LinesAnswer(answers.Lines, new SceneLine?[chunk.Count]);
                }, ct),
                RewriteWay.Seen => await session.PagesAsync(async (chat, token) =>
                {
                    var reader = Reader(chat);
                    var got = story ? await reader.LinesAsync(premise, chunk, done, token, pictureOf) : await reader.PictureLinesAsync(chunk, done, token, pictureOf);
                    return new LinesAnswer(got, await reader.FixLinesAsync(chunk, got, story, null, token, oneAtATime: true));
                }, ct),
                _ => await session.TextAsync(async (chat, token) =>
                {
                    var reader = Reader(chat);
                    var got = story ? await reader.LinesAsync(premise, chunk, done, token) : await reader.PictureLinesAsync(chunk, done, token);
                    return new LinesAnswer(got, await reader.FixLinesAsync(chunk, got, story, null, token));   // 처음 분석과 같이 자동 다듬기
                }, ct),
            };
            if (call.Value is not { } answer) return call.Error ?? "받지 못했습니다";
            for (int i = 0; i < chunk.Count; i++)
            {
                var line = answer.Lines[i] ?? new SceneLine(true, "", "");
                lines[chunk[i].ImageId] = answer.Mended[i] is { } mended ? Mend(chunk[i].ImageId, line, mended, before) : line;
            }
        }
        if (way == RewriteWay.Direct && mean) await MeanRemadeAsync(session, lines, failures, job, ct);
        return null;
    }

    /// <summary>JoyCaption만으로 다시 만든 줄(영어만)의 뜻을 글 모델이 한꺼번에 옮긴다(설계 2026-12-24). 못 받은 줄은 빈 뜻([뜻 받기]),
    /// 글 모델을 못 켜면 뜻 없이 두고 <paramref name="failures"/>에 한 줄.</summary>
    private async Task MeanRemadeAsync(FixSession session, Dictionary<string, SceneLine> lines, List<string> failures, WorkJobViewModel job, CancellationToken ct)
    {
        var ids = lines.Where(l => l.Value is { NudeOrSex: true, En.Length: > 0, Ko.Length: 0 }).Select(l => l.Key).ToList();
        if (ids.Count == 0) return;
        var texts = ids.Select(id => lines[id].En).ToList();
        var progress = LineProgress(ids.Count, job, "문장 뜻", "문장 뜻 받기");
        var call = await session.TextAsync((chat, token) => NewReader(chat).MeaningsAsync(texts, progress, token), ct);
        if (call.Value is not { } got)
        {
            failures.Add($"문장 뜻 — {call.Error ?? "받지 못했습니다"}. 뜻 없이 보입니다(확인 창의 [뜻 받기]로 받습니다)");
            return;
        }
        for (int k = 0; k < ids.Count; k++)
            if (got[k].Length > 0) lines[ids[k]] = lines[ids[k]] with { Ko = got[k] };
    }

    /// <summary>확인 창 줄의 [읽은 내용] 버튼.</summary>
    private IRelayCommand ReadingCommand(string imageId, ReviewFixHost host, Func<FixRowViewModel> row) =>
        new RelayCommand(() => ReviewReading(imageId, host, row()));
}
