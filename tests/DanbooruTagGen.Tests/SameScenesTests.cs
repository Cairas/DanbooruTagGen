using DanbooruTagGen.Core.Models;
using DanbooruTagGen.Core.Workbench;

namespace DanbooruTagGen.Tests;

public class SameScenesTests
{
    private static readonly LinePart Altar = new("장면 › 제단", "She lies on her back on the stone altar", 1, 0);
    private static readonly LinePart AltarAgain = new("장면 › 제물", "On the altar stone she rests flat on her back", 1, 1);
    private static readonly LinePart Third = new("장면 › 동굴", "She kneels in a dark cave", 1, 2);
    private static readonly IReadOnlySet<string> NoneOk = new HashSet<string>();

    /// <summary>첫 장면은 축 0, 나머지는 축 0과 정해 준 점수.</summary>
    private static IReadOnlyList<float[]> Vectors(params double[] scores)
    {
        var list = new List<float[]> { Unit(1) };
        list.AddRange(scores.Select(Unit));
        return list;

        static float[] Unit(double score) => new[] { (float)score, (float)Math.Sqrt(1 - score * score), 0f };
    }

    private static Dictionary<LinePart, SceneLabel> Labels(SceneLabel a, SceneLabel b) => new() { [Altar] = a, [AltarAgain] = b };

    private static readonly SceneLabel BackAltar = new("lying on back", "stone altar");

    private static IReadOnlyList<SameScene> Find(double score, SceneLabel a, SceneLabel b, Func<LinePart, string>? family = null,
        IReadOnlySet<string>? ok = null) =>
        SameScenes.Find(new[] { Altar, AltarAgain }, Vectors(score), Labels(a, b), family ?? (p => p.Where), ok ?? NoneOk);

    [Fact]
    public void Find_pairs_same_posture_same_place_above_threshold()
    {
        var pair = Assert.Single(Find(0.97, BackAltar, new SceneLabel("lying on back", "altar")));   // 한쪽 이름이 다른 쪽에 들면 같은 곳
        Assert.Equal(Altar, pair.A);
        Assert.Equal(AltarAgain, pair.B);
        Assert.Equal(0.97, pair.Score, 3);
    }

    [Fact]
    public void Find_skips_below_threshold() => Assert.Empty(Find(SameScenes.At - 0.01, BackAltar, BackAltar));

    // 넓히기 형제(같은 장면의 변형)끼리는 보지 않는다
    [Fact]
    public void Find_skips_same_family() => Assert.Empty(Find(0.97, BackAltar, BackAltar, family: _ => "1:제단"));

    // 측정 반례: 뜻 점수 0.92인데 자세가 다르다(등 · 옆)
    [Fact]
    public void Find_skips_different_posture() => Assert.Empty(Find(0.92, BackAltar, new SceneLabel("lying on side", "stone altar")));

    [Fact]
    public void Find_skips_none_posture() =>
        Assert.Empty(Find(0.97, new SceneLabel(CoherenceCheck.NoPosture, "stone altar"), new SceneLabel(CoherenceCheck.NoPosture, "stone altar")));

    [Fact]
    public void Find_skips_different_place() => Assert.Empty(Find(0.97, BackAltar, new SceneLabel("lying on back", "bed")));

    [Fact]
    public void Find_allows_unknown_place() => Assert.Single(Find(0.97, BackAltar, new SceneLabel("lying on back", CoherenceCheck.NoPosture)));

    [Fact]
    public void Find_skips_scene_without_label() =>
        Assert.Empty(SameScenes.Find(new[] { Altar, AltarAgain }, Vectors(0.97), new Dictionary<LinePart, SceneLabel> { [Altar] = BackAltar },
            p => p.Where, NoneOk));

    [Fact]
    public void Find_skips_ok_pairs() =>
        Assert.Empty(Find(0.97, BackAltar, BackAltar, ok: new HashSet<string> { SameScenes.OkKey(AltarAgain, Altar) }));

    [Fact]
    public void Find_sorts_by_score()
    {
        var labels = new Dictionary<LinePart, SceneLabel> { [Altar] = BackAltar, [AltarAgain] = BackAltar, [Third] = BackAltar };
        var found = SameScenes.Find(new[] { Altar, AltarAgain, Third }, Vectors(0.95, 0.99), labels, p => p.Where, NoneOk);
        Assert.Equal(new[] { 0.99, 0.98, 0.95 }, found.Select(f => Math.Round(f.Score, 2)));
        Assert.Equal(Third, found[0].B);
    }

    [Fact]
    public void OkKey_is_order_free() => Assert.Equal(SameScenes.OkKey(Altar, AltarAgain), SameScenes.OkKey(AltarAgain, Altar));

    // 넓히기 형제("침대 · 2")는 한 갈래, 이름 없는 카드는 저마다 따로
    [Fact]
    public void FamilyOf_groups_spread_siblings_and_keeps_unnamed_cards_apart()
    {
        var recipe = new Recipe { Name = "시험" };
        recipe.Slots.Add(new FixedSlot { Label = "고정" });
        var bundle = new AlternativeSlot { Label = "장면" };
        foreach (var label in new[] { "침대", "침대 · 2", "", "" }) bundle.Groups.Add(new AlternativeGroup { Label = label, Weight = 1 });
        recipe.Slots.Add(bundle);
        string Of(int card) => SameScenes.FamilyOf(recipe, new LinePart("장면", "x", 1, card));

        Assert.Equal(Of(0), Of(1));
        Assert.NotEqual(Of(2), Of(3));
        Assert.NotEqual(Of(0), Of(2));
    }
}
