using DanbooruTagGen.Core.Models;

namespace DanbooruTagGen.Core.Generation;

/// <summary>짝 막기(<see cref="Recipe.PairBlocks"/>)와 어긋난 조합 찾기가 함께 쓰는 글 열쇠. 둘이 같은 글을 봐야 막은 짝이 생성에서 빠진다.</summary>
public static class PairText
{
    /// <summary>원문 하나를 가중치 없는 글로. 판정 전용 조각(implies:)은 뺀다.</summary>
    public static string Of(string raw) =>
        string.Join(", ", TagKey.Split(raw).Where(f => !f.IsImplied).Select(f => f.Text).Where(t => t.Length > 0));

    /// <summary>장면 카드의 글: 카드 태그마다의 글을 "; "로 잇는다. 안전 태그(<see cref="AnimaTags"/>)는 뺀다 — 그림이 무엇인지와 상관없는 등급이고,
    /// 넣으면 등급을 붙인 것만으로 카드 글이 바뀌어 막은 짝 · 괜찮다고 한 짝 · 읽은 자세가 모두 풀렸다.</summary>
    public static string Card(AlternativeGroup card) =>
        string.Join("; ", card.Tags.Where(t => !AnimaTags.IsSafetyRaw(t)).Select(Of).Where(t => t.Length > 0));

    /// <summary>축 후보의 글: 추첨 가중치 접두(<c>N::</c>)를 뗀 본문의 글.</summary>
    public static string Option(string raw) => Of(TagKey.ParsePickWeight(raw).Body);
}
