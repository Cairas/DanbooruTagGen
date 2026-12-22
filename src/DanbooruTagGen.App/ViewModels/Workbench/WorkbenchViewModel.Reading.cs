using System.IO;
using System.Net.Http;
using System.Windows;
using CommunityToolkit.Mvvm.Input;
using DanbooruTagGen.App.Services;
using DanbooruTagGen.App.ViewModels.Fixing;
using DanbooruTagGen.App.Views.Workbench;
using DanbooruTagGen.Core.Fixing;
using DanbooruTagGen.Core.Workbench;
using DanbooruTagGen.Core.Workbench.Reading;
using DanbooruTagGen.Llm;

namespace DanbooruTagGen.App.ViewModels.Workbench;

/// <summary>[문장 분석]: 작업대 이미지를 로컬 언어 모델이 읽어 문장을 만든다. 시작할 때 고른 종류(<see cref="ImagesKind"/>)에 따라
/// 이어지는 작품이면 전제 문장과 장면 문장, 서로 다른 그림이면 전제 없이 그림마다 한 문장.
/// 1단계(그림 읽기)는 그림 투영을 실은 서버, 2단계(줄거리·전제·장면 문장)는 글만 다루는 서버로 따로 켠다 — VRAM을 덜 쓰려고.
/// 읽은 결과는 이미지 기록에 남아 다음에는 다시 읽지 않는다. 넣기는 확인 창에서 고른 뒤 되돌리기 한 번으로 묶는다.</summary>
public sealed partial class WorkbenchViewModel
{
    private const int MaxListedMissing = 5;

    /// <summary>그림을 이만큼 읽을 때마다 읽은 것을 기록에 넣고 임시 저장한다 — 300장이면 한 시간 넘게 걸려, 도중에 꺼지면 다 잃었다.</summary>
    internal const int StoreEvery = 20;

    private sealed record TextResult(StoryFacts? Facts, IReadOnlyList<PremiseCandidate> Premises, Dictionary<string, SceneLine> Lines);

    [RelayCommand]
    private Task ReadSentences() => StartAnalysisWork(ReadSentencesCoreAsync);

