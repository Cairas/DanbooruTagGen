using DanbooruTagGen.Core.Models;

namespace DanbooruTagGen.Mcp.Services;

/// <summary>두 레시피의 슬롯 차이. 같은 종류·같은 라벨의 슬롯끼리 순서대로 짝짓는다(라벨이 겹치면 앞의 것부터).</summary>
public static class RecipeDiff
{
    public static IReadOnlyList<string> Slots(Recipe a, Recipe b, IReadOnlyDictionary<string, Pool> pools)
    {
        var result = new List<string>();
        var left = b.Slots.Select((s, i) => (Slot: s, Index: i)).ToList();
        var order = new List<int>();
        for (int i = 0; i < a.Slots.Count; i++)
        {
            var slot = a.Slots[i];
            int match = left.FindIndex(x => x.Slot.GetType() == slot.GetType() && x.Slot.Label == slot.Label);
            if (match < 0)
            {
                result.Add($"삭제 [{i}] {slot.Label}");
                continue;
            }
            var other = left[match].Slot;
            order.Add(left[match].Index);
            left.RemoveAt(match);
            var changes = Changes(slot, other, pools);
            if (changes.Count > 0) result.Add($"변경 [{i}] {slot.Label}: {string.Join(" · ", changes)}");
        }
        foreach (var (slot, index) in left) result.Add($"추가 {RecipeText.SlotLine(index, slot, pools)}");
        if (!order.SequenceEqual(order.Order())) result.Add("슬롯 순서가 바뀜");
        return result;
    }

    private static List<string> Changes(Slot a, Slot b, IReadOnlyDictionary<string, Pool> pools)
    {
        var c = new List<string>();
        if (a.IsEnabled != b.IsEnabled) c.Add(b.IsEnabled ? "켬" : "끔");
        switch (a, b)
        {
            case (FixedSlot x, FixedSlot y):
                Tags(c, x.Tags, y.Tags);
                break;
            case (RandomPoolSlot x, RandomPoolSlot y):
                if (x.MinCount != y.MinCount || x.MaxCount != y.MaxCount) c.Add($"{x.MinCount}~{x.MaxCount}개 → {y.MinCount}~{y.MaxCount}개");
                if (x.ChancePercent != y.ChancePercent) c.Add($"{x.ChancePercent}% → {y.ChancePercent}%");
                Tags(c, RecipeText.PoolIds(x).Select(p => "풀 " + RecipeText.PoolName(p, pools)), RecipeText.PoolIds(y).Select(p => "풀 " + RecipeText.PoolName(p, pools)));
                Tags(c, x.Tags, y.Tags);
                break;
            case (AlternativeSlot x, AlternativeSlot y):
                Groups(c, x, y);
                break;
        }
        return c;
    }

    private static void Groups(List<string> c, AlternativeSlot a, AlternativeSlot b)
    {
        var left = b.Groups.ToList();
        foreach (var g in a.Groups)
        {
            var other = left.FirstOrDefault(x => x.Label == g.Label);
            if (other == null)
            {
                c.Add($"그룹 삭제 '{g.Label}'");
                continue;
            }
            left.Remove(other);
            var inner = new List<string>();
            if (g.Weight != other.Weight) inner.Add($"×{g.Weight} → ×{other.Weight}");
            Tags(inner, g.Tags, other.Tags);
            if (inner.Count > 0) c.Add($"그룹 '{g.Label}' {string.Join(" ", inner)}");
        }
        foreach (var g in left) c.Add($"그룹 추가 {RecipeText.GroupLine(g)}");
    }

    private static void Tags(List<string> c, IEnumerable<string> a, IEnumerable<string> b)
    {
        List<string> x = a.ToList(), y = b.ToList();
        c.AddRange(x.Except(y).Select(t => "-" + t));
        c.AddRange(y.Except(x).Select(t => "+" + t));
        if (c.Count == 0 && !x.SequenceEqual(y)) c.Add("순서·중복이 바뀜");
    }
}
