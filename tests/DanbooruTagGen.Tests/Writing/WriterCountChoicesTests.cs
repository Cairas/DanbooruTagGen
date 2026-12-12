using DanbooruTagGen.Core.Workbench.Writing;

namespace DanbooruTagGen.Tests.Writing;

public class WriterCountChoicesTests
{
    [Fact]
    public void Choices_ShowPresetsAndCurrentCustomValue()
    {
        Assert.Equal(["5개", "10개", "20개", "50개", "100개", WriterCountChoices.Custom], WriterCountChoices.Choices(5));
        Assert.Equal(["12개", WriterCountChoices.Custom], WriterCountChoices.Choices(12).TakeLast(2));
    }

    [Fact]
    public void Of_ReadsCountLabels()
    {
        Assert.Equal(8, WriterCountChoices.Of("8개"));
        Assert.Equal(12, WriterCountChoices.Of("12개"));
        Assert.Null(WriterCountChoices.Of(WriterCountChoices.Custom));
    }

    [Theory]
    [InlineData("12", 12)]
    [InlineData(" 12개 ", 12)]
    [InlineData("1", 1)]
    [InlineData("100", 100)]
    [InlineData("0", null)]
    [InlineData("101", null)]
    [InlineData("abc", null)]
    public void Parse_OneToHundred(string text, int? expected) => Assert.Equal(expected, WriterCountChoices.Parse(text));

    [Fact]
    public void Glossary_LongestWordWins()
    {
        Assert.Contains("from behind", Assert.Single(WriterGlossary.For("후배위 체위")).Meaning);
        Assert.Equal("역기승위", Assert.Single(WriterGlossary.For("역기승위로 올라탄")).Word);
        Assert.Empty(WriterGlossary.For("웃는 표정"));
    }
}
