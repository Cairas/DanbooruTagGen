using DanbooruTagGen.Core.Workbench.Reading;

namespace DanbooruTagGen.Tests.Reading;

/// <summary>헷갈리기 쉬운 태그의 뜻(단부루 위키, docs/picture-expression-research.md 5절): 상태를 행동으로 읽으면 손이 늘고, 몸속을 말하면 구멍이 그려진다.</summary>
public class TagGlossaryTests
{
    [Fact]
    public void Gaping_IsAState_WithNoHands()
    {
        var gloss = Assert.Single(TagGlossary.For(["gaping"]));
        Assert.StartsWith("gaping = the anus or pussy stays open by itself", gloss);
        Assert.Contains("no hands", gloss);
    }

    [Fact]
    public void DoubleHandjob_IsOneHandOnEach()
    {
        Assert.Contains("one hand on each of two penises", Assert.Single(TagGlossary.For(["double handjob"])));
        Assert.Contains("both hands", Assert.Single(TagGlossary.For(["two-handed handjob"])));
    }

    /// <summary>그림 설명(자연어)의 gaping도 — 단, 구멍 이야기일 때만("mouth gaping"은 아니다).</summary>
    [Theory]
    [InlineData("Her gaping pussy drips onto the sheets.", true)]
    [InlineData("Her anus is left gaping after the act.", true)]
    [InlineData("She stares with her mouth gaping open.", false)]
    public void Text_FindsGapingOnlyForAHole(string text, bool found) =>
        Assert.Equal(found, TagGlossary.For([], text).Any(g => g.StartsWith("gaping =", StringComparison.Ordinal)));

    [Fact]
    public void Text_FindsInsideViewsAndBulges()
    {
        var glosses = TagGlossary.For([], "An x-ray inset shows the inside; her belly bulges outward.");
        Assert.Contains(glosses, g => g.StartsWith("x-ray =", StringComparison.Ordinal) && g.Contains("leave it out"));
        Assert.Contains(glosses, g => g.StartsWith("stomach bulge =", StringComparison.Ordinal) && g.Contains("seen from the outside"));
    }

    /// <summary>설계 E: D에서 위키를 못 읽어 빠졌던 여섯 — 2026-12-26 단부루 위키 본문으로 읽었다.</summary>
    [Theory]
    [InlineData("handjob", "massaged by hand")]
    [InlineData("fingering", "fingers rub or go into")]
    [InlineData("cum in pussy", "left inside her pussy")]
    [InlineData("imminent penetration", "about to happen")]
    [InlineData("deep penetration", "all the way in")]
    [InlineData("spread ass", "buttocks are spread apart")]
    public void WikiEntries_FromE(string word, string meaning) =>
        Assert.Contains(meaning, Assert.Single(TagGlossary.For([word])), StringComparison.Ordinal);

    /// <summary>몸 안에 있는 것(정액 · 깊이 넣음)은 겉에서 보이는 것만 말하게 — 몸속을 말하면 구멍이 그려진다.</summary>
    [Theory]
    [InlineData("cum in pussy")]
    [InlineData("deep penetration")]
    public void InsideThings_DescribedFromTheOutside(string word) =>
        Assert.Contains("from the outside", Assert.Single(TagGlossary.For([word])), StringComparison.Ordinal);

    [Fact]
    public void UnknownWords_Repeats_AndTheLimit()
    {
        Assert.Empty(TagGlossary.For(["bed", "kneeling"]));
        Assert.Single(TagGlossary.For(["gaping", "gaping"], "her gaping pussy"));
        var many = TagGlossary.For(["gaping", "spread legs", "panties aside", "panty pull", "skirt lift", "double handjob", "pov hands", "x-ray"]);
        Assert.Equal(TagGlossary.Most, many.Count);
        Assert.StartsWith("gaping =", many[0]);
    }

    [Fact]
    public void Note_IsOneLine_OrEmpty()
    {
        Assert.Equal("", TagGlossary.Note(["bed"]));
        var note = TagGlossary.Note(["spread legs", "panties aside"]);
        Assert.StartsWith("\nWhat some of these words mean here: spread legs = ", note);
        Assert.Contains("; panties aside = ", note);
        Assert.EndsWith(".", note);
        Assert.DoesNotContain("\n", note[1..]);
    }

    /// <summary>쪽 읽기 힌트와 장면 문장 질문에 실린다. JoyCaption에는 태그를 주지 않아 싣지 않는다.</summary>
    [Fact]
    public void Prompts_CarryTheMeanings()
    {
        var hints = new TagHintGroups(["one woman"], ["spread pussy"], [], ["x-ray"]);
        var page = ReadingPrompts.Page(hints);
        Assert.Contains("spread pussy = ", page);
        Assert.Contains("x-ray = ", page);
        var picture = ReadingPrompts.Picture("Her gaping pussy drips.", "spread legs, bed");
        Assert.Contains("gaping = ", picture);
        Assert.Contains("spread legs = ", picture);
        Assert.Contains("gaping = ", ReadingPrompts.Line("pr", "", "Her gaping pussy drips."));
        Assert.DoesNotContain(" = ", ReadingPrompts.Caption() + ReadingPrompts.Picture("She kneels.", "bed"));
        Assert.DoesNotContain("@", picture);
    }
}
