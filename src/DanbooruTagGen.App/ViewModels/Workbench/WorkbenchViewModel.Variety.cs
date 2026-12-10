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
            FixedSlot when part.Where == CoherenceCheck.FixedWhere => FixedRows.FirstOrDefault(r => r.SlotIndex == part.Slot),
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

    /// <summary>[어긋난 조합 찾기]: 지금 구성의 복사본으로 줄을 골라(백그라운드) 로컬 언어 모델에게 묻는다.
    /// <c>Stopped</c>가 있으면 끝까지 못 한 까닭. 생성 검증 실패는 그대로 올린다(창이 보인다).</summary>
    internal async Task<(CoherenceResult? Result, int Sampled, string? Stopped)> CheckCoherenceAsync(IProgress<string> status, CancellationToken ct)
    {
        if (IsAnalyzing) return (null, 0, "분석 중에는 할 수 없습니다. 끝난 뒤에 하세요.");
        if (!LlmSetupDialog.EnsureReady(OwnerWindow, _llm)) return (null, 0, "언어 모델이 준비되지 않았습니다.");
        var recipe = WorkbenchDocument.Clone(Document.Recipe);
        var pools = _main.Pools.ToDictionary(x => x.Id);
        var options = _main.Generation?.SnapshotOptions() ?? new GenerationOptions();
        var conflicts = _main.Conflicts;
        var tagInfo = _main.TagInfo;
        status.Report("줄을 뽑는 중…");
        var lines = await Task.Run(() => CoherenceCheck.Sample(recipe, pools, options, conflicts, tagInfo, ct: ct), ct);
        if (lines.Count == 0) return (new CoherenceResult(Array.Empty<Clash>(), 0, 0), 0, null);
        WriterLog.Append($"coherence recipe={recipe.Name} lines={lines.Count}");
        CoherenceResult? result = null;
        var stopped = await RunLlmAsync(LlmPhase.Text,
            async chat => result = await CoherenceCheck.CheckAsync(chat, lines, status, ct, s => WriterLog.Append("coherence " + s)), status, ct);
        return (result, lines.Count, stopped);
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
