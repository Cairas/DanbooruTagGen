using DanbooruTagGen.Core.Generation;
using DanbooruTagGen.Core.Models;

namespace DanbooruTagGen.Core.Workbench;

/// <summary>랜덤 후보의 자주도(추첨 가중치 접두 <c>N::</c>). 표에서 ± 버튼으로 고치는 값이다.</summary>
public static class PickWeights
{
    public const int Max = 9;

    /// <summary>TagKey가 읽는 접두 구분자와 같아야 한다(TagKey 쪽은 private이라 엔진을 건드리지 않으려고 따로 둔다).</summary>
    private const string Separator = "::";

    public static int Get(string raw) => TagKey.ParsePickWeight(raw).Weight;

    /// <summary>자주도를 바꾼 후보 문자열. 1이면 접두를 없애 원래 모양으로 돌린다(기존 데이터와 같은 모양 유지).
    /// 본문(강조 범위·implies: 조각)은 그대로 둔다.</summary>
    public static string Set(string raw, int weight)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(weight);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(weight, Max);
        var body = TagKey.ParsePickWeight(raw).Body;
        return weight == 1 ? body : $"{weight}{Separator}{body}";
    }
}

public enum CountPreset { One, OneToTwo, Two, Sometimes, Custom }

/// <summary>"한 줄에 몇 개" 버튼. 그 밖의 값은 직접 입력(Custom).</summary>
public static class CountPresets
{
    public static (int Min, int Max) Range(CountPreset preset) => preset switch
    {
        CountPreset.One => (1, 1),
        CountPreset.OneToTwo => (1, 2),
        CountPreset.Two => (2, 2),
        CountPreset.Sometimes => (0, 1),
        _ => throw new ArgumentOutOfRangeException(nameof(preset), preset, "직접 입력은 정해진 범위가 없습니다."),
    };

    public static CountPreset Of(int min, int max) => (min, max) switch
    {
        (1, 1) => CountPreset.One,
        (1, 2) => CountPreset.OneToTwo,
        (2, 2) => CountPreset.Two,
        (0, 1) => CountPreset.Sometimes,
        _ => CountPreset.Custom,
    };
}

/// <summary>공용 풀을 이 레시피 전용 사본으로 바꾼다. 공용 풀은 여러 레시피가 같이 쓰므로 작업대가 절대 고치지 않는다 —
/// 후보를 끄거나 자주도를 바꾸려 하면 먼저 이걸 부른다.</summary>
public static class LocalCopy
{
    /// <summary>슬롯 후보를 생성기가 보는 그대로(<see cref="WildcardGenerator.ResolveCandidates"/>) 슬롯에 옮기고 풀 연결을 끊는다.
    /// 바꾼 풀 이름들을 " + "로 이어 돌려준다. 붙은 풀이 (사전에) 하나도 없으면 null이고 아무것도 바꾸지 않는다.</summary>
    public static string? MakeLocal(RandomPoolSlot slot, IReadOnlyDictionary<string, Pool> pools)
    {
        var names = new[] { slot.PoolId }.Concat(slot.ExtraPoolIds)
            .Where(id => !string.IsNullOrEmpty(id) && pools.ContainsKey(id))
            .Select(id => pools[id].Name)
            .ToList();
        if (names.Count == 0) return null;

        var merged = WildcardGenerator.ResolveCandidates(slot, pools).ToList();
        slot.Tags.Clear();
        foreach (var t in merged) slot.Tags.Add(t);
        slot.PoolId = "";
        slot.ExtraPoolIds.Clear();
        return string.Join(" + ", names);
    }
}

/// <summary>장면 카드 켜고 끄기. 끄기 = 비중 0(생성기가 이미 "0이면 안 뽑음"으로 다룬다)이라 형식을 바꾸지 않는다.
/// 원래 비중은 부가 파일에 기억해 켤 때 돌려놓는다.</summary>
public static class SceneGroups
{
    public static string Key(int altOrdinal, int groupIndex) => $"{altOrdinal}/{groupIndex}";

    public static void Disable(AlternativeGroup group, string key, WorkbenchMeta meta)
    {
        if (group.Weight > 0) meta.DisabledGroupWeights[key] = group.Weight;
        group.Weight = 0;
    }

    public static void Enable(AlternativeGroup group, string key, WorkbenchMeta meta)
    {
        group.Weight = meta.DisabledGroupWeights.TryGetValue(key, out int w) && w > 0 ? w : 1;
        meta.DisabledGroupWeights.Remove(key);
    }
}
