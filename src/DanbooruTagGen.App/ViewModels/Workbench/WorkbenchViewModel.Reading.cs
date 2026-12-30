using System.IO;
using System.Net.Http;
using System.Windows;
using CommunityToolkit.Mvvm.Input;
using DanbooruTagGen.App.Services;
using DanbooruTagGen.App.ViewModels.Fixing;
using DanbooruTagGen.App.Views.Workbench;
using DanbooruTagGen.Core.Fixing;
using DanbooruTagGen.Core.Persistence;
using DanbooruTagGen.Core.Workbench;
using DanbooruTagGen.Core.Workbench.Reading;
using DanbooruTagGen.Core.Workbench.Writing;
using DanbooruTagGen.Llm;

namespace DanbooruTagGen.App.ViewModels.Workbench;

/// <summary>[문장 분석]: 작업대 이미지를 로컬 언어 모델이 읽어 문장을 만든다. 시작할 때 고른 종류(<see cref="ImagesKind"/>)에 따라
/// 이어지는 작품이면 전제 문장과 장면 문장, 서로 다른 그림이면 전제 없이 그림마다 한 문장.
/// 1단계(그림 읽기)는 그림 투영을 실은 서버, 2단계(줄거리·전제·장면 문장)는 글만 다루는 서버로 따로 켠다 — VRAM을 덜 쓰려고.
/// JoyCaption을 켜면 1단계가 둘로 나뉜다: 고른 모델이 대사만 읽고(이어지는 작품), JoyCaption이 그림을 묘사한다 — 모델은 한 번에 하나씩, 그림 전체를 돈 뒤 다음 모델.
/// 읽은 결과는 누가 읽었는지와 함께 이미지 기록에 남아 다음에는 모자란 단계만 돈다. 넣기는 확인 창에서 고른 뒤 되돌리기 한 번으로 묶는다.</summary>
public sealed partial class WorkbenchViewModel
{
    private const int MaxListedMissing = 5;

    /// <summary>그림을 이만큼 읽을 때마다 읽은 것을 기록에 넣고 임시 저장한다 — 300장이면 한 시간 넘게 걸려, 도중에 꺼지면 다 잃었다.</summary>
    internal const int StoreEvery = 20;

    internal sealed record TextResult(StoryFacts? Facts, IReadOnlyList<PremiseCandidate> Premises, Dictionary<string, SceneLine> Lines)
    {
        /// <summary>장면 문장을 쓸 때 맥락으로 준 전제.</summary>
        public string LinesPremise { get; init; } = Premises.FirstOrDefault()?.En ?? "";

        /// <summary>전에 창에서 사람이 고치거나 다시 받은 줄(지난 결과로 다시 열 때).</summary>
        public IReadOnlySet<string> Edited { get; init; } = new HashSet<string>(StringComparer.Ordinal);

        /// <summary>JoyCaption만으로 받았다 — 확인 창의 [다시 받기]도 JoyCaption이 그림을 다시 본다.</summary>
        public bool Direct { get; init; }

        /// <summary>앱이 고친 줄(자동 다듬기)의 처음 문장 — 확인 창에서 ↶로 돌아간다. 고치지 않은 줄은 없다.</summary>
        public IReadOnlyDictionary<string, SceneLine> Before { get; init; } = new Dictionary<string, SceneLine>(StringComparer.Ordinal);

        /// <summary>문장 쓸 때 그림도 보고 받았다 — 확인 창의 [다시 받기](글 모델)도 그 그림을 함께 본다.</summary>
        public bool Seen { get; init; }

        /// <summary>그림과 맞대보기가 짚은 곳(그림 Id → 그 줄에서 그림에 없다고 한 말, 설계 2026-12-26 E). 확인 창에는 지금 글에 남은 것만 보인다.</summary>
        public IReadOnlyDictionary<string, IReadOnlyList<string>> Unseen { get; init; } = new Dictionary<string, IReadOnlyList<string>>(StringComparer.Ordinal);

        /// <summary>앱이 그림에 없는 것을 고친 줄(앱이 고친 줄 알림에 그 종류를 보인다). 지난 결과로 다시 열면 비어 있다(처음 문장도 남기지 않는다).</summary>
        public IReadOnlySet<string> UnseenFixed { get; init; } = new HashSet<string>(StringComparer.Ordinal);

        /// <summary>그림과 맞대보기가 짚은 글에 빠진 것(그림 Id → 그 그림에 있는데 줄이 말하지 않은 것, 설계 2026-12-30 AL). 확인 창에는 지금 글에 아직 빠진 것만 보인다.</summary>
        public IReadOnlyDictionary<string, IReadOnlyList<string>> LeftOut { get; init; } = new Dictionary<string, IReadOnlyList<string>>(StringComparer.Ordinal);

        /// <summary>앱이 글에 빠진 것을 더한 줄(앱이 고친 줄 알림에 보인다). 지난 결과로 다시 열면 비어 있다.</summary>
        public IReadOnlySet<string> LeftOutAdded { get; init; } = new HashSet<string>(StringComparer.Ordinal);
    }

    /// <summary>2단계에서 받는 것 — 도중에 멈추거나 오류여도 받은 것까지 남기려고 받는 대로 담는다(사용자 요청 2026-12-22).</summary>
    internal sealed class Composing(IReadOnlyList<PageNote> pages, IReadOnlyList<PageNote> linked)
    {
        public IReadOnlyList<PageNote> Pages { get; } = pages;
        public IReadOnlyList<PageNote> Linked { get; } = linked;
        public LineAnswers Answers { get; } = new(linked.Count);
        public StoryFacts? Facts { get; set; }
        public IReadOnlyList<PremiseCandidate> Premises { get; set; } = [];

        /// <summary>줄거리 정리가 오류로 끝났다(그 까닭) — 전제 없이 장면 문장만 받았다.</summary>
        public string? FactsError { get; set; }

        /// <summary>장면 문장을 하나라도 물었다.</summary>
        public bool AnyAsked => Answers.Asked.Any(a => a);

        /// <summary>글 단계에서 뜻을 채울 장면 설명(<see cref="SentenceReading.UnmeantScenes"/> — JoyCaption이 쓴 것, 설계 2026-12-24). 보기용이라 문장에는 쓰지 않는다.</summary>
        public IReadOnlyList<ImageReading> Scenes { get; init; } = [];

        /// <summary>자동 다듬기로 고친 줄(<see cref="Linked"/> 순서, 고친 영어와 그 뜻 — 고치지 않은 줄은 null). 다듬기 전이거나 멈췄으면 비어 있다.</summary>
        public SceneLine?[] Mended { get; set; } = [];

        /// <summary>그림과 맞대본 것(<see cref="Linked"/> 순서 — 맞대보지 않았거나 모르는 줄은 null). 맞대보기 전이거나 멈췄으면 비어 있다.</summary>
        public LineCheck?[] Checks { get; set; } = [];

        /// <summary>지금 줄: 앱이 고친 줄이면 고친 것, 아니면 받은 것(<see cref="Linked"/> 순서) — 맞대보기는 이것을 본다.</summary>
        public SceneLine?[] Current() =>
            Enumerable.Range(0, Linked.Count).Select(i => i < Mended.Length && Mended[i] is { } mended ? mended : Answers.Lines[i]).ToArray();

        /// <summary>받은 것 — 못 받은 그림은 빈 문장(확인 창에서 "문장을 만들지 못함"으로 보이고 [다시 받기]로 받는다). 앱이 고친 줄은 고친 문장(그림에 없는 것을
        /// 고쳤으면 그것), 처음 문장은 <see cref="TextResult.Before"/>에. 맞대보기가 짚은 곳은 <see cref="TextResult.Unseen"/>에.</summary>
        public TextResult Result()
        {
            var lines = new Dictionary<string, SceneLine>(StringComparer.Ordinal);
            var before = new Dictionary<string, SceneLine>(StringComparer.Ordinal);
            var unseen = new Dictionary<string, IReadOnlyList<string>>(StringComparer.Ordinal);
            var unseenFixed = new HashSet<string>(StringComparer.Ordinal);
            var leftOut = new Dictionary<string, IReadOnlyList<string>>(StringComparer.Ordinal);
            var leftOutAdded = new HashSet<string>(StringComparer.Ordinal);
            for (int i = 0; i < Linked.Count; i++)
            {
                var id = Linked[i].ImageId;
                var line = Answers.Lines[i] ?? new SceneLine(true, "", "");
                var check = i < Checks.Length ? Checks[i] : null;
                if (check is { Unseen.Count: > 0 }) unseen[id] = check.Unseen;
                if (check is { LeftOut.Count: > 0 }) leftOut[id] = check.LeftOut;
                if (check?.Final is { } seen)
                {
                    lines[id] = Mend(id, line, seen, before);
                    if (check.Fixed is not null) unseenFixed.Add(id);
                    if (check.Added is not null) leftOutAdded.Add(id);
                }
                else lines[id] = i < Mended.Length && Mended[i] is { } mended ? Mend(id, line, mended, before) : line;
            }
            return new(Facts, Premises, lines) { Before = before, Unseen = unseen, UnseenFixed = unseenFixed, LeftOut = leftOut, LeftOutAdded = leftOutAdded };
        }

        /// <summary>분석하지 못한 것 알림에 더할 줄.</summary>
        public IEnumerable<string> Problems()
        {
            if (FactsError is { } facts) yield return $"줄거리 정리 — 언어 모델이 답하지 않아 전제 없이 장면 문장만 받았습니다({facts})";
            if (Answers is { Errors: > 0, LastError: { } error })
                yield return $"장면 문장 {Answers.Errors}장 — 언어 모델이 오류로 답했습니다({Why(error)}). 확인 창에서 [다시 받기]로 받을 수 있습니다";
            if (Answers.GaveUp) yield return $"연달아 오류가 나서 장면 문장 {Answers.Unasked}장은 묻지 않았습니다";
        }
    }

    /// <summary>앱이 고친 줄: 고친 영어와 그 뜻(<see cref="SentenceReading.FixLinesAsync"/>가 새로 받은 것 — 못 받았으면 빈 뜻, [뜻 받기]),
    /// 처음 줄은 <paramref name="before"/>에.</summary>
    private static SceneLine Mend(string imageId, SceneLine line, SceneLine mended, Dictionary<string, SceneLine> before)
    {
        before[imageId] = line;
        return mended;
    }

    /// <summary>요청이 실패한 까닭(짧게).</summary>
    private static string Why(Exception ex) => ex is OperationCanceledException
        ? "제한 시간 안에 답하지 않음"
        : ex.Message.Length <= 120 ? ex.Message : ex.Message[..120] + "…";

    /// <summary>답을 읽지 못한 일을 남긴다(끝난 이유와 길이만 — <see cref="SentenceReading.Log"/>).</summary>
    private static void LogUnreadable(string line) => AppLog.Program("문장 분석 답을 읽지 못함", line);

    [RelayCommand]
    private Task ReadSentences() => StartAnalysisWork(ReadSentencesCoreAsync);

