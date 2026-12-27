using DanbooruTagGen.Core.Workbench.Reading;

namespace DanbooruTagGen.Tests.Reading;

/// <summary>장면 문장을 문장 조각으로 나누고 잇기, 고치지 못한 곳의 마디 빼기(설계 2026-12-27 P — 문제 있는 문장만 고친다).</summary>
public class SentencePiecesTests
{
    [Fact]
    public void Of_SplitsAtSentenceEnds_AndJoinKeepsTheText()
    {
        const string text = "She kneels on the bed. His hands hold her hips!  Is she smiling? \"Yes.\" She looks back at him.";
        var pieces = SentencePieces.Of(text);
        Assert.Equal(["She kneels on the bed.", "His hands hold her hips!", "Is she smiling?", "\"Yes.\"", "She looks back at him."], pieces);
        Assert.Equal("She kneels on the bed. His hands hold her hips! Is she smiling? \"Yes.\" She looks back at him.", SentencePieces.Join(pieces));
    }

    [Fact]
    public void Of_KeepsNumbersAndOneSentence_AndEmptyIsNone()
    {
        Assert.Equal(["Her waist is 1.5 times wider, and she sits on the bed by the window"], SentencePieces.Of(" Her waist is 1.5 times wider, and she sits on the bed by the window "));
        Assert.Empty(SentencePieces.Of("   "));
        Assert.Equal("a b.", SentencePieces.Join(["a", "", " b."]));   // 빈 조각(뺀 문장)은 건너뛴다
    }

    [Fact]
    public void Cut_TakesOutTheClauseWithTheWord()
    {
        Assert.Equal("He thrusts into her from behind.", SentencePieces.Cut("He thrusts into her from behind, his face not visible above the frame.", ["not"]));
        Assert.Equal("Her legs are spread wide, while he holds her waist.",
            SentencePieces.Cut("Her legs are spread wide, and nothing covers her pussy, while he holds her waist.", ["nothing"]));
        Assert.Equal("She lies on the bed; he kneels between her legs.",
            SentencePieces.Cut("She lies on the bed; a red pillow sits behind her; he kneels between her legs.", ["a red pillow"]));
        // 여러 낱말로 된 곳 · 대소문자 · 띄어쓰기는 가리지 않는다
        Assert.Equal("She sits on the desk.", SentencePieces.Cut("She sits on the desk, A  Red pillow behind her.", ["a red pillow"]));
    }

    [Fact]
    public void Cut_InTheMainClause_DropsTheSentence_AndNothingFoundKeepsIt()
    {
        Assert.Equal("", SentencePieces.Cut("Her face is not visible, but her legs are spread wide on the bed.", ["not"]));
        Assert.Equal("", SentencePieces.Cut("She seems shy.", ["seems"]));
        const string clean = "She kneels on the bed, her hands on her knees.";
        Assert.Equal(clean, SentencePieces.Cut(clean, ["not"]));
        Assert.Equal(clean, SentencePieces.Cut(clean, []));
        // 낱말 중간은 치지 않는다(knot에 not이 있다)
        Assert.Equal("She pulls the rope, the knot tight on her wrist.", SentencePieces.Cut("She pulls the rope, the knot tight on her wrist.", ["not"]));
    }
}
