using CommunityToolkit.Mvvm.Input;
using DanbooruTagGen.Core.Models;
using DanbooruTagGen.Core.Workbench.Reading;
using DanbooruTagGen.Core.Workbench.Writing;

namespace DanbooruTagGen.App.ViewModels.Workbench;

/// <summary>[표현 제안…](설계 2026-12-25, 부가 표현 — 앱 쪽): 문장 만들기 창을 열면서 제안 창을 바로 띄운다.
/// 고른 제안은 그 창의 요청과 자리가 되고, 넣는 것은 사람이 후보를 보고 고른 문장이다(자율 정책 C — 보이기만 한다).</summary>
public sealed partial class WorkbenchViewModel
{
    [RelayCommand]
    private Task SuggestIdeas() => OpenWriterAsync(null, suggest: true);

    /// <summary>제안에 줄 것: 컨셉 맥락(새 변주 축 자리 — 컨셉 전체를 보인다), 변주 축 이름(전제 축 빼고),
    /// 같은 이름이면 뺄 이름(축 · 장면 카드 · 이미 보인 제안).</summary>
    internal (WriterContext Ctx, IReadOnlyList<string> Axes, IReadOnlyList<string> Labels) IdeaInputs(IReadOnlyCollection<string> shown)
    {
        var recipe = Document.Recipe;
        var axes = recipe.Slots.OfType<RandomPoolSlot>().Where(s => s.Label != SentenceAssembler.PremiseLabel)
            .Select(s => s.Label.Trim()).Where(l => l.Length > 0).Distinct(StringComparer.Ordinal).ToList();
        var cards = recipe.Slots.OfType<AlternativeSlot>().SelectMany(b => b.Groups).Select(g => SentenceInsert.BaseLabel(g.Label).Trim()).Where(l => l.Length > 0);
        var labels = axes.Concat(cards).Concat(shown).Distinct(StringComparer.Ordinal).ToList();
        return (WriterContexts.For(recipe, new WriteToNewAxis(), basis: BaseFor(null)), axes, labels);
    }
}