    private async Task ReadSentencesCoreAsync()
    {
        if (!HasImages) { StatusText = "먼저 참고 이미지를 넣으세요."; return; }

        var mode = CurrentMode();
        var plan = ReadablePages.Plan(Document.Meta, File.Exists, rereadAll: false, mode, Document.Meta.ImagesKind ?? ImagesKind.Story);
        var last = LastAnalysisOf();
        if (plan.ToRead.Count == 0 && plan.AlreadyRead.Count == 0 && last is null)
        {
            StatusText = "읽을 수 있는 이미지가 없습니다 — 원본 파일이 없거나 이 기능 전에 분석한 이미지입니다. 이미지를 다시 넣어 주세요.";
            return;
        }
        var lastRun = last is { } l ? new LastRun(l.Kind, l.Text.Lines.Count, Document.Meta.LastAnalysis!.At) { Direct = l.Text.Direct } : null;
        Func<Window, bool>? clear = Document.Meta.Images.Any(i => i.Reading is not null) || Document.Meta.LastAnalysis is not null ? AskClearReadings : null;
        if (ReadKindDialog.Ask(OwnerWindow, Document.Meta.ImagesKind, CountReadable, DialogMode(), lastRun, clear, _llm.LinesSeePicture, _llm.FaithfulReading, _llm.AutoMend,
                _llm.CaptionTags, _llm.CheckWithPicture, _llm.SceneLength, PartsChoiceNow()) is not { } start) return;
        if (start.Reopen && last is { } reopen)
        {
            await ReopenAsync(reopen);
            return;
        }
        ApplyParts(start.Parts);
        _llm.Direct = start.Mode.Direct;
        _llm.LinesSeePicture = start.SeePicture;
        _llm.FaithfulReading = start.Faithful;
        _llm.AutoMend = start.Mend;
        _llm.CaptionTags = start.CaptionTags;
        _llm.CheckWithPicture = start.Check;
        _llm.SceneLength = start.Length;
        if (start.Mode.Direct)
        {
            await DirectCoreAsync();
            return;
        }
        _llm.UseWriter(start.Mode.Model);
        _llm.Caption = start.Mode.Caption;
        _llm.CaptionModel = LlmModels.DescriberOf(start.Mode.CaptionModel);
        if (!LlmSetupDialog.EnsureReadyForReading(OwnerWindow, _llm, start.Mode.Caption)) { StatusText = "언어 모델이 준비되지 않아 문장 분석을 하지 않았습니다."; return; }
        plan = ReadablePages.Plan(Document.Meta, File.Exists, rereadAll: start.Reread, start.Mode, start.Kind, start.RereadDifferent, start.Length);
        bool separate = start.Kind == ImagesKind.Separate;
        var missingNote = MissingNote(plan.Missing);

        var recipeId = Document.Recipe.Id;
        var threshold = Document.Meta.Settings.Threshold;
        var readings = new Dictionary<string, ImageReading>(StringComparer.Ordinal);
        var failures = new List<string>();
        Composing? composing = null;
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
                stopped = await ReadImagesAsync(plan.ToRead, start.Mode, start.Kind, again: start.Reread, readings, failures, job, status, cts.Token, start.Length);
            if (stopped is null)
            {
                var pages = Pages(plan, readings);
                textPages = pages;
                if (pages.Count == 0) stopped = "읽은 그림이 없습니다";
                else
                {
                    var linked = LinkedPages(pages);
                    var into = composing = new Composing(pages, linked) { Scenes = SentenceReading.UnmeantScenes(linked) };
                    stopped = await ComposeRunAsync(into, separate, start.SeePicture, failures, job, status, cts.Token, start.Check);
                }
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
        TextResult? text = null;
        if (composing is { } got)
        {
            failures.AddRange(got.Problems());
            if (got.Answers.LastError is { } error) AppLog.Exception("장면 문장 요청 실패", error);
            if (stopped is null || got.AnyAsked)   // 끝났거나 받은 것이 있으면 남긴다 — 멈춰도 다시 돌리지 않고 창을 열 수 있게
            {
                text = got.Result() with { Seen = start.SeePicture };
                KeepAnalysis(Saved(start.Kind, text));
            }
        }
        if (stopped is not null || text is null)
        {
            if (stored > 0) Commit("그림 읽기");
            var kept = text is null ? "" : $"받은 장면 문장 {text.Lines.Values.Count(x => x.En.Length > 0)}장은 남겨 두었습니다([문장 분석] → [지난 결과로 창 열기]). ";
            StatusText = $"문장 분석을 끝내지 못했습니다({stopped ?? "결과 없음"}). " +
                         (stored > 0 ? $"그림 {stored}장을 읽어 두었습니다(다음에 이어서 읽습니다). " : "") + kept + "아무것도 넣지 않았습니다." + missingNote;
            ReportFailures(failures);
            return;
        }
        if (separate) await InsertPicturesAsync(text, textPages, stored, failures, missingNote);
        else await InsertAsync(text, textPages, stored, failures, missingNote);
    }

    /// <summary>지금 고른 읽기 방식(앱 설정): 글을 쓰는 모델과 그림 묘사 켜기 · 그 모델. 그림 다시 읽기 · 읽은 내용 창이 쓴다(JoyCaption만이어도 읽기는 이것으로).</summary>
    internal ReadMode CurrentMode() => new(_llm.Writer.Id, _llm.Caption) { CaptionModel = _llm.CaptionModel.Id };

    /// <summary>첫 창에 골라 둘 방식: JoyCaption만을 골라 두었으면 그것(그림 묘사 모델 고르기에는 고른 묘사 모델을 골라 둔다).</summary>
    internal ReadMode DialogMode() => _llm.Direct ? ReadMode.JoyCaptionOnly with { CaptionModel = _llm.CaptionModel.Id } : CurrentMode();

    /// <summary>첫 창의 수: 그 종류 · 방식으로 새로 읽을 그림, 이미 읽은 그림, 그 가운데 다르게(다른 모델 · 예전 방식 · 다른 묘사 길이로) 읽어 다시 읽을 수 있는 그림.
    /// JoyCaption만이면 문장을 쓸 그림(카드에 이어진 것)과 나머지.</summary>
    private ReadCounts CountReadable(ImagesKind kind, ReadMode mode, SceneLength size)
    {
        if (mode.Direct)
        {
            int direct = DirectPages().Count;
            return new ReadCounts(direct, Document.Meta.Images.Count - direct, 0);
        }
        var plan = ReadablePages.Plan(Document.Meta, File.Exists, rereadAll: false, mode, kind, size: size);
        return new ReadCounts(plan.ToRead.Count, plan.AlreadyRead.Count, plan.Different.Count(i => i.SourcePath is { } p && File.Exists(p)));
    }

    /// <summary>화면 점검이 모델 대신 끼우는 것: 단계와 할 일을 받아 멈춘 이유(끝까지 했으면 null)를 돌려준다.</summary>
    internal Func<LlmPhase, Func<ILlmChat, Task>, Task<string?>>? RunOverride { get; set; }

    /// <summary>그림 읽기(1단계): 그림마다 <paramref name="mode"/>에 모자란 단계(<see cref="ReadablePages.Needs"/>)만 — 고른 모델로 읽을 것을 먼저 다 읽고,
    /// 그다음 고른 그림 묘사 모델(<see cref="ReadMode.CaptionModel"/>)로 묘사할 것을 묘사한다(모델은 한 번에 하나). 묘사를 켜면 고른 모델은 대사만 읽는다(장면은 묘사가 쓴다).
    /// 앞 단계가 멈추면 뒤 단계는 하지 않는다. <paramref name="again"/>: 모자란 것과 상관없이 모든 단계를 다시(전에 읽은 그림은 더 뜨겁게).
    /// 멈춘 이유를, 끝까지 했으면 null을 돌려준다. 취소는 예외로 올린다. <paramref name="size"/>: 묘사 길이도 견준다(다른 길이로 묘사한 그림은 묘사만 다시).</summary>
    internal async Task<string?> ReadImagesAsync(IReadOnlyList<AnalyzedImage> images, ReadMode mode, ImagesKind kind, bool again,
        Dictionary<string, ImageReading> readings, List<string> failures, WorkJobViewModel job, IProgress<string> status, CancellationToken ct, SceneLength? size = null)
    {
        var needs = images.Select(i => (Image: i, Needs: ReadablePages.Needs(again ? null : i.Reading, mode, kind, size))).ToList();
        var read = needs.Where(n => n.Needs.Qwen).Select(n => n.Image).ToList();
        var describe = needs.Where(n => n.Needs.Caption).Select(n => n.Image).ToList();
        var threshold = Document.Meta.Settings.Threshold;
        Task<string?> Run(LlmPhase phase, Func<ILlmChat, Task> work, LlmModelSpec? spec = null) => RunPhaseAsync(phase, work, status, ct, spec);

        string? stopped = null;
        if (read.Count > 0)
            stopped = await Run(LlmPhase.Pages, chat => ReadPagesAsync(chat, read, threshold, readings, failures, job, ct, mode, textOnly: mode.Caption, again));
        if (stopped is null && describe.Count > 0)
            stopped = await Run(LlmPhase.Caption, chat => DescribePagesAsync(chat, describe, readings, failures, job, ct, again, mode.CaptionModel),
                LlmModels.DescriberOf(mode.CaptionModel));
        return stopped;
    }

    /// <summary>단계 하나를 돌린다 — 화면 점검이 끼운 것(<see cref="RunOverride"/>)이 있으면 그것으로. <paramref name="spec"/>: 켤 모델(없으면 그 단계의 모델).</summary>
    private Task<string?> RunPhaseAsync(LlmPhase phase, Func<ILlmChat, Task> work, IProgress<string> status, CancellationToken ct, LlmModelSpec? spec = null) =>
        RunOverride is { } run ? run(phase, work) : RunLlmAsync(phase, work, status, ct, spec);

    /// <summary>문장 쓸 때 그림도 보기: 줄 요청에 실을 그림의 긴 변(픽셀). 그림을 싣는 서버는 문맥이 작아(<see cref="LlmModel.PageContextSize"/>)
    /// 그림 읽기(1600)보다 줄인다 — 긴 묘사 · 질문 · 답이 함께 들어가게.</summary>
    private const int LinePictureSide = 1280;

    /// <summary>2단계를 돌린다. 기본은 글 단계 하나(<see cref="ComposeAsync"/> · <see cref="ComposePicturesAsync"/>) — 끝에 장면 설명의 뜻(<see cref="ScenesMeaningAsync"/>).
    /// <paramref name="seePicture"/>(설계 2026-12-24): 이어지는 작품은 줄거리 · 전제 · 장면 설명 뜻을 글 단계에서 받고 장면 문장 · 다듬기는 그림을 싣는 단계에서
    /// (모델을 한 번 더 켠다), 서로 다른 그림은 그림 단계 하나(<see cref="SeenLinesAsync"/>) — 뜻을 채울 장면 설명이 있을 때만 그 앞에 글 단계를 하나 더
    /// (그림 단계는 처리 칸이 하나라 여럿을 한꺼번에 못 옮긴다). 그 글 단계가 멈추면 뜻 없이 넘어간다(<paramref name="failures"/>에 한 줄).
    /// 앞 단계가 멈추면 뒤 단계는 하지 않는다. 멈춘 이유를, 끝까지 했으면 null을 돌려준다. 취소는 예외로 올린다.
    /// <paramref name="check"/>: 다 쓴 뒤 그림과 맞대보기(설계 2026-12-26 E) — 그림을 안 보면 글 단계 뒤 그림 단계를 하나 더(그 단계가 멈추면 맞대보지 않고
    /// <paramref name="failures"/>에 한 줄), 보면 그림 단계 끝에서(<see cref="CheckAsync"/>).</summary>
    internal async Task<string?> ComposeRunAsync(Composing into, bool separate, bool seePicture, List<string> failures, WorkJobViewModel job,
        IProgress<string> status, CancellationToken ct, bool check = false)
    {
        if (!seePicture)
        {
            if (await RunPhaseAsync(LlmPhase.Text, async chat =>
                {
                    if (separate) await ComposePicturesAsync(chat, into, job, ct);
                    else await ComposeAsync(chat, into, job, ct);
                    await ScenesMeaningAsync(Reader(chat), into, job, ct);
                }, status, ct) is { } stopped) return stopped;
            if (check && SentenceReading.ToCheck(into.Current()) > 0 && !into.Answers.GaveUp
                && await RunPhaseAsync(LlmPhase.Pages, chat => CheckAsync(Reader(chat), into, story: !separate, failures, job, ct), status, ct) is { } skipped)
                failures.Add($"그림과 맞대보기 — {skipped}. 맞대보지 않고 둡니다");
            return null;
        }
        if (!separate)
        {
            if (await RunPhaseAsync(LlmPhase.Text, async chat =>
                {
                    var reader = Reader(chat);
                    await StoryAsync(reader, into, job, ct);
                    await ScenesMeaningAsync(reader, into, job, ct);
                }, status, ct) is { } stopped) return stopped;
        }
        else if (into.Scenes.Count > 0 && await RunPhaseAsync(LlmPhase.Text, chat => ScenesMeaningAsync(Reader(chat), into, job, ct), status, ct) is { } missed)
            failures.Add($"장면 설명 뜻 — {missed}. 뜻 없이 둡니다(읽은 내용 창의 [뜻 받기]로 받습니다)");
        return await RunPhaseAsync(LlmPhase.Pages, chat => SeenLinesAsync(chat, into, separate, failures, job, ct, check), status, ct);
    }

    /// <summary>그림과 맞대보기(설계 2026-12-26 E): 지금 줄(<see cref="Composing.Current"/>)을 그림마다 맞대보고(<see cref="SentenceReading.CheckLinesAsync"/>),
    /// 고칠 것으로 골랐으면 고친 줄까지 <see cref="Composing.Checks"/>에. 고친 줄은 다시 맞대보지 않는다. 서버가 멎어 줄 쓰기를 그만두었으면 하지 않는다.
    /// 원본이 없거나 열리지 않는 그림은 <paramref name="failures"/>에 — 같은 그림을 앞 단계가 이미 적었으면 다시 적지 않는다.</summary>
    private async Task CheckAsync(SentenceReading reader, Composing into, bool story, List<string> failures, WorkJobViewModel job, CancellationToken ct)
    {
        var current = into.Current();
        int total = SentenceReading.ToCheck(current);
        if (total == 0 || into.Answers.GaveUp) return;
        var missed = new List<string>();
        into.Checks = await reader.CheckLinesAsync(into.Linked, current, story, JpegOf(missed, LinePictureSide, "(그림과 맞대보지 못했습니다)"),
            LineProgress(total, job, "그림과 맞대보기", "그림과 맞대보기"), ct);
        lock (failures)
            foreach (var miss in missed)
                if (!failures.Any(f => f.StartsWith(miss[..(miss.IndexOf(" — ", StringComparison.Ordinal) + 3)], StringComparison.Ordinal))) failures.Add(miss);
    }

    /// <summary>JoyCaption만의 맞대보기(설계 2026-12-26 E): 맞대보기를 켰고 글 모델이 있으면(<paramref name="writerReady"/>) 그림 단계에서 짚기만 한다 —
    /// JoyCaption과 견주려고 받은 문장이라 다른 모델이 고치지 않는다. 그 단계가 멈추면 맞대보지 않고 <paramref name="failures"/>에 한 줄.</summary>
    internal async Task DirectCheckAsync(Composing into, List<string> failures, WorkJobViewModel job, IProgress<string> status, bool writerReady, CancellationToken ct)
    {
        if (!_llm.CheckWithPicture || !writerReady || SentenceReading.ToCheck(into.Current()) == 0 || into.Answers.GaveUp) return;
        if (await RunPhaseAsync(LlmPhase.Pages, chat => CheckAsync(NewReader(chat, mend: _llm.AutoMend & ~(IssueKinds.Unseen | IssueKinds.LeftOut)), into, story: false, failures, job, ct), status, ct)
            is { } skipped)
            failures.Add($"그림과 맞대보기 — {skipped}. 맞대보지 않고 둡니다");
    }

    /// <summary>JoyCaption이 쓴 장면 설명(<see cref="Composing.Scenes"/>)의 뜻을 글 모델이 옮긴다(설계 2026-12-24) — 읽은 내용 창에 보인다.
    /// 못 받은 것은 빈 뜻으로 둔다. 서버가 멎어 줄 쓰기를 그만두었으면 하지 않는다.</summary>
    internal async Task ScenesMeaningAsync(SentenceReading reader, Composing into, WorkJobViewModel job, CancellationToken ct)
    {
        if (into.Scenes.Count == 0 || into.Answers.GaveUp) return;
        await reader.MeanScenesAsync(into.Scenes, LineProgress(into.Scenes.Count, job, "장면 설명 뜻", "장면 설명 뜻 받기"), ct);
    }

    /// <summary>읽은 내용 지우기에서 지울 것: 원본이 있는 그림의 읽은 내용 수, 원본이 없어 남길 수, 지난 결과가 있는지.</summary>
    internal (int Cleared, int Kept, bool Last) ClearCounts()
    {
        int cleared = 0, kept = 0;
        foreach (var image in Document.Meta.Images.Where(i => i.Reading is not null))
            if (image.SourcePath is { } path && File.Exists(path)) cleared++;
            else kept++;
        return (cleared, kept, Document.Meta.LastAnalysis is not null);
    }

    /// <summary>읽은 내용 지우기(설계 2026-12-22): 원본이 있는 그림의 읽은 내용을 사본으로 바꿔 지우고(되돌리기 한 번으로 돌아온다),
    /// 지난 결과를 문서와 파일에서 지운다(돌아오지 않는다 — 되돌리기와 상관없이 남는 것이라). 원본이 없는 그림은 다시 읽을 수 없어 남긴다. 지운 그림 수.</summary>
    internal int ClearReadings()
    {
        var images = Document.Meta.Images;
        int cleared = 0;
        for (int i = 0; i < images.Count; i++)
            if (images[i].Reading is not null && images[i].SourcePath is { } path && File.Exists(path))
            {
                images[i] = images[i].WithReading(null);
                cleared++;
            }
        Document.Meta.LastAnalysis = null;
        var (root, id) = (AppPaths.WorkbenchDir, Document.Recipe.Id);
        _analysisWrite = _analysisWrite.ContinueWith(_ =>   // 쓰던 지난 결과가 끝난 뒤에 지운다
        {
            try { WorkbenchStore.DeleteAnalysis(root, id); }
            catch (Exception ex) { AppLog.Exception("지난 문장 분석 지우기 실패", ex); }
        }, TaskScheduler.Default);
        if (cleared > 0) Commit("읽은 내용 지우기");
        SaveDraft();
        return cleared;
    }

    /// <summary>첫 창의 [읽은 내용 지우기…]: 무엇을 지우는지 보이고 확인을 받아 지운다. 지웠으면 참.</summary>
    private bool AskClearReadings(Window owner)
    {
        var (cleared, kept, last) = ClearCounts();
        var keptNote = kept > 0 ? $" 원본이 없는 {kept}장은 다시 읽을 수 없어 남깁니다." : "";
        if (cleared == 0 && !last)
        {
            ChoiceDialog.Ask(owner, "읽은 내용 지우기", "지울 것이 없습니다." + keptNote, 0, "확인");
            return false;
        }
        var what = cleared > 0 && last ? $"그림 {cleared}장의 읽은 내용과 지난 결과를" : cleared > 0 ? $"그림 {cleared}장의 읽은 내용을" : "지난 결과를";
        var undo = cleared > 0 && last ? " 읽은 내용은 되돌리기(Ctrl+Z)로 돌아오지만 지난 결과는 돌아오지 않습니다."
            : cleared > 0 ? " 되돌리기(Ctrl+Z)로 돌아옵니다." : " 지난 결과는 되돌리기로 돌아오지 않습니다.";
        var message = $"{what} 지웁니다. 다음 [시작]에서 처음부터 다시 읽습니다. 카드에 넣은 문장은 그대로 둡니다.{keptNote}{undo}";
        if (ChoiceDialog.Ask(owner, "읽은 내용 지우기", message, 1, "지우기", "취소") != 0) return false;
        int n = ClearReadings();
        StatusText = (n > 0 ? $"그림 {n}장의 읽은 내용을 지웠습니다" : "지난 결과를 지웠습니다") + " — 다음 문장 분석은 처음부터 읽습니다.";
        return true;
    }

    /// <summary>JoyCaption만(설계 2026-12-22): 읽기 단계 없이 JoyCaption이 카드에 이어진 그림을 하나씩 보고 문장을 바로 쓴다 → 서로 다른 그림과 같은 확인 창 · 넣기.
    /// 그림의 읽은 내용과 작업대의 그림 종류는 바꾸지 않는다. 멈춰도 받은 것은 지난 결과로 남긴다.</summary>
    private async Task DirectCoreAsync()
    {
        if (!LlmSetupDialog.EnsureReady(OwnerWindow, _llm, LlmModels.JoyCaption)) { StatusText = "JoyCaption이 준비되지 않아 문장 분석을 하지 않았습니다."; return; }
        var pages = DirectPages();
        if (pages.Count == 0) { StatusText = "카드에 이어진 그림 중 원본이 있는 것이 없습니다 — JoyCaption만으로는 쓸 그림이 없습니다."; return; }
        var recipeId = Document.Recipe.Id;
        var failures = new List<string>();
        var into = new Composing(pages, pages);
        string? stopped = null;
        using var cts = new CancellationTokenSource();
        _analysisCts = cts;
        IsAnalyzing = true;
        using var job = _main.Progress.Begin(WorkKind.SentenceReading, "문장 분석 준비", CancelAnalysisCommand);
        var status = new Progress<string>(s => { AnalysisText = s; job.Phase(s); });
        try
        {
            stopped = await RunLlmAsync(LlmPhase.Caption, chat => DirectLinesAsync(chat, into, failures, job, cts.Token), status, cts.Token);
            // 뜻(설계 2026-12-24): 글 모델을 받아 두었으면 한 번 올려 한꺼번에 — 못 하면 뜻 없이 넣는다
            if (stopped is null && SentenceReading.Unmeant(into.Answers.Lines) > 0 && _llm.IsReady(_llm.Writer)
                && await RunLlmAsync(LlmPhase.Text, chat => DirectMeaningsAsync(chat, into, job, cts.Token), status, cts.Token) is { } missed)
                failures.Add($"문장 뜻 — {missed}. 뜻 없이 넣습니다(확인 창의 [뜻 받기]로 받습니다)");
            if (stopped is null) await DirectCheckAsync(into, failures, job, status, _llm.IsReady(_llm.Writer), cts.Token);
        }
        catch (OperationCanceledException) { stopped = "멈췄습니다"; }
        catch (ObjectDisposedException) when (_closed) { stopped = "창을 닫았습니다"; }
        finally
        {
            _analysisCts = null;
            IsAnalyzing = false;
            AnalysisText = "";
            job.Dispose();
        }

        if (_closed) return;
        if (Document.Recipe.Id != recipeId) { StatusText = "문장 분석 동안 다른 레시피를 열어서 결과를 넣지 않았습니다."; return; }
        failures.AddRange(into.Problems());
        if (into.Answers.LastError is { } error) AppLog.Exception("JoyCaption 문장 요청 실패", error);
        if (!into.AnyAsked)
        {
            StatusText = $"문장 분석을 끝내지 못했습니다({stopped ?? "결과 없음"}). 아무것도 넣지 않았습니다.";
            ReportFailures(failures);
            return;
        }
        var text = into.Result() with { Direct = true };
        KeepAnalysis(Saved(ImagesKind.Separate, text));
        if (stopped is not null)
        {
            StatusText = $"문장 분석을 끝내지 못했습니다({stopped}). 받은 문장 {text.Lines.Values.Count(x => x.En.Length > 0)}장은 남겨 두었습니다([문장 분석] → [지난 결과로 창 열기]). 아무것도 넣지 않았습니다.";
            ReportFailures(failures);
            return;
        }
        await InsertPicturesAsync(text, pages, 0, failures, "");
    }

    /// <summary>JoyCaption만으로 문장을 쓸 그림: 카드에 이어진 그림 중 원본이 있는 것(쪽 순서). 읽은 내용이 없으면 빈 읽기로(확인 창 줄에 쓴다).</summary>
    internal List<PageNote> DirectPages()
    {
        var linked = Document.Meta.SceneLinks.Where(l => SceneLinks.Resolve(Document.Recipe, l) is not null).Select(l => l.ImageId).ToHashSet(StringComparer.Ordinal);
        return Document.Meta.Images.Where(i => linked.Contains(i.Id) && i.SourcePath is { } p && File.Exists(p))
            .OrderBy(i => i.DisplayName, Comparer<string>.Create(PageOrder.Compare))
            .Select(i => new PageNote(i.Id, i.DisplayName, i.Reading ?? new ImageReading()))
            .ToList();
    }

    /// <summary>JoyCaption만의 문장 단계: 그림마다 원본을 줄여 JPEG로 → JoyCaption이 문장 하나. 원본이 없거나 열리지 않으면 그 그림만 <paramref name="failures"/>에.
    /// 켜진 축이 고르는 칸은 Qwen 문장처럼 쓰지 않게 한다(O).</summary>
    internal Task DirectLinesAsync(ILlmChat chat, Composing into, List<string> failures, WorkJobViewModel job, CancellationToken ct)
    {
        var now = Now();
        var reader = ReaderOf(SentenceElsewhere(now), now: now)(chat);
        return reader.CaptionLinesAsync(into.Linked, JpegOf(failures), into.Answers, LineProgress(into.Linked.Count, job), ct);
    }

    /// <summary>JoyCaption만의 뜻 단계: JoyCaption이 쓴 줄(뜻이 빈 것)을 글 모델이 옮긴다. 못 받은 줄은 빈 뜻([뜻 받기]).</summary>
    internal async Task DirectMeaningsAsync(ILlmChat chat, Composing into, WorkJobViewModel job, CancellationToken ct)
    {
        var reader = NewReader(chat);
        await reader.MeanLinesAsync(into.Answers, LineProgress(SentenceReading.Unmeant(into.Answers.Lines), job, "문장 뜻", "문장 뜻 받기"), ct);
    }

    /// <summary>그림마다 원본을 줄여 JPEG로(긴 변 <paramref name="side"/>, 없으면 그림 읽기와 같게). 원본이 없거나 열리지 않으면 null —
    /// 그 그림은 <paramref name="failures"/>에(뒤에 <paramref name="then"/>를 붙여).</summary>
    private Func<PageNote, CancellationToken, Task<byte[]?>> JpegOf(List<string> failures, int? side = null, string then = "")
    {
        var sources = Document.Meta.Images.ToDictionary(i => i.Id, i => i.SourcePath, StringComparer.Ordinal);
        return async (page, token) =>
        {
            if (sources.GetValueOrDefault(page.ImageId) is not { } path || !File.Exists(path))
            {
                lock (failures) failures.Add(MissingSource(page.Name) + then);
                return null;
            }
            try { return await Task.Run(() => side is { } s ? ImageLoader.EncodeJpeg(path, s) : ImageLoader.EncodeJpeg(path), token); }
            catch (ImageLoadException ex)
            {
                lock (failures) failures.Add($"{ex.FileName} — {ex.Reason}{then}");
                return null;
            }
        };
    }

    /// <summary>원본 그림을 싣지 못한 까닭(원본 파일이 없음) — 알림에 쓴다.</summary>
    private static string MissingSource(string name) => $"{name} — 원본 파일이 없습니다";

    /// <summary>서버를 켜고 일을 시킨다. 메모리가 모자라면 [다시 확인]으로 되풀이할 수 있다.
    /// 멈췄으면 그 이유를, 끝까지 했으면 null을 돌려준다. 취소는 예외로 그대로 올린다.</summary>
    private async Task<string?> RunLlmAsync(LlmPhase phase, Func<ILlmChat, Task> work, IProgress<string> status, CancellationToken ct, LlmModelSpec? model = null)
    {
        while (true)
        {
            try
            {
                await _llm.RunAsync(phase, async chat => { await work(chat); return 0; }, status, ct, model);
                return null;
            }
            catch (LlmMemoryException ex)
            {
                if (!ModelCalls.AskMemoryRetry(OwnerWindow, ex)) return "GPU 메모리 부족";
            }
            catch (LlamaServerException ex)
            {
                AppLog.Exception("문장 분석 언어 모델 서버를 켜지 못함", ex);
                var spec = model ?? LlmService.SpecFor(phase, _llm.Writer);
                LlmSetupDialog.Repair(OwnerWindow, _llm, ex.Message, spec);
                return $"{spec.Name} 서버를 켜지 못했습니다";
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
    /// <see cref="StoreEvery"/>장마다 기록에도(앱이 꺼져도 남게). <paramref name="again"/>: [그림 다시 읽기] — 전에 읽은 그림은 더 뜨겁게 묻는다.
    /// 읽은 것에는 <paramref name="mode"/>의 모델을 적는다. <paramref name="textOnly"/>: 대사 · 줄거리만 — 장면 부분은 전에 읽은 것을 그대로 둔다.</summary>
    internal async Task ReadPagesAsync(ILlmChat chat, IReadOnlyList<AnalyzedImage> images, float threshold,
        Dictionary<string, ImageReading> readings, List<string> failures, WorkJobViewModel job, CancellationToken ct, ReadMode mode, bool textOnly, bool again = false)
    {
        var reader = NewReader(chat);
        var recipeId = Document.Recipe.Id;
        var ctx = Context;   // 생김새 판단에 쓴다 — 장마다 풀 목록을 다시 훑지 않게 한 번만
        bool IsLook(string tag) => TagJudge.IsCharacterLook(tag, ctx.Lookup, ctx.AppearanceKeys);
        int streak = 0;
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
            ImageReading? reading;
            try { reading = await reader.ReadPageAsync(jpeg, TagHints.From(image, threshold, IsLook), ct, again: again && image.Reading is not null, textOnly: textOnly); }
            catch (Exception ex) when (!ct.IsCancellationRequested && ex is HttpRequestException or OperationCanceledException)
            {
                // 그 한 장만 실패로 — 전에는 분석 전체가 멈추고, 이어 읽으면 같은 그림에서 또 멈췄다. 연달아면 서버가 멎은 것이라 멈춘다(읽은 것은 남는다).
                AppLog.Exception("그림 읽기 요청 실패", ex);
                failures.Add($"{image.DisplayName} — 언어 모델이 답하지 않았습니다({Why(ex)})");
                if (++streak >= SentenceReading.ErrorStreak) throw;
                continue;
            }
            streak = 0;
            if (reading is null) { failures.Add($"{image.DisplayName} — 모델의 답을 읽지 못했습니다"); continue; }
            reading.ReadBy = mode.Model;
            if (!textOnly)
            {
                reading.DescribedBy = mode.Model;
                reading.DescribedAs = reader.Size;
            }
            else if ((readings.TryGetValue(image.Id, out var had) ? had : image.Reading) is { } before)
            {
                reading.Scene = before.Scene;
                reading.SceneKo = before.SceneKo;
                reading.DescribedBy = before.DescribedBy;
                reading.DescribedAs = before.DescribedAs;
                reading.AdultFixed |= before.AdultFixed;
            }
            readings[image.Id] = reading;
        }
        KeepReadings(recipeId, readings, again);
    }

    /// <summary>1단계의 그림 묘사(<paramref name="describer"/> — JoyCaption · ToriiGate): 그림마다 긴 묘사를 받아 지금 읽기(없으면 새 읽기)의 장면 설명으로 넣는다. 대사 · 줄거리는 그대로 둔다.
    /// 오류 · 저장 규칙은 <see cref="ReadPagesAsync"/>와 같다(그 한 장만 실패로, 연달아면 멈춘다, <see cref="StoreEvery"/>장마다 기록에).</summary>
    internal async Task DescribePagesAsync(ILlmChat chat, IReadOnlyList<AnalyzedImage> images, Dictionary<string, ImageReading> readings, List<string> failures,
        WorkJobViewModel job, CancellationToken ct, bool again = false, string describer = ReadMode.CaptionId)
    {
        var reader = NewReader(chat, describer: describer);
        int side = DescribeSide(describer);
        var recipeId = Document.Recipe.Id;
        int streak = 0;
        job.Phase("그림 묘사", images.Count);
        for (int i = 0; i < images.Count; i++)
        {
            var image = images[i];
            job.Report(i);
            if (i > 0 && i % StoreEvery == 0) KeepReadings(recipeId, readings, again);
            AnalysisText = $"그림 묘사 중 {i + 1}/{images.Count} — {image.DisplayName}";
            byte[] jpeg;
            try { jpeg = await Task.Run(() => ImageLoader.EncodeJpeg(image.SourcePath!, side), ct); }
            catch (ImageLoadException ex) { failures.Add($"{ex.FileName} — {ex.Reason}"); continue; }
            CaptionResult? caption;
            try { caption = await reader.DescribeAsync(jpeg, ct, PictureCast.Of(image), reader.CaptionTagsFor(image.Id)); }
            catch (Exception ex) when (!ct.IsCancellationRequested && ex is HttpRequestException or OperationCanceledException)
            {
                AppLog.Exception("그림 묘사 요청 실패", ex);
                failures.Add($"{image.DisplayName} — 그림 묘사 모델이 답하지 않았습니다({Why(ex)})");
                if (++streak >= SentenceReading.ErrorStreak) throw;
                continue;
            }
            streak = 0;
            if (caption is null) { failures.Add($"{image.DisplayName} — 그림 묘사 모델의 답을 받지 못했습니다"); continue; }
            // 기록의 읽기를 제자리에서 바꾸지 않는다 — 다시 읽기는 되돌리면 앞 판이 돌아와야 한다
            var reading = readings.TryGetValue(image.Id, out var now) ? now : image.Reading?.Copy() ?? new ImageReading();
            reading.Scene = caption.Scene;
            reading.SceneKo = "";
            reading.DescribedBy = describer;
            reading.DescribedAs = reader.Size;
            reading.AdultFixed |= caption.AdultFixed;
            readings[image.Id] = reading;
        }
        KeepReadings(recipeId, readings, again);
    }

    /// <summary>그림 묘사에 줄 그림의 긴 변(픽셀): ToriiGate는 만든 이의 예시대로 약 1메가픽셀(긴 묘사와 함께 4,096칸 문맥에 들어가게), JoyCaption은 그림 읽기와 같다.</summary>
    internal static int DescribeSide(string describer) => describer == ReadMode.ToriiId ? LinePictureSide : 1600;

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

    /// <summary>2단계: 사실 → 전제 후보 → 카드에 연결된 쪽마다 장면 문장. 장면 문장의 맥락에는 첫 후보를 준다(고르기 전이라).
    /// 줄거리 정리가 오류면 전제 없이 장면 문장만 받는다(<see cref="Composing.FactsError"/>).</summary>
    internal async Task ComposeAsync(ILlmChat chat, Composing into, WorkJobViewModel job, CancellationToken ct)
    {
        var reader = Reader(chat);
        await StoryAsync(reader, into, job, ct);
        await reader.LinesAsync(LinesContext(into), into.Linked, into.Answers, LineProgress(into.Linked.Count, job), ct);
        await MendAsync(reader, into, story: true, job, ct);
    }

    /// <summary>줄거리 정리: 사실 → 전제 후보. 오류면 전제 없이 장면 문장만 받는다(<see cref="Composing.FactsError"/>).</summary>
    private async Task StoryAsync(SentenceReading reader, Composing into, WorkJobViewModel job, CancellationToken ct)
    {
        AnalysisText = "줄거리 정리 중";
        job.Phase("줄거리 정리");
        try
        {
            into.Facts = await reader.FactsAsync(into.Pages, ct);
            into.Premises = into.Facts is null ? [] : await reader.PremisesAsync(into.Facts, ct);
        }
        catch (Exception ex) when (!ct.IsCancellationRequested && ex is HttpRequestException or OperationCanceledException)
        {
            AppLog.Exception("줄거리 정리 요청 실패", ex);
            into.FactsError = Why(ex);
        }
    }

    /// <summary>장면 문장의 맥락: 첫 전제 후보(고르기 전이라).</summary>
    private static string LinesContext(Composing into) => into.Premises.FirstOrDefault()?.En ?? "";

    /// <summary>문장 쓸 때 그림도 보기(설계 2026-12-24): 그림을 싣는 서버에서 쪽마다 그 그림을 실어 장면 문장을 하나씩 쓰고, 같은 서버에서 하나씩 다듬는다
    /// (다듬기는 글만 — 문제 낱말만 고친다). 원본이 없거나 열리지 않는 그림은 묘사만으로 쓰고 <paramref name="failures"/>에 적는다.
    /// <paramref name="check"/>: 끝에 같은 단계에서 그림과 맞대보기(<see cref="CheckAsync"/>).</summary>
    internal async Task SeenLinesAsync(ILlmChat chat, Composing into, bool separate, List<string> failures, WorkJobViewModel job, CancellationToken ct, bool check = false)
    {
        var reader = Reader(chat);
        var pictureOf = JpegOf(failures, LinePictureSide, "(그림 없이 묘사만으로 썼습니다)");
        var progress = LineProgress(into.Linked.Count, job);
        if (separate) await reader.PictureLinesAsync(into.Linked, into.Answers, progress, ct, pictureOf);
        else await reader.LinesAsync(LinesContext(into), into.Linked, into.Answers, progress, ct, pictureOf);
        await MendAsync(reader, into, story: !separate, job, ct, oneAtATime: true);
        if (check) await CheckAsync(reader, into, story: !separate, failures, job, ct);
    }

    /// <summary>2단계(서로 다른 그림): 줄거리와 전제를 묻지 않고 카드에 연결된 그림마다 한 문장. 답을 못 읽은 그림은 빈 문장으로 남겨 확인 창에서 알린다.</summary>
    internal async Task ComposePicturesAsync(ILlmChat chat, Composing into, WorkJobViewModel job, CancellationToken ct)
    {
        var reader = Reader(chat);
        await reader.PictureLinesAsync(into.Linked, into.Answers, LineProgress(into.Linked.Count, job), ct);
        await MendAsync(reader, into, story: false, job, ct);
    }

    /// <summary>자동 다듬기(설계 2026-12-24): 줄을 다 쓴 뒤 생김새 · 없는 것을 말하는 말 · 추측 말이 남은 줄만 같은 모델이 고친다(영어만 고치고, 고친 줄은 뜻을 새로 받는다).
    /// 서버가 멎어 줄 쓰기를 그만두었으면 하지 않는다. <paramref name="oneAtATime"/>: 그림을 싣는 서버(처리 칸 하나)에서.</summary>
    private async Task MendAsync(SentenceReading reader, Composing into, bool story, WorkJobViewModel job, CancellationToken ct, bool oneAtATime = false)
    {
        int total = SentenceReading.ToFix(into.Answers.Lines, reader.Mend, reader.Owned);
        if (total == 0 || into.Answers.GaveUp) return;
        into.Mended = await reader.FixLinesAsync(into.Linked, into.Answers.Lines, story, LineProgress(total, job, "문장 다듬기", "문장 다듬기"), ct, oneAtATime);
    }

    /// <summary>장면 문장을 묻는 쪽(처음 · 다시 만들기 · [다시 받기] 모두). 켜진 축이 고르는 시각 칸(표정 · 시점 · 포즈 · 체위)은 묻지 않는다 —
    /// 문장의 것과 축의 것이 한 줄에서 부딪힌다. 그 그림의 카드 · 고정 태그를 함께 주어 거기에 맞춰 쓰게 한다(사용자 선택 2026-12-22).
    /// 태그는 부를 때 한 번 모아 둔다 — 질문은 한꺼번에 돌아 다른 스레드에서 레시피를 읽지 않게.</summary>
    private SentenceReading Reader(ILlmChat chat) => LineReaderOf()(chat);

    /// <summary><see cref="Reader"/>에 실을 것(켜진 축 · 카드 태그)을 지금(화면 스레드에서) 모아 두고 대화 통로마다 만든다 — 여러 줄을 함께 보낼 때(설계 2026-12-26 H).
    /// <paramref name="now"/>: 부르는 쪽이 이미 잡아 둔 지금 값(없으면 여기서).</summary>
    private Func<ILlmChat, SentenceReading> LineReaderOf(PartsNow? now = null)
    {
        now ??= Now();
        return ReaderOf(SentenceElsewhere(now), CardTags(now), now: now);
    }

    /// <summary>장면 문장이 쓰지 않을 칸: 켜진 시각 축 · 빼기로 고른 옷 · 부가 요소(<see cref="WorkbenchWarnings.SentenceElsewhere(Core.Models.Recipe, ConceptParts, WorkbenchContext, IReadOnlyCollection{Core.Models.RandomPoolSlot}?)"/>).</summary>
    internal Elsewhere SentenceElsewhere(PartsNow? now = null)
    {
        var ctx = now?.Ctx ?? Context;
        return WorkbenchWarnings.SentenceElsewhere(Document.Recipe, now?.Parts ?? ConceptParts.For(Document.Recipe, Document.Meta, ctx), ctx);
    }

    /// <summary>지금 쓰는 옷 · 부가 요소: [문장 분석] 첫 창에서 고른 것, 고른 적이 없으면 짐작(<see cref="ConceptParts.For"/>).</summary>
    internal ConceptParts Parts => ConceptParts.For(Document.Recipe, Document.Meta, Context);

    /// <summary>문장을 묻거나 고칠 준비에 쓰는 지금 값: 판단 정보 · 옷 · 부가 요소 · 캐릭터 몫. 짐작과 캐릭터 몫은 그림을 다 훑으므로 준비 한 번에 한 번만 잡는다 —
    /// [문제 있는 줄 모두 고치기] · 여러 줄 [다시 받기]는 줄마다 화면 스레드에서 준비한다(설계 2026-12-28 AE: 그림 300장에서 줄마다 짐작을 여섯 번 해 약 100ms).</summary>
    internal sealed record PartsNow(WorkbenchContext Ctx, ConceptParts Parts, CharacterOwned Owned);

    internal PartsNow Now()
    {
        var ctx = Context;
        var parts = ConceptParts.For(Document.Recipe, Document.Meta, ctx);
        return new(ctx, parts, Owned(parts));
    }

    /// <summary>첫 창의 [옷 · 부가 요소]에 골라 둘 것 — 고른 적이 없으면 짐작과 그 까닭, 지금 카드가 다른 값으로 나눠져 있는지.</summary>
    internal PartsChoice PartsChoiceNow()
    {
        if (Document.Meta.Settings.Parts is { } chosen) return new(chosen, Guessed: false);
        var ((clothing, clothingWhy), (extras, extrasWhy)) = ConceptParts.GuessWhy(Document.Recipe, Document.Meta, Context);
        ConceptParts guess = new(clothing, extras);
        return new(guess, Guessed: true, clothingWhy, extrasWhy) { Stale = StaleSplit(guess) };
    }

    /// <summary>카드 · 고정이 지금 값과 다른 값으로 나눠져 있는가 — 나눈 뒤 짐작이 바뀌었다(옷 축을 켬 · 그림을 바꿈 등).
    /// 이 기능 전에 나눈 컨셉(<see cref="WorkbenchMeta.SplitParts"/> 없음)은 무엇으로 나눴는지 몰라 그림이 있으면 다르다고 본다 — 옷 기본이 빼기로 바뀌어
    /// (설계 2026-12-28 R) 예전 카드에는 참고 캐릭터의 옷이 남아 있다. 한 번 다시 나누면 값이 남아 다시 묻지 않는다.</summary>
    private bool StaleSplit(ConceptParts now) => Document.Meta.SplitParts is { } split ? split != now : Document.Meta.Images.Count > 0;

    /// <summary>첫 창에서 고른 옷 · 부가 요소(설계 2026-12-28 Q). 지금 쓰는 값(고른 것 · 짐작)과 다르면 이 컨셉에 남기고 저장해 둔 점수로 다시 나눈다(손으로 옮기거나 넣은 태그는 그대로).
    /// 같으면 남기지 않는다 — 짐작은 짐작으로 남아 그림 · 축이 바뀌면 다시 짐작한다. 다만 카드가 예전 짐작으로 나눠져 있으면 첫 창에 보인 값으로 다시 나눈다
    /// (문장은 지금 값을 따르니 카드도 맞춘다). 문장을 묻기 전이라 카드 태그 힌트도 새 나눔을 따른다.</summary>
    internal void ApplyParts(ConceptParts? chosen)
    {
        if (chosen is null || IsAnalyzing) return;
        bool changed = chosen != Parts;
        if (!changed && !StaleSplit(chosen)) return;
        WorkbenchAssembler.Resplit(Document.Recipe, Document.Meta, changed ? Document.Meta.Settings with { Parts = chosen } : Document.Meta.Settings, Context);
        StatusText = $"옷 · 부가 요소{(changed ? "를 바꿔" : " 짐작이 바뀌어")} 다시 나눴습니다 — 옷: {UseName(chosen.Clothing)} · 부가 요소: {UseName(chosen.Extras)}(Ctrl+Z로 되돌림).";
        Commit("옷 · 부가 요소 정하기");
    }

    private static string UseName(PartUse use) => use switch { PartUse.Concept => "컨셉 것", PartUse.Leave => "빼기", _ => "그림대로" };

    /// <summary>문장에서 캐릭터 몫으로 덜 것(설계 2026-12-28 R): 옷이 빼기면 옷, 가슴 컨셉이 아니고(<see cref="BreastRule.IsConcept"/>) 켜진 고정 · 장면 카드에
    /// 크기 태그가 없으면 가슴 크기 — 사용자가 제외 칸에서 크기를 끌어올렸으면 그 크기는 컨셉 것이다. 옷을 덜어도 켜진 고정 · 카드 · 축 태그에 있는
    /// 가면 · 헤드폰은 남긴다(<see cref="ClothingWords.KeepOf"/>, 2026-12-29 AF).</summary>
    internal CharacterOwned Owned() => Owned(Parts);

    /// <inheritdoc cref="Owned()"/>
    /// <param name="parts">이미 잡아 둔 옷 · 부가 요소.</param>
    private CharacterOwned Owned(ConceptParts parts)
    {
        // 고정 · 카드 태그(가슴 크기)와 축 태그(걸친 것)를 한 번에 모은다 — 줄마다 준비에서 부른다.
        var sceneTags = new List<string>();
        var axisTags = new List<string>();
        foreach (var slot in Document.Recipe.Slots)
        {
            if (!slot.IsEnabled) continue;
            switch (slot)
            {
                case Core.Models.FixedSlot f: sceneTags.AddRange(f.Tags); break;
                case Core.Models.AlternativeSlot a: foreach (var g in a.Groups) sceneTags.AddRange(g.Tags); break;
                case Core.Models.RandomPoolSlot r: axisTags.AddRange(r.Tags); break;
            }
        }
        bool clothing = parts.Clothing == PartUse.Leave;
        bool sizeChosen = sceneTags.Any(t => BreastRule.IsSize(Core.Generation.TagKey.KeyOf(t)));
        bool breastConcept = sizeChosen || new BreastRule(Document.Meta.Images, Document.Meta.Settings).IsConcept;
        return new(clothing, BreastSize: !breastConcept) { Keep = clothing ? ClothingWords.KeepOf(sceneTags.Concat(axisTags)) : WornKeep.None };
    }

    /// <summary>앱에서 문장 분석(<see cref="SentenceReading"/>)을 만드는 유일한 곳: 읽지 못한 답을 남기고(<see cref="LogUnreadable"/>),
    /// 첫 창의 그림대로 보강(<see cref="LlmService.FaithfulReading"/>) · JoyCaption 태그(<see cref="LlmService.CaptionTags"/>) · 장면 문장 길이(<see cref="LlmService.SceneLength"/>)를 싣는다.
    /// 장면 문장을 묻는 쪽은 <see cref="Reader"/>로 켜진 축 · 카드 태그도 함께.</summary>
    /// <param name="mend">고칠 문제 종류(없으면 첫 창에서 고른 것, <see cref="LlmService.AutoMend"/>).</param>
    /// <param name="describer">그림 묘사 모델(<see cref="SentenceReading.Describer"/>, 없으면 고른 것 — <see cref="LlmService.CaptionModel"/>).</param>
    internal SentenceReading NewReader(ILlmChat chat, Elsewhere elsewhere = Elsewhere.None, Func<string, string>? tagsOf = null, IssueKinds? mend = null, string? describer = null) =>
        ReaderOf(elsewhere, tagsOf, mend, describer: describer)(chat);

    /// <summary><see cref="NewReader"/>에 실을 것을 지금(화면 스레드에서) 한 번 모아 두고, 대화 통로마다 문장 분석을 만든다 —
    /// 여러 줄을 함께 보낼 때 다른 스레드에서도 쓴다(모아 둔 것은 읽기만 한다). <paramref name="now"/>: 부르는 쪽이 이미 잡아 둔 지금 값(없으면 여기서).</summary>
    private Func<ILlmChat, SentenceReading> ReaderOf(Elsewhere elsewhere = Elsewhere.None, Func<string, string>? tagsOf = null, IssueKinds? mend = null, PartsNow? now = null,
        string? describer = null)
    {
        now ??= Now();
        describer ??= _llm.CaptionModel.Id;
        var casts = Casts();
        var captionTags = _llm.CaptionTags ? CaptionTags(now) : null;
        bool faithful = _llm.FaithfulReading;
        var kinds = mend ?? _llm.AutoMend;
        var size = _llm.SceneLength;
        // 컨셉 핵심(설계 2026-12-30 AN)은 켜진 축이 고르는 칸을 뺀다 — 장면 문장 쪽이 아닌 질문(그림 설명 등)도 같은 핵심을 싣게 그때는 여기서 잡는다
        var concept = ConceptParts.WordsOf(Document.Recipe, now.Parts, now.Ctx.Lookup) with
        {
            Core = ConceptParts.CoreOf(Document.Recipe, now.Ctx, elsewhere != Elsewhere.None ? elsewhere : WorkbenchWarnings.VisualElsewhere(Document.Recipe, now.Ctx)),
        };
        var owned = now.Owned;
        return chat => new(chat)
        {
            Elsewhere = elsewhere, TagsOf = tagsOf, CastOf = casts, Log = LogUnreadable, Faithful = faithful, Mend = kinds, CaptionTagsOf = captionTags, Size = size,
            Concept = concept, StripClothing = owned.Clothing, StripBreastSize = owned.BreastSize, KeepWorn = owned.Keep, Describer = describer,
        };
    }

    /// <summary>그림 Id → JoyCaption에 줄 태그 낱말(<see cref="TagHints.ForCaption"/>, 생김새는 뺀다). 그림 · 기준값 · 생김새 판단은 부를 때 한 번 잡아 두고
    /// 낱말은 물을 때 만든다 — 대부분의 질문은 JoyCaption이 아니고, 질문은 다른 스레드에서도 돈다(잡아 둔 것은 읽기만 한다).</summary>
    private Func<string, string> CaptionTags(PartsNow now)
    {
        var (ctx, parts) = (now.Ctx, now.Parts);
        float threshold = Document.Meta.Settings.Threshold;
        var images = new Dictionary<string, AnalyzedImage>(StringComparer.Ordinal);
        foreach (var image in Document.Meta.Images) images.TryAdd(image.Id, image);
        // 빼기로 고른 옷 · 부가 요소도 주지 않는다 — 문장에 쓰지 말라면서 태그로 보이면 따라 쓴다
        return id => images.TryGetValue(id, out var image)
            ? TagHints.ForCaption(image, threshold, tag => TagJudge.IsCharacterLook(tag, ctx.Lookup, ctx.AppearanceKeys) || parts.Leaves(tag, ctx.Lookup)) : "";
    }

    /// <summary>그림 Id → 그림 속 사람(태거, 설계 2026-12-25 D). 부를 때 한 번 모아 둔다 — 질문은 다른 스레드에서도 돈다.</summary>
    private Func<string, PictureCast> Casts()
    {
        var casts = new Dictionary<string, PictureCast>(StringComparer.Ordinal);
        foreach (var image in Document.Meta.Images) casts.TryAdd(image.Id, PictureCast.Of(image));
        return id => casts.GetValueOrDefault(id, PictureCast.Unknown);
    }

    /// <summary>그 그림 속 사람(없는 그림이면 모름).</summary>
    private PictureCast CastOf(string imageId) =>
        Document.Meta.Images.FirstOrDefault(i => i.Id == imageId) is { } image ? PictureCast.Of(image) : PictureCast.Unknown;

    /// <summary>그 그림의 JoyCaption 태그 낱말(화면 점검이 요청과 견준다).</summary>
    internal string CaptionTagsOf(string imageId) => CaptionTags(Now())(imageId);

    /// <summary>그 그림의 첫 장면 카드와 켜진 고정 슬롯의 태그를 낱말로(<see cref="TagHints.Words"/> — 장면 문장 · 생김새는 뺀다).</summary>
    internal string CardTagsOf(string imageId) => CardTags(Now())(imageId);

    private Func<string, string> CardTags(PartsNow now)
    {
        var (ctx, parts) = (now.Ctx, now.Parts);
        // 빼기로 고른 옷 · 부가 요소는 주지 않는다(연 레시피의 고정에 남은 것 등)
        bool IsLook(string tag) => TagJudge.IsCharacterLook(tag, ctx.Lookup, ctx.AppearanceKeys) || parts.Leaves(tag, ctx.Lookup);
        var fixedTags = Document.Recipe.Slots.OfType<Core.Models.FixedSlot>().Where(s => s.IsEnabled).SelectMany(s => s.Tags).ToList();
        var words = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var link in Document.Meta.SceneLinks)
            if (!words.ContainsKey(link.ImageId) && SceneLinks.Resolve(Document.Recipe, link) is { } card)
                words[link.ImageId] = TagHints.Words(fixedTags.Concat(card.Tags), IsLook);
        var fixedOnly = TagHints.Words(fixedTags, IsLook);
        return id => words.GetValueOrDefault(id, fixedOnly);
    }

    /// <summary>장면 카드에 연결된 그림만(넣을 자리가 있는 것).</summary>
    private List<PageNote> LinkedPages(IReadOnlyList<PageNote> pages)
    {
        var ids = Document.Meta.SceneLinks.Where(l => SceneLinks.Resolve(Document.Recipe, l) is not null).Select(l => l.ImageId).ToHashSet(StringComparer.Ordinal);
        return pages.Where(p => ids.Contains(p.ImageId)).ToList();
    }

    /// <summary>쪽끼리는 기대지 않아 한꺼번에 묻는다(서버의 처리 칸 수만큼). 끝난 수만 보인다 — 끝나는 순서가 섞인다.</summary>
    private IProgress<int> LineProgress(int total, WorkJobViewModel job, string what = "장면 문장", string phase = "장면 문장 쓰기")
    {
        AnalysisText = $"{what} 0/{total}";
        job.Phase(phase, total);
        var shownGate = new object();
        int shown = 0;
        return new Progress<int>(n =>
        {
            lock (shownGate)   // 이 일이 UI 스레드 밖에서 돌면 알림이 스레드 풀에서 섞여 올 수 있다 — 숫자가 뒤로 가지 않게
            {
                if (n <= shown) return;
                shown = n;
            }
            AnalysisText = $"{what} {n}/{total}";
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
            var host = ReviewHost(session, pages, story: true, seen: text.Seen, unseen: text.Unseen, leftOut: text.LeftOut);
            PremiseRow Premise(PremiseCandidate c) => new(new FixRowViewModel(new FixVersion(c.En, c.Ko, FixSource.First), host, _main.FixInstructions, ReviewFixHost.PremiseKey)
                { RefineText = "고치기" });
            var premises = text.Premises.Select(Premise).ToList();
            host.Premise = () => premises.FirstOrDefault(p => p.Use && p.Fix.En.Trim().Length > 0)?.Fix.En.Trim() ?? "";
            var facts = text.Facts;
            var setup = WithRetryChoice(new ReviewSetup(ReviewRows(text.Lines, host, text.Before, text.UnseenFixed, text.LeftOutAdded), ImageFileOf,
                rows => Doubts(rows, text.Unseen, text.LeftOut))
            {
                Premises = premises,
                StoryKo = facts?.StoryKo ?? "",
                StoryCardNames = storyCards,
                LinesPremise = text.LinesPremise,
                MorePremises = facts is null ? null : ct => session.TextAsync((chat, token) => Reader(chat).PremisesAsync(facts, token), ct),
                NewPremise = Premise,
                Session = session,
                LineWeight = _main.SceneSentenceWeight,
                Keep = state => KeepReview(ImagesKind.Story, facts, text.Edited, state, seen: text.Seen, unseen: text.Unseen, leftOut: text.LeftOut),
            }, host);
            choice = text.Lines.Count == 0 && text.Premises.Count == 0 && facts is null ? null : SentenceReviewWindow.Ask(OwnerWindow, setup);
        }
        if (_closed) return;
        if (choice is null)
        {
            if (stored > 0) Commit("그림 읽기");
            StatusText = NotInserted + missingNote;
            ReportFailures(failures);
            return;
        }

        _main.SceneSentenceWeight = choice.LineWeight;
        var plan = new SentencePlan(choice.Premises, choice.Lines, choice.TurnOff) { LineWeight = choice.LineWeight, Overwrite = choice.Edited };
        var result = SentenceAssembler.Apply(Document.Recipe, Document.Meta, plan);
        MarkEdited(choice, text.Edited);
        Commit("문장 분석");
        var summary = $"전제 {result.PremisesPlaced}개" + (result.PremisesPlaced > 1 ? "(줄마다 하나)" : "") + $" · 장면 문장 {result.LinesPlaced}장을 넣었습니다";
        summary += KeptNote(result, choice.LineWeight);
        if (result.CardsDisabled > 0)
            summary += $" · 카드 {result.CardsDisabled}장을 껐습니다" + (!choice.DisableStoryCards ? "(뺀 그림)" : choice.TurnOff.Overlaps(choice.LeftOut) ? "(이야기 쪽 · 뺀 그림)" : "(이야기 쪽)");
        StatusText = summary + "." + LooksNote(choice.Premises, choice.Lines) + missingNote;
        ReportFailures(failures);
    }

    /// <summary>넣지 않고 둔 고친 문장 — 그중 세기만 고른 값으로 바꾼 수.</summary>
    private static string KeptNote(SentenceApplyResult result, double weight) =>
        result.LinesKeptByUser == 0 ? ""
        : result.LinesReweighted > 0 ? $"(고친 문장 {result.LinesKeptByUser}장은 글을 그대로 두고, 그중 {result.LinesReweighted}장은 세기만 {SentenceStrength.Format(weight)}로)"
        : $"(고친 문장 {result.LinesKeptByUser}장은 그대로)";

    private const string NotInserted = "문장을 넣지 않았습니다 — 창의 글(고친 것 · 다시 받은 것)은 남겨 두어 [문장 분석] → [지난 결과로 창 열기]로 모델 없이 다시 엽니다.";

    /// <summary>확인 창에서 사람이 고친 줄은 다시 분석해도 덮지 않게 표시한다. <paramref name="before"/>: 전에 열었던 창에서 고친 줄(지난 결과).</summary>
    private void MarkEdited(SentenceReviewChoice choice, IReadOnlySet<string> before)
    {
        foreach (var id in choice.Edited.Concat(before).Distinct())
            if (choice.Lines.TryGetValue(id, out var line))
                SentenceAssembler.MarkLineByUser(Document.Meta, id, line.En);
    }

    private FixSession ReviewSession() =>
        new(_llm, () => Application.Current?.Windows.OfType<SentenceReviewWindow>().FirstOrDefault() ?? OwnerWindow, "문장 확인");

    /// <param name="seen">문장 쓸 때 그림도 보고 받은 줄 — 글 모델의 [다시 받기]도 그 그림을 싣는다.</param>
    /// <param name="unseen">그림과 맞대보기가 짚은 곳 — [문제 고치기]가 글에 남은 것을 함께 고친다.</param>
    /// <param name="leftOut">그림과 맞대보기가 짚은 글에 빠진 것 — [문제 고치기]가 아직 빠진 것을 더한다(설계 2026-12-30 AL).</param>
    private ReviewFixHost ReviewHost(FixSession session, IReadOnlyList<PageNote> pages, bool story, bool direct = false, bool seen = false,
        IReadOnlyDictionary<string, IReadOnlyList<string>>? unseen = null, IReadOnlyDictionary<string, IReadOnlyList<string>>? leftOut = null) =>
        new(this, session, pages.ToDictionary(p => p.ImageId, StringComparer.Ordinal), story, direct, seen)
        {
            Unseen = unseen ?? new Dictionary<string, IReadOnlyList<string>>(StringComparer.Ordinal),
            LeftOut = leftOut ?? new Dictionary<string, IReadOnlyList<string>>(StringComparer.Ordinal),
        };

    /// <summary>확인 창의 줄: 작업대 쪽 순서대로, 이야기 쪽은 흐리게. <paramref name="before"/>에 있는 줄은 앱이 고친 것 — 고친 문장으로 시작하고 ↶로 처음 문장.
    /// <paramref name="unseenFixed"/>: 그 가운데 그림에 없는 것을 고친 줄, <paramref name="leftOutAdded"/>: 글에 빠진 것을 더한 줄(알림에 그 종류를 보인다).</summary>
    private List<ReviewRow> ReviewRows(IReadOnlyDictionary<string, SceneLine> lines, ReviewFixHost host, IReadOnlyDictionary<string, SceneLine>? before = null,
        IReadOnlySet<string>? unseenFixed = null, IReadOnlySet<string>? leftOutAdded = null)
    {
        var owned = Owned();
        return Document.Meta.Images.Where(i => lines.ContainsKey(i.Id))
            .OrderBy(i => i.DisplayName, Comparer<string>.Create(PageOrder.Compare))
            .Select(i =>
            {
                var line = lines[i.Id];
                var now = new FixVersion(line.En, line.Ko, FixSource.First);
                var original = before?.GetValueOrDefault(i.Id);
                FixRowViewModel? fix = null;
                fix = new FixRowViewModel(original is null ? now : new FixVersion(original.En, original.Ko, FixSource.First), host, _main.FixInstructions, i.Id,
                    original is null ? null : now with { Source = FixSource.Auto })
                {
                    ExtraText = "읽은 내용",
                    ExtraCommand = ReadingCommand(i.Id, host, () => fix!),
                };
                if (original is not null && fix.Current.Source == FixSource.Auto)
                    fix.Message = AutoMessage(original.En, owned, noMeaning: line.Ko.Length == 0, unseen: unseenFixed?.Contains(i.Id) == true,
                        leftOut: leftOutAdded?.Contains(i.Id) == true);
                else if (line is { NudeOrSex: true, En.Length: 0, Blocked: { Count: > 0 } words })   // 못 쓰는 낱말 탓에 빈 줄은 그 낱말을(2026-12-27)
                    fix.Message = $"문장을 만들지 못했습니다({BlockedText(words)}) — 답마다 그 낱말이 있어 버렸습니다. [다시 받기]로 받으세요.";
                return new ReviewRow(i.Id, i.DisplayName, fix, ThumbnailOf, story: !line.NudeOrSex);
            })
            .ToList();
    }

    /// <summary>앱이 고친 줄의 알림: 처음 문장에서 무엇을 고쳤는지(<paramref name="unseen"/>: 그림에 없는 것도, <paramref name="leftOut"/>: 글에 빠진 것을 더했다) · ↶ ·
    /// 뜻을 못 받았으면 [뜻 받기].</summary>
    private static string AutoMessage(string originalEn, CharacterOwned owned, bool noMeaning, bool unseen = false, bool leftOut = false)
    {
        var what = IssueNames(LineIssues.Of(originalEn, owned));
        if (unseen) what.Add("그림에 없는 것");
        if (leftOut) what.Add("글에 빠진 것 더함");
        return $"앱이 고쳤습니다{(what.Count > 0 ? $"({string.Join(" · ", what)})" : "")} — 처음 문장은 ↶로 돌아갑니다." + (noMeaning ? " 뜻은 [뜻 받기]로." : "");
    }

    /// <summary>낱말로 짚는 문제의 이름(알림용, <see cref="LineProblems.Names"/>와 같은 말).</summary>
    private static List<string> IssueNames(LineIssues issues)
    {
        var what = new List<string>();
        if (issues.Looks.Count > 0) what.Add("생김새");
        if (issues.Clothing.Count > 0) what.Add("옷");
        if (issues.Absent.Count > 0) what.Add("없는 것을 말하는 말");
        if (issues.Vague.Count > 0) what.Add("추측 · 추상 말");
        if (issues.Inside.Count > 0) what.Add("몸속 보기");
        return what;
    }

    /// <summary>앱이 고친 판에 있는 줄의 까닭(확인할 것).</summary>
    internal const string AutoFixedDoubt = "앱이 고친 문장";

    /// <summary>그림과 맞대보기가 짚은 곳의 까닭 머리(확인할 것).</summary>
    internal const string UnseenDoubt = "그림과 다른 곳";

    /// <summary>그림과 맞대보기가 짚은 글에 빠진 것의 까닭 머리(확인할 것, 설계 2026-12-30 AL).</summary>
    internal const string LeftOutDoubt = "글에 빠진 것";

    /// <summary>확인해 볼 것(이야기 쪽을 뺀 줄로). 앱이 고친 판에 있는 줄은 <see cref="AutoFixedDoubt"/>도.</summary>
    private IReadOnlyDictionary<string, IReadOnlyList<string>> Doubts(IReadOnlyList<ReviewRow> rows) => Doubts(rows, null);

    /// <param name="unseen">그림과 맞대보기가 짚은 곳(그림 Id → 말) — 그 줄의 지금 글에 남은 것만 "<see cref="UnseenDoubt"/>: '…'"로(손으로 고쳐 없앴으면 보이지 않는다).</param>
    /// <param name="leftOut">글에 빠진 것(그림 Id → 말) — 그 줄의 지금 글에 아직 빠진 것만 "<see cref="LeftOutDoubt"/>: '…'"로.</param>
    private IReadOnlyDictionary<string, IReadOnlyList<string>> Doubts(IReadOnlyList<ReviewRow> rows, IReadOnlyDictionary<string, IReadOnlyList<string>>? unseen,
        IReadOnlyDictionary<string, IReadOnlyList<string>>? leftOut = null)
    {
        var images = Document.Meta.Images.ToDictionary(i => i.Id, StringComparer.Ordinal);
        var found = PictureLineCheck.Find(rows.Where(r => images.ContainsKey(r.ImageId)).Select(r => (images[r.ImageId], r.Fix.En)).ToList(), _llm.SceneLength, Owned());
        var auto = rows.Where(r => r.Fix.Current.Source == FixSource.Auto).Select(r => r.ImageId).ToList();
        var left = unseen is not { Count: > 0 } ? []
            : rows.Select(r => (r.ImageId, Left: unseen.TryGetValue(r.ImageId, out var said) ? PictureCheck.Remaining(r.Fix.En, said) : []))
                .Where(r => r.Left.Count > 0).ToList();
        var missing = leftOut is not { Count: > 0 } ? []
            : rows.Select(r => (r.ImageId, Left: leftOut.TryGetValue(r.ImageId, out var said) && r.Fix.En.Trim().Length > 0 ? PictureCheck.StillLeftOut(r.Fix.En, said) : []))
                .Where(r => r.Left.Count > 0).ToList();
        if (auto.Count == 0 && left.Count == 0 && missing.Count == 0) return found;
        var all = new Dictionary<string, IReadOnlyList<string>>(found, StringComparer.Ordinal);
        foreach (var (id, said) in left) all[id] = [.. all.GetValueOrDefault(id, []), $"{UnseenDoubt}: " + string.Join(" · ", said.Select(s => $"'{s}'"))];
        foreach (var (id, said) in missing) all[id] = [.. all.GetValueOrDefault(id, []), $"{LeftOutDoubt}: " + string.Join(" · ", said.Select(s => $"'{s}'"))];
        foreach (var id in auto) all[id] = [.. all.GetValueOrDefault(id, []), AutoFixedDoubt];
        return all;
    }

    /// <summary>지우고도 여자의 생김새가 남은 전제 · 장면 문장을 알린다(캐릭터 쪽 생김새와 한 줄에서 부딪힌다). 카드 이름은 셋까지.
    /// 캐릭터 몫(<see cref="Owned"/>, 설계 2026-12-28 R): 가슴 크기는 생김새로, 옷이 빼기면 남은 옷 이름도 — 손으로 고친 줄은 덜지 않아 남을 수 있다.</summary>
    internal string LooksNote(IReadOnlyList<PremiseCandidate> premises, IReadOnlyDictionary<string, SceneLine> lines)
    {
        var owned = Owned();
        var left = lines.Where(l => l.Value.NudeOrSex).Select(l => (l.Key, Issues: LineIssues.Of(l.Value.En, owned)))
            .Concat(premises.Select(p => (Key: "", Issues: LineIssues.Of(p.En, owned))))
            .Where(l => l.Issues.Looks.Count > 0 || l.Issues.Clothing.Count > 0)
            .ToList();
        var ids = left.Where(l => l.Key.Length > 0).Select(l => l.Key).ToHashSet(StringComparer.Ordinal);
        var cards = Document.Meta.SceneLinks
            .Where(l => ids.Contains(l.ImageId))
            .Select(l => SceneLinks.Resolve(Document.Recipe, l))
            .OfType<Core.Models.AlternativeGroup>()
            .Distinct()
            .Select(g => g.Label.Length > 0 ? g.Label : "(이름 없음)")
            .ToList();
        var parts = new List<string>();
        if (left.Any(l => l.Key.Length == 0)) parts.Add("전제");
        if (cards.Count > 0) parts.Add($"장면 카드 {cards.Count}장({string.Join(", ", cards.Take(3))}{(cards.Count > 3 ? " 외" : "")})");
        if (parts.Count == 0) return "";
        bool looks = left.Any(l => l.Issues.Looks.Count > 0), clothing = left.Any(l => l.Issues.Clothing.Count > 0);
        var what = looks && clothing ? "생김새(머리 · 눈 · 몸 특징) · 옷 이름이" : looks ? "생김새(머리 · 눈 · 몸 특징)가" : "옷 이름이";
        return $" {what} 남은 곳: {string.Join(" · ", parts)} — 확인해 주세요([모두에 요청…]의 줄: '남은 생김새'로 한꺼번에 고칠 수 있습니다).";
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
            choice = SentenceReviewWindow.Ask(OwnerWindow, PicturesReviewOf(text, pages, session, offAsStory.Count));
        }
        if (_closed) return;
        if (choice is null)
        {
            if (stored > 0) Commit("그림 읽기");
            StatusText = (!any ? "장면 카드에 연결된 그림이 없어 문장을 만들지 않았습니다(읽은 결과는 남겨 두어 다음에는 빠릅니다)." : NotInserted) + missingNote;
            ReportFailures(failures);
            return;
        }

        _main.SceneSentenceWeight = choice.LineWeight;
        var plan = new SentencePlan(Array.Empty<PremiseCandidate>(), choice.Lines, choice.TurnOff)
        {
            ClearPremises = true,
            LineWeight = choice.LineWeight,
            Overwrite = choice.Edited,
            EnableImageIds = choice.TurnOnStoryCards ? offAsStory.Except(choice.LeftOut).ToHashSet(StringComparer.Ordinal) : new HashSet<string>(),
        };
        var result = SentenceAssembler.Apply(Document.Recipe, Document.Meta, plan);
        MarkEdited(choice, text.Edited);
        Commit("문장 분석");
        var summary = $"그림마다 한 문장씩 {result.LinesPlaced}장에 넣었습니다" + KeptNote(result, choice.LineWeight);
        if (result.CardsEnabled > 0) summary += $" · 카드 {result.CardsEnabled}장을 다시 켰습니다";
        if (result.CardsDisabled > 0) summary += $" · 뺀 그림의 카드 {result.CardsDisabled}장을 껐습니다";
        if (result.PremisesRemoved > 0) summary += $" · 전에 넣은 전제 {result.PremisesRemoved}개를 뺐습니다";
        if (result.PremisesLeft > 0) summary += $" · 직접 고치거나 넣은 전제 {result.PremisesLeft}개는 남아 모든 그림에 붙습니다(필요 없으면 지우세요)";
        StatusText = summary + "." + missingNote;
        ReportFailures(failures);
    }

    /// <summary>서로 다른 그림의 확인 창에 줄 것(점검도 연다). <paramref name="storyCardsOff"/>: 지난번 이야기 쪽으로 꺼진 것으로 보이는 카드 수.</summary>
    internal ReviewSetup PicturesReviewOf(TextResult text, IReadOnlyList<PageNote> pages, FixSession session, int storyCardsOff = 0)
    {
        var host = ReviewHost(session, pages, story: false, direct: text.Direct, seen: text.Seen, unseen: text.Unseen, leftOut: text.LeftOut);
        return WithRetryChoice(new ReviewSetup(ReviewRows(text.Lines, host, text.Before, text.UnseenFixed, text.LeftOutAdded), ImageFileOf,
            rows => Doubts(rows, text.Unseen, text.LeftOut))
        {
            StoryCardsOff = storyCardsOff,
            OldPremises = Document.Meta.AutoSentences.Count(a => a.ImageId is null && !a.ByUser),
            Session = session,
            LineWeight = _main.SceneSentenceWeight,
            Keep = state => KeepReview(ImagesKind.Separate, null, text.Edited, state, text.Direct, text.Seen, text.Unseen, text.LeftOut),
        }, host);
    }

    // ───────────── 지난 결과 ─────────────

    private Task _analysisWrite = Task.CompletedTask;

    private static SavedAnalysis Saved(ImagesKind kind, TextResult text) =>
        new(kind, DateTime.Now, text.Facts, text.Premises, new Dictionary<string, SceneLine>(text.Lines, StringComparer.Ordinal), text.LinesPremise)
        {
            Edited = text.Edited.ToList(),
            Direct = text.Direct,
            Seen = text.Seen,
            Unseen = text.Unseen,
            LeftOut = text.LeftOut,
        };

    /// <summary>지난 결과로 남긴다: 문서(되돌리기와 상관없이)와 레시피 폴더의 파일(레시피를 저장하지 않아도 다음에 열리게). 파일은 뒤에서 차례로 쓴다.</summary>
    internal void KeepAnalysis(SavedAnalysis saved)
    {
        Document.Meta.LastAnalysis = saved;
        var (root, id) = (AppPaths.WorkbenchDir, Document.Recipe.Id);
        _analysisWrite = _analysisWrite.ContinueWith(_ =>
        {
            try { WorkbenchStore.SaveAnalysis(root, id, saved); }
            catch (Exception ex) { AppLog.Exception("지난 문장 분석 저장 실패", ex); }
        }, TaskScheduler.Default);
    }

    /// <summary>쓰고 있는 지난 결과 파일이 끝나길 기다린다(점검 · 닫기 전).</summary>
    internal void WaitForAnalysisWrite() => _analysisWrite.Wait();

    /// <summary>확인 창을 닫을 때(넣기 · 취소): 창의 지금 글로 지난 결과를 바꾼다. 맞대보기가 짚은 곳(<paramref name="unseen"/>)은 남은 줄 것만 그대로 —
    /// 다시 열면 그때의 글에 남은 것만 보인다.</summary>
    private void KeepReview(ImagesKind kind, StoryFacts? facts, IReadOnlySet<string> before, ReviewState state, bool direct = false, bool seen = false,
        IReadOnlyDictionary<string, IReadOnlyList<string>>? unseen = null, IReadOnlyDictionary<string, IReadOnlyList<string>>? leftOut = null)
    {
        var edited = before.Concat(state.Edited).Where(state.Lines.ContainsKey).Distinct(StringComparer.Ordinal).ToList();
        Dictionary<string, IReadOnlyList<string>> Kept(IReadOnlyDictionary<string, IReadOnlyList<string>>? of) =>
            (of ?? new Dictionary<string, IReadOnlyList<string>>()).Where(u => state.Lines.ContainsKey(u.Key)).ToDictionary(u => u.Key, u => u.Value, StringComparer.Ordinal);
        KeepAnalysis(new SavedAnalysis(kind, DateTime.Now, facts, state.Premises, state.Lines, state.LinesPremise)
            { Edited = edited, Direct = direct, Seen = seen, Unseen = Kept(unseen), LeftOut = Kept(leftOut) });
    }

    /// <summary>지난 결과를 지금 문서에 맞춰: 지금 없는 그림은 뺀다(<c>Dropped</c>). 남은 그림도 전제도 없으면 null.</summary>
    internal (ImagesKind Kind, TextResult Text, List<PageNote> Pages, int Dropped)? LastAnalysisOf()
    {
        if (Document.Meta.LastAnalysis is not { } saved) return null;
        var images = Document.Meta.Images.ToDictionary(i => i.Id, StringComparer.Ordinal);
        var lines = saved.Lines.Where(l => images.ContainsKey(l.Key)).ToDictionary(l => l.Key, l => l.Value, StringComparer.Ordinal);
        if (lines.Count == 0 && saved.Premises.Count == 0) return null;
        // JoyCaption만으로 받은 것은 읽은 내용 없이도 줄이 있다([다시 받기]는 그림을 다시 본다)
        var pages = lines.Keys.Select(id => images[id]).Where(i => saved.Direct || i.Reading is not null)
            .OrderBy(i => i.DisplayName, Comparer<string>.Create(PageOrder.Compare))
            .Select(i => new PageNote(i.Id, i.DisplayName, i.Reading ?? new ImageReading()))
            .ToList();
        var text = new TextResult(saved.Facts, saved.Premises, lines)
        {
            LinesPremise = saved.LinesPremise,
            Edited = saved.Edited.Where(lines.ContainsKey).ToHashSet(StringComparer.Ordinal),
            Direct = saved.Direct,
            Seen = saved.Seen,
            Unseen = saved.Unseen.Where(u => lines.ContainsKey(u.Key)).ToDictionary(u => u.Key, u => u.Value, StringComparer.Ordinal),
            LeftOut = saved.LeftOut.Where(u => lines.ContainsKey(u.Key)).ToDictionary(u => u.Key, u => u.Value, StringComparer.Ordinal),
        };
        return (saved.Kind, text, pages, saved.Lines.Count - lines.Count);
    }

    /// <summary>[지난 결과로 창 열기]: 모델을 돌리지 않고 지난 확인 창을 연다. 창 안의 [다시 받기] · 말로 고치기만 그때 모델을 켠다.</summary>
    private async Task ReopenAsync((ImagesKind Kind, TextResult Text, List<PageNote> Pages, int Dropped) last)
    {
        var note = last.Dropped > 0 ? $" 지난 결과 중 지금 없는 그림 {last.Dropped}장은 뺐습니다." : "";
        if (last.Kind == ImagesKind.Separate) await InsertPicturesAsync(last.Text, last.Pages, 0, [], note);
        else await InsertAsync(last.Text, last.Pages, 0, [], note);
    }

    private static string MissingNote(IReadOnlyList<AnalyzedImage> missing)
    {
        if (missing.Count == 0) return "";
        var names = string.Join(", ", missing.Take(MaxListedMissing).Select(i => i.DisplayName))
                    + (missing.Count > MaxListedMissing ? $" 외 {missing.Count - MaxListedMissing}장" : "");
        return $" 원본이 없어 읽지 못한 이미지 {missing.Count}장: {names}.";
    }
}
