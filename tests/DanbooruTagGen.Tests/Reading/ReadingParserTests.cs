using DanbooruTagGen.Core.Workbench.Reading;

namespace DanbooruTagGen.Tests.Reading;

public class ReadingParserTests
{
    [Fact]
    public void Page_ParsesAllFields()
    {
        var r = ReadingParser.Page("""
            {"text":["하나","둘"],"page_type":"sex scene","scene":"A woman kneels.","scene_ko":"여자가 무릎 꿇는다.","story_ko":"줄거리"}
            """);
        Assert.NotNull(r);
        Assert.Equal(new[] { "하나", "둘" }, r.Text);
        Assert.Equal("sex scene", r.PageType);
        Assert.Equal("A woman kneels.", r.Scene);
        Assert.Equal("여자가 무릎 꿇는다.", r.SceneKo);
        Assert.Equal("줄거리", r.StoryKo);
        Assert.False(r.AdultFixed);
    }

    [Fact]
    public void Page_FencedJson_Parses() =>
        Assert.Equal("x", ReadingParser.Page("```json\n{\"scene\":\"x\"}\n```")?.Scene);

    [Fact]
    public void Page_TruncatedJson_Null()
    {
        Assert.Null(ReadingParser.Page("""{"text":["하나","둘"],"scene":"A woman kne"""));
        Assert.Null(ReadingParser.Page("이 이 이 이"));
        Assert.Null(ReadingParser.Page("[1,2]"));
    }

    [Fact]
    public void Page_TextAsString_BecomesOneItem() =>
        Assert.Equal(new[] { "혼자" }, ReadingParser.Page("""{"text":"혼자"}""")?.Text);

    [Fact]
    public void Facts_ArrayValueJoined()
    {
        var f = ReadingParser.Facts("""{"woman":"a nurse","partners":["her husband","his boss"],"story_ko":"요약","n":3}""");
        Assert.NotNull(f);
        Assert.Equal("her husband; his boss", f.Values["partners"]);
        Assert.Equal("a nurse", f.Values["woman"]);
        Assert.Equal("3", f.Values["n"]);
        Assert.Equal("요약", f.StoryKo);
        Assert.False(f.Values.ContainsKey("story_ko"));
        Assert.Contains("his boss", f.Json);
        Assert.DoesNotContain("요약", f.Json);
    }

    [Fact]
    public void Premise_ReadsEnKo()
    {
        var p = ReadingParser.Premise("""{"premise_en":"A wife films herself.","premise_ko":"아내가 자신을 찍는다."}""");
        Assert.Equal(new PremiseCandidate("A wife films herself.", "아내가 자신을 찍는다."), p);
    }

    [Fact]
    public void Line_MissingKeys_FalseAndEmpty()
    {
        var l = ReadingParser.Line("{}");
        Assert.Equal(new SceneLine(false, "", ""), l);
        Assert.Equal(new SceneLine(true, "she kneels", "무릎"), ReadingParser.Line("""{"nude_or_sex":"true","line":"she kneels","line_ko":"무릎"}"""));
    }

    [Fact]
    public void Summary_ReadsText() => Assert.Equal("they meet", ReadingParser.Summary("""{"summary":"they meet"}"""));

    [Fact]
    public void Order_Natural()
    {
        var names = new List<string> { "10", "2", "1", "p10", "p9", "000003", "000011" };
        names.Sort(PageOrder.Compare);
        Assert.Equal(new[] { "1", "2", "000003", "10", "000011", "p9", "p10" }, names);
    }

    [Fact]
    public void Prompts_HaveNoLeftoverPlaceholders()
    {
        var hints = new TagHintGroups(new[] { "one woman" }, new[] { "large breasts" }, Array.Empty<string>(), new[] { "bed" });
        foreach (var p in new[]
                 {
                     ReadingPrompts.Page(hints), ReadingPrompts.Page(null), ReadingPrompts.Facts("[1] a", false), ReadingPrompts.Facts("[1] a", true),
                     ReadingPrompts.ChunkSummary("[1] a"), ReadingPrompts.Premise("{}"), ReadingPrompts.Line("pr", "", "sc"),
                     ReadingPrompts.Picture("sc"),
                 })
            Assert.DoesNotContain("@", p);
        Assert.Contains("large breasts", ReadingPrompts.Page(hints));
        Assert.Contains("about the man/men: -", ReadingPrompts.Page(hints));
        Assert.DoesNotContain("tagger", ReadingPrompts.Page(null));
        Assert.Contains("descriptions", ReadingPrompts.Facts("[1] a", true));
    }

    [Fact]
    public void PremisePrompt_LeavesOutPoseAndPlace()
    {
        var prompt = ReadingPrompts.Premise("{}");
        Assert.DoesNotContain("the setting", prompt);
        Assert.Contains("do not describe a pose", prompt);
    }
}
