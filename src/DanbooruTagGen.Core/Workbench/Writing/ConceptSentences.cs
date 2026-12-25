using DanbooruTagGen.Core.Models;
using DanbooruTagGen.Core.Workbench.Reading;

namespace DanbooruTagGen.Core.Workbench.Writing;

/// <summary>문장이 든 자리: 전제(고정 줄의 전제 문장 · 전제 축), 고정 줄의 다른 문장, 장면 카드, 변주 축.</summary>
public enum ConceptPlace { Premise, Fixed, Card, Axis }

/// <summary>컨셉에 든 문장 하나. <see cref="Raw"/>는 세기까지 든 원문, <see cref="Where"/>는 창에 보일 자리 이름.</summary>
public sealed record ConceptSentence(string Raw, TagLocation At, ConceptPlace Place, string Where);

/// <summary>[모두에 요청…](설계 2026-12-25): 컨셉의 문장을 레시피 차례대로 모은다 — 같은 말로 한꺼번에 고칠 줄. 태그는 빼고 문장만.</summary>
public static class ConceptSentences
{
    public static IReadOnlyList<ConceptSentence> Of(Recipe recipe)
    {
        var found = new List<ConceptSentence>();
        for (int i = 0; i < recipe.Slots.Count; i++)
        {
            switch (recipe.Slots[i])
            {
                case FixedSlot f:
                    foreach (var raw in f.Tags.Where(IsSentence))
                        found.Add(SentenceInsert.IsPremiseRaw(raw)
                            ? new(raw, new TagLocation(i), ConceptPlace.Premise, SentenceAssembler.PremiseLabel)
                            : new(raw, new TagLocation(i), ConceptPlace.Fixed, "고정 줄"));
                    break;
                case RandomPoolSlot { Label: SentenceAssembler.PremiseLabel } premise:
                    found.AddRange(premise.Tags.Where(IsSentence).Select(raw => new ConceptSentence(raw, new TagLocation(i), ConceptPlace.Premise, SentenceAssembler.PremiseLabel)));
                    break;
                case RandomPoolSlot axis:
                    found.AddRange(axis.Tags.Where(IsSentence).Select(raw => new ConceptSentence(raw, new TagLocation(i), ConceptPlace.Axis, $"변주 축 '{Name(axis.Label)}'")));
                    break;
                case AlternativeSlot bundle:
                    for (int g = 0; g < bundle.Groups.Count; g++)
                    {
                        var card = bundle.Groups[g];
                        found.AddRange(card.Tags.Where(IsSentence).Select(raw => new ConceptSentence(raw, new TagLocation(i, g), ConceptPlace.Card, $"장면 '{Name(card.Label)}'")));
                    }
                    break;
            }
        }
        return found;
    }

    /// <summary>고칠 수 있는 문장(본문이 있는 세기 붙은 문장).</summary>
    private static bool IsSentence(string raw) => BundleTags.IsSentence(raw) && SentenceStrength.TextOf(raw) is not null;

    private static string Name(string label) => label.Trim().Length > 0 ? label.Trim() : "(이름 없음)";
}
