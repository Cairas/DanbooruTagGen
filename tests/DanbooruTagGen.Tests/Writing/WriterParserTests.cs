using DanbooruTagGen.Core.Workbench.Writing;

namespace DanbooruTagGen.Tests.Writing;

public class WriterParserTests
{
    [Fact]
    public void Candidates_ReadsEnKo()
    {
        var items = WriterParser.Candidates("""{"candidates":[{"en":"A","ko":"가"},{"en":"B","ko":"나"}]}""")!;
        Assert.Equal(new[] { new WriterCandidate("A", "가"), new WriterCandidate("B", "나") }, items);
    }

    [Fact]
    public void Candidates_SkipsJunkAndThinkBlock()
    {
        var items = WriterParser.Candidates("<think>{\"x\":1} hmm</think>Sure! Here you go:\n{\"candidates\":[{\"en\":\"A\",\"ko\":\"가\"}]}\nHope it helps.")!;
        Assert.Equal("A", Assert.Single(items).En);
    }

    [Fact]
    public void Candidates_AcceptsAliasesAndStrings()
    {
        var items = WriterParser.Candidates("""{"sentences":[{"sentence":"A","korean":"가"},{"text":"B","meaning":"나"},{"english":"C"},"D"]}""")!;
        Assert.Equal(new[] { "A", "B", "C", "D" }, items.Select(i => i.En));
        Assert.Equal(new[] { "가", "나", "", "" }, items.Select(i => i.Ko));
    }

    [Fact]
    public void Candidates_AcceptsTopLevelArray()
    {
        var items = WriterParser.Candidates("""[{"en":"A","ko":"가"}]""")!;
        Assert.Equal("A", Assert.Single(items).En);
    }

    [Theory]
    [InlineData("""{"candidates":[{"en":"A""")]
    [InlineData("I'm sorry, I can't help with that.")]
    [InlineData("")]
    public void Candidates_Unreadable_Null(string content) => Assert.Null(WriterParser.Candidates(content));

    [Fact]
    public void Single_ReadsObjectOrFirstCandidate()
    {
        Assert.Equal(new WriterCandidate("A", "가"), WriterParser.Single("""{"en":"A","ko":"가"}"""));
        Assert.Equal(new WriterCandidate("B", ""), WriterParser.Single("""{"candidates":[{"en":"B"}]}"""));
        Assert.Null(WriterParser.Single("garbage"));
        Assert.Null(WriterParser.Single("""{"ko":"가"}"""));
    }

    [Fact]
    public void Candidates_Truncated_SalvagesCompleteItems()
    {
        var items = WriterParser.Candidates("""{"candidates":[{"en":"A","ko":"가"},{"en":"B","ko":"나"},{"en":"C wa""")!;
        Assert.Equal(new[] { "A", "B" }, items.Select(i => i.En));
    }

    [Fact]
    public void Understood_ReadsTopLevelReading()
    {
        Assert.Equal("right after sex, a dazed look",
            WriterParser.Understood("{\"understood\":\"right after sex, a dazed look\",\"candidates\":[{\"en\":\"A\",\"ko\":\"가\"}]}"));
        Assert.Null(WriterParser.Understood("{\"candidates\":[]}"));
        Assert.Null(WriterParser.Understood("garbage"));
    }
}
