using DanbooruTagGen.Core.Generation;
using Xunit;

namespace DanbooruTagGen.Tests;

/// <summary>사전 점검(<see cref="ConflictRules.AnalyzeRecipe(IReadOnlyList{SlotSpec})"/>)의 면제·다인수 억제가
/// 생성기 판정(<see cref="ConflictRules.Detect"/>)과 같은 기준인지 본다.
/// <para>왜: 생성기는 "그 줄 전체"에 면제 태그나 다인수 마커가 있는지를 한 곳에서 보는데, 사전 점검은 출처(고정·ALT
/// 그룹·풀 후보·예산)마다 면제를 따로 구현해서 경로마다 빠진 곳이 달랐다 — ALT 그룹 하나에 vaginal·anal·
/// double_penetration을 같이 넣으면 생성은 멀쩡한데 점검은 "항상 모순"으로 막았다(preset-r-ztest, 2026-12-03).
/// 사례 테스트로는 다음 빈틈을 못 막으므로, 작은 레시피를 무작위로 만들어 나올 수 있는 줄을 전부 판정기에 돌려 보고
/// 점검 결과와 대조한다.</para></summary>
public class ConflictSuppressionAnalysisTests
{
    private static ConflictRules Penetration() => new(new[]
    {
        new ConflictGroup("삽입 부위", new[] { "vaginal", "anal" }, ConflictScope.Scene,
            new[] { "double_penetration", "triple_penetration" }),
    });

    private static ConflictRules EyeColor() => new(new[]
    {
        new ConflictGroup("눈 색", new[] { "blue_eyes", "red_eyes" }, ConflictScope.Character),
    });

    [Fact]
    public void AltGroupCarryingExceptTagIsNotAConflict()
    {
        // 그룹이 뽑히면 면제 태그도 늘 같이 나온다 → 생성기는 면제한다.
        Assert.Empty(Penetration().AnalyzeRecipe(new[]
        {
            new SlotSpec(new[] { "1girl" }, 1, IsFixed: true),
            new SlotSpec(new[] { "double_penetration", "vaginal", "anal" }, 3, IsFixed: false, AltGroupOwnerId: 0),
            new SlotSpec(new[] { "vaginal", "missionary" }, 2, IsFixed: false, AltGroupOwnerId: 0),
        }));
    }

    [Fact]
    public void FixedMemberWithAltGroupCarryingExceptTagIsNotAConflict()
    {
        // 고정 anal + (vaginal, double_penetration) 그룹: 그 그룹이 나오는 줄엔 면제 태그가 늘 있다.
        Assert.Empty(Penetration().AnalyzeRecipe(new[]
        {
            new SlotSpec(new[] { "anal" }, 1, IsFixed: true),
            new SlotSpec(new[] { "vaginal", "double_penetration" }, 2, IsFixed: false, AltGroupOwnerId: 0),
            new SlotSpec(new[] { "kiss" }, 1, IsFixed: false, AltGroupOwnerId: 0),
        }));
    }

    [Fact]
    public void PoolBundleCarryingExceptTagIsNotAConflictWithFixed()
    {
        Assert.Empty(Penetration().AnalyzeRecipe(new[]
        {
            new SlotSpec(new[] { "anal" }, 1, IsFixed: true),
            new SlotSpec(new[] { "vaginal, double_penetration", "kiss" }, 1, IsFixed: false),
        }));
    }

    [Fact]
    public void AltGroupWithMultiPersonMarkerSuppressesCharacterRule()
    {
        Assert.Empty(EyeColor().AnalyzeRecipe(new[]
        {
            new SlotSpec(new[] { "2girls", "blue_eyes", "red_eyes" }, 3, IsFixed: false, AltGroupOwnerId: 0),
            new SlotSpec(new[] { "solo", "blue_eyes" }, 2, IsFixed: false, AltGroupOwnerId: 0),
        }));
    }

