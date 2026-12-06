using DanbooruTagGen.Core.Generation;
using DanbooruTagGen.Core.Models;
using DanbooruTagGen.Core.Tags;
using DanbooruTagGen.Core.Workbench;

namespace DanbooruTagGen.Tests;

public class LocalRecommenderTests
{
    private static Tag T(string name, int posts, string group, bool nsfw = false) =>
        new(name, TagCategory.General, posts, new[] { group }, "", nsfw);

    private static readonly TagDatabase Db = TagDatabase.FromTags(new[]
    {
        T("smile", 900, "표정"), T("blush", 800, "표정"), T("open_mouth", 700, "표정"), T("ahegao", 600, "표정", nsfw: true),
        T("sitting", 900, "포즈"), T("standing", 800, "포즈"),
        T("long_hair", 990, "머리"), T("short_hair", 980, "머리"), T("very_long_hair", 970, "머리"), T("ponytail", 960, "머리"),
        T("twintails", 950, "머리"), T("braid", 940, "머리"), T("bob_cut", 930, "머리"), T("hair_bun", 920, "머리"),
        T("ahoge", 910, "머리"), T("sidelocks", 900, "머리"), T("bangs", 890, "머리"), T("hair_over_one_eye", 880, "머리"),
        T("messy_hair", 870, "머리"), T("wet_hair", 860, "머리", nsfw: true),
    });

    private static readonly ConflictRules Rules = new(new[]
    {
        new ConflictGroup("머리 길이", new[] { "short_hair", "long_hair", "very_long_hair" }),
    });

    private static LocalRecommender Rec(params Pool[] pools) => new(pools, Db, Rules);

    private static Pool P(string name, params string[] candidates)
    {
        var p = new Pool { Name = name };
        foreach (var c in candidates) p.Candidates.Add(c);
        return p;
    }

    private static readonly IReadOnlySet<string> Analyzed = new HashSet<string> { "smile", "blush" };

    [Fact]
    public void SuggestPools_RanksByOverlap()
    {
        var one = P("[축] 표정 하나", "smile", "open_mouth", "(blush:0.8)");
        var two = P("[축] 표정 둘", "smile", "blush", "open_mouth");
        var small = P("[축] 표정 셋", "2::smile", "blush");
        var none = P("[축] 표정 넷", "open_mouth");
        var result = Rec(none, one, small, two).SuggestPools("표정", Analyzed, allowNsfw: false);
        // 겹침 2가 셋(one·two·small), 그중 후보 수가 많은 쪽 먼저(one·two 동률은 원래 순서), 겹침 0이 마지막
        Assert.Equal(new[] { "[축] 표정 하나", "[축] 표정 둘", "[축] 표정 셋", "[축] 표정 넷" }, result.Select(s => s.Pool.Name));
        Assert.Equal(new[] { 2, 2, 2, 0 }, result.Select(s => s.Overlap));
        Assert.All(result, s => Assert.Equal("표정", s.MajorityGroup));
    }

    [Fact]
    public void SuggestPools_OnlyMatchingMajorityGroup()
    {
        var pose = P("[축] 포즈", "sitting", "standing", "smile");
        var face = P("[축] 얼굴", "smile");
        var result = Rec(pose, face).SuggestPools("표정", Analyzed, allowNsfw: false);
        Assert.Equal(new[] { "[축] 얼굴" }, result.Select(s => s.Pool.Name));
        Assert.Equal(2, Rec(pose, face, P("a", "sitting"), P("b", "sitting"), P("c", "sitting")).SuggestPools("포즈", Analyzed, false, limit: 2).Count);
    }

    [Fact]
    public void SuggestPools_HidesNsfwUnlessAllowed()
    {
        var adult = P("[축🔞] 표정", "smile", "ahegao");
        var safe = P("[축] 표정", "open_mouth");
        Assert.Equal(new[] { "[축] 표정" }, Rec(adult, safe).SuggestPools("표정", Analyzed, allowNsfw: false).Select(s => s.Pool.Name));
        Assert.Equal(new[] { "[축🔞] 표정", "[축] 표정" }, Rec(adult, safe).SuggestPools("표정", Analyzed, allowNsfw: true).Select(s => s.Pool.Name));
    }

    [Fact]
    public void SuggestTags_SkipsPresentAndConflicting_ByPostCount_MaxEight()
    {
        var present = new HashSet<string> { "ponytail", "long_hair" };
        var result = Rec().SuggestTags("머리", present, fixedTags: new[] { "1girl", "long_hair" }, allowNsfw: false);
        Assert.Equal(new[] { "twintails", "braid", "bob_cut", "hair_bun", "ahoge", "sidelocks", "bangs", "hair_over_one_eye" },
            result.Select(t => t.Name));

        var adult = Rec().SuggestTags("머리", present, new[] { "long_hair" }, allowNsfw: true, limit: 20);
        Assert.Contains(adult, t => t.Name == "wet_hair");
        Assert.DoesNotContain(adult, t => t.Name is "short_hair" or "very_long_hair");
    }

    [Fact]
    public void SuggestTags_FixedAlreadyConflicting_DoesNotFilterByConflict()
    {
        var result = Rec().SuggestTags("머리", new HashSet<string>(), new[] { "long_hair", "short_hair" }, allowNsfw: false, limit: 3);
        Assert.Equal(new[] { "long_hair", "short_hair", "very_long_hair" }, result.Select(t => t.Name));
    }

    [Fact]
    public void HasNsfw_DetectsAdultTagInRaws()
    {
        Assert.False(LocalRecommender.HasNsfw(new[] { "smile", "(blush:1.2)", "unknown" }, Db));
        Assert.True(LocalRecommender.HasNsfw(new[] { "smile", "2::ahegao" }, Db));
    }
}
