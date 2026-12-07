using System.Windows;
using CommunityToolkit.Mvvm.Input;
using DanbooruTagGen.App.Views.Workbench;
using DanbooruTagGen.Core.Models;
using DanbooruTagGen.Core.Workbench;
using DanbooruTagGen.Core.Workbench.Writing;

namespace DanbooruTagGen.App.ViewModels.Workbench;

/// <summary>[가이드]: 초안부터 다양성까지 단계별 안내 창(설계 2026-12-08). 열어 둔 채 작업하는 보조 창이고 하나만 뜬다.
/// 글은 Core <see cref="WorkbenchGuide"/>에, 여기는 [해 보기] 버튼을 이미 있는 기능에 잇기만 한다.</summary>
public sealed partial class WorkbenchViewModel
{
    private GuideWindow? _guideWindow;

    [RelayCommand]
    private void ShowGuide()
    {
        if (_guideWindow is { } open)
        {
            if (open.WindowState == WindowState.Minimized) open.WindowState = WindowState.Normal;
            open.Activate();
            return;
        }
        var window = new GuideWindow(this, OwnerWindow);
        window.Closed += (_, _) => _guideWindow = null;
        _guideWindow = window;
        window.Show();
    }

    /// <summary>[해 보기]를 못 누르는 까닭. 누를 수 있으면 null.</summary>
    internal string? GuideBlock(GuideAction action)
    {
        if (IsAnalyzing) return "분석 중입니다 — 끝난 뒤에 누를 수 있습니다.";
        if (action == GuideAction.SpreadFirstCard && FirstSceneCard() is null) return "장면 카드가 먼저 있어야 합니다.";
        return null;
    }

    internal async Task RunGuideAction(GuideAction action)
    {
        if (GuideBlock(action) is { } why) { StatusText = why; return; }
        switch (action)
        {
            case GuideAction.AddImages:
                await AddImagesCommand.ExecuteAsync(null);
                break;
            case GuideAction.WritePremise:
                await OpenWriterAsync(new WriteToPremise());
                break;
            case GuideAction.WriteNeighbors:
                await WriteNeighborsFromGuide();
                break;
            case GuideAction.SpreadFirstCard:
                if (FirstSceneCard() is { } first) await OpenWriterAsync(new SpreadCard(first.Bundle, first.Card));
                break;
            case GuideAction.WriteAxis:
                await OpenWriterAsync(new WriteToNewAxis());
                break;
            case GuideAction.Reroll:
                Preview.RerollCommand.Execute(null);
                break;
            case GuideAction.CheckVariety:
                OpenVarietyCheck();
                break;
        }
    }

    /// <summary>첫 묶음의 새 장면 카드로 연다. 묶음이 없으면 하나 만든다(되돌리기 한 번).
    /// 모델 준비를 먼저 본다 — 준비를 그만두었을 때 빈 묶음만 남지 않게.</summary>
    private async Task WriteNeighborsFromGuide()
    {
        if (!LlmSetupDialog.EnsureReady(OwnerWindow, _llm)) { StatusText = "언어 모델이 준비되지 않아 문장 만들기를 열지 않았습니다."; return; }
        if (Document.Recipe.Slots.OfType<AlternativeSlot>().FirstOrDefault() is not { } bundle)
        {
            AddSceneBundle();
            bundle = Document.Recipe.Slots.OfType<AlternativeSlot>().First();
        }
        await OpenWriterAsync(new WriteToNewCard(bundle));
    }

    /// <summary>카드가 있는 첫 묶음의 첫 카드(앞 묶음이 비어 있어도 뒤 묶음의 카드로 연다).</summary>
    private (AlternativeSlot Bundle, AlternativeGroup Card)? FirstSceneCard()
    {
        foreach (var bundle in Document.Recipe.Slots.OfType<AlternativeSlot>())
            if (bundle.Groups.Count > 0) return (bundle, bundle.Groups[0]);
        return null;
    }
}
