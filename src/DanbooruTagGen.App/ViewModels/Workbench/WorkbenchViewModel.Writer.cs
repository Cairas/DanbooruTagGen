using System.Windows;
using CommunityToolkit.Mvvm.Input;
using DanbooruTagGen.App.Services;
using DanbooruTagGen.App.Views;
using DanbooruTagGen.App.Views.Workbench;
using DanbooruTagGen.Core.Meaning;
using DanbooruTagGen.Core.Models;
using DanbooruTagGen.Core.Workbench;
using DanbooruTagGen.Core.Workbench.Reading;
using DanbooruTagGen.Core.Workbench.Writing;
using DanbooruTagGen.Llm;

namespace DanbooruTagGen.App.ViewModels.Workbench;

/// <summary>[문장 만들기…]: 말로 요청하면 로컬 언어 모델이 문장 후보를 만들고, 체크한 것을 고른 자리에 넣는다.
/// 창이 열려 있는 동안 글 모델 서버 하나를 켜 둔다(<see cref="WarmSession"/>) — 처음만 수십 초, 그 뒤 요청은 몇 초. 창을 닫으면 내린다.</summary>
public sealed partial class WorkbenchViewModel
{
    /// <summary>창이 열려 있는 동안 대화 상자의 주인(메모리 부족·복구 창이 문장 만들기 창 위에 뜨게).</summary>
    private Window? _writerWindow;

    /// <summary>창이 열려 있는 동안 쓰는 뜻 비교(없거나 받지 않았으면 null — 뜻이 같은 후보 표시만 빠진다).</summary>
    private IMeaning? _writerMeaning;

    [RelayCommand]
    private Task WriteSentences() => OpenWriterAsync(null);

    /// <summary>장면 카드 ⋯ 메뉴에서: 그 카드가 넣을 자리.</summary>
    internal Task WriteSentencesForCard(int slotIndex, int groupIndex) =>
        Document.Recipe.Slots.ElementAtOrDefault(slotIndex) is AlternativeSlot bundle && groupIndex >= 0 && groupIndex < bundle.Groups.Count
            ? OpenWriterAsync(new WriteToCard(bundle.Groups[groupIndex]))
            : Task.CompletedTask;

    /// <summary>장면 카드 ⋯ 메뉴 "이 장면 넓히기…": 같은 순간의 형제 카드를 만든다.</summary>
    internal Task SpreadCardScene(int slotIndex, int groupIndex) =>
        Document.Recipe.Slots.ElementAtOrDefault(slotIndex) is AlternativeSlot bundle && groupIndex >= 0 && groupIndex < bundle.Groups.Count
            ? OpenWriterAsync(new SpreadCard(bundle, bundle.Groups[groupIndex]))
            : Task.CompletedTask;

    /// <summary>변주 축의 [+ 문장…]에서: 그 축이 넣을 자리(전제 축이면 전제).</summary>
    internal Task WriteSentencesForAxis(int slotIndex) =>
        Document.Recipe.Slots.ElementAtOrDefault(slotIndex) is RandomPoolSlot axis
            ? OpenWriterAsync(axis.Label == SentenceAssembler.PremiseLabel ? new WriteToPremise() : new WriteToAxis(axis))
            : Task.CompletedTask;

    /// <param name="suggest">툴바 [표현 제안…]: 창이 뜨면 바로 제안 창을 연다(같은 모델 — 두 번 켜지 않게).</param>
    internal async Task OpenWriterAsync(WriterTarget? preset, bool suggest = false)
    {
        if (IsAnalyzing) { StatusText = "분석 중에는 문장 만들기를 열 수 없습니다. 끝난 뒤에 하세요."; return; }
        if (!LlmSetupDialog.EnsureReady(OwnerWindow, _llm)) { StatusText = "언어 모델이 준비되지 않아 문장 만들기를 열지 않았습니다."; return; }

        var meaning = _main.Meaning is { } m && MeaningSetupDialog.OfferOnce(OwnerWindow, m, "문장 만들기의 '뜻이 거의 같은 후보' 표시") ? m : null;

        SentenceWriterWindow? window = null;
        var status = new Progress<string>(s => window?.ShowModelProgress(s));
        var session = ModelCalls.NewSession(_llm, status);
        var warm = new CancellationTokenSource();
        WriterLog.Append($"open recipe={Document.Recipe.Name} meaning={(meaning is null ? "off" : "on")}");
        try
        {
            _writerMeaning = meaning;
            if (meaning is not null) _ = PrewarmMeaningAsync(meaning, WriterContexts.For(Document.Recipe, new WriteToNewAxis()).Existing, warm.Token);
            window = new SentenceWriterWindow(new WriterHost(this, session), preset) { Owner = OwnerWindow, InstructionStore = _main.FixInstructions, SuggestOnOpen = suggest };
            _writerWindow = window;
            window.ShowDialog();
            await window.Pending;   // 하던 요청이 멈출 때까지 — 그 뒤에 서버를 내린다
        }
        finally
        {
            warm.Cancel();
            _writerMeaning = null;
            _writerWindow = null;
            await session.DisposeAsync();
            WriterLog.Append("close");
        }
    }