    private async Task ReadSentencesCoreAsync()
    {
        if (!HasImages) { StatusText = "먼저 참고 이미지를 넣으세요."; return; }
        if (!LlmSetupDialog.EnsureReady(OwnerWindow, _llm)) { StatusText = "언어 모델이 준비되지 않아 문장 분석을 하지 않았습니다."; return; }

        var plan = ReadablePages.Plan(Document.Meta, File.Exists, rereadAll: false);
        if (plan.ToRead.Count == 0 && plan.AlreadyRead.Count == 0)
        {
            StatusText = "읽을 수 있는 이미지가 없습니다 — 원본 파일이 없거나 이 기능 전에 분석한 이미지입니다. 이미지를 다시 넣어 주세요.";
            return;
        }
        if (ReadKindDialog.Ask(OwnerWindow, Document.Meta.ImagesKind, plan.ToRead.Count, plan.AlreadyRead.Count) is not { } start) return;
        if (start.Reread) plan = ReadablePages.Plan(Document.Meta, File.Exists, rereadAll: true);
        bool separate = start.Kind == ImagesKind.Separate;
        var missingNote = MissingNote(plan.Missing);

        var recipeId = Document.Recipe.Id;
        var threshold = Document.Meta.Settings.Threshold;
        var readings = new Dictionary<string, ImageReading>(StringComparer.Ordinal);
        var failures = new List<string>();
        TextResult? text = null;
        IReadOnlyList<PageNote> textPages = [];
        string? stopped = null;   // 도중에 멈춘 이유(취소 · 오류). null이면 끝까지 갔다
        using var cts = new CancellationTokenSource();
        _analysisCts = cts;
        IsAnalyzing = true;
        using var job = _main.Progress.Begin(WorkKind.SentenceReading, "문장 분석 준비", CancelAnalysisCommand);
        var status = new Progress<string>(s => { AnalysisText = s; job.Phase(s); });
        try
        {
            if (plan.ToRead.Count > 0)
                stopped = await RunLlmAsync(LlmPhase.Pages, chat => ReadPagesAsync(chat, plan.ToRead, threshold, readings, failures, job, cts.Token), status, cts.Token);
            if (stopped is null)
            {
                var pages = Pages(plan, readings);
                textPages = pages;
                if (pages.Count == 0) stopped = "읽은 그림이 없습니다";
                else stopped = await RunLlmAsync(LlmPhase.Text, async chat => text = await (separate ? ComposePicturesAsync(chat, pages, job, cts.Token) : ComposeAsync(chat, pages, job, cts.Token)), status, cts.Token);
            }
        }
        catch (OperationCanceledException) { stopped = "멈췄습니다"; }
        catch (ObjectDisposedException) when (_closed) { stopped = "창을 닫았습니다"; }
        finally
        {
            _analysisCts = null;
            IsAnalyzing = false;
            _hasLooseReadings = false;
            AnalysisText = "";
            job.Dispose();   // 뒤에 확인 창이 뜬다 — 끝난 일을 도는 것처럼 두지 않는다
        }

        if (_closed) return;
        if (Document.Recipe.Id != recipeId)
        {
            StatusText = "문장 분석 동안 다른 레시피를 열어서 결과를 넣지 않았습니다.";
            return;
        }
        Document.Meta.ImagesKind = start.Kind;   // 다음에는 이것을 골라 둔다
        int stored = StoreReadings(readings);
        if (stopped is not null || text is null)
        {
            if (stored > 0) Commit("그림 읽기");
            StatusText = $"문장 분석을 끝내지 못했습니다({stopped ?? "결과 없음"}). " +
                         (stored > 0 ? $"그림 {stored}장을 읽어 두었습니다(다음에 이어서 읽습니다). " : "") + "아무것도 넣지 않았습니다." + missingNote;
            ReportFailures(failures);
            return;
        }
        if (separate) await InsertPicturesAsync(text, textPages, stored, failures, missingNote);
        else await InsertAsync(text, textPages, stored, failures, missingNote);
    }

    /// <summary>서버를 켜고 일을 시킨다. 메모리가 모자라면 [다시 확인]으로 되풀이할 수 있다.
    /// 멈췄으면 그 이유를, 끝까지 했으면 null을 돌려준다. 취소는 예외로 그대로 올린다.</summary>
    private async Task<string?> RunLlmAsync(LlmPhase phase, Func<ILlmChat, Task> work, IProgress<string> status, CancellationToken ct)
    {
        while (true)
        {
            try
            {
                await _llm.RunAsync(phase, async chat => { await work(chat); return 0; }, status, ct);
                return null;
            }
            catch (LlmMemoryException ex)
            {
                if (!ModelCalls.AskMemoryRetry(OwnerWindow, ex)) return "GPU 메모리 부족";
            }
            catch (LlamaServerException ex)
            {
                AppLog.Exception("문장 분석 언어 모델 서버를 켜지 못함", ex);
                LlmSetupDialog.Repair(OwnerWindow, _llm, ex.Message);
                return "언어 모델 서버를 켜지 못했습니다";
            }
            catch (HttpRequestException ex)
            {
                AppLog.Exception("문장 분석 요청 실패", ex);
                return "언어 모델이 오류로 답했습니다 — " + ex.Message;
            }
            catch (OperationCanceledException) when (!ct.IsCancellationRequested)
            {
                return "언어 모델이 제한 시간 안에 답하지 않았습니다";   // HttpClient 제한 시간(600초)
            }
        }
    }

