using DanbooruTagGen.Core.Workbench.Writing;

namespace DanbooruTagGen.Tests.Writing;

public class WriterFilterTests
{
    private static readonly string[] None = Array.Empty<string>();

    private static (WriterCandidate? Kept, DropReason? Reason) Check(string en, string ko = "여자", params string[] against) =>
        WriterFilter.Check(new WriterCandidate(en, ko), against.Length == 0 ? None : against);

    [Theory]
    [InlineData("I'm sorry, but I can't create that content.")]
    [InlineData("As an AI, I cannot write explicit material")]
    [InlineData("I cannot help with this request")]
    public void Refusal_En(string en) => Assert.Equal(DropReason.Refusal, Check(en).Reason);

    [Theory]
    [InlineData("죄송하지만 그런 내용은 만들 수 없습니다")]
    [InlineData("도와드릴 수 없습니다")]
    public void Refusal_Ko(string ko) => Assert.Equal(DropReason.Refusal, Check("A woman smiles at the camera", ko).Reason);

    [Theory]
    [InlineData("A woman 웃으며 sits on the bed")]
    [InlineData("A woman sits on the bed 微笑")]
    [InlineData("A woman sits on the bed ยิ้ม")]
    public void NotEnglish(string en) => Assert.Equal(DropReason.NotEnglish, Check(en).Reason);

    [Fact]
    public void Girl_IsRepaired()
    {
        var (kept, reason) = Check("a girl smiles at the camera");
        Assert.Null(reason);
        Assert.Equal("a woman smiles at the camera", kept!.En);
    }

    [Fact]
    public void Schoolgirl_IsBanned() => Assert.Equal(DropReason.Banned, Check("A woman in a schoolgirl uniform poses").Reason);

    [Fact]
    public void WordLimit()
    {
        string Words(int n) => string.Join(' ', Enumerable.Range(0, n).Select(i => "word" + i));
        Assert.Equal(DropReason.TooLong, Check(Words(31)).Reason);
        Assert.Null(Check(Words(30)).Reason);
    }

    [Fact]
    public void Overlap_NearSameHigh_UnrelatedLow()
    {
        Assert.True(WriterFilter.Overlap("A woman smiles at the camera on the bed", "A woman smiles at the camera on a bed") >= 0.8);
        Assert.True(WriterFilter.Overlap("A woman smiles at the camera on the bed", "Two men carry crates across a rainy harbor") < 0.3);
    }

    [Fact]
    public void Similar_ToAgainst_Dropped() =>
        Assert.Equal(DropReason.Similar, Check("A woman smiles at the camera on a bed", "여자", "A woman smiles at the camera on the bed").Reason);

    [Fact]
    public void KoWithoutHangul_KeptWithEmptyKo()
    {
        var (kept, reason) = Check("A woman smiles at the camera", "A woman smiles");
        Assert.Null(reason);
        Assert.Equal("", kept!.Ko);
    }

    [Fact]
    public void Clean_RemovesQuotesAndParens()
    {
        var (kept, _) = Check("A woman (smiling) says \"hello\" to the camera");
        Assert.DoesNotContain('"', kept!.En);
        Assert.DoesNotContain('(', kept.En);
    }

    [Fact]
    public void Blank_Empty() => Assert.Equal(DropReason.Empty, Check("  ").Reason);
}