    /// <summary>레시피 문장의 뜻을 미리 물어 둔다(CPU, 앱이 기억) — 첫 후보 묶음이 이것을 기다리지 않게.</summary>
    private static async Task PrewarmMeaningAsync(IMeaning meaning, IReadOnlyList<string> sentences, CancellationToken ct)
    {
        if (sentences.Count == 0) return;
        try { await meaning.EmbedAsync(sentences, MeaningKind.Compare, ct); }
        catch (OperationCanceledException) { /* 창을 닫았다 */ }
    }

    /// <summary>넣을 자리 목록: 새 변주 축(기본) / 전제 / 묶음마다 새 장면 카드와 각 카드 / 전제 축을 뺀 변주 축.</summary>
    private List<WriterTargetOption> WriterTargets()
    {
        var options = new List<WriterTargetOption>
        {
            new("새 변주 축 (랜덤 풀 — 줄마다 하나)", new WriteToNewAxis()),
            new("전제", new WriteToPremise()),
        };
        foreach (var bundle in Document.Recipe.Slots.OfType<AlternativeSlot>())
        {
            var name = NameOr(bundle.Label, "장면 묶음");
            options.Add(new($"새 장면 카드 — {name}", new WriteToNewCard(bundle)));
            foreach (var card in bundle.Groups)
                options.Add(new($"장면 카드 — {name} › {NameOr(card.Label, "(이름 없음)")}", new WriteToCard(card)));
            foreach (var card in bundle.Groups)
                options.Add(new($"장면 넓히기 — {name} › {NameOr(card.Label, "(이름 없음)")}", new SpreadCard(bundle, card)));
        }
        foreach (var axis in Document.Recipe.Slots.OfType<RandomPoolSlot>().Where(s => s.Label != SentenceAssembler.PremiseLabel))
            options.Add(new($"변주 축 — {NameOr(axis.Label, "(이름 없음)")}", new WriteToAxis(axis)));
        return options;
    }

    private static string NameOr(string label, string fallback) => label.Trim().Length > 0 ? label.Trim() : fallback;

    /// <summary>모델 호출 하나(<see cref="ModelCalls"/>): 실패는 한국어 한 줄로 돌아오고 창은 받아 둔 후보를 그대로 둔다.</summary>
    private Task<WriterCall<T>> CallWriterAsync<T>(WarmSession session, Func<SentenceWriter, CancellationToken, Task<T>> work, CancellationToken ct)
        where T : class =>
        new ModelCalls(_llm, session, () => _writerWindow ?? OwnerWindow, "문장 만들기")
            .RunAsync((chat, token) => work(new SentenceWriter(chat, WriterLog.Append, _writerMeaning), token), ct);

