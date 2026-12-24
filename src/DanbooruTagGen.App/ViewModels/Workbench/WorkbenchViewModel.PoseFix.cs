using DanbooruTagGen.Core.Generation;
using DanbooruTagGen.Core.Models;
using DanbooruTagGen.Core.Workbench;
using DanbooruTagGen.Core.Workbench.Writing;

namespace DanbooruTagGen.App.ViewModels.Workbench;

/// <summary>카드 문장에서 자세 빼기(설계 2026-12-25): 다양성 점검 창에서 자세가 달라 걸린 장면 카드의 문장을 고치기 창으로 고친다.
/// 체위 같은 자세는 축이 정하니 카드 문장에서는 몸 자세를 덜어 낸다. 고칠 문장은 모델이 옮겨 적은 자세 낱말이 든 조각, 없으면 카드의 하나뿐인 문장.
/// 넣는 것은 칩 [고치기…]와 같다(<see cref="ApplyFixAt"/> — 세기 그대로, 사람이 고친 것으로, 되돌리기 한 번).</summary>
public sealed partial class WorkbenchViewModel
{
    /// <summary>고칠 문장(원문 · 자리). 고치지 않으면 <see cref="Raw"/>는 null이고 까닭이 <see cref="Note"/>에.</summary>
    internal sealed record PoseFixTarget(string? Raw, TagLocation At, string? Note);

    private const string PoseCardChanged = "확인한 뒤 이 카드가 바뀌었습니다 — [어긋난 조합 찾기]를 다시 눌러 주세요.";

    /// <summary>걸린 카드 <paramref name="scene"/>에서 자세를 뺄 문장. <paramref name="words"/>는 모델이 카드 글에서 옮겨 적은 자세 낱말(없으면 null).
    /// 분석이 도는 중 · 확인한 뒤 카드가 바뀜 · 고칠 문장을 못 고름 · 자세가 태그에 있음이면 고치지 않고 까닭을 알린다.</summary>
    internal PoseFixTarget PoseFixOf(LinePart scene, string? words)
    {
        var at = new TagLocation(scene.Slot, scene.Card);
        if (IsAnalyzing) return new(null, at, AlreadyAnalyzing);
        var slots = Document.Recipe.Slots;
        if (scene.Slot < 0 || scene.Slot >= slots.Count || slots[scene.Slot] is not AlternativeSlot bundle
            || scene.Card < 0 || scene.Card >= bundle.Groups.Count) return new(null, at, PoseCardChanged);
        var card = bundle.Groups[scene.Card];
        if (CoherenceCheck.CardWhere(bundle, card) != scene.Where || PairText.Card(card) != scene.Text) return new(null, at, PoseCardChanged);
        int entry = CoherenceCheck.PoseEntry(card, words);
        if (entry < 0) return new(null, at, "어느 문장에 자세가 있는지 찾지 못했습니다 — [→ 카드]로 가서 고치세요.");
        var raw = card.Tags[entry];
        if (SentenceStrength.TextOf(raw) is null)
            return new(null, at, $"자세가 태그 '{PairText.Of(raw)}'에 있습니다 — [→ 카드]로 가서 그 태그를 빼거나 바꾸세요.");
        return new(raw, at, null);
    }

    /// <summary>고치기 창 맨 위 안내: 어디의 문장인지, 세기는 그대로라는 것, 무엇을 고치는 중인지.</summary>
    internal string PoseFixNote(string raw, TagLocation at) =>
        $"{WhereOf(at)} · 세기 {StrengthTextOf(raw)}는 그대로 둡니다. 자세는 축이 정하니 이 문장에서 몸 자세를 빼도록 고치는 중입니다 — 결과를 보고 [넣기]를 누르세요(처음 문장은 ↶).";

    /// <summary>이 카드 글에 걸어 둔 같이 안 나오게(<see cref="Recipe.PairBlocks"/>) 수. 문장을 고치면 카드 글이 바뀌어 저절로 풀린다.</summary>
    internal int BlocksOn(LinePart scene) => Document.Recipe.PairBlocks?.Count(b => b.Card == scene.Text) ?? 0;
}
