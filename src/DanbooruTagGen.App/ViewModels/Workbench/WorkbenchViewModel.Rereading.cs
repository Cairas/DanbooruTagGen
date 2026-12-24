using System.IO;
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

    /// <summary>읽은 내용 창의 장면 설명 줄이 맡기는 일: [다시 읽기]는 그 그림을 다시(더 뜨겁게), 메모 붙여 다시 읽기는 메모를 태그보다 믿게 해서.
    /// JoyCaption을 켜 두었으면 [다시 읽기]는 JoyCaption이 장면만 다시 묘사한다(메모는 그 모델이 따르지 못해 고른 모델이 전체를 읽는다).
    /// 답의 Payload는 새로 읽은 내용 전체 — 창이 이야기 · 그림 속 글 칸을 채운다. 뜻은 비워 둔다(창의 [뜻 받기]가 옮긴다).</summary>
    private sealed class ReadingFixHost(WorkbenchViewModel owner, FixSession session, AnalyzedImage image) : IFixHost
    {
        public bool CanRetry(FixRowViewModel row) => owner.CannotRead(image) is null;

        public bool CanRefine(FixRowViewModel row) => CanRetry(row);

        public Task<FixReply> RetryAsync(FixRowViewModel row, CancellationToken ct) => ReadAsync(null, again: row.Current.En.Trim().Length > 0, ct);

        public Task<FixReply> RefineAsync(FixRowViewModel row, string instruction, CancellationToken ct) => ReadAsync(instruction, again: false, ct);

        public Task<FixReply> KoreanAsync(FixRowViewModel row, CancellationToken ct) => KoreanOf(session, row.En, ct);

        private async Task<FixReply> ReadAsync(string? note, bool again, CancellationToken ct)
        {
            if (owner.CannotRead(image) is { } why) return FixReply.Failed(why);
            byte[] jpeg;
            try { jpeg = await Task.Run(() => ImageLoader.EncodeJpeg(image.SourcePath!), ct); }
            catch (ImageLoadException ex) { return FixReply.Failed($"그림을 열지 못했습니다 — {ex.Reason}"); }
            if (note is null && owner._llm.Caption) return await DescribeAsync(jpeg, ct);
            var hints = owner.HintsOf(image);
            var model = owner._llm.Writer.Id;
            var call = await session.PagesAsync(async (chat, token) => new PageAnswer(await new SentenceReading(chat).ReadPageAsync(jpeg, hints, token, note, again)), ct);
            if (call.Value is not { } answer) return FixReply.Failed(call.Error ?? "읽지 못했습니다 — 지금 내용을 둡니다.");
            if (answer.Reading is not { } reading) return FixReply.Failed("모델의 답을 읽지 못했습니다 — 지금 내용을 둡니다.");
            if (reading.Scene.Trim().Length == 0) return FixReply.Failed("장면 설명 없이 답했습니다(표지 · 글만 있는 쪽 등) — 지금 내용을 둡니다.");
            reading.ReadBy = reading.DescribedBy = model;
            return new FixReply(reading.Scene, "", reading.AdultFixed ? "새로 읽었습니다 — 못 쓰는 낱말은 고쳐 넣었습니다. 앞 판은 ↶로." : null, reading);
        }

        /// <summary>JoyCaption이 장면만 다시 묘사한다. 대사 · 이야기 · 쪽 종류는 지금 기록 그대로.</summary>
        private async Task<FixReply> DescribeAsync(byte[] jpeg, CancellationToken ct)
        {
            var call = await session.CaptionAsync(async (chat, token) => new CaptionAnswer(await new SentenceReading(chat) { Log = LogUnreadable }.DescribeAsync(jpeg, token)), ct);
            if (call.Value is not { } answer) return FixReply.Failed(call.Error ?? "묘사를 받지 못했습니다 — 지금 내용을 둡니다.");
            if (answer.Caption is not { } caption) return FixReply.Failed("그림 묘사 모델의 답을 받지 못했습니다 — 지금 내용을 둡니다.");
            var reading = image.Reading?.Copy() ?? new ImageReading();
            reading.Scene = caption.Scene;
            reading.SceneKo = "";
            reading.DescribedBy = ReadMode.CaptionId;
            reading.AdultFixed = caption.AdultFixed;
            return new FixReply(caption.Scene, "", caption.AdultFixed ? "새로 묘사했습니다 — 못 쓰는 낱말이 든 문장은 고치거나 뺐습니다. 앞 판은 ↶로." : null, reading);
        }
    }

    /// <summary>뜻 받기(고치기 줄 공통).</summary>
    private static async Task<FixReply> KoreanOf(FixSession session, string en, CancellationToken ct)
    {
        var call = await session.TextAsync((chat, token) => new SentenceReading(chat).KoreanAsync(en, token), ct);
        return call.Value is { Length: > 0 } ko ? new FixReply(null, ko, null) : FixReply.Failed(call.Error ?? "뜻을 받지 못했습니다.");
    }

    /// <summary>다시 읽을 수 없는 이유. 읽을 수 있으면 null.</summary>
    private string? CannotRead(AnalyzedImage image) =>
        image.SourcePath is not { } path || !File.Exists(path) ? "원본 파일이 없어 다시 읽을 수 없습니다 — 손으로 고칠 수는 있습니다."
        : !_llm.ModelReady ? "언어 모델이 없어 다시 읽을 수 없습니다 — 손으로 고칠 수는 있습니다(모델은 [문장 분석]에서 받습니다)."
        : _llm.Caption && !_llm.IsReady(LlmModels.JoyCaption) ? "그림 묘사 모델(JoyCaption)이 없어 다시 읽을 수 없습니다 — 손으로 고칠 수는 있습니다(모델은 [문장 분석]에서 받습니다)."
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
        StatusText = $"'{image.DisplayName}'의 읽은 내용을 고쳤습니다." + (HasCard(imageId) ? " 장면 문장은 그대로입니다 — 바꾸려면 [문장 다시 만들기]." : "");
    }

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
        var host = new ReviewFixHost(this, session, new Dictionary<string, PageNote>(StringComparer.Ordinal) { [imageId] = new(imageId, image.DisplayName, reading) },
            story);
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
                       ".\n\n지금 읽은 내용은 새로 읽은 것으로 바뀝니다(되돌리기 한 번으로 돌아옵니다). 장면 문장은 그대로 둡니다 — 바꾸려면 다 읽은 뒤 [문장 다시 만들기].";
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
                     (stored > 0 ? " 장면 문장은 그대로입니다 — 바꾸려면 [문장 다시 만들기]." : "");
        ReportFailures(failures);
    }

    /// <summary>여러 장 고르기 [문장 다시 만들기].</summary>
    internal Task RemakePickedAsync(int slotIndex, IReadOnlyList<int> groupIndexes) =>
        StartAnalysisWork(() => RemakeCoreAsync(ImagesOfCards(slotIndex, groupIndexes)));

    /// <summary>고른 카드의 그림마다 지금 읽은 내용으로 문장을 새로 받아 문장 확인 창에 보이고, 넣는 것만 그 카드에(되돌리기 한 번).
    /// 이어지는 작품이면 지금 들어 있는 첫 전제를 맥락으로. 카드는 켜고 끄지 않는다.</summary>
    private async Task RemakeCoreAsync(List<AnalyzedImage> images)
    {
        if (images.Count == 0) { StatusText = "고른 카드에 이어진 그림이 없습니다."; return; }
        var pages = images.Where(i => i.Reading is { Scene.Length: > 0 }).Select(i => new PageNote(i.Id, i.DisplayName, i.Reading!)).ToList();
        if (pages.Count == 0) { StatusText = "고른 카드의 그림을 아직 읽지 않았습니다 — 먼저 [그림 다시 읽기]나 [문장 분석]을 하세요."; return; }
        if (!LlmSetupDialog.EnsureReady(OwnerWindow, _llm)) { StatusText = "언어 모델이 준비되지 않아 문장을 만들지 않았습니다."; return; }

        var recipeId = Document.Recipe.Id;
        bool story = Document.Meta.ImagesKind == ImagesKind.Story;
        var premise = CurrentPremise();
        var lines = new Dictionary<string, SceneLine>(StringComparer.Ordinal);
        var before = new Dictionary<string, SceneLine>(StringComparer.Ordinal);   // 앱이 고친 줄의 처음 문장
        string? stopped = null;
        await using var session = ReviewSession();
        using (var cts = new CancellationTokenSource())
        {
            _analysisCts = cts;
            IsAnalyzing = true;
            using var job = _main.Progress.Begin(WorkKind.SentenceReading, "문장 다시 만들기", CancelAnalysisCommand);
            job.Phase("장면 문장 쓰기", pages.Count);
            try
            {
                for (int at = 0; at < pages.Count && stopped is null; at += RemakeChunk)
                {
                    var chunk = pages.Skip(at).Take(RemakeChunk).ToList();
                    AnalysisText = $"장면 문장 {at}/{pages.Count}";
                    job.Report(at);
                    var call = await session.TextAsync(async (chat, token) =>
                    {
                        var reader = Reader(chat);
                        var got = story ? await reader.LinesAsync(premise, chunk, null, token) : await reader.PictureLinesAsync(chunk, null, token);
                        return new LinesAnswer(got, await reader.FixLinesAsync(chunk, got, story, null, token));   // 처음 분석과 같이 자동 다듬기
                    }, cts.Token);
                    if (call.Value is not { } answer) { stopped = call.Error ?? "받지 못했습니다"; break; }
                    for (int i = 0; i < chunk.Count; i++)
                    {
                        var line = answer.Lines[i] ?? new SceneLine(true, "", "");
                        lines[chunk[i].ImageId] = answer.Mended[i] is { } mended ? Mend(chunk[i].ImageId, line, mended, before) : line;
                    }
                }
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
        if (lines.Count == 0) { StatusText = $"문장을 만들지 못했습니다({stopped ?? "결과 없음"})."; return; }

        var host = ReviewHost(session, pages, story);
        host.Premise = () => premise;
        var setup = WithRetryChoice(new ReviewSetup(ReviewRows(lines, host, before), ImageFileOf, Doubts)
        {
            Session = session,
            LinesOnly = true,
            Title = $"문장 다시 만들기 — 고른 카드 {lines.Count}장",
        }, host);
        if (SentenceReviewWindow.Ask(OwnerWindow, setup) is not { } choice || _closed || Document.Recipe.Id != recipeId)
        {
            StatusText = "문장을 바꾸지 않았습니다.";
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
    }

    /// <summary>확인 창 줄의 [읽은 내용] 버튼.</summary>
    private IRelayCommand ReadingCommand(string imageId, ReviewFixHost host, Func<FixRowViewModel> row) =>
        new RelayCommand(() => ReviewReading(imageId, host, row()));
}