    /// <summary>체크한 문장을 넣는다(되돌리기 한 번). 새 축에 넣었으면 다음 자리는 만든 그 축.
    /// 상태 줄에 자리 이름을 밝힌다 — 새 장면 카드는 묶음 맨 끝에 붙어 못 찾기 쉬웠다(사용자 시험).</summary>
    private WriterInserted InsertWritten(WriterTarget target, IReadOnlyList<Written> sentences, double weight)
    {
        var before = Document.Recipe.Slots.ToList();
        var place = PlaceOf(target);
        var result = SentenceInsert.Apply(Document.Recipe, Document.Meta, target, sentences, weight);
        if (target is WriteToPremise) weight = SentenceAssembler.PremiseWeight;   // 전제는 고른 세기와 상관없이 1.3
        int skipped = sentences.Count - result.Placed;
        if (result.Placed == 0)
        {
            WriterLog.Append($"insert 0 into {place}: all {sentences.Count} already there");
            return new WriterInserted($"{place}에 이미 있는 문장이라 넣은 것이 없습니다.", target);
        }
        if (result.ShiftedFrom is { } at) ShiftViewState(at, +1);
        if (target is SpreadCard moved)
        {
            int slot = Document.Recipe.Slots.IndexOf(moved.Bundle);
            _expandedRows.RemoveWhere(r => r.Slot == slot);   // 형제 카드가 끼어 카드 번호가 밀렸다
        }
        Commit("문장 만들기");

        var next = target is WriteToNewAxis && Document.Recipe.Slots.OfType<RandomPoolSlot>().FirstOrDefault(s => !before.Contains(s)) is { } created
            ? new WriteToAxis(created)
            : target;
        if (target is WriteToNewAxis) place = PlaceOf(next);
        var strength = SentenceStrength.Format(weight);
        WriterLog.Append($"insert {result.Placed} into {place} at {strength}" + (skipped > 0 ? $" ({skipped} already there)" : ""));
        var status = $"{place}에 문장 {result.Placed}개를 넣었습니다(세기 {strength})" + (skipped > 0 ? $" — {skipped}개는 이미 있어 건너뜀" : "") +
                     ". 창을 닫은 뒤 Ctrl+Z 한 번으로 되돌립니다.";
        // 형제 카드만큼 그 장면이 자주 나온다 — 자동으로 맞추지 않고 알린다(설계 판단 2)
        if (target is SpreadCard spread)
            status += $" '{SentenceInsert.BaseLabel(spread.Card.Label)}' 장면이 이제 카드 {SentenceInsert.FamilyOf(spread.Bundle, spread.Card).Count}장입니다 — " +
                      "다른 장면보다 그만큼 자주 나옵니다. 비중(−/+)으로 맞출 수 있습니다.";
        StatusText = status;
        return new WriterInserted(status, next);
    }

    /// <summary>공용 풀 뒤에 추가하고 바로 저장한다(사용자 요청 2026-12-12). 레시피를 바꾸지 않아 되돌리기(Ctrl+Z) 대신 빼는 일을 돌려준다.</summary>
    /// <param name="isNewCopy">제공 풀을 복사한 것이라 아직 풀 목록에 없다 — 처음 넣는 지금 목록에 올린다.</param>
    private WriterInserted InsertIntoPool(WriteToPool target, IReadOnlyList<Written> sentences, double weight, bool isNewCopy)
    {
        var pool = target.Pool;
        var place = PlaceOf(target);
        if (!isNewCopy && !_main.Pools.Contains(pool))
            return new WriterInserted($"{place}이 지워졌거나 바뀌었습니다 — 자리를 다시 골라 주세요.", target);
        var placed = PoolAppend.Add(pool, sentences.Select(s => s.Text).ToList(), weight);
        if (placed.Count == 0)
        {
            WriterLog.Append($"insert 0 into {place}: all {sentences.Count} already there");
            return new WriterInserted($"{place}에 이미 있는 문장이라 넣은 것이 없습니다.", target);
        }
        if (isNewCopy)
        {
            _main.Pools.Add(pool);
            _main.PoolLibrary.AddExistingPool(pool);
        }
        _main.SavePoolEdit(pool);

        int skipped = sentences.Count - placed.Count;
        var strength = SentenceStrength.Format(weight);
        WriterLog.Append($"insert {placed.Count} into {place} at {strength}" + (skipped > 0 ? $" ({skipped} already there)" : ""));
        var status = $"{place}에 문장 {placed.Count}개를 추가하고 저장했습니다(세기 {strength}, 모두 {pool.Candidates.Count}개)" +
                     (skipped > 0 ? $" — {skipped}개는 이미 있어 건너뜀" : "") + ". 공용 풀은 Ctrl+Z로 되돌려지지 않습니다.";
        StatusText = status;
        return new WriterInserted(status, target, () =>
        {
            if (!_main.Pools.Contains(pool)) return $"{place}이 지워졌거나 바뀌어 뺄 것이 없습니다.";
            int removed = PoolAppend.Remove(pool, placed);
            _main.SavePoolEdit(pool);
            WriterLog.Append($"took back {removed}/{placed.Count} from {place}");
            return StatusText = $"{place}에서 방금 추가한 {removed}개를 뺐습니다" +
                                (removed < placed.Count ? $"({placed.Count - removed}개는 그사이 바뀌어 그대로 둠)" : "") + ".";
        });
    }