    /// <summary>1단계: 그림마다 원본을 줄여 JPEG로 → 태그 힌트와 함께 읽는다. 읽은 것은 바로 <paramref name="readings"/>에(멈춰도 남게),
    /// <see cref="StoreEvery"/>장마다 기록에도(앱이 꺼져도 남게). <paramref name="again"/>: [그림 다시 읽기] — 전에 읽은 그림은 더 뜨겁게 묻는다.</summary>
    internal async Task ReadPagesAsync(ILlmChat chat, IReadOnlyList<AnalyzedImage> images, float threshold,
        Dictionary<string, ImageReading> readings, List<string> failures, WorkJobViewModel job, CancellationToken ct, bool again = false)
    {
        var reader = new SentenceReading(chat);
        var recipeId = Document.Recipe.Id;
        var ctx = Context;   // 생김새 판단에 쓴다 — 장마다 풀 목록을 다시 훑지 않게 한 번만
        bool IsLook(string tag) => TagJudge.IsCharacterLook(tag, ctx.Lookup, ctx.AppearanceKeys);
        job.Phase("그림 읽기", images.Count);
        for (int i = 0; i < images.Count; i++)
        {
            var image = images[i];
            job.Report(i);
            if (i > 0 && i % StoreEvery == 0) KeepReadings(recipeId, readings, again);
            AnalysisText = $"그림 읽는 중 {i + 1}/{images.Count} — {image.DisplayName}";
            byte[] jpeg;
            try { jpeg = await Task.Run(() => ImageLoader.EncodeJpeg(image.SourcePath!), ct); }
            catch (ImageLoadException ex) { failures.Add($"{ex.FileName} — {ex.Reason}"); continue; }
            var reading = await reader.ReadPageAsync(jpeg, TagHints.From(image, threshold, IsLook), ct, again: again && image.Reading is not null);
            if (reading is null) failures.Add($"{image.DisplayName} — 모델의 답을 읽지 못했습니다");
            else readings[image.Id] = reading;
        }
        KeepReadings(recipeId, readings, again);
    }

    /// <summary>지금까지 읽은 것을 이미지 기록에 넣고 뒤에서 임시 저장한다. 되돌리기 단계는 만들지 않는다(끝날 때 한 번).</summary>
    private void KeepReadings(string recipeId, IReadOnlyDictionary<string, ImageReading> readings, bool undoable)
    {
        if (_closed || Document.Recipe.Id != recipeId || StoreReadings(readings, undoable) == 0) return;
        _hasLooseReadings = true;
        SaveDraft();
    }

    /// <summary>줄거리에 쓸 쪽: 이번에 읽은 것 + 전에 읽어 둔 것(쪽 순서).</summary>
    private static List<PageNote> Pages(ReadablePlan plan, IReadOnlyDictionary<string, ImageReading> readings) =>
        plan.ToRead.Concat(plan.AlreadyRead)
            .Select(i => (Image: i, Reading: readings.TryGetValue(i.Id, out var r) ? r : i.Reading))
            .Where(x => x.Reading is not null)
            .OrderBy(x => x.Image.DisplayName, Comparer<string>.Create(PageOrder.Compare))
            .Select(x => new PageNote(x.Image.Id, x.Image.DisplayName, x.Reading!))
            .ToList();

    /// <summary>2단계: 사실 → 전제 후보 → 카드에 연결된 쪽마다 장면 문장. 장면 문장의 맥락에는 첫 후보를 준다(고르기 전이라).</summary>
    private async Task<TextResult> ComposeAsync(ILlmChat chat, IReadOnlyList<PageNote> pages, WorkJobViewModel job, CancellationToken ct)
    {
        var reader = Reader(chat);
        AnalysisText = "줄거리 정리 중";
        job.Phase("줄거리 정리");
        var facts = await reader.FactsAsync(pages, ct);
        var premises = facts is null ? Array.Empty<PremiseCandidate>() : await reader.PremisesAsync(facts, ct);
        var context = premises.FirstOrDefault()?.En ?? "";
        var linked = LinkedPages(pages);
        var results = await reader.LinesAsync(context, linked, LineProgress(linked.Count, job), ct);
        var lines = new Dictionary<string, SceneLine>(StringComparer.Ordinal);
        for (int i = 0; i < linked.Count; i++)
            if (results[i] is { } line) lines[linked[i].ImageId] = line;
        return new TextResult(facts, premises, lines);
    }

