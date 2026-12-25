using System.Windows;
using CommunityToolkit.Mvvm.Input;
using DanbooruTagGen.App.Services;
using DanbooruTagGen.App.Views.Workbench;
using DanbooruTagGen.Core.Generation;
using DanbooruTagGen.Core.Meaning;
using DanbooruTagGen.Core.Models;
using DanbooruTagGen.Core.Workbench;

namespace DanbooruTagGen.App.ViewModels.Workbench;

/// <summary>[어긋난 조합 찾기] 한 번의 결과. <see cref="Same"/>: 거의 같은 장면일 수 있는 카드 짝(보지 못했으면 null — 까닭은 <see cref="SameNote"/>).
/// <see cref="MeaningMissing"/>: 뜻 비교 모델을 받지 않아 못 봤다(창이 [받기]를 보인다).</summary>
internal sealed record CoherenceRun(CoherenceResult? Result, string? Stopped, IReadOnlyList<SameScene>? Same = null, string? SameNote = null,
    bool MeaningMissing = false);

/// <summary>다양성 점검(설계 2026-12-08): 보드 경고 줄의 고치기 버튼과 [다양성 점검] 보고서 창. 판정과 글은 Core <see cref="VarietyCheck"/>.</summary>
public sealed partial class WorkbenchViewModel
{
    private VarietyWindow? _varietyWindow;

    /// <summary>보드에서 보여 줄 자리가 생겼다 — 뷰가 <see cref="TakePendingReveal"/>로 받아 그리로 스크롤하고 잠깐 테두리를 칠한다.</summary>
    public event Action? RevealRequested;

    private object? _pendingReveal;

    /// <summary>보여 줄 자리(카드 · 축 줄 · 고정 줄 VM)를 꺼낸다. 탭을 막 바꿔 보드가 아직 안 떴으면 뷰가 뜰 때 꺼낸다.</summary>
    internal object? TakePendingReveal()
    {
        var target = _pendingReveal;
        _pendingReveal = null;
        return target;
    }

    /// <summary>어긋난 조합 결과에서 그 조각의 자리로 간다(사용자 승인 2026-12-11): 작업대 탭으로 바꾸고, 태그 거르기에 가려진 카드면 거르기를 푼다.
    /// 확인한 뒤 고쳐져 그 자리에 다른 것이 있으면(출처 이름이 다르면) false.</summary>
    internal bool Reveal(LinePart part)
    {
        var slots = Document.Recipe.Slots;
        if (part.Slot < 0 || part.Slot >= slots.Count) return false;
        object? target = slots[part.Slot] switch
        {
            AlternativeSlot bundle when part.Card >= 0 && part.Card < bundle.Groups.Count
                && CoherenceCheck.CardWhere(bundle, bundle.Groups[part.Card]) == part.Where => ShownCard(part.Slot, part.Card),
            RandomPoolSlot axis when part.Card < 0 && CoherenceCheck.AxisWhere(axis.Label) == part.Where
                => Axes.FirstOrDefault(a => a.SlotIndex == part.Slot),
            _ => null,
        };
        if (target is null) return false;
        _pendingReveal = target;
        _main.SelectedTabIndex = MainViewModel.WorkbenchTabIndex;
        RevealRequested?.Invoke();
        return true;
    }

    private SceneCardViewModel? ShownCard(int slotIndex, int groupIndex)
    {
        if (SceneBundles.FirstOrDefault(b => b.SlotIndex == slotIndex) is not { } bundle) return null;
        var card = bundle.Cards.FirstOrDefault(c => c.GroupIndex == groupIndex);
        if (card is not null && !bundle.VisibleCards.Contains(card)) bundle.ShowAll();
        return card;
    }

    /// <summary>[다양성 점검]: 보고서 창을 연다(하나만). 이미 열려 있으면 앞으로 가져와 지금 레시피로 다시 잰다.</summary>
    internal void OpenVarietyCheck()
    {
        if (_varietyWindow is { } open)
        {
            if (open.WindowState == WindowState.Minimized) open.WindowState = WindowState.Normal;
            open.Activate();
            _ = open.MeasureAsync();
            return;
        }
        var window = new VarietyWindow(this, OwnerWindow);
        window.Closed += (_, _) => _varietyWindow = null;
        _varietyWindow = window;
        window.Show();
    }

    /// <summary>지금 레시피의 복사본으로 천 줄을 뽑아 잰다(백그라운드). 생성 검증 실패는 그대로 올린다.</summary>
    internal Task<VarietyReport> MeasureVarietyAsync(CancellationToken ct)
    {
        var recipe = WorkbenchDocument.Clone(Document.Recipe);
        var pools = _main.Pools.ToDictionary(x => x.Id);
        var options = _main.Generation?.SnapshotOptions() ?? new GenerationOptions();
        var conflicts = _main.Conflicts;
        var tagInfo = _main.TagInfo;
        return Task.Run(() => VarietyCheck.Measure(recipe, pools, options, conflicts, tagInfo, ct: ct), ct);
    }