    /// <summary>컨셉 바탕(설계 2026-12-29 AG): 맡은 칸(축 · 공용 풀 자리면 지금 쓰는 축은 뺀다 — <see cref="ConceptBase.AxesBeingWritten"/>) · 그림 카드 / 글 카드 수. 화면 스레드에서.
    /// <paramref name="now"/>: 여러 줄을 준비할 때 한 번 잡아 둔 값(짐작은 그림을 다 훑는다 — 줄마다 다시 하지 않게).</summary>
    internal ConceptBase BaseFor(WriterTarget? target, PartsNow? now = null)
    {
        var ctx = now?.Ctx ?? Context;
        var parts = now?.Parts ?? ConceptParts.For(Document.Recipe, Document.Meta, ctx);
        var owned = WorkbenchWarnings.SentenceElsewhere(Document.Recipe, parts, ctx, ConceptBase.AxesBeingWritten(Document.Recipe, target));
        var (pictures, written) = ConceptBase.CountCards(Document.Recipe, Document.Meta);
        return new ConceptBase(owned, pictures, written);
    }

    /// <summary>그 자리의 맥락에 컨셉 바탕을 실은 것.</summary>
    internal WriterContext WriterContextFor(WriterTarget target, bool showConcept, PartsNow? now = null) =>
        WriterContexts.For(Document.Recipe, target, showConcept, BaseFor(target, now));

    /// <summary>창의 [여러 방향으로]에 쓸 방향과 뺀 방향(설계 2026-12-29 AG).</summary>
    internal WriterDirectionPlan DirectionsFor(WriterTarget target)
    {
        var basis = BaseFor(target);
        return new(WriterDirections.For(target, basis), WriterDirections.Skipped(target, basis));
    }

    /// <summary>후보 옆 표시의 준비물(설계 2026-12-29 AH B). <see cref="Cards"/>: 켜진 장면 카드(레시피 순서)와 기억해 둔 자세 · 장소(없으면 null — 읽을 것).
    /// <see cref="Candidates"/>: 후보마다 읽을 조각(빈 글은 읽지 않는다).</summary>
    internal sealed record ClashPrep(bool ForAxis, bool PoseOwned, IReadOnlyList<(LinePart Scene, SceneLabel? Kept)> Cards,
        IReadOnlyList<LinePart> Candidates, string RecipeId)
    {
        /// <summary>기억이 없는 카드(같은 글은 한 장만).</summary>
        public IReadOnlyList<LinePart> Unread { get; } = Cards.Where(c => c.Kept is null).Select(c => c.Scene).DistinctBy(s => s.Text).ToList();

        /// <summary>읽을 후보(빈 글 · 같은 글은 빼고).</summary>
        public IReadOnlyList<LinePart> CandidatesToRead { get; } = Candidates.Where(c => c.Text.Length > 0).Distinct().ToList();

        /// <summary>모델에게 읽힐 것: 기억이 없는 카드, 그다음 후보.</summary>
        public IReadOnlyList<LinePart> ToRead => [.. Unread, .. CandidatesToRead];
    }

    private const string CandidateWhere = "후보";

    /// <summary>기억이 없는 카드를 한 번에 읽는 수 — 묶음마다 기억해 두어, 수백 장 도중에 멈추거나 모델이 꺼져도 읽은 만큼은 남는다.</summary>
    internal const int ClashCardChunk = 40;

