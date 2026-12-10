using System.Windows;
using CommunityToolkit.Mvvm.Input;
using DanbooruTagGen.App.Services;
using DanbooruTagGen.App.Views.Workbench;
using DanbooruTagGen.Core.Models;
using DanbooruTagGen.Core.Workbench;

namespace DanbooruTagGen.App.ViewModels.Workbench;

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
        if (card is not null && !bundle.VisibleCards.Contains(card)) bundle.ClearTagFilterCommand.Execute(null);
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

    /// <summary>괜찮음 표시를 모두 지운다(다음 점검에서 다시 묻는다).</summary>
    internal void ClearClashOk()
    {
        if (Document.Meta.ClashOk.Count == 0) return;
        Document.Meta.ClashOk.Clear();
        Commit("괜찮음 표시 모두 지우기");
    }

    /// <summary>[어긋난 조합 찾기]: 장면 카드마다 고른 축의 후보를 로컬 언어 모델에게 묻는다(설계 2026-12-11).
    /// <c>Stopped</c>가 있으면 끝까지 못 한 까닭.</summary>
    internal async Task<(CoherenceResult? Result, string? Stopped)> CheckCoherenceAsync(IReadOnlyCollection<int> axisSlots,
        IProgress<string> status, CancellationToken ct)
    {
        if (IsAnalyzing) return (null, "분석 중에는 할 수 없습니다. 끝난 뒤에 하세요.");
        var plan = CoherencePlanFor(axisSlots);
        if (plan.Scenes.Count == 0) return (null, "켜진 장면 카드가 없습니다.");
        if (plan.Axes.Count == 0) return (null, "볼 축을 하나 이상 고르세요.");
        var ok = new HashSet<string>(Document.Meta.ClashOk, StringComparer.Ordinal);
        var questions = CoherenceCheck.Questions(plan, ok);
        if (questions.Count == 0) return (new CoherenceResult(Array.Empty<Clash>(), 0, 0, plan.Pairs), null);
        if (!LlmSetupDialog.EnsureReady(OwnerWindow, _llm)) return (null, "언어 모델이 준비되지 않았습니다.");
        WriterLog.Append($"coherence recipe={Document.Recipe.Name} scenes={plan.Scenes.Count} pairs={plan.Pairs} questions={questions.Count}");
        CoherenceResult? result = null;
        var stopped = await RunLlmAsync(LlmPhase.Text,
            async chat => result = await CoherenceCheck.CheckAsync(chat, plan, ok, status, ct, s => WriterLog.Append("coherence " + s)), status, ct);
        return (result, stopped);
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
