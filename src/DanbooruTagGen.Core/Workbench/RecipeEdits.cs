using System.Text.Json;
using DanbooruTagGen.Core.Models;
using DanbooruTagGen.Core.Persistence;

namespace DanbooruTagGen.Core.Workbench;

/// <summary>레시피 안의 태그 자리. <paramref name="GroupIndex"/>는 대안 슬롯일 때만 쓴다.</summary>
public readonly record struct TagLocation(int SlotIndex, int GroupIndex = -1);

/// <summary>칩 넣기·빼기·옮기기와 슬롯 가져오기. 모두 레시피를 직접 고친다.</summary>
public static class RecipeEdits
{
    /// <summary>같은 태그(가중치·접두만 다른 것 포함)가 이미 있으면 넣지 않고 false.</summary>
    public static bool AddTag(Recipe recipe, TagLocation at, string raw)
    {
        if (TagsAt(recipe, at) is not { } tags || CandidateKeys.Overlaps(tags, raw)) return false;
        tags.Add(raw);
        return true;
    }

    public static bool RemoveTag(Recipe recipe, TagLocation at, string raw) => TagsAt(recipe, at)?.Remove(raw) ?? false;

    /// <summary>원문 그대로 옮긴다(가중치·접두 유지). 대상에 같은 태그가 이미 있으면 원래 자리에서만 빼서 하나로 합친다.</summary>
    public static bool MoveTag(Recipe recipe, TagLocation from, TagLocation to, string raw)
    {
        if (from == to || TagsAt(recipe, from) is not { } source || TagsAt(recipe, to) is not { } target) return false;
        if (!source.Remove(raw)) return false;
        if (!CandidateKeys.Overlaps(target, raw)) target.Add(raw);
        return true;
    }

    /// <summary>다른 레시피의 슬롯을 깊은 복사해 넣는다(JSON 왕복 — 저장 형식 그대로라 빠지는 속성이 없다).
    /// 라벨이 겹치면 " 2", " 3"…을 붙인다. 같은 종류의 마지막 슬롯 뒤에, 없으면 조립 순서(고정 → 장면 → 변주) 자리에 넣는다.</summary>
    public static Slot CopySlotFrom(Recipe source, int slotIndex, Recipe target)
    {
        var json = JsonSerializer.Serialize(source.Slots[slotIndex], JsonStore.Options);
        var copy = JsonSerializer.Deserialize<Slot>(json, JsonStore.Options)!;
        copy.Label = UniqueLabel(target, copy.Label);

        int last = target.Slots.FindLastIndex(s => s.GetType() == copy.GetType());
        int at = last >= 0 ? last + 1 : copy switch
        {
            FixedSlot => 0,
            AlternativeSlot => target.Slots.FindLastIndex(s => s is FixedSlot) + 1,
            _ => target.Slots.Count,
        };
        target.Slots.Insert(at, copy);
        return copy;
    }

    /// <summary>그 자리의 태그 목록(없는 자리면 null). 원문 고치기처럼 목록을 직접 다뤄야 할 때 쓴다.</summary>
    public static IList<string>? TagsAt(Recipe recipe, TagLocation at)
    {
        if (at.SlotIndex < 0 || at.SlotIndex >= recipe.Slots.Count) return null;
        return recipe.Slots[at.SlotIndex] switch
        {
            FixedSlot f => f.Tags,
            RandomPoolSlot r => r.Tags,
            AlternativeSlot a when at.GroupIndex >= 0 && at.GroupIndex < a.Groups.Count => a.Groups[at.GroupIndex].Tags,
            _ => null,
        };
    }

    private static string UniqueLabel(Recipe recipe, string label)
    {
        if (!recipe.Slots.Any(s => s.Label == label)) return label;
        for (int n = 2; ; n++)
            if (!recipe.Slots.Any(s => s.Label == $"{label} {n}")) return $"{label} {n}";
    }
}