    /// <summary>2단계(서로 다른 그림): 줄거리와 전제를 묻지 않고 카드에 연결된 그림마다 한 문장. 답을 못 읽은 그림은 빈 문장으로 남겨 확인 창에서 알린다.</summary>
    private async Task<TextResult> ComposePicturesAsync(ILlmChat chat, IReadOnlyList<PageNote> pages, WorkJobViewModel job, CancellationToken ct)
    {
        var linked = LinkedPages(pages);
        var results = await Reader(chat).PictureLinesAsync(linked, LineProgress(linked.Count, job), ct);
        var lines = linked.Select((p, i) => (p.ImageId, Line: results[i] ?? new SceneLine(true, "", "")))
            .ToDictionary(x => x.ImageId, x => x.Line, StringComparer.Ordinal);
        return new TextResult(null, Array.Empty<PremiseCandidate>(), lines);
    }

    /// <summary>장면 문장을 묻는 쪽. 켜진 표정 축이 있으면 표정은 묻지 않는다 — 문장의 표정과 축의 표정이 한 줄에서 부딪힌다.</summary>
    private SentenceReading Reader(ILlmChat chat) =>
        new(chat) { ExpressionElsewhere = WorkbenchWarnings.HasExpressionAxis(Document.Recipe, Context) };

    /// <summary>장면 카드에 연결된 그림만(넣을 자리가 있는 것).</summary>
    private List<PageNote> LinkedPages(IReadOnlyList<PageNote> pages)
    {
        var ids = Document.Meta.SceneLinks.Where(l => SceneLinks.Resolve(Document.Recipe, l) is not null).Select(l => l.ImageId).ToHashSet(StringComparer.Ordinal);
        return pages.Where(p => ids.Contains(p.ImageId)).ToList();
    }

    /// <summary>쪽끼리는 기대지 않아 한꺼번에 묻는다(서버의 처리 칸 수만큼). 끝난 수만 보인다 — 끝나는 순서가 섞인다.</summary>
    private IProgress<int> LineProgress(int total, WorkJobViewModel job)
    {
        AnalysisText = $"장면 문장 0/{total}";
        job.Phase("장면 문장 쓰기", total);
        var shownGate = new object();
        int shown = 0;
        return new Progress<int>(n =>
        {
            lock (shownGate)   // 이 일이 UI 스레드 밖에서 돌면 알림이 스레드 풀에서 섞여 올 수 있다 — 숫자가 뒤로 가지 않게
            {
                if (n <= shown) return;
                shown = n;
            }
            AnalysisText = $"장면 문장 {n}/{total}";
            job.Report(n);
        });
    }

    /// <summary>읽은 결과를 지금 문서의 이미지 기록에 넣는다(분석 중 되돌리기로 기록이 바뀌었을 수 있어 Id로 찾는다). 넣은 수.
    /// <paramref name="undoable"/>: 그 이미지를 사본으로 바꿔 되돌리면 앞의 읽은 내용이 돌아오게 한다(다시 읽기 · 고치기).
    /// 아니면 제자리에서 — 문장 분석의 첫 읽기는 되돌려도 남긴다(한 시간 넘게 걸린 것을 잃지 않게).</summary>
    private int StoreReadings(IReadOnlyDictionary<string, ImageReading> readings, bool undoable = false)
    {
        var images = Document.Meta.Images;
        var at = images.Select((image, index) => (image.Id, index)).ToDictionary(x => x.Id, x => x.index, StringComparer.Ordinal);
        int stored = 0;
        foreach (var (id, reading) in readings)
            if (at.TryGetValue(id, out int index))
            {
                if (undoable) images[index] = images[index].WithReading(reading);
                else images[index].Reading = reading;
                stored++;
            }
        return stored;
    }