    [Fact]
    public void BudgetOptionWithMultiPersonMarkerIsSuppressed()
    {
        var rules = new ConflictRules(new[]
        {
            ConflictGroup.WithBudget("그의 손", "hands", 1, new[] { ("grab_a", 1), ("grab_b", 1) },
                ConflictScope.Character),
        });
        Assert.Empty(rules.AnalyzeRecipe(new[]
        {
            new SlotSpec(new[] { "2boys", "grab_a", "grab_b" }, 3, IsFixed: false, AltGroupOwnerId: 0),
            new SlotSpec(new[] { "kiss" }, 1, IsFixed: false, AltGroupOwnerId: 0),
        }));
    }

    [Fact]
    public void AltGroupWithBothMembersIsStillDefiniteWithoutExcept()
    {
        var hit = Assert.Single(Penetration().AnalyzeRecipe(new[]
        {
            new SlotSpec(new[] { "vaginal", "anal" }, 2, IsFixed: false, AltGroupOwnerId: 0),
            new SlotSpec(new[] { "kiss" }, 1, IsFixed: false, AltGroupOwnerId: 0),
        }));
        Assert.Equal(ConflictSeverity.Definite, hit.Severity);
    }

    [Fact]
    public void ExceptFromAnotherSlotMakesItPossibleNotDefinite()
    {
        // 그룹 자체는 모순이지만 다른 슬롯이 가끔 면제 태그를 가져오면 그 줄은 살아남는다 → "가끔".
        var hit = Assert.Single(Penetration().AnalyzeRecipe(new[]
        {
            new SlotSpec(new[] { "vaginal", "anal" }, 2, IsFixed: false, AltGroupOwnerId: 0),
            new SlotSpec(new[] { "double_penetration" }, 1, IsFixed: false, AltGroupOwnerId: 1),
            new SlotSpec(new[] { "kiss" }, 1, IsFixed: false, AltGroupOwnerId: 1),
        }));
        Assert.Equal(ConflictSeverity.Possible, hit.Severity);
    }

    [Fact]
    public void AltSlotWhoseEveryGroupCarriesExceptSuppressesTheRule()
    {
        // 어느 그룹이 뽑혀도 면제 태그가 온다 → 매 줄 면제.
        Assert.Empty(Penetration().AnalyzeRecipe(new[]
        {
            new SlotSpec(new[] { "vaginal", "anal" }, 2, IsFixed: true),
            new SlotSpec(new[] { "double_penetration" }, 1, IsFixed: false, AltGroupOwnerId: 0),
            new SlotSpec(new[] { "triple_penetration", "kiss" }, 2, IsFixed: false, AltGroupOwnerId: 0),
        }));
    }

    [Fact]
    public void FixedMemberAgainstAltGroupMemberIsDefinite()
    {
        // 그 그룹이 뽑히면 매번 고정과 부딪힌다 → 그 그룹은 한 번도 못 나온다 → "항상"(2026-12-04 결정).
        var hit = Assert.Single(Penetration().AnalyzeRecipe(new[]
        {
            new SlotSpec(new[] { "anal" }, 1, IsFixed: true),
            new SlotSpec(new[] { "vaginal", "missionary" }, 2, IsFixed: false, AltGroupOwnerId: 0),
            new SlotSpec(new[] { "kiss" }, 1, IsFixed: false, AltGroupOwnerId: 0),
        }));
        Assert.Equal(ConflictSeverity.Definite, hit.Severity);
    }

    [Fact]
    public void FixedMemberAgainstPoolCandidateStaysPossible()
    {
        // 풀은 그 후보를 가끔만 뽑고 다른 후보로 살아남는다 → "가끔".
        var hit = Assert.Single(Penetration().AnalyzeRecipe(new[]
        {
            new SlotSpec(new[] { "anal" }, 1, IsFixed: true),
            new SlotSpec(new[] { "vaginal", "kiss" }, 1, IsFixed: false),
        }));
        Assert.Equal(ConflictSeverity.Possible, hit.Severity);
    }

    // ── 생성기 판정과의 대조(무작위) ─────────────────────────────────

