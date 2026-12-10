using DanbooruTagGen.Core.Meaning;
using DanbooruTagGen.Core.Models;
using DanbooruTagGen.Core.Workbench.Writing;

namespace DanbooruTagGen.Core.Workbench;

/// <summary>사실상 같은 장면일 수 있는 카드 두 장. <see cref="Score"/>: 카드 글의 뜻 점수.</summary>
public sealed record SameScene(LinePart A, LinePart B, double Score);

/// <summary>사실상 같은 장면 카드 찾기(설계 2026-12-11): 어긋난 조합 확인이 읽은 장면 자세 · 장소와 카드 글의 뜻 점수를 함께 본다.
/// 뜻 점수만으로는 안 된다 — 실측: 자세만 다른 두 문장이 0.92~0.95로 같은 뜻 짝보다 높았다. 그래서 모델이 읽은 자세가 같을 때만 잡는다.</summary>
public static class SameScenes
{
    /// <summary>뜻 점수 기준. 보정(2026-12-11, CPU 모델, 같은 뜻 지시문, 카드 글 짝): 같은 장면을 달리 쓴 짝 10개 0.889~0.961,
    /// 자세 · 장소가 같은 다른 장면 짝 10개 0.750~0.869. 둘 사이에 둔다 — 틀리면 [괜찮음] 한 번이 드는 쪽으로 조금 낮게.</summary>
    public const double At = 0.88;

    /// <summary>"괜찮음"으로 기억할 짝의 열쇠: 두 카드 글(순서 무관). 카드 글을 고치면 다시 본다.</summary>
    public static string OkKey(LinePart a, LinePart b) =>
        string.CompareOrdinal(a.Text, b.Text) <= 0 ? a.Text + "\u001e" + b.Text : b.Text + "\u001e" + a.Text;

    /// <summary>같은 장면의 변형(넓히기 형제: "침대", "침대 · 2")은 한 갈래 — 서로 비교하지 않는다(다양성 점검과 같은 규칙).
    /// 이름 없는 카드는 저마다 한 갈래.</summary>
    public static string FamilyOf(Recipe recipe, LinePart scene)
    {
        if (scene.Slot >= 0 && scene.Slot < recipe.Slots.Count && recipe.Slots[scene.Slot] is AlternativeSlot bundle
            && scene.Card >= 0 && scene.Card < bundle.Groups.Count
            && SentenceInsert.BaseLabel(bundle.Groups[scene.Card].Label).Trim() is { Length: > 0 } name)
            return $"{scene.Slot}:{name}";
        return $"{scene.Slot}:#{scene.Card}";
    }

    /// <summary>잡는 짝(모두): 다른 갈래, 뜻 점수 ≥ <see cref="At"/>, 두 장면 모두 읽었고 자세가 같으며 none이 아님, 장소가 둘 다 적혀 있으면
    /// 같은 곳(한쪽이 다른 쪽 이름을 담으면 같은 곳), 괜찮다고 해 두지 않음. 점수 큰 순. <paramref name="vectors"/>는 <paramref name="scenes"/>와 같은 순서.</summary>
    public static IReadOnlyList<SameScene> Find(IReadOnlyList<LinePart> scenes, IReadOnlyList<float[]> vectors,
        IReadOnlyDictionary<LinePart, SceneLabel> labels, Func<LinePart, string> family, IReadOnlySet<string> ok)
    {
        var found = new List<SameScene>();
        for (int i = 0; i < scenes.Count; i++)
        {
            if (!labels.TryGetValue(scenes[i], out var la) || la.Posture == CoherenceCheck.NoPosture) continue;
            for (int j = i + 1; j < scenes.Count; j++)
            {
                var (a, b) = (scenes[i], scenes[j]);
                if (!labels.TryGetValue(b, out var lb) || lb.Posture != la.Posture) continue;
                if (CoherenceCheck.Stated(la.Place) && CoherenceCheck.Stated(lb.Place) && !CoherenceCheck.SamePlace(la.Place, lb.Place)) continue;
                if (family(a) == family(b) || ok.Contains(OkKey(a, b))) continue;
                var score = MeaningMath.Cosine(vectors[i], vectors[j]);
                if (score >= At) found.Add(new SameScene(a, b, score));
            }
        }
        return found.OrderByDescending(f => f.Score).ToList();
    }
}
