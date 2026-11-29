using DanbooruTagGen.Mcp.Services;
using DanbooruTagGen.Mcp.Tools;

namespace DanbooruTagGen.Mcp.Tests;

public class TagToolsTests
{
    private sealed class NoFooter : IFooter { public string Line(string tool) => "-"; }

    private static TagTools Make(TestRepo t) =>
        new(new Library(t.Paths), t.Paths, new Reply(t.Paths, new WriteGate(t.Paths), new NoFooter()));

    private static string LineOf(string text, string start) => text.Split('\n').Single(l => l.StartsWith(start));

    [Fact]
    public void Check_Mixed()
    {
        using var t = new TestRepo();
        var text = Make(t).TagCheck(["smile", "smlie", "long hair", "she looks away", "implies:n1_L1", "(smile:1.2)", "3::umbrella", "(a quiet smile:1.1), smirk"]);
        Assert.Contains("있음", LineOf(text, "smile:"));
        Assert.Contains("3,000,000", LineOf(text, "smile:"));
        Assert.Contains("웃음", LineOf(text, "smile:"));
        Assert.Contains("없음", LineOf(text, "smlie:"));
        Assert.Contains("smile", LineOf(text, "smlie:").Split("없음")[1]);
        Assert.Contains("long_hair로 쓰세요", LineOf(text, "long hair:"));
        Assert.Contains("자연어", LineOf(text, "she looks away:"));
        Assert.Contains("표식", LineOf(text, "implies:n1_L1:"));
        Assert.Contains("있음", LineOf(text, "(smile:1.2):"));
        Assert.Contains("우산", LineOf(text, "3::umbrella:"));
        var bundle = LineOf(text, "(a quiet smile:1.1), smirk:");
        Assert.Contains("자연어", bundle);
        Assert.Contains("smirk 있음", bundle);
    }

    [Fact]
    public void Check_LowCount()
    {
        using var t = new TestRepo();
        Assert.Contains("저빈도", LineOf(Make(t).TagCheck(["rare_hat"]), "rare_hat:"));
        Assert.DoesNotContain("저빈도", LineOf(Make(t).TagCheck(["smirk"]), "smirk:"));
    }

    [Fact]
    public void Check_SummaryFirst()
    {
        using var t = new TestRepo();
        Assert.StartsWith("없음 1개: smlie", Make(t).TagCheck(["smile", "smlie"]));
        Assert.StartsWith("모두 있음", Make(t).TagCheck(["smile", "park"]));
    }

    [Fact]
    public void Search_Korean()
    {
        using var t = new TestRepo();
        Assert.Contains("umbrella", Make(t).TagSearch("우산"));
        Assert.Contains("비를 막는 우산", Make(t).TagSearch("우산"));
        Assert.Contains("long_hair", Make(t).TagSearch("long hair"));
        Assert.Contains("없습니다", Make(t).TagSearch("낙타털"));
    }

    [Fact]
    public void Suggest_Typo()
    {
        using var t = new TestRepo();
        var text = Make(t).TagSuggest(["smlie", "umbrela"]);
        Assert.StartsWith("smile", LineOf(text, "smlie:").Split(':')[1].Trim());
        Assert.Contains("umbrella", LineOf(text, "umbrela:"));
    }

    [Fact]
    public void Pair_NamesRule()
    {
        using var t = new TestRepo();
        var text = Make(t).TagPair(["day", "night"]);
        Assert.Contains("시간", text);
        Assert.Contains("2번째 줄", text);
        Assert.Contains("모순 없음", Make(t).TagPair(["day", "smile"]));
        Assert.Contains("자세", Make(t).TagPair(["(sitting:1.2)", "walking, smile"]));
    }

    [Fact]
    public void EmptyInput_Throws()
    {
        using var t = new TestRepo();
        Assert.Throws<ToolError>(() => Make(t).TagCheck([]));
        Assert.Throws<ToolError>(() => Make(t).TagPair(["day"]));
    }
}