    /// <summary>후보 옆 표시 준비(화면 스레드). 축 · 새 축 · 공용 풀 자리는 켜진 장면 카드와, 어느 자리든 켜진 자세 · 체위 축(쓰는 축 자신은 빼고)과 견준다.
    /// 견줄 것이 없으면(전제, 카드 자리인데 자세 축이 없음, 카드도 자세 축도 없음) null — 모델을 부르지 않는다.</summary>
    internal ClashPrep? PrepareClash(WriterTarget target, IReadOnlyList<string> candidates)
    {
        if (target is WriteToPremise || candidates.All(c => c.Length == 0)) return null;
        bool forAxis = target is WriteToAxis or WriteToNewAxis or WriteToPool;
        var ctx = Context;
        var visual = WorkbenchWarnings.VisualElsewhere(Document.Recipe, ctx, ConceptBase.AxesBeingWritten(Document.Recipe, target));
        bool poseOwned = (visual & (Elsewhere.Pose | Elsewhere.Position)) != 0;
        var cards = new List<(LinePart, SceneLabel?)>();
        if (forAxis)
        {
            var kept = Document.Meta.SceneLabels;
            foreach (var scene in CoherenceCheck.Plan(Document.Recipe, ctx.PoolsById, []).Scenes)
                cards.Add((scene, kept.TryGetValue(scene.Text, out var label) ? label : null));
        }
        if (!poseOwned && cards.Count == 0) return null;
        return new ClashPrep(forAxis, poseOwned, cards, candidates.Select(c => new LinePart(CandidateWhere, c)).ToList(), Document.Recipe.Id);
    }

    /// <summary>처음 읽은 카드를 카드의 자세 · 장소 표시와 같은 곳에 기억한다(화면 스레드, 편집 기록 없음 — 같은 컨셉일 때만). 읽은 카드 수.</summary>
    internal int KeepClashCards(ClashPrep prep, SceneReading read)
    {
        var readCards = prep.Unread.Where(read.Labels.ContainsKey).ToDictionary(s => s, s => read.Labels[s]);
        if (readCards.Count > 0 && Document.Recipe.Id == prep.RecipeId) KeepSceneLabels(readCards);
        return readCards.Count;
    }

    /// <summary>읽은 것으로 후보마다 표시를 매긴다(화면 스레드). 처음 읽은 카드는 기억한다(<see cref="KeepClashCards"/>).</summary>
    internal ClashNotes FinishClash(ClashPrep prep, SceneReading read)
    {
        int readCards = KeepClashCards(prep, read);
        var readByText = prep.Unread.Where(read.Labels.ContainsKey).ToDictionary(s => s.Text, s => read.Labels[s], StringComparer.Ordinal);
        var known = prep.Cards
            .Select(c => (c.Scene.Where, Label: c.Kept ?? readByText.GetValueOrDefault(c.Scene.Text)))
            .Where(c => c.Label is not null).Select(c => (c.Where, c.Label!)).ToList();
        var notes = prep.Candidates
            .Select(c => c.Text.Length > 0 && read.Labels.TryGetValue(c, out var label) ? CandidateClash.Note(label, known, prep.ForAxis, prep.PoseOwned) : null)
            .ToList();
        var asked = prep.CandidatesToRead;
        int marked = notes.Count(n => n is not null);
        int unreadCards = prep.Unread.Count - readCards;
        WriterLog.Append($"clash marked {marked}/{asked.Count}, cards known {known.Count}/{prep.Cards.Count} (read {readCards}/{prep.Unread.Count}), pose axis {(prep.PoseOwned ? "on" : "off")}");
        return new ClashNotes(notes, CandidateClash.Summary(asked.Count, marked, unreadCards, asked.Count(c => !read.Labels.ContainsKey(c))));
    }

    /// <summary>상태 줄·기록에 쓰는 자리 이름.</summary>
    private string PlaceOf(WriterTarget target) => target switch
    {
        WriteToPremise => "'전제'",
        WriteToCard card => $"'{BundleNameOf(card.Group)} › {NameOr(card.Group.Label, "(이름 없음)")}' 카드",
        WriteToNewCard bundle => $"'{NameOr(bundle.Bundle.Label, "장면 묶음")}' 묶음 맨 끝의 새 카드",
        WriteToAxis axis => $"'변주 › {NameOr(axis.Axis.Label, "(이름 없음)")}' 축",
        WriteToPool pool => $"공용 풀 '{NameOr(pool.Pool.Name, "(이름 없음)")}'",
        SpreadCard spread => $"'{NameOr(spread.Bundle.Label, "장면 묶음")} › {NameOr(spread.Card.Label, "(이름 없음)")}' 바로 뒤의 형제 카드",
        _ => "새 변주 축",
    };

    private string BundleNameOf(AlternativeGroup group) =>
        NameOr(Document.Recipe.Slots.OfType<AlternativeSlot>().FirstOrDefault(b => b.Groups.Contains(group))?.Label ?? "", "장면 묶음");