    /// <summary>확인 창 → 레시피에 넣기(되돌리기 한 번). 취소해도 읽은 결과는 기록에 남긴다.
    /// 창이 열려 있는 동안 고치기 도구가 쓸 모델은 처음 요청 때 켜고, 닫으면 내린다.</summary>
    private async Task InsertAsync(TextResult text, IReadOnlyList<PageNote> pages, int stored, IReadOnlyList<string> failures, string missingNote)
    {
        var storyIds = text.Lines.Where(l => !l.Value.NudeOrSex).Select(l => l.Key).ToHashSet(StringComparer.Ordinal);
        var storyCards = Document.Meta.SceneLinks
            .Where(l => storyIds.Contains(l.ImageId))
            .Select(l => SceneLinks.Resolve(Document.Recipe, l))
            .OfType<Core.Models.AlternativeGroup>()
            .Where(g => g.Weight > 0)
            .Distinct()
            .Select(g => g.Label.Length > 0 ? g.Label : "(이름 없음)")
            .ToList();

        SentenceReviewChoice? choice;
        await using (var session = ReviewSession())
        {
            var host = ReviewHost(session, pages, story: true);
            PremiseRow Premise(PremiseCandidate c) => new(new FixRowViewModel(new FixVersion(c.En, c.Ko, FixSource.First), host, _main.FixInstructions, ReviewFixHost.PremiseKey)
                { RefineText = "고치기" });
            var premises = text.Premises.Select(Premise).ToList();
            host.Premise = () => premises.FirstOrDefault(p => p.Use && p.Fix.En.Trim().Length > 0)?.Fix.En.Trim() ?? "";
            var facts = text.Facts;
            var setup = new ReviewSetup(ReviewRows(text.Lines, host), ImageFileOf, Doubts)
            {
                Premises = premises,
                StoryKo = facts?.StoryKo ?? "",
                StoryCardNames = storyCards,
                LinesPremise = text.Premises.FirstOrDefault()?.En ?? "",
                MorePremises = facts is null ? null : ct => session.TextAsync((chat, token) => Reader(chat).PremisesAsync(facts, token), ct),
                NewPremise = Premise,
                Session = session,
                LineWeight = _main.SceneSentenceWeight,
            };
            choice = text.Lines.Count == 0 && text.Premises.Count == 0 && facts is null ? null : SentenceReviewWindow.Ask(OwnerWindow, setup);
        }
        if (_closed) return;
        if (choice is null)
        {
            if (stored > 0) Commit("그림 읽기");
            StatusText = "문장을 넣지 않았습니다(읽은 결과는 남겨 두어 다음에는 빠릅니다)." + missingNote;
            ReportFailures(failures);
            return;
        }

        _main.SceneSentenceWeight = choice.LineWeight;
        var plan = new SentencePlan(choice.Premises, choice.Lines, choice.TurnOff) { LineWeight = choice.LineWeight };
        var result = SentenceAssembler.Apply(Document.Recipe, Document.Meta, plan);
        MarkEdited(choice);
        Commit("문장 분석");
        var summary = $"전제 {result.PremisesPlaced}개" + (result.PremisesPlaced > 1 ? "(줄마다 하나)" : "") + $" · 장면 문장 {result.LinesPlaced}장을 넣었습니다";
        if (result.LinesKeptByUser > 0) summary += $"(고친 문장 {result.LinesKeptByUser}장은 그대로)";
        if (result.CardsDisabled > 0)
            summary += $" · 카드 {result.CardsDisabled}장을 껐습니다" + (!choice.DisableStoryCards ? "(뺀 그림)" : choice.TurnOff.Overlaps(choice.LeftOut) ? "(이야기 쪽 · 뺀 그림)" : "(이야기 쪽)");
        StatusText = summary + "." + LooksNote(choice.Premises, choice.Lines) + missingNote;
        ReportFailures(failures);
    }