    /// <summary>[어긋난 조합 찾기]에서 고를 수 있는 축(지금 레시피). 창이 고르기 칸을 만든다.</summary>
    internal IReadOnlyList<AxisChoice> CoherenceAxes() =>
        CoherenceCheck.Axes(Document.Recipe, _main.Pools.ToDictionary(x => x.Id), _main.TagInfo);

    /// <summary>고른 축으로 물어볼 범위(지금 레시피). 창이 누르기 전에 짝 수 · 질문 수를 보인다.</summary>
    internal CoherencePlan CoherencePlanFor(IEnumerable<int> axisSlots) =>
        CoherenceCheck.Plan(Document.Recipe, _main.Pools.ToDictionary(x => x.Id), axisSlots);

    /// <summary>괜찮다고 해 둔 짝(이 레시피의 부가 정보 — 되돌리기 · 저장을 따른다).</summary>
    internal IReadOnlySet<string> ClashOk => Document.Meta.ClashOk;

    /// <summary>[괜찮음]: 이 짝을 기억해 다음 점검에서 묻지 않는다. 편집 하나로 기록한다(되돌릴 수 있다).</summary>
    internal void MarkClashOk(Clash clash)
    {
        if (Document.Meta.ClashOk.Add(CoherenceCheck.OkKey(clash.Scene, clash.Option)))
            Commit("어긋난 조합 하나를 괜찮음으로 표시");
    }

    /// <summary>같이 안 나오게 한 짝의 열쇠(<see cref="CoherenceCheck.OkKey"/>와 같은 꼴) — 다음 점검에서 묻지 않는다.</summary>
    internal IReadOnlySet<string> PairBlockKeys =>
        (Document.Recipe.PairBlocks ?? []).Select(CoherenceCheck.KeyOf).ToHashSet(StringComparer.Ordinal);

    /// <summary>[같이 안 나오게]: 이 짝들이 생성에서 한 줄에 같이 나오지 않게 한다(설계 2026-12-24). 편집 하나로 기록한다(되돌릴 수 있다).
    /// 이미 막은 짝은 겹쳐 넣지 않는다. 돌려준 값: 새로 막은 수.</summary>
    internal int BlockClashes(IEnumerable<Clash> clashes)
    {
        var blocks = Document.Recipe.PairBlocks?.ToList() ?? [];
        int added = 0;
        foreach (var clash in clashes)
        {
            var block = CoherenceCheck.BlockOf(clash.Scene, clash.Option);
            if (blocks.Contains(block)) continue;
            blocks.Add(block);
            added++;
        }
        if (added == 0) return 0;
        Document.Recipe.PairBlocks = blocks;
        Commit(added == 1 ? "어긋난 조합 하나를 같이 안 나오게" : $"어긋난 조합 {added}개를 같이 안 나오게");
        return added;
    }

    /// <summary>막은 짝을 모두 푼다. 저장할 칸도 비워(null) 막은 짝이 없던 레시피와 같은 파일이 된다.</summary>
    internal void ClearPairBlocks()
    {
        if (Document.Recipe.PairBlocks is not { Count: > 0 }) return;
        Document.Recipe.PairBlocks = null;
        Commit("같이 안 나오게 한 짝 모두 풀기");
    }

    /// <summary>거의 같은 장면에서 괜찮다고 해 둔 카드 짝.</summary>
    internal IReadOnlySet<string> SameSceneOk => Document.Meta.SameSceneOk;

    /// <summary>[괜찮음](거의 같은 장면): 이 카드 짝을 기억해 다음 점검에서 띄우지 않는다. 편집 하나로 기록한다.</summary>
    internal void MarkSameSceneOk(SameScene pair)
    {
        if (Document.Meta.SameSceneOk.Add(SameScenes.OkKey(pair.A, pair.B)))
            Commit("거의 같은 장면 짝 하나를 괜찮음으로 표시");
    }

    /// <summary>괜찮음 표시를 모두 지운다(어긋난 조합 · 거의 같은 장면 둘 다 — 다음 점검에서 다시 본다).</summary>
    internal void ClearClashOk()
    {
        if (Document.Meta.ClashOk.Count == 0 && Document.Meta.SameSceneOk.Count == 0) return;
        Document.Meta.ClashOk.Clear();
        Document.Meta.SameSceneOk.Clear();
        Commit("괜찮음 표시 모두 지우기");
    }