    private static readonly string[] Members = { "m0", "m1", "m2", "m3" };
    private static readonly string[] Others = { "x", "y", "ex", "2girls" };

    private static ConflictGroup RandomRule(Random rnd)
    {
        var scope = rnd.Next(2) == 0 ? ConflictScope.Scene : ConflictScope.Character;
        string[]? except = rnd.Next(3) == 0 ? null : new[] { "ex" };
        return rnd.Next(3) switch
        {
            0 => new ConflictGroup("r", Members.Take(rnd.Next(2, 5)).ToList(), scope, except),
            1 => ConflictGroup.Bipartite("r", new IReadOnlyList<string>[] { new[] { "m0", "m1" }, new[] { "m2" }, new[] { "m3" } }
                .Take(rnd.Next(2, 4)).ToList(), scope, except),
            _ => ConflictGroup.WithBudget("r", "res", rnd.Next(0, 3),
                Members.Select(m => (m, rnd.Next(0, 3))).ToList(), scope, except),
        };
    }

    private static string RandomTag(Random rnd) =>
        rnd.Next(2) == 0 ? Members[rnd.Next(Members.Length)] : Others[rnd.Next(Others.Length)];

    private static List<string> RandomTags(Random rnd, int min, int max) =>
        Enumerable.Range(0, rnd.Next(min, max + 1)).Select(_ => RandomTag(rnd)).Distinct().ToList();

    /// <summary>고정 0~1개, ALT 슬롯 0~2개(그룹 1~3개), 풀 슬롯 0~2개(후보 1~3개, 묶음 후보 포함, MaxCount 1~2).</summary>
    private static List<SlotSpec> RandomSlots(Random rnd)
    {
        var slots = new List<SlotSpec>();
        if (rnd.Next(2) == 0)
        {
            var f = RandomTags(rnd, 1, 2);
            slots.Add(new SlotSpec(f, f.Count, IsFixed: true));
        }
        int alts = rnd.Next(3);
        for (int owner = 0; owner < alts; owner++)
            for (int g = rnd.Next(1, 4); g > 0; g--)
            {
                var t = RandomTags(rnd, 1, 3);
                slots.Add(new SlotSpec(t, t.Count, IsFixed: false, owner));
            }
        for (int p = rnd.Next(3); p > 0; p--)
        {
            var cands = Enumerable.Range(0, rnd.Next(1, 4))
                .Select(_ => rnd.Next(3) == 0 ? string.Join(", ", RandomTags(rnd, 2, 2)) : RandomTag(rnd))
                .Distinct().ToList();
            slots.Add(new SlotSpec(cands, rnd.Next(1, 3), IsFixed: false));
        }
        return slots;
    }

    /// <summary>나올 수 있는 줄 전부: 고정 전부 + ALT 슬롯마다 그룹 하나 + 풀 슬롯마다 후보 0~MaxCount개.
    /// Choices는 그 줄을 만든 선택지(고정 = -1, ALT 그룹 = 슬롯 인덱스).</summary>
    private static List<(List<string> Tags, HashSet<int> Choices)> AllLines(List<SlotSpec> slots)
    {
        var fixedTags = slots.Where(s => s.IsFixed).SelectMany(s => s.Tags).ToList();
        var sources = new List<List<(List<string> Tags, int? Choice)>>();
        foreach (var owner in slots.Select((s, i) => (s, i)).Where(x => x.s.AltGroupOwnerId != null).GroupBy(x => x.s.AltGroupOwnerId))
            sources.Add(owner.Select(x => (x.s.Tags.ToList(), (int?)x.i)).ToList());
        foreach (var pool in slots.Where(s => !s.IsFixed && s.AltGroupOwnerId == null))
        {
            var options = new List<(List<string>, int?)> { (new List<string>(), null) };
            var c = pool.Tags;
            for (int i = 0; i < c.Count; i++)
            {
                options.Add((new List<string> { c[i] }, null));
                if (pool.MaxCount >= 2)
                    for (int j = i + 1; j < c.Count; j++) options.Add((new List<string> { c[i], c[j] }, null));
            }
            sources.Add(options);
        }

        var lines = new List<(List<string>, HashSet<int>)> { (fixedTags, new HashSet<int> { -1 }) };
        foreach (var options in sources)
            lines = lines.SelectMany(l => options.Select(o =>
            {
                var choices = new HashSet<int>(l.Item2);
                if (o.Choice is int ch) choices.Add(ch);
                return (l.Item1.Concat(o.Tags).ToList(), choices);
            })).ToList();
        return lines;
    }