    /// <summary>확인 창에서 사람이 고친 줄은 다시 분석해도 덮지 않게 표시한다.</summary>
    private void MarkEdited(SentenceReviewChoice choice)
    {
        foreach (var id in choice.Edited)
            if (choice.Lines.TryGetValue(id, out var line))
            {
                var text = SentenceAssembler.Weighted(line.En, choice.LineWeight);
                SentenceAssembler.MarkByUser(Document.Meta, text, text);
            }
    }

    private FixSession ReviewSession() =>
        new(_llm, () => Application.Current?.Windows.OfType<SentenceReviewWindow>().FirstOrDefault() ?? OwnerWindow, "문장 확인");

    private ReviewFixHost ReviewHost(FixSession session, IReadOnlyList<PageNote> pages, bool story) =>
        new(this, session, pages.ToDictionary(p => p.ImageId, StringComparer.Ordinal), story,
            WorkbenchWarnings.HasExpressionAxis(Document.Recipe, Context));

    /// <summary>확인 창의 줄: 작업대 쪽 순서대로, 이야기 쪽은 흐리게.</summary>
    private List<ReviewRow> ReviewRows(IReadOnlyDictionary<string, SceneLine> lines, ReviewFixHost host) =>
        Document.Meta.Images.Where(i => lines.ContainsKey(i.Id))
            .OrderBy(i => i.DisplayName, Comparer<string>.Create(PageOrder.Compare))
            .Select(i =>
            {
                var line = lines[i.Id];
                FixRowViewModel? fix = null;
                fix = new FixRowViewModel(new FixVersion(line.En, line.Ko, FixSource.First), host, _main.FixInstructions, i.Id)
                {
                    ExtraText = "읽은 내용",
                    ExtraCommand = ReadingCommand(i.Id, host, () => fix!),
                };
                return new ReviewRow(i.Id, i.DisplayName, fix, ThumbnailOf, story: !line.NudeOrSex);
            })
            .ToList();

    /// <summary>확인해 볼 것(이야기 쪽을 뺀 줄로).</summary>
    private IReadOnlyDictionary<string, IReadOnlyList<string>> Doubts(IReadOnlyList<ReviewRow> rows)
    {
        var images = Document.Meta.Images.ToDictionary(i => i.Id, StringComparer.Ordinal);
        return PictureLineCheck.Find(rows.Where(r => images.ContainsKey(r.ImageId)).Select(r => (images[r.ImageId], r.Fix.En)).ToList());
    }

    /// <summary>지우고도 여자의 생김새가 남은 전제 · 장면 문장을 알린다(캐릭터 쪽 생김새와 한 줄에서 부딪힌다). 카드 이름은 셋까지.</summary>
    private string LooksNote(IReadOnlyList<PremiseCandidate> premises, IReadOnlyDictionary<string, SceneLine> lines)
    {
        var ids = lines.Where(l => l.Value.NudeOrSex && LookWords.Has(l.Value.En)).Select(l => l.Key).ToHashSet(StringComparer.Ordinal);
        var cards = Document.Meta.SceneLinks
            .Where(l => ids.Contains(l.ImageId))
            .Select(l => SceneLinks.Resolve(Document.Recipe, l))
            .OfType<Core.Models.AlternativeGroup>()
            .Distinct()
            .Select(g => g.Label.Length > 0 ? g.Label : "(이름 없음)")
            .ToList();
        var parts = new List<string>();
        if (premises.Any(p => LookWords.Has(p.En))) parts.Add("전제");
        if (cards.Count > 0) parts.Add($"장면 카드 {cards.Count}장({string.Join(", ", cards.Take(3))}{(cards.Count > 3 ? " 외" : "")})");
        return parts.Count == 0 ? "" : $" 생김새(머리 · 눈 · 몸 특징)가 남은 곳: {string.Join(" · ", parts)} — 확인해 주세요.";
    }

