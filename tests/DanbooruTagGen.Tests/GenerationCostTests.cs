using System.Collections.ObjectModel;
using System.Security.Cryptography;
using System.Text;
using DanbooruTagGen.Core.Generation;
using DanbooruTagGen.Core.Models;
using DanbooruTagGen.Core.Tags;

namespace DanbooruTagGen.Tests;

/// <summary>생성 비용(켜면 팬이 돌 만큼 CPU를 쓰던 문제)과, 비용을 줄이면서 출력이 바뀌지 않는지.
/// 시간 대신 "몇 번 계산했는가"를 센다 — 시간은 PC마다 흔들린다.</summary>
public class GenerationCostTests
{
    private const int Universe = 400;

    private static Tag MakeTag(int i)
    {
        var categories = Enum.GetValues<TagCategory>();
        // 자동 정렬이 실제로 순서를 바꾸도록 등급이 다른 그룹을 섞는다(일부는 미분류로 남긴다).
        string[] groups = { "배경", "눈", "행위", "시점", "품질", "미분류" };
        return new Tag($"tag_{i}", categories[i % categories.Length], 50 + i * 7919 % 90000, new List<string> { "별칭" + i, groups[i % groups.Length] });
    }

    private sealed class CountingLookup : ITagLookup
    {
        private readonly Dictionary<string, Tag> _tags = Enumerable.Range(0, Universe).Select(MakeTag).ToDictionary(t => t.Name);
        public int Calls;

        public Tag? Lookup(string tagName)
        {
            Calls++;
            return _tags.GetValueOrDefault(tagName);
        }
    }

    private static string Candidate(Random rnd)
    {
        string t = $"tag_{rnd.Next(Universe)}";
        return rnd.Next(10) switch
        {
            0 or 1 => $"({t}:1.2)",
            2 => $"3::{t}",
            3 => $"(a plain sentence, with a comma:1.1), {t}",
            4 => $"(soft light:1.0~1.3), {t}, implies:tag_{rnd.Next(Universe)}",
            _ => t,
        };
    }

    private static (Recipe Recipe, Dictionary<string, Pool> Pools, ConflictRules Rules) Build(int seed)
    {
        var rnd = new Random(seed);
        var pools = Enumerable.Range(0, 6).Select(p => new Pool
        {
            Id = "p" + p,
            Name = "p" + p,
            Candidates = new ObservableCollection<string>(Enumerable.Range(0, 12 + p * 3).Select(_ => Candidate(rnd)).Distinct()),
        }).ToDictionary(p => p.Id);

        var recipe = new Recipe { Id = "r", Name = "r" };
        recipe.Slots.Add(new FixedSlot { Label = "기본", Tags = new ObservableCollection<string> { "tag_1", "(tag_2:1.1)", "tag_3" } });
        for (int s = 0; s < 4; s++)
            recipe.Slots.Add(new RandomPoolSlot
            {
                Label = s % 2 == 0 ? "배경" : "표정",
                PoolId = "p" + s,
                MinCount = 1,
                MaxCount = 1 + s % 3,
                ChancePercent = s == 3 ? 70 : 100,
                Tags = new ObservableCollection<string> { $"tag_{10 + s}" },
                ExtraPoolIds = new ObservableCollection<string> { "p" + (s + 2) },
            });
        for (int s = 0; s < 3; s++)
        {
            var alt = new AlternativeSlot { Label = "대안" + s };
            for (int g = 0; g < 4; g++)
                alt.Groups.Add(new AlternativeGroup
                {
                    Label = "그룹" + g,
                    Weight = s == 0 ? 1 : g,
                    Tags = new ObservableCollection<string>(Enumerable.Range(0, 3).Select(_ => Candidate(rnd).Replace("3::", ""))),
                });
            recipe.Slots.Add(alt);
        }

        var rules = new ConflictRules(Enumerable.Range(0, 400).Select(i => new ConflictGroup(
            "규칙" + i, new List<string> { $"tag_{rnd.Next(Universe)}", $"tag_{Universe + i}", $"tag_{Universe - 1 - rnd.Next(Universe - 1)}" }.Distinct().ToList())));
        return (recipe, pools, rules);
    }

    private static GenerationOptions Options(bool weighted, bool local, bool order, int lines = 60) => new()
    {
        LineCount = lines,
        Seed = 4242,
        Sampling = weighted ? SamplingMode.Weighted : SamplingMode.Uniform,
        LocalConflictFiltering = local,
        AutoOrderTags = order,
        CaptureOrigins = true,
        StopWhenExhausted = true,
        Blocklist = new List<string> { "tag_7", "(tag_8:1.2)" },
    };

