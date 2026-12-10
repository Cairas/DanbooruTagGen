using DanbooruTagGen.Core.Meaning;
using DanbooruTagGen.Core.Models;

namespace DanbooruTagGen.Tests.Meaning;

public class MeaningSearchTests
{
    // 풀의 뜻 글: 이름 | 후보 앞 30개(추첨 가중치 · 문장 가중치 · 밑줄을 걷은 글)
    [Fact]
    public void PoolText_joins_name_and_first_thirty()
    {
        var pool = new Pool { Name = "표정 - 부끄러움" };
        pool.Candidates.Add("2::blush");
        pool.Candidates.Add("(She hides her face behind her hands:1.3)");
        for (int i = 0; i < 40; i++) pool.Candidates.Add($"tag_{i}");

        var text = MeaningSearch.PoolText(pool);

        Assert.StartsWith("표정 - 부끄러움 | blush, She hides her face behind her hands, tag 0, tag 1, ", text);
        Assert.Contains("tag 27", text);
        Assert.DoesNotContain("tag 28", text);
    }

    // 보정(가짜 풀 14개 · 질문 10개): 맞는 풀 0.40~0.68, 가장 높은 틀린 풀 ~0.53 — 고정 기준 하나로는 못 가른다.
    // 바닥 이상이면서 1등에 가까운 것만 둔다
    [Fact]
    public void Pick_keeps_scores_near_the_best_above_floor()
    {
        var scored = new[] { ("앉기", 0.53), ("뒤에서", 0.52), ("구도", 0.44), ("위에서", 0.40) };
        Assert.Equal(new[] { "앉기", "뒤에서" }, MeaningSearch.Pick(scored, 0.40, 0.08, 8).Select(p => p.Item));

        Assert.Equal(new[] { "빛" }, MeaningSearch.Pick(new[] { ("빛", 0.40), ("황홀", 0.30) }, 0.40, 0.08, 8).Select(p => p.Item));
        Assert.Empty(MeaningSearch.Pick(new[] { ("빛", 0.39) }, 0.40, 0.08, 8));
        Assert.Equal(2, MeaningSearch.Pick(new[] { ("a", 0.6), ("b", 0.59), ("c", 0.58) }, 0.40, 0.08, 2).Count);
    }

    [Fact]
    public void PoolText_of_empty_pool_is_its_name() => Assert.Equal("빈 풀", MeaningSearch.PoolText(new Pool { Name = "빈 풀" }));
}