    /// <summary>창이 작업대에 맡기는 일. 맥락은 부를 때마다 지금 레시피에서 만든다.</summary>
    private sealed class WriterHost(WorkbenchViewModel owner, WarmSession session) : ISentenceWriterHost
    {
        public bool IsModelOn => session.IsRunning;

        public DateTime? ModelReadyAt => session.ReadyAt;

        /// <summary>이 창에서 고른 공용 풀(창을 닫을 때까지 자리 목록에 남는다). <c>CopiedFrom</c>: 제공 풀을 복사한 것이면 그 풀의 id.</summary>
        private readonly List<(Pool Pool, string? CopiedFrom)> _pools = new();

        public IReadOnlyList<WriterTargetOption> Targets()
        {
            var options = owner.WriterTargets();
            foreach (var (pool, _) in _pools)
                options.Add(new($"공용 풀 — {NameOr(pool.Name, "(이름 없음)")}", new WriteToPool(pool)));
            options.Add(new("공용 풀에 추가…", null));
            return options;
        }

        public WriterTarget? ChoosePool()
        {
            if (owner.PickPool("추가할 공용 풀 고르기", "고르기", owner._writerWindow) is not { } pool) return null;
            if (_pools.FirstOrDefault(p => p.Pool == pool || p.CopiedFrom == pool.Id) is { Pool: { } known }) return new WriteToPool(known);
            string? copiedFrom = null;
            if (owner._main.IsBundled(pool.Id))
            {
                if (!owner._main.AskCopyBundledPool(owner._writerWindow, pool, "추가")) return null;
                (copiedFrom, pool) = (pool.Id, PoolAppend.CopyOf(pool, owner._main.Pools));
            }
            _pools.Add((pool, copiedFrom));
            return new WriteToPool(pool);
        }

        public WriterDirectionPlan DirectionsFor(WriterTarget target) => owner.DirectionsFor(target);

        public async Task<WriterCall<ClashNotes>> ClashNotesAsync(WriterTarget target, IReadOnlyList<string> candidates, IProgress<string>? status, CancellationToken ct)
        {
            if (owner.PrepareClash(target, candidates) is not { } prep) return new(null, null);
            WriterLog.Append($"clash {owner.PlaceOf(target)}: candidates={candidates.Count} cards={prep.Cards.Count} unread={prep.Unread.Count}");
            var calls = new ModelCalls(owner._llm, session, () => owner._writerWindow ?? owner.OwnerWindow, "문장 만들기");
            var labels = new Dictionary<LinePart, SceneLabel>();
            int total = prep.ToRead.Count, at = 0;
            // 카드는 묶음마다 읽고 바로 기억한다, 후보는 맨 끝에 한 번
            foreach (var part in prep.Unread.Chunk(ClashCardChunk).Append([.. prep.CandidatesToRead]))
            {
                if (part.Length == 0) continue;
                int from = at;
                var call = await calls.RunAsync((chat, token) =>
                    CoherenceCheck.ReadScenesAsync(chat, part, status, token, s => WriterLog.Append("clash " + s), "장면 자세 읽는 중", from, total), ct);
                if (call.Value is not { } read) return new(null, call.Error);   // 앞 묶음에서 읽은 카드는 이미 기억했다
                foreach (var (scene, label) in read.Labels) labels[scene] = label;
                owner.KeepClashCards(prep, read);
                at += part.Length;
            }
            return new(owner.FinishClash(prep, new SceneReading(labels, new Dictionary<LinePart, string>(), 0)), null);
        }

        public async Task<WriterCall<IdeasResult>> IdeasAsync(IdeaAsk ask, CancellationToken ct)
        {
            var (ctx, axes, labels) = owner.IdeaInputs(ask.Shown.Select(i => i.Label).ToList());
            var call = await owner.CallWriterAsync(session, (writer, token) => writer.IdeasAsync(ctx, axes, labels, ExpressionIdeas.DefaultCount, ask, token), ct);
            // 무엇을 기준으로 제안했는지(설계 2026-12-29 AG) — 창이 상태 줄 끝에 보인다
            return call.Value is { } result ? call with { Value = result with { Basis = ctx.Base.Describe() } } : call;
        }