    private static string Hash(string text) => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(text)))[..16];

    /// <summary>줄·판정 키·줄 출처·남은 모순·경고까지 한데 묶은 지문.</summary>
    private static string Fingerprint(GenerationResult r)
    {
        var sb = new StringBuilder();
        for (int i = 0; i < r.Lines.Count; i++)
        {
            sb.Append(r.Lines[i]).Append('\n').Append(r.LineKeys[i]).Append('\n').Append(r.Origins![i].Retries);
            foreach (var s in r.Origins[i].Slots) sb.Append('|').Append(System.Text.Json.JsonSerializer.Serialize(s));
        }
        foreach (var c in r.Conflicts) sb.Append(c.LineIndex).Append(string.Join(",", c.Hits.Select(h => h.Label + string.Join("+", h.Tags))));
        return Hash(sb.Append(string.Join("/", r.Warnings)).ToString());
    }

    /// <summary>같은 시드면 예전(반복 계산하던) 코드와 한 글자도 다르지 않아야 한다. 지문은 고치기 전 코드에서 기록했다.</summary>
    [Theory]
    [InlineData(false, false, false, "4F8AA93B12C06E4D")]
    [InlineData(true, false, false, "764B9E447FB2A99C")]
    [InlineData(true, false, true, "5856AD0175F34C86")]
    [InlineData(false, true, true, "99B4D65A1AA28DFC")]
    [InlineData(true, true, true, "0D0FBE5B0438DE97")]
    public void SameSeedGivesTheSameResultAsBefore(bool weighted, bool local, bool order, string expected)
    {
        var parts = new List<string>();
        int retries = 0;
        for (int seed = 1; seed <= 6; seed++)
        {
            var (recipe, pools, rules) = Build(seed);
            var result = new WildcardGenerator().Generate(recipe, pools, Options(weighted, local, order), rules, new CountingLookup());
            retries += result.Origins!.Sum(o => o.Retries);
            parts.Add(Fingerprint(result));
        }
        if (!local) Assert.True(retries > 100, $"재추첨이 {retries}번뿐이라 버린 시도의 경로를 시험하지 못한다");
        Assert.Equal(expected, Hash(string.Join(",", parts)));
    }

    /// <summary>후보의 빈도 가중치는 생성하는 동안 변하지 않는다 — 줄 수(재추첨 수)에 비례해 다시 조회하면 안 된다.</summary>
    [Fact]
    public void FrequencyWeightsAreLookedUpOncePerGeneration()
    {
        static int CallsFor(int lines)
        {
            var (recipe, pools, rules) = Build(1);
            var lookup = new CountingLookup();
            new WildcardGenerator().Generate(recipe, pools, Options(weighted: true, local: false, order: false, lines), rules, lookup);
            return lookup.Calls;
        }

        Assert.Equal(CallsFor(10), CallsFor(60));
    }

    /// <summary>자동 정렬은 채택된 줄에만 필요하다 — 버린 시도까지 정렬하면 재추첨이 많은 레시피에서 낭비가 커진다.</summary>
    [Fact]
    public void OnlyAcceptedLinesAreReordered()
    {
        var recipe = new Recipe { Id = "r", Name = "r" };
        recipe.Slots.Add(new RandomPoolSlot { Label = "a", Tags = new ObservableCollection<string>(Enumerable.Range(0, 40).Select(i => $"tag_{i}")) });
        recipe.Slots.Add(new RandomPoolSlot { Label = "b", Tags = new ObservableCollection<string>(Enumerable.Range(100, 40).Select(i => $"tag_{i}")) });
        // 앞 슬롯 후보 40개 중 36개가 뒤 슬롯 전부와 모순이라 재추첨이 많이 일어난다.
        var others = Enumerable.Range(100, 40).Select(i => $"tag_{i}").ToArray();
        var rules = new ConflictRules(Enumerable.Range(0, 36).Select(i =>
            ConflictGroup.Bipartite("규칙" + i, new List<IReadOnlyList<string>> { new[] { $"tag_{i}" }, others })));
        var lookup = new CountingLookup();

        var result = new WildcardGenerator().Generate(recipe, new Dictionary<string, Pool>(),
            new GenerationOptions { LineCount = 20, Seed = 5, AutoOrderTags = true, CaptureOrigins = true }, rules, lookup);

        Assert.True(result.Origins!.Sum(o => o.Retries) > 60, "재추첨이 많아야 의미가 있는 시험이다");
        Assert.True(lookup.Calls <= result.Lines.Count * 2, $"줄 {result.Lines.Count}개(태그 2개씩)인데 조회가 {lookup.Calls}번");
    }

    [Theory]
    [InlineData(1, 1)]
    [InlineData(4, 1)]
    [InlineData(8, 2)]
    [InlineData(16, 4)]
    [InlineData(32, 8)]
    public void ParallelWorkUsesAQuarterOfTheLogicalCores(int logicalCores, int expected) =>
        Assert.Equal(expected, WorkBudget.ThreadsFor(logicalCores));

    [Fact]
    public void ParallelOptionsStayInsideTheBudget() =>
        Assert.Equal(WorkBudget.Threads, WorkBudget.Options().MaxDegreeOfParallelism);
}
