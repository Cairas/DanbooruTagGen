using System.Text;
using DanbooruTagGen.Core.Generation;
using DanbooruTagGen.Core.Models;
using DanbooruTagGen.Core.Tags;
using DanbooruTagGen.Core.Workbench.Reading;
using Xunit;

namespace DanbooruTagGen.Tests;

public class AnimaTagsTests
{
    private static Dictionary<string, float> Rating(float general, float sensitive, float questionable, float explicitScore) => new()
    {
        ["general"] = general, ["sensitive"] = sensitive, ["questionable"] = questionable, ["explicit"] = explicitScore,
    };

    [Theory]
    [InlineData(.7f, .2f, .05f, .05f, "safe")]
    [InlineData(.2f, .6f, .1f, .1f, "sensitive")]
    [InlineData(.1f, .2f, .5f, .2f, "nsfw")]
    [InlineData(.05f, .05f, .3f, .6f, "explicit")]
    public void SafetyOf_TakesTheTopRating(float g, float s, float q, float e, string want) =>
        Assert.Equal(want, AnimaTags.SafetyOf(Rating(g, s, q, e)));

    [Fact]
    public void SafetyOf_TieGoesToTheStronger_AndNothingKnownIsNull()
    {
        Assert.Equal("explicit", AnimaTags.SafetyOf(Rating(.1f, .1f, .4f, .4f)));
        Assert.Null(AnimaTags.SafetyOf(new Dictionary<string, float>()));
        Assert.Null(AnimaTags.SafetyOf(new Dictionary<string, float> { ["other"] = .9f }));
        Assert.Equal("sensitive", AnimaTags.SafetyOf(new Dictionary<string, float> { ["sensitive"] = .3f }));
    }

    [Fact]
    public void Severity_AndStronger()
    {
        Assert.Equal(new[] { 0, 1, 2, 3, -1 }, new[] { "safe", "sensitive", "nsfw", "explicit", "smile" }.Select(AnimaTags.Severity));
        Assert.Equal("nsfw", AnimaTags.Stronger("sensitive", "nsfw"));
        Assert.Equal("nsfw", AnimaTags.Stronger("nsfw", "safe"));
        Assert.Equal("safe", AnimaTags.Stronger(null, "safe"));
        Assert.Equal("safe", AnimaTags.Stronger("safe", null));
    }

    [Fact]
    public void IsSafetyRaw_SeesWeightsButNotMixes()
    {
        Assert.True(AnimaTags.IsSafetyRaw("explicit"));
        Assert.True(AnimaTags.IsSafetyRaw("(nsfw:1.1)"));
        Assert.False(AnimaTags.IsSafetyRaw("explicit, smile"));
        Assert.False(AnimaTags.IsSafetyRaw("smile"));
        Assert.False(AnimaTags.IsSafetyRaw(""));
        Assert.False(AnimaTags.IsSafetyRaw("(A woman keeps the safe closed:1.7)"));
    }

    [Fact]
    public void PairText_Card_LeavesSafetyOut_SoRememberedJudgmentsKeep()
    {
        var before = new AlternativeGroup { Label = "a", Tags = { "(A woman sits on a bed:1.7)", "smile" } };
        var after = new AlternativeGroup { Label = "a", Tags = { "(A woman sits on a bed:1.7)", "explicit", "smile" } };
        Assert.Equal(PairText.Card(before), PairText.Card(after));
    }

    [Fact]
    public void TagHints_Words_LeavesSafetyOut() =>
        Assert.Equal("smile, bed", TagHints.Words(new[] { "explicit", "smile", "(safe:1.1)", "bed" }, null));

    [Fact]
    public void TagOrdering_PutsSafetyWithQuality()
    {
        var order = new TagOrdering(new FakeTagLookup().Add("1girl", 0, "인원").Add("smile", 0, "미소", "표정"));
        Assert.Equal(new[] { "masterpiece", "explicit", "1girl", "smile" }, order.Reorder(new[] { "masterpiece", "1girl", "smile", "explicit" }));
    }

    [Fact]
    public void TagDatabase_KnowsSafetyTags_ButFileEntriesWin()
    {
        var f = Path.GetTempFileName();
        try
        {
            File.WriteAllText(f, "safe,0,1234,\"금고\"\nsmile,0,10,\n", new UTF8Encoding(false));
            var db = TagDatabase.LoadFromFiles(new[] { f });
            Assert.Equal(TagCategory.Meta, db.Lookup("explicit")!.Category);
            Assert.True(db.Lookup("explicit")!.IsNsfw);
            Assert.Equal(TagCategory.General, db.Lookup("safe")!.Category);   // 파일에 있으면 파일 것
            Assert.Equal(1234, db.Lookup("safe")!.PostCount);
            Assert.Equal(2 + AnimaTags.Known.Count - 1, db.Count);
        }
        finally { File.Delete(f); }
    }
}