    [Fact]
    public void StaticAnalysisMatchesRuntimeOnRandomRecipes()
    {
        var rnd = new Random(20261203);
        for (int iter = 0; iter < 4000; iter++)
        {
            var rule = RandomRule(rnd);
            var rules = new ConflictRules(new[] { rule });
            var slots = RandomSlots(rnd);
            var lines = AllLines(slots);
            var violating = lines.Where(l => rules.Detect(l.Tags).Count > 0).ToList();
            var report = rules.AnalyzeRecipe(slots);
            string Where() => $"iter {iter}: rule {rule.Kind}/{rule.Scope}/except={(rule.Except is null ? "-" : string.Join(",", rule.Except))}"
                + $" tags={string.Join(",", rule.Tags)}{(rule.Budget is { } b ? $" limit={b.Limit} costs={string.Join(",", b.Costs)}" : "")}\n"
                + string.Join("\n", slots.Select((s, i) => $"  [{i}] {(s.IsFixed ? "fixed" : s.AltGroupOwnerId is int o ? $"alt{o}" : $"pool max{s.MaxCount}")}: {string.Join(" | ", s.Tags)}"))
                + $"\n  report: {string.Join("; ", report.Select(r => $"{r.Severity} {string.Join("+", r.Tags)}"))}"
                + $"\n  violating lines: {violating.Count}/{lines.Count}";

            // 놓치지 않는다: 깨지는 줄이 하나라도 있으면 점검이 보고한다.
            if (violating.Count > 0) Assert.True(report.Count > 0, "놓침 — " + Where());
            // 지어내지 않는다: 깨지는 줄이 없으면 점검도 조용하다.
            if (violating.Count == 0) Assert.True(report.Count == 0, "오탐 — " + Where());
            // "항상"은 그 선택지(고정 또는 ALT 그룹 하나)가 들어간 줄이 전부 깨질 때만.
            if (report.Any(r => r.Severity == ConflictSeverity.Definite))
            {
                var choices = lines.SelectMany(l => l.Choices).Distinct();
                bool someChoiceAlwaysBreaks = choices.Any(ch =>
                    lines.Where(l => l.Choices.Contains(ch)).All(l => rules.Detect(l.Tags).Count > 0));
                Assert.True(someChoiceAlwaysBreaks, "'항상' 과장 — " + Where());
            }
            // 거꾸로, 선택지(고정 또는 ALT 그룹 하나)가 고정과 합친 것만으로 이미 깨지고 그 선택지가 든 줄이 하나도
            // 살아남지 못하면 "항상"이어야 한다. (다른 ALT 슬롯이 늘 가져오는 멤버와 부딪히는 경우는 아직 "가끔"이라 뺀다.)
            var fixedTags = slots.Where(s => s.IsFixed).SelectMany(s => s.Tags).ToList();
            foreach (var ch in lines.SelectMany(l => l.Choices).Distinct())
            {
                var own = ch < 0 ? fixedTags : fixedTags.Concat(slots[ch].Tags).ToList();
                if (rules.Detect(own).Count == 0) continue;
                if (lines.Where(l => l.Choices.Contains(ch)).Any(l => rules.Detect(l.Tags).Count == 0)) continue;
                Assert.True(report.Any(r => r.Severity == ConflictSeverity.Definite), $"'항상' 놓침(선택지 {ch}) — " + Where());
            }
        }
    }
}