        public string PoolNote(WriteToPool pool)
        {
            if (IsNewCopy(pool.Pool)) return " 문장을 넣을 때 새 풀로 만듭니다.";
            int users = PoolReferences.FindRecipesUsing(pool.Pool.Id, owner._main.SavedRecipes).Count;
            return users > 0 ? $" 이 풀을 쓰는 레시피 {users}개에도 들어갑니다." : "";
        }

        private bool IsNewCopy(Pool pool) => _pools.Any(p => p.Pool == pool && p.CopiedFrom is not null) && !_added.Contains(pool);

        private readonly HashSet<Pool> _added = new();

        public async Task<WriterBulkResult> CandidatesAsync(string request, WriterTarget target, bool showConcept, bool spread,
            IReadOnlyList<string> shown, int count, IReadOnlyList<string> banned, Action<WriterBatch> onBatch, CancellationToken ct)
        {
            var basis = owner.BaseFor(target);
            var ctx = WriterContexts.For(owner.Document.Recipe, target, showConcept, basis);
            var directions = spread ? WriterDirections.For(target, basis) : null;
            WriterLog.Append($"request {owner.PlaceOf(target)} concept={(ctx.ShowConcept ? "on" : "off")} spread={(directions is null ? "off" : "on")} count={count}{(banned.Count > 0 ? " avoid=" + string.Join("/", banned) : "")}: {request}");
            if (directions is null)
            {
                string? understood = null;
                var result = await WriterBulk.RunAsync(count, shown, async (want, sofar, overused, stop) =>
                {
                    // 묶음마다 세션을 따로 쓴다 — 요청 하나의 제한 시간을 100개 전체가 나눠 쓰지 않게
                    var reply = await owner.CallWriterAsync(session, (writer, token) => writer.CandidatesAsync(request, ctx, sofar, token, want, banned, overused), stop);
                    understood ??= reply.Value?.Understood;
                    return new WriterBulkReply(reply.Value, reply.Error);
                }, onBatch, all => WriterRepeats.Find(all, new[] { understood, request }, banned, ctx.Premises.Append(ctx.Subject)), ct);
                WriterLog.Append($"got {result.Batch.Candidates.Count}/{count}: {result.Stop}");
                return result;
            }
            var call = await owner.CallWriterAsync(session, (writer, token) => writer.SpreadAsync(request, ctx, shown, directions, token), ct);
            if (call.Value is not { } batch)
                return new WriterBulkResult(new WriterBatch([], new Dictionary<DropReason, int>(), WriterFailure.None), WriterBulkStop.Failed, call.Error);
            WriterLog.Append("spread kept: " + string.Join(", ", batch.Candidates.Select(c => c.Direction)) +
                                 "; dropped: " + string.Join(", ", (batch.DroppedDirections ?? Array.Empty<DroppedDirection>()).Select(d => $"{d.Label}({d.Reason})")));
            onBatch(batch);
            return new WriterBulkResult(batch, WriterBulkStop.Done, null);
        }

        public Task<WriterCall<RefineResult>> RefineAsync(WriterCandidate original, string instruction, string request, WriterTarget target, bool showConcept, CancellationToken ct)
        {
            var ctx = owner.WriterContextFor(target, showConcept);
            WriterLog.Append($"refine concept={(ctx.ShowConcept ? "on" : "off")}: {instruction} | {original.En}");
            return owner.CallWriterAsync(session, (writer, token) => writer.RefineAsync(original, instruction, request, ctx, token), ct);
        }

        public async Task<WriterCall<IReadOnlyList<string>>> SynonymsAsync(IReadOnlyList<string> words, IReadOnlyList<string> sentences, CancellationToken ct)
        {
            WriterLog.Append("synonyms for " + string.Join("/", words));
            var call = await owner.CallWriterAsync(session, (writer, token) => writer.SynonymsAsync(words, sentences, token), ct);
            if (call.Value is { } found) WriterLog.Append("synonyms: " + (found.Count > 0 ? string.Join("/", found) : "(none)"));
            return call;
        }

        public WriterInserted Insert(WriterTarget target, IReadOnlyList<Written> sentences, double weight)
        {
            if (target is not WriteToPool pool) return owner.InsertWritten(target, sentences, weight);
            var inserted = owner.InsertIntoPool(pool, sentences, weight, IsNewCopy(pool.Pool));
            if (inserted.TakeBack is not null) _added.Add(pool.Pool);
            return inserted;
        }
    }
}
