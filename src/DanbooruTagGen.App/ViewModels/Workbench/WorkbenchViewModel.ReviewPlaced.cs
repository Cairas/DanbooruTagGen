using DanbooruTagGen.App.Services;
using DanbooruTagGen.App.Views.Workbench;
using DanbooruTagGen.Core.Workbench;
using DanbooruTagGen.Core.Workbench.Reading;

namespace DanbooruTagGen.App.ViewModels.Workbench;

/// <summary>[문장 확인 창](설계 2026-12-22, 넣은 문장 다시 고치기): 카드에 이미 넣은 문장으로 문장 확인 창을 바로 연다(모델에 묻지 않고).
/// 여러 줄을 골라 한꺼번에 다시 받거나 같은 말로 고친 뒤 [넣기]면 바뀐 줄만 그 문장 자리에(세기 · 자주도 그대로), 되돌리기 한 번.</summary>
public sealed partial class WorkbenchViewModel
{
    /// <param name="Before">그림 Id → 창을 열 때의 문장 본문(넣을 때 이 문장을 찾아 바꾼다).</param>
    /// <param name="Missing">문장을 찾지 못해 창에 넣지 않은 그림 수(문장이 없거나 둘 이상이라 어느 것인지 모름).</param>
    internal sealed record PlacedReview(ReviewSetup Setup, IReadOnlyDictionary<string, string> Before, int Missing);

    /// <summary>묶음의 [문장 확인 창]. 분석이 도는 동안에는 열지 않는다(그 분석이 같은 자리를 바꿀 수 있다).</summary>
    internal async Task ReviewPlacedAsync(int slotIndex, IReadOnlyList<int> groupIndexes)
    {
        if (IsAnalyzing) { StatusText = AlreadyAnalyzing; return; }
        var recipeId = Document.Recipe.Id;
        await using var session = ReviewSession();
        if (PlacedReviewOf(slotIndex, groupIndexes, session) is not { } review) return;
        if (SentenceReviewWindow.Ask(OwnerWindow, review.Setup) is not { } choice || _closed || Document.Recipe.Id != recipeId)
        {
            if (!_closed) StatusText = "문장을 바꾸지 않았습니다.";
            return;
        }
        PlaceReviewed(choice, review);
    }

    /// <summary>고른 카드에 지금 든 문장으로 확인 창에 줄 것. 이어진 그림이 없거나 문장을 하나도 찾지 못하면 null(까닭은 상태 줄에).</summary>
    internal PlacedReview? PlacedReviewOf(int slotIndex, IReadOnlyList<int> groupIndexes, FixSession session)
    {
        var images = ImagesOfCards(slotIndex, groupIndexes);
        if (images.Count == 0) { StatusText = "고른 카드에 이어진 그림이 없습니다 — 그림에서 만든 장면 카드만 문장 확인 창으로 볼 수 있습니다."; return null; }
        var lines = new Dictionary<string, SceneLine>(StringComparer.Ordinal);
        foreach (var image in images)
            if (SentenceAssembler.CurrentLine(Document.Recipe, Document.Meta, image.Id) is { } line) lines[image.Id] = new SceneLine(true, line.En, line.Ko);
        int missing = images.Count - lines.Count;
        if (lines.Count == 0)
        {
            StatusText = $"카드 {images.Count}장에서 그림의 문장을 찾지 못했습니다 — 문장이 없으면 [여러 장 고르기]의 [문장 다시 만들기]를 쓰세요.";
            return null;
        }
        var pages = images.Where(i => lines.ContainsKey(i.Id) && i.Reading is { Scene.Length: > 0 }).Select(i => new PageNote(i.Id, i.DisplayName, i.Reading!)).ToList();
        var way = CurrentRewriteWay;   // 다시 받을 모델의 처음 값 · 글 모델이 그림도 볼지는 첫 창의 방식대로
        var host = ReviewHost(session, pages, Document.Meta.ImagesKind == ImagesKind.Story, direct: way == RewriteWay.Direct, seen: way == RewriteWay.Seen);
        var premise = CurrentPremise();
        host.Premise = () => premise;
        var setup = WithRetryChoice(new ReviewSetup(ReviewRows(lines, host), ImageFileOf, Doubts)
        {
            Session = session,
            LinesOnly = true,
            Title = $"문장 확인 — 카드 {lines.Count}장" + (missing > 0 ? $" (문장을 찾지 못한 {missing}장은 뺌)" : ""),
        }, host);
        return new PlacedReview(setup, lines.ToDictionary(l => l.Key, l => l.Value.En, StringComparer.Ordinal), missing);
    }

    /// <summary>창에서 넣기로 한 줄 중 바뀐 것만 그 문장 자리에. 바꾼 그림 수.</summary>
    internal int PlaceReviewed(SentenceReviewChoice choice, PlacedReview review)
    {
        int changed = 0;
        foreach (var (id, line) in choice.Lines)
        {
            if (!review.Before.TryGetValue(id, out var before) || string.Equals(line.En, SentenceGuard.Clean(before), StringComparison.Ordinal)) continue;   // 그대로
            if (SentenceAssembler.PlaceUserLine(Document.Recipe, Document.Meta, id, line.En, line.Ko, current: before, weight: _main.SceneSentenceWeight) > 0) changed++;
        }
        if (changed > 0) Commit("문장 확인");
        StatusText = (changed > 0 ? $"그림 {changed}장의 문장을 바꿨습니다(세기 그대로 · 다시 분석해도 덮지 않음 · Ctrl+Z로 한 번에 되돌림)." : "바뀐 문장이 없습니다.") +
                     (review.Missing > 0 ? $" 문장을 찾지 못한 카드 {review.Missing}장은 창에 넣지 않았습니다." : "");
        return changed;
    }
}
