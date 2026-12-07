using DanbooruTagGen.Core.Generation;

namespace DanbooruTagGen.Core.Models;

/// <summary>성인 레시피 표시(설계 2026-12-08): 이름 앞의 🔞(번들 팩 전부가 지키는 규칙)와 판정 하나.
/// 레시피 라이브러리 · 일괄 생성 목록의 일반/성인 보기와 작업대의 [🔞] 버튼이 모두 이것만 쓴다.</summary>
public static class AdultMark
{
    public const string Mark = "🔞";

    /// <summary>이름이 🔞로 시작하는지(앞 공백은 무시).</summary>
    public static bool HasMark(string name) => name.TrimStart().StartsWith(Mark, StringComparison.Ordinal);

    /// <summary>이름 앞에 "🔞 "를 붙인다. 이미 있으면 그대로.</summary>
    public static string Add(string name) => HasMark(name) ? name : $"{Mark} {name.Trim()}";

    /// <summary>앞의 🔞 하나와 그 뒤 공백을 뗀다. 표시가 없으면 그대로. 🔞만 있었으면 빈 문자열.</summary>
    public static string Remove(string name) =>
        HasMark(name) ? name.TrimStart()[Mark.Length..].TrimStart() : name;

    /// <summary>이름에 🔞가 있거나, 슬롯 태그 · 참조 풀 후보에 성인 태그가 하나라도 있으면 성인.
    /// 꺼진 슬롯도 본다(켜면 바로 성인이 되니). 태그 사전이 없으면 이름만 본다.</summary>
    public static bool IsAdult(Recipe recipe, ITagLookup? lookup, IReadOnlyList<Pool> pools)
    {
        if (HasMark(recipe.Name)) return true;
        if (lookup is null) return false;
        bool Nsfw(string tag) => lookup.Lookup(tag)?.IsNsfw == true;

        foreach (var slot in recipe.Slots)
        {
            IEnumerable<string> tags = slot switch
            {
                FixedSlot f => f.Tags,
                RandomPoolSlot r => r.Tags,
                AlternativeSlot a => a.Groups.SelectMany(g => g.Tags),
                _ => [],
            };
            if (tags.Any(Nsfw)) return true;
            if (slot is not RandomPoolSlot random) continue;

            foreach (var id in random.ExtraPoolIds.Prepend(random.PoolId))
            {
                if (string.IsNullOrEmpty(id)) continue;
                if (pools.FirstOrDefault(p => p.Id == id) is { } pool && pool.Candidates.Any(Nsfw)) return true;
            }
        }
        return false;
    }
}
