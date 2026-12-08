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
