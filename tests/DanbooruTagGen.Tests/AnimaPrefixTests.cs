using DanbooruTagGen.Core.Generation;
using Xunit;

namespace DanbooruTagGen.Tests;

public class AnimaPrefixTests
{
    private const string OldDefault =
        "masterpiece, score_9, score_8, score_7, score_6, best quality, amazing quality, very aesthetic, extremely detailed, very detailed, absurdres, newest, highres, uncensored";

    [Fact]
    public void Recommended_HasNoNotes() => Assert.Empty(AnimaPrefix.Notes(AnimaPrefix.Recommended));

    [Fact]
    public void CardWords_HaveNoNotes() =>
        Assert.Empty(AnimaPrefix.Notes("year 2025, newest, good quality, score_5, highres, absurdres, official art, (masterpiece:1.2)"));

    [Fact]
    public void OldDefault_NamesEachProblem()
    {
        var notes = AnimaPrefix.Notes(OldDefault);
        Assert.Equal(3, notes.Count);
        Assert.Contains(notes, n => n.Contains("amazing quality · very aesthetic · extremely detailed · very detailed"));
        Assert.Contains(notes, n => n.Contains("점수 태그가 4개") && n.Contains("score_7 하나"));
        Assert.Contains(notes, n => n.StartsWith("uncensored"));
        Assert.DoesNotContain(notes, n => n.Contains("absurdres") || n.Contains("newest") || n.Contains("highres"));
    }

    [Fact]
    public void PonyScores_AndSafetyTags_AreNamed()
    {
        var notes = AnimaPrefix.Notes("score_9, score_8_up, masterpiece, safe, Explicit");
        Assert.Contains(notes, n => n.StartsWith("score_8_up") && n.Contains("Pony"));
        Assert.Contains(notes, n => n.StartsWith("safe · Explicit") && n.Contains("카드마다"));
        Assert.DoesNotContain(notes, n => n.Contains("점수 태그가"));   // 숫자만 쓴 점수 태그는 하나
    }

    [Fact]
    public void SameWordTwice_IsNamedOnce_AndEmptyHasNoNotes()
    {
        Assert.Equal("very aesthetic — Anima 공식 카드에 없는 낱말입니다(토큰만 쓰고 잘 듣지 않습니다)",
            Assert.Single(AnimaPrefix.Notes("very aesthetic, masterpiece, very_aesthetic")));
        Assert.Empty(AnimaPrefix.Notes(""));
        Assert.Empty(AnimaPrefix.Notes("  ,  "));
    }
}
