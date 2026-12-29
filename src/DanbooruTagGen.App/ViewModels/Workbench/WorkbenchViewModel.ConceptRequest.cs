using CommunityToolkit.Mvvm.Input;
using DanbooruTagGen.App.Services;
using DanbooruTagGen.App.Views.Workbench;
using DanbooruTagGen.Core.Workbench.Writing;

namespace DanbooruTagGen.App.ViewModels.Workbench;

/// <summary>[모두에 요청…](설계 2026-12-25, 부가 표현 — 사용자 쪽): 컨셉의 문장(전제 · 고정 줄 · 장면 카드 · 변주 축)에 같은 말을 한꺼번에 보낸다.
/// 줄마다 칩의 [고치기…]와 같은 고치기 줄이라 같은 거름(생김새 · 금지어)을 지난다. [넣기]면 바뀌고 체크한 줄만 그 자리에(세기 그대로), 되돌리기 한 번.</summary>
public sealed partial class WorkbenchViewModel
{
    [RelayCommand]
    private async Task RequestAll()
    {
        if (IsAnalyzing) { StatusText = AlreadyAnalyzing; return; }
        var recipeId = Document.Recipe.Id;
        await using var session = new FixSession(_llm, () => System.Windows.Application.Current?.Windows.OfType<ConceptRequestWindow>().FirstOrDefault() ?? OwnerWindow, "모두에 요청");
        var rows = RequestRowsOf(session);
        if (rows.Count == 0)
        {
            StatusText = "컨셉에 고칠 문장이 없습니다 — 문장 분석이나 [문장 만들기…]로 먼저 넣으세요.";
            return;
        }
        if (ConceptRequestWindow.Ask(OwnerWindow, rows, session) is not { } chosen || _closed || Document.Recipe.Id != recipeId)
        {
            if (!_closed) StatusText = "문장을 바꾸지 않았습니다.";
            return;
        }
        ApplyRequested(chosen);
    }

    /// <summary>컨셉의 문장마다 고치기 줄(<see cref="FixRowAt"/>). 고칠 수 없는 문장은 뺀다. 줄마다 이 컨셉의 캐릭터 몫(<see cref="Owned"/>)을 싣는다.</summary>
    internal IReadOnlyList<ConceptRequestRow> RequestRowsOf(FixSession session)
    {
        var now = Now();   // 캐릭터 몫과 말로 고치기의 컨셉 바탕이 함께 쓴다(줄마다 그림을 다시 훑지 않게)
        var owned = now.Owned;
        return ConceptSentences.Of(Document.Recipe)
            .Select(s => FixRowAt(s.Raw, s.At, session, now) is { } fix ? new ConceptRequestRow(s, fix, owned) : null)
            .OfType<ConceptRequestRow>()
            .ToList();
    }

    /// <summary>창에서 고른 줄을 그 자리에(되돌리기 한 번). 그사이 바뀐 자리는 넣지 않고 센다. 넣은 수.</summary>
    internal int ApplyRequested(IReadOnlyList<ConceptRequestRow> chosen)
    {
        int placed = 0, missed = 0;
        foreach (var row in chosen.Where(r => r.Changed))
            if (ApplyFixAt(row.Sentence.Raw, row.Sentence.At, row.Fix.Current, null, "모두에 요청", commit: false)) placed++;
            else missed++;
        if (placed > 0) Commit("모두에 요청");
        StatusText = (placed > 0 ? $"문장 {placed}개를 바꿨습니다(세기 그대로 · 다시 분석해도 덮지 않음 · Ctrl+Z로 한 번에 되돌림)." : "바뀐 문장이 없습니다.")
                     + (missed > 0 ? $" {missed}개는 그사이 자리가 바뀌었거나 같은 문장이 있어 넣지 않았습니다." : "");
        return placed;
    }
}