    /// <summary>서로 다른 그림: 확인 창(기본 모두 넣기) → 그림마다 제 카드에(되돌리기 한 번). 전에 자동으로 넣은 전제는 걷어 낸다.</summary>
    private async Task InsertPicturesAsync(TextResult text, IReadOnlyList<PageNote> pages, int stored, IReadOnlyList<string> failures, string missingNote)
    {
        var offAsStory = SentenceAssembler.CardsOffAsStory(Document.Recipe, Document.Meta).Where(text.Lines.ContainsKey).ToHashSet(StringComparer.Ordinal);
        SentenceReviewChoice? choice = null;
        bool any = Document.Meta.Images.Any(i => text.Lines.ContainsKey(i.Id));
        if (any)
        {
            await using var session = ReviewSession();
            var host = ReviewHost(session, pages, story: false);
            var setup = new ReviewSetup(ReviewRows(text.Lines, host), ImageFileOf, Doubts)
            {
                StoryCardsOff = offAsStory.Count,
                OldPremises = Document.Meta.AutoSentences.Count(a => a.ImageId is null && !a.ByUser),
                Session = session,
                LineWeight = _main.SceneSentenceWeight,
            };
            choice = SentenceReviewWindow.Ask(OwnerWindow, setup);
        }
        if (_closed) return;
        if (choice is null)
        {
            if (stored > 0) Commit("그림 읽기");
            StatusText = (!any ? "장면 카드에 연결된 그림이 없어 문장을 만들지 않았습니다" : "문장을 넣지 않았습니다") +
                         "(읽은 결과는 남겨 두어 다음에는 빠릅니다)." + missingNote;
            ReportFailures(failures);
            return;
        }

        _main.SceneSentenceWeight = choice.LineWeight;
        var plan = new SentencePlan(Array.Empty<PremiseCandidate>(), choice.Lines, choice.TurnOff)
        {
            ClearPremises = true,
            LineWeight = choice.LineWeight,
            EnableImageIds = choice.TurnOnStoryCards ? offAsStory.Except(choice.LeftOut).ToHashSet(StringComparer.Ordinal) : new HashSet<string>(),
        };
        var result = SentenceAssembler.Apply(Document.Recipe, Document.Meta, plan);
        MarkEdited(choice);
        Commit("문장 분석");
        var summary = $"그림마다 한 문장씩 {result.LinesPlaced}장에 넣었습니다";
        if (result.LinesKeptByUser > 0) summary += $"(고친 문장 {result.LinesKeptByUser}장은 그대로)";
        if (result.CardsEnabled > 0) summary += $" · 카드 {result.CardsEnabled}장을 다시 켰습니다";
        if (result.CardsDisabled > 0) summary += $" · 뺀 그림의 카드 {result.CardsDisabled}장을 껐습니다";
        if (result.PremisesRemoved > 0) summary += $" · 전에 넣은 전제 {result.PremisesRemoved}개를 뺐습니다";
        if (result.PremisesLeft > 0) summary += $" · 직접 고치거나 넣은 전제 {result.PremisesLeft}개는 남아 모든 그림에 붙습니다(필요 없으면 지우세요)";
        StatusText = summary + "." + missingNote;
        ReportFailures(failures);
    }

    private static string MissingNote(IReadOnlyList<AnalyzedImage> missing)
    {
        if (missing.Count == 0) return "";
        var names = string.Join(", ", missing.Take(MaxListedMissing).Select(i => i.DisplayName))
                    + (missing.Count > MaxListedMissing ? $" 외 {missing.Count - MaxListedMissing}장" : "");
        return $" 원본이 없어 읽지 못한 이미지 {missing.Count}장: {names}.";
    }
}
