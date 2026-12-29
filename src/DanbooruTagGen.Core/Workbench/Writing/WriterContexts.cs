using System.Text.RegularExpressions;
using DanbooruTagGen.Core.Generation;
using DanbooruTagGen.Core.Models;
using DanbooruTagGen.Core.Workbench.Reading;

namespace DanbooruTagGen.Core.Workbench.Writing;

/// <summary>문장 만들기 때 모델에게 줄 맥락을 레시피에서 모은다. 모델에게는 가중치 없는 글만 보인다(괄호·숫자를 따라 쓰지 않게).</summary>
public static partial class WriterContexts
{
    [GeneratedRegex(@"\b(?:\d?girls?|\d?woman|women|female)\b", RegexOptions.IgnoreCase)]
    private static partial Regex Female();

    [GeneratedRegex(@"\b(?:\d?boys?|\d?man|men|male)\b", RegexOptions.IgnoreCase)]
    private static partial Regex Male();

    /// <summary>원문 하나를 가중치 없는 글로. 판정 전용 조각(implies:)은 뺀다.</summary>
    public static string TextOf(string raw) => PairText.Of(raw);

    /// <summary><paramref name="showConcept"/>가 false면 자리 내용을 비우고 자리 설명에서 컨셉을 뺀다(사용자 시험: 상태 하나만 원해도
    /// 컨셉 낱말이 섞였다). 전제는 컨셉 그 자체라 늘 보인다.
    /// <paramref name="basis"/>: 컨셉 바탕(설계 2026-12-29 AG — 맡은 칸 · 그림 카드 수). 컨셉 섞기와 상관없이 싣는다(컨셉 낱말이 아니라 자리 규칙이다).</summary>
    public static WriterContext For(Recipe recipe, WriterTarget target, bool showConcept = true, ConceptBase? basis = null) =>
        Of(recipe, target, showConcept) with { Base = basis ?? ConceptBase.None, ForAxis = target is WriteToAxis or WriteToNewAxis or WriteToPool };

    private static WriterContext Of(Recipe recipe, WriterTarget target, bool showConcept)
    {
        var premises = Premises(recipe);
        var subject = SubjectOf(recipe, premises);
        var scene = target is SpreadCard spread ? spread.Card.Tags.Select(TextOf).Where(t => t.Length > 0).ToList() : null;
        var focus = target switch
        {
            WriteToPremise => WriterFocus.Premise,
            WriteToNewCard => WriterFocus.Scenes,
            _ => WriterFocus.Request,
        };
        var existing = Sentences(recipe);
        if (target is WriteToPool { Pool: var shared })
            existing = existing.Concat(shared.Candidates.Where(BundleTags.IsSentence).Select(TextOf)).Distinct(StringComparer.Ordinal).ToList();
        if (!showConcept && target is not WriteToPremise)
            return new WriterContext(recipe.Name, premises, PlainDescription(target), Array.Empty<string>(), existing, ShowConcept: false, subject, scene, focus);
        var (description, content) = target switch
        {
            WriteToPremise => ("the premise: one sentence that sets up the whole concept and appears in every prompt", premises),
            WriteToCard card => ($"the scene card \"{card.Group.Label}\": the sentences describe this one scene of the concept",
                                 card.Group.Tags.Select(TextOf).ToList()),
            WriteToNewCard => ("new scene cards: each sentence becomes a new scene of the concept", Array.Empty<string>()),
            WriteToAxis axis => ($"the variation axis \"{axis.Axis.Label}\": each prompt picks one entry, so every sentence must fit any scene as a small variation",
                                 axis.Axis.Tags.Select(TextOf).ToList()),
            WriteToNewAxis => ("a new variation axis: each prompt picks one entry, so every sentence must fit any scene as a small variation", Array.Empty<string>()),
            WriteToPool pool => ($"the shared pool \"{pool.Pool.Name}\": each prompt picks one entry, so every sentence must fit any scene as a small variation",
                                 pool.Pool.Candidates.Select(TextOf).ToList()),
            SpreadCard s => ($"variations of the scene card \"{s.Card.Label}\": each sentence becomes a separate copy of this same moment", Array.Empty<string>()),
            _ => throw new ArgumentOutOfRangeException(nameof(target)),
        };
        return new WriterContext(recipe.Name, premises, description, content, existing, Subject: subject, Scene: scene, Focus: focus);
    }

    /// <summary>주인공: 고정 태그와 전제에 여자 표시가 있으면 "the woman"(남녀가 함께여도 — 상태·표정 요청은 대개 그쪽), 남자 표시만 있으면 "the man".</summary>
    private static string? SubjectOf(Recipe recipe, IReadOnlyList<string> premises)
    {
        var text = string.Join(" | ", recipe.Slots.OfType<FixedSlot>().SelectMany(s => s.Tags).Select(TextOf).Concat(premises));
        if (Female().IsMatch(text)) return "the woman";
        return Male().IsMatch(text) ? "the man" : null;
    }

    private static string PlainDescription(WriterTarget target) => target switch
    {
        WriteToCard => "an extra sentence added to one scene; it must read well on its own",
        WriteToNewCard => "each sentence becomes a scene of its own",
        SpreadCard => "variations of one scene: each sentence becomes a separate copy of this same moment",
        _ => "each prompt picks one entry and adds it to any scene, so every sentence must work on its own as a small variation",
    };

    /// <summary>전제 축의 문장 + 고정 슬롯의 전제(가중치 1.3) 문장.</summary>
    private static IReadOnlyList<string> Premises(Recipe recipe)
    {
        var axis = recipe.Slots.OfType<RandomPoolSlot>()
            .Where(s => s.Label == SentenceAssembler.PremiseLabel)
            .SelectMany(s => s.Tags.Where(BundleTags.IsSentence));
        var fixedOnes = recipe.Slots.OfType<FixedSlot>().SelectMany(s => s.Tags.Where(SentenceInsert.IsPremiseRaw));
        return axis.Concat(fixedOnes).Select(TextOf).Distinct(StringComparer.Ordinal).ToList();
    }

    /// <summary>레시피에 든 모든 문장(슬롯 순서대로, 겹친 것은 한 번).</summary>
    private static IReadOnlyList<string> Sentences(Recipe recipe) =>
        recipe.Slots.SelectMany(RawsOf).Where(BundleTags.IsSentence).Select(TextOf).Distinct(StringComparer.Ordinal).ToList();

    private static IEnumerable<string> RawsOf(Slot slot) => slot switch
    {
        FixedSlot f => f.Tags,
        RandomPoolSlot r => r.Tags,
        AlternativeSlot a => a.Groups.SelectMany(g => g.Tags),
        _ => Array.Empty<string>(),
    };
}
