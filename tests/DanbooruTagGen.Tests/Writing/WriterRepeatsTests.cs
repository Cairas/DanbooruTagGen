using DanbooruTagGen.Core.Workbench.Writing;

namespace DanbooruTagGen.Tests.Writing;

public class WriterRepeatsTests
{
    // 실측(2026-12-09 고친 뒤): "황홀하게 녹아내린 표정" 다섯 후보 모두 surrender — 요청에 없는 낱말이 되풀이됐다
    private static readonly string[] Surrender =
    {
        "Her face melts into rapturous surrender, eyes glazed with pleasure",
        "Her features dissolve into a blissful, dreamlike haze of surrender",
        "Her expression liquefies into a languid, ecstatic surrender, skin glistening with desire",
        "Her visage melts into a sensual, ecstatic surrender, lips parted in rapture",
        "Her gaze dissolves into a molten, ecstatic surrender, eyes shimmering with rapture",
    };

    private const string Understood = "Her expression is hypnotically melted into ecstasy.";

    [Fact]
    public void Find_WordInMostCandidates_AskedOnesMarked()
    {
        var words = WriterRepeats.Find(Surrender, new[] { Understood });
        Assert.Equal(new WriterRepeat("surrender", Asked: false), words[0]);   // 요청에 없는 것이 먼저
        Assert.True(words.Single(w => w.Word == "ecstatic").Asked);            // 이해한 요청의 ecstasy와 앞부분이 같다 — 보이되 기본은 안 피함
        Assert.DoesNotContain(words, w => w.Word is "eyes" or "into");        // 몸 · 얼굴 낱말과 흔한 낱말
    }

    // 실측: 이해한 요청에 모델이 surrendering을 넣어 다섯 후보 모두의 surrender가 "요청한 뜻"으로 빠졌다 — 그래서 빼지 않고 표시만 한다
    [Fact]
    public void Find_StyleWordThatLeakedIntoUnderstood_IsStillShown()
    {
        var words = WriterRepeats.Find(Surrender, new[] { "melting into ecstasy, surrendering fully" });
        Assert.Equal(new WriterRepeat("surrender", Asked: true), words.Single(w => w.Word == "surrender"));
    }

    // 전제 · 주인공 낱말은 아예 보이지 않는다(용의 신부 컨셉이면 dragon이 늘 나온다)
    [Fact]
    public void Find_ContextWordsAreLeftOut()
    {
        var lines = new[] { "The dragon purrs softly", "A dragon nuzzles her", "Dragon scales gleam", "Quiet night" };
        Assert.Empty(WriterRepeats.Find(lines, Array.Empty<string>(), context: new[] { "A woman who married a dragon" }));
    }

    [Fact]
    public void Find_NeedsThreeCandidatesAndThreeUses()
    {
        Assert.Empty(WriterRepeats.Find(Surrender.Take(2).ToList(), new[] { Understood }));
        var two = new[] { "A surrender here", "A surrender there", "Nothing alike", "Something else", "Other words" };
        Assert.Empty(WriterRepeats.Find(two, Array.Empty<string>()));   // 다섯 중 둘은 되풀이가 아니다
    }

    [Fact]
    public void Find_KeepsAtMostFourWords()
    {
        var lines = Enumerable.Repeat("crimson velvet thunder marble lantern harbor", 4).ToList();
        Assert.Equal(WriterRepeats.MaxWords, WriterRepeats.Find(lines, Array.Empty<string>()).Count);
        // 요청에 없는 낱말이 요청 낱말보다 먼저(자리가 모자라면 요청 낱말이 밀린다)
        var mixed = WriterRepeats.Find(lines, new[] { "crimson velvet thunder" });
        Assert.Equal(new[] { "marble", "lantern", "harbor", "crimson" }, mixed.Select(w => w.Word));
    }

    // 실측: 피하라고 한 뒤 모델이 이해한 요청에 그 낱말을 넣고 또 썼다 — 피할 낱말은 요청 낱말로 치지 않는다
    [Fact]
    public void Find_BannedWordIsReportedEvenIfTheUnderstoodLineHasIt()
    {
        var lines = new[] { "She surrenders to bliss", "Her surrender is total", "Surrendering, she sighs", "Calm night" };
        Assert.True(WriterRepeats.Find(lines, new[] { "blissful surrender" }).Single().Asked);
        Assert.False(WriterRepeats.Find(lines, new[] { "blissful surrender" }, banned: new[] { "surrender" }).Single().Asked);
    }

    [Theory]
    [InlineData("She surrenders to bliss", "surrender", true)]
    [InlineData("Surrendering, she sighs", "surrender", true)]
    [InlineData("A rapturous glow", "rapture", true)]
    [InlineData("Please stay", "pleasure", false)]
    [InlineData("A calm night", "surrender", false)]
    public void Uses_MatchesFormsOfTheWord(string sentence, string word, bool expected) =>
        Assert.Equal(expected, WriterRepeats.Uses(sentence, new[] { word }));

    [Fact]
    public void FormsOf_ListsCommonEndings() =>
        Assert.Equal(new[] { "melts", "melt", "melting", "melted" }, WriterRepeats.FormsOf("melts"));

    [Fact]
    public void Stem_JoinsCommonForms()
    {
        Assert.Equal(WriterRepeats.Stem("melts"), WriterRepeats.Stem("melted"));
        Assert.Equal(WriterRepeats.Stem("glistening"), WriterRepeats.Stem("glisten"));
    }
}