    /// <summary>[어긋난 조합 찾기]: 장면 카드마다 고른 축의 후보를 로컬 언어 모델에게 묻는다(설계 2026-12-11).
    /// 카드가 둘 이상이고 뜻 비교 모델이 있으면 거의 같은 장면 카드도 본다(<see cref="SameScenes"/>) — 그 자세 · 장소를 읽으려고
    /// 짝이 모두 괜찮음이어도 모델을 켠다. 카드 글의 뜻은 언어 모델이 도는 동안 CPU에서 함께 구한다.</summary>
    internal async Task<CoherenceRun> CheckCoherenceAsync(IReadOnlyCollection<int> axisSlots, IProgress<string> status, CancellationToken ct)
    {
        if (IsAnalyzing) return new(null, "분석 중에는 할 수 없습니다. 끝난 뒤에 하세요.");
        var plan = CoherencePlanFor(axisSlots);
        if (plan.Scenes.Count == 0) return new(null, "켜진 장면 카드가 없습니다.");
        if (plan.Axes.Count == 0) return new(null, "볼 축을 하나 이상 고르세요.");
        var ok = new HashSet<string>(Document.Meta.ClashOk, StringComparer.Ordinal);
        ok.UnionWith(PairBlockKeys);   // 같이 안 나오게 한 짝도 다시 묻지 않는다
        var questions = CoherenceCheck.Questions(plan, ok);
        bool lookSame = plan.Scenes.Count >= 2;
        var meaning = _main.Meaning is { IsReady: true } m ? m : null;
        bool missing = lookSame && meaning is null;
        var missingNote = missing ? "뜻 비교 모델이 없어 거의 같은 장면 카드는 보지 않았습니다." : null;
        if (questions.Count == 0 && (!lookSame || meaning is null))
            return new(new CoherenceResult(Array.Empty<Clash>(), 0, 0, plan.Pairs), null, null, missingNote, missing);
        if (RunOverride is null && !LlmSetupDialog.EnsureReady(OwnerWindow, _llm)) return new(null, "언어 모델이 준비되지 않았습니다.");
        var recipeId = Document.Recipe.Id;
        WriterLog.Append($"coherence recipe={Document.Recipe.Name} scenes={plan.Scenes.Count} pairs={plan.Pairs} questions={questions.Count} same={(meaning is null ? "off" : "on")}");

        var vectorsTask = lookSame && meaning is not null ? meaning.EmbedAsync(plan.Scenes.Select(s => s.Text).ToList(), MeaningKind.Compare, ct) : null;
        CoherenceResult? result = null;
        var stopped = await RunPhaseAsync(LlmPhase.Text,
            async chat => result = await CoherenceCheck.CheckAsync(chat, plan, ok, status, ct, s => WriterLog.Append("coherence " + s)), status, ct);
        if (result is not null && Document.Recipe.Id == recipeId) KeepSceneLabels(result.Labels);
        if (result is null || vectorsTask is null) return new(result, stopped, null, missingNote, missing);

        var vectors = await vectorsTask;
        if (vectors is null) return new(result, stopped, null, "뜻 비교 모델을 쓰지 못해 거의 같은 장면 카드는 보지 못했습니다.");
        var recipe = Document.Recipe;
        var same = SameScenes.Find(plan.Scenes, vectors, result.Labels, s => SameScenes.FamilyOf(recipe, s), Document.Meta.SameSceneOk);
        WriterLog.Append($"coherence same scenes={same.Count}" + string.Concat(same.Select(p => $"\n  {p.Score:0.000} {p.A.Where} ~ {p.B.Where}")));
        return new(result, stopped, same);
    }

    /// <summary>점검이 읽은 카드마다의 큰 자세 · 장소를 기억해 카드에 보인다(<see cref="WorkbenchMeta.SceneLabels"/>). 편집 기록은 남기지 않는다 —
    /// 레시피를 바꾸지 않는 읽은 결과다. 저장 · 임시 저장에 함께 실린다. 지금 어느 카드에도 없는 글의 것은 지운다.</summary>
    private void KeepSceneLabels(IReadOnlyDictionary<LinePart, SceneLabel> read)
    {
        var texts = new HashSet<string>(Document.Recipe.Slots.OfType<AlternativeSlot>().SelectMany(s => s.Groups).Select(PairText.Card), StringComparer.Ordinal);
        var kept = Document.Meta.SceneLabels;
        var merged = CoherenceCheck.MergeLabels(kept, read, texts);
        if (merged.Count == kept.Count && merged.All(m => kept.TryGetValue(m.Key, out var old) && old == m.Value)) return;
        Document.Meta.SceneLabels = merged;
        Rebuild();
        SaveDraft();
    }

    /// <summary>안내의 고치기 버튼들. 누르면 가이드와 같은 기능을 연다.</summary>
    internal IReadOnlyList<FixButtonViewModel> FixButtons(VarietyHint hint) =>
        hint.Fixes.Select(fix => new FixButtonViewModel(VarietyCheck.LabelOf(fix), new AsyncRelayCommand(() => RunVarietyFix(fix, hint.SlotIndex)))).ToList();

    /// <summary>고치기 버튼 하나. 분석 중이면 상태 줄에 까닭만(가이드와 같은 규칙).</summary>
    internal Task RunVarietyFix(VarietyFix fix, int slotIndex) => fix switch
    {
        VarietyFix.Neighbors => RunGuideAction(GuideAction.WriteNeighbors),
        VarietyFix.SpreadFirstCard => RunGuideAction(GuideAction.SpreadFirstCard),
        VarietyFix.NewAxis => RunGuideAction(GuideAction.WriteAxis),
        VarietyFix.MoreForAxis => WriteSentencesForAxis(slotIndex),
        _ => Task.CompletedTask,
    };
}
