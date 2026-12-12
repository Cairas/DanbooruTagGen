namespace DanbooruTagGen.Core.Characters;

/// <summary>섞을 값 하나. <paramref name="Min"/>~<paramref name="Max"/>는 머리 모양이 되는 머리 길이(0 아주 짧음 … 4 아주 긺),
/// 머리 길이 값은 자기 길이가 둘 다에 들어 있다. 사용자가 더한 값은 다 된다.
/// <paramref name="Rare"/>는 튀는 값이라 처음에는 꺼 둔다.</summary>
public sealed record MixValue(string Ko, string En, int Min = 0, int Max = 4, bool Rare = false);

/// <summary>백지부터 만들 때의 종류 하나: 값이 여럿이면 섞고, 하나면 고정이다.</summary>
/// <param name="Share">이 특징을 붙일 사람의 몫(0~1). 나머지 사람에게는 없다.</param>
public sealed record MixKind(TraitKind Kind, IReadOnlyList<MixValue> Values, double Share = 1);

/// <summary>만들 사람 하나의 생김새 조합.</summary>
public sealed record PersonMix(IReadOnlyDictionary<TraitKind, MixValue> Values)
{
    public int DifferenceFrom(PersonMix other, IReadOnlyCollection<TraitKind> mixed) => mixed.Count(k => Values.GetValueOrDefault(k) != other.Values.GetValueOrDefault(k));
}

/// <summary>특징을 나누는 일은 앱이 한다(설계 2026-12-12): 모델에게 맡기면 비슷한 인물로 쏠린다.
/// 값마다 고르게 나오고, 누구든 서로 섞는 종류 중 셋 이상이 다르다(섞는 종류가 셋보다 적으면 조합만 겹치지 않는다).</summary>
public static class PersonMixer
{
    public const int MinDifferent = 3;
    private const int Tries = 400;

    /// <summary>이 값들로 만들 수 있는 사람 수의 위쪽 한계. 이보다 많이 달라면 창이 먼저 알린다.</summary>
    public static int MostPossible(IReadOnlyList<MixKind> kinds)
    {
        var counts = kinds.Where(k => k.Values.Count > 1).Select(k => k.Values.Count).OrderBy(n => n).ToList();
        long most = 1;
        foreach (int n in counts.Take(Math.Max(1, counts.Count - Needed(counts.Count) + 1))) most = Math.Min(int.MaxValue, most * n);
        return (int)most;
    }

    private static int Needed(int mixed) => mixed < MinDifferent ? 1 : MinDifferent;

    /// <summary>조합이 모자라면 만들 수 있는 만큼만 돌려준다.</summary>
    /// <param name="others">이미 있는 사람들 — 이들과도 달라야 한다([다시 섞기]).</param>
    public static IReadOnlyList<PersonMix> Mix(IReadOnlyList<MixKind> kinds, int count, Random random, IReadOnlyList<PersonMix>? others = null)
    {
        var used = kinds.ToDictionary(k => k.Kind, k => k.Values.ToDictionary(v => v, _ => 0));
        var mixed = kinds.Where(k => k.Values.Count > 1).Select(k => k.Kind).ToList();
        int needed = mixed.Count == 0 ? 0 : Needed(mixed.Count);
        var all = new List<PersonMix>(others ?? Array.Empty<PersonMix>());
        foreach (var person in all) Count(person);

        var made = new List<PersonMix>();
        while (made.Count < count)
        {
            PersonMix? next = null;
            for (int t = 0; t < Tries && next is null; t++)
            {
                // 처음에는 덜 나온 값에서, 안 되면 점점 아무 값이나
                var draw = new PersonMix(kinds.Where(k => k.Share >= 1 || random.NextDouble() < k.Share).ToDictionary(k => k.Kind, k => Draw(k, t)));
                if (Fits(draw) && all.All(p => draw.DifferenceFrom(p, mixed) >= needed)) next = draw;
            }
            if (next is null) break;
            Count(next);
            all.Add(next);
            made.Add(next);
            if (mixed.Count == 0) break;   // 다 고정이면 한 사람뿐이다
        }
        return made;

        MixValue Draw(MixKind kind, int tryIndex)
        {
            var counts = used[kind.Kind];
            int limit = counts.Values.Min() + tryIndex / 40;
            var pool = kind.Values.Where(v => counts[v] <= limit).ToList();
            return pool[random.Next(pool.Count)];
        }

        void Count(PersonMix person)
        {
            foreach (var (kind, value) in person.Values)
                if (used.TryGetValue(kind, out var counts) && counts.ContainsKey(value)) counts[value]++;
        }
    }

    /// <summary>머리 길이와 머리 모양이 함께 될 수 있나(아주 짧은 머리 + 긴 땋은 머리는 안 된다).</summary>
    private static bool Fits(PersonMix person) =>
        !person.Values.TryGetValue(TraitKind.HairLength, out var length) || !person.Values.TryGetValue(TraitKind.HairStyle, out var style)
        || (length.Max >= style.Min && length.Min <= style.Max);
}
