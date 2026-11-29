using System.Text.RegularExpressions;
using DanbooruTagGen.Core.Models;
using DanbooruTagGen.Mcp.Services;
using DanbooruTagGen.Mcp.Tools;

namespace DanbooruTagGen.Mcp.Tests;

public class BulkTests
{
    private sealed class NoFooter : IFooter { public string Line(string tool) => "-"; }

    private static (TestKit Kit, BulkTools Tools) Make(TestRepo t)
    {
        var k = new TestKit(t);
        return (k, new BulkTools(new BulkEditor(t.Paths, k.Lib, k.Checks, k.Ready), k.Publisher, new ConfirmTokens(), k.Work, new Reply(t.Paths, k.Gate, new NoFooter())));
    }

    private static string TokenOf(string text) => Regex.Match(text, "확인 번호: ([0-9a-f]+)").Groups[1].Value;

    private static void Run(BulkTools tools, BulkOp op, string[]? ids = null, bool pools = false) =>
        tools.Apply(op, TokenOf(tools.Preview(op, ids, pools)), ids, pools);

    private static string Fixed(string id, string tags) =>
        $$"""{"id":"{{id}}","name":"{{id}}","category":"","labels":[],"slots":[{"type":"fixed","label":"기본","isEnabled":true,"tags":[{{tags}}]}],"defaultLineCount":100}""";

    private static BulkOp Replace(string from, string to) => new() { Op = "replace_tag", From = from, To = to };

    [Fact]
    public void Preview_WritesNothing()
    {
        using var t = new TestRepo();
        var before = t.Snapshot();
        var text = Make(t).Tools.Preview(Replace("smile", "smirk"));
        Assert.Equal(before, t.Snapshot());
        Assert.Contains("레시피 2개", text);
        Assert.Contains("preset-r-n1", text);
    }

    [Fact]
    public void Apply_OneBatchUndo()
    {
        using var t = new TestRepo();
        var m = Make(t);
        var before = t.Snapshot();
        Run(m.Tools, Replace("smile", "smirk"));
        Assert.Contains("\"smirk\"", t.ReadSource("preset-r-n1"));
        Assert.Contains("\"smirk\"", t.ReadOutput("preset-r-n2"));
        Assert.Single(m.Kit.History.List(null, 10));
        m.Kit.Publisher.Undo(null);
        Assert.Equal(before, t.Snapshot());
    }

    [Theory]
    [InlineData("smile", "smirk")]
    [InlineData("3::smile", "3::smirk")]
    [InlineData("(smile:1.2)", "(smirk:1.2)")]
    [InlineData("2::(smile:1.1~1.3)", "2::(smirk:1.1~1.3)")]
    [InlineData("(a soft, warm smile:1.1), smile", "(a soft, warm smile:1.1), smirk")]
    [InlineData("smile, implies:smile", "smirk, implies:smile")]
    public void ReplaceTag_KeepsSyntax(string before, string after)
    {
        using var t = new TestRepo();
        t.AddRecipe("preset-r-n9", "", Fixed("preset-r-n9", $"\"1girl\",\"{before}\""));
        var m = Make(t);
        Run(m.Tools, Replace("smile", "smirk"), ["n9"]);
        Assert.Equal(new[] { "1girl", after }, ((FixedSlot)m.Kit.Lib.Find("n9").Recipe.Slots[0]).Tags);
    }

    [Theory]
    [InlineData("a gentle smile")]
    [InlineData("implies:smile")]
    [InlineData("smile_open")]
    [InlineData("she stands, smile, and waits")]
    [InlineData("(a soft, warm smile:1.1)")]
    public void ReplaceTag_LeavesOthersAlone(string raw)
    {
        using var t = new TestRepo();
        t.AddRecipe("preset-r-n9", "", Fixed("preset-r-n9", $"\"1girl\",\"{raw}\""));
        Assert.Contains("바뀔 것이 없", Assert.Throws<ToolError>(() => Make(t).Tools.Preview(Replace("smile", "smirk"), ["n9"])).Message);
    }

    [Fact]
    public void ReplaceTag_ReportsImplies()
    {
        using var t = new TestRepo();
        t.AddRecipe("preset-r-n9", "", Fixed("preset-r-n9", "\"1girl\",\"smile\",\"park, implies:smile\""));
        Assert.Contains("표식 1곳", Make(t).Tools.Preview(Replace("smile", "smirk"), ["n9"]));
    }

    [Fact]
    public void ReplaceTag_MergesDuplicates()
    {
        using var t = new TestRepo();
        t.AddRecipe("preset-r-n9", "", Fixed("preset-r-n9", "\"1girl\",\"smile\",\"smirk\""));
        var m = Make(t);
        Run(m.Tools, Replace("smile", "smirk"), ["n9"]);
        Assert.Equal(new[] { "1girl", "smirk" }, ((FixedSlot)m.Kit.Lib.Find("n9").Recipe.Slots[0]).Tags);
    }

    [Fact]
    public void ReplaceTag_ParenthesizedTagName()
    {
        using var t = new TestRepo();
        File.AppendAllText(Path.Combine(t.Data, "danbooru.csv"), "\nwave_(water),0,5000,\"\"\n");
        t.AddRecipe("preset-r-n9", "", Fixed("preset-r-n9", "\"1girl\",\"(wave_(water):1.2)\",\"beach\""));
        var m = Make(t);
        Run(m.Tools, Replace("wave_(water)", "park"), ["n9"]);
        Assert.Contains("(park:1.2)", ((FixedSlot)m.Kit.Lib.Find("n9").Recipe.Slots[0]).Tags);
        Run(m.Tools, Replace("park", "wave_(water)"), ["n9"]);
        Assert.Contains("(wave_(water):1.2)", ((FixedSlot)m.Kit.Lib.Find("n9").Recipe.Slots[0]).Tags);
    }

    [Fact]
    public void Pools_OnlyWhenAsked()
    {
        using var t = new TestRepo();
        var m = Make(t);
        Assert.Throws<ToolError>(() => m.Tools.Preview(Replace("beach", "bench")));
        Run(m.Tools, Replace("beach", "bench"), pools: true);
        Assert.Equal(new[] { "park", "bench", "library", "garden" }, m.Kit.Lib.FindPool("pool-place").Candidates);
        Assert.Equal(File.ReadAllText(t.Paths.PoolsFile), File.ReadAllText(Path.Combine(t.Output, "presets", "pools.json")));
    }

    [Fact]
    public void RemoveTag_InsideBundle()
    {
        using var t = new TestRepo();
        t.AddRecipe("preset-r-n9", "", Fixed("preset-r-n9", "\"1girl\",\"(smile:1.2), park\",\"smile\""));
        var m = Make(t);
        Run(m.Tools, new BulkOp { Op = "remove_tag", From = "smile" }, ["n9"]);
        Assert.Equal(new[] { "1girl", "park" }, ((FixedSlot)m.Kit.Lib.Find("n9").Recipe.Slots[0]).Tags);
    }

    [Fact]
    public void RemoveTag_EmptySlot_Blocks()
    {
        using var t = new TestRepo();
        t.AddRecipe("preset-r-n9", "", Fixed("preset-r-n9", "\"smile\""));
        Assert.Contains("비게", Assert.Throws<ToolError>(() => Make(t).Tools.Preview(new BulkOp { Op = "remove_tag", From = "smile" }, ["n9"])).Message);
        Assert.Contains("걷기", Assert.Throws<ToolError>(() => Make(t).Tools.Preview(new BulkOp { Op = "remove_tag", From = "walking" }, ["n1"])).Message);
    }

    [Fact]
    public void RemoveTag_LeavingOnlyMarker_Blocks()
    {
        using var t = new TestRepo();
        t.AddRecipe("preset-r-n9", "", Fixed("preset-r-n9", "\"1girl\",\"smile, implies:n9_L1\""));
        Assert.Contains("표식만", Assert.Throws<ToolError>(() => Make(t).Tools.Preview(new BulkOp { Op = "remove_tag", From = "smile" }, ["n9"])).Message);
    }

    [Fact]
    public void RemoveTag_EmptyPool_Blocks()
    {
        using var t = new TestRepo();
        TestRepo.Write(t.Paths.PoolsFile, File.ReadAllText(t.Paths.PoolsFile).Replace("\"sunlight\",\r\n      \"candle\"", "\"candle\""));
        TestRepo.Write(Path.Combine(t.Output, "presets", "pools.json"), File.ReadAllText(t.Paths.PoolsFile));
        Assert.Contains("비게", Assert.Throws<ToolError>(() => Make(t).Tools.Preview(new BulkOp { Op = "remove_tag", From = "candle" }, includePools: true)).Message);
    }

    [Fact]
    public void NewProblem_BlocksAll()
    {
        using var t = new TestRepo();
        var before = t.Snapshot();
        var m = Make(t);
        Assert.Contains("smlie", Assert.Throws<ToolError>(() => m.Tools.Preview(Replace("smile", "smlie"))).Message);
        Assert.Contains("handshake", Assert.Throws<ToolError>(() => m.Tools.Preview(Replace("smile", "handshake"))).Message);
        Assert.Contains("handshake", Assert.Throws<ToolError>(() => m.Tools.Preview(Replace("candle", "handshake"), includePools: true)).Message);
        Assert.Equal(before, t.Snapshot());
    }

    [Theory]
    [InlineData("smile", "a soft smile")]
    [InlineData("smile", "smirk, park")]
    [InlineData("smile", "")]
    [InlineData("", "smirk")]
    [InlineData("smile", "smile")]
    [InlineData("smile", "(smirk:1.2)")]
    public void ReplaceTag_BadInput_Rejects(string from, string to)
    {
        using var t = new TestRepo();
        Assert.Throws<ToolError>(() => Make(t).Tools.Preview(Replace(from, to)));
    }

    [Fact]
    public void ReplacePool()
    {
        using var t = new TestRepo();
        var m = Make(t);
        Run(m.Tools, new BulkOp { Op = "replace_pool", PoolId = "장소", ToPoolId = "조명" }, ["n1"]);
        Assert.Equal("pool-light", m.Kit.Lib.Find("n1").Recipe.Slots.OfType<RandomPoolSlot>().Single().PoolId);
        Assert.Equal("pool-place", m.Kit.Lib.Find("n2").Recipe.Slots.OfType<RandomPoolSlot>().Single().PoolId);
        Assert.Throws<ToolError>(() => m.Tools.Preview(new BulkOp { Op = "replace_pool", PoolId = "장소", ToPoolId = "없음" }, ["n2"]));
    }

    [Fact]
    public void SetCategory_And_Rename()
    {
        using var t = new TestRepo();
        var m = Make(t);
        Run(m.Tools, new BulkOp { Op = "set_category", Category = "산책" }, ["n1", "n2"]);
        Assert.Equal("산책", m.Kit.Lib.Find("n2").Recipe.Category);
        Run(m.Tools, new BulkOp { Op = "rename", From = "공원", To = "정원" });
        Assert.Equal("정원 산책", m.Kit.Lib.Find("n1").Recipe.Name);
        Assert.Throws<ToolError>(() => m.Tools.Preview(new BulkOp { Op = "set_category", Category = "전부" }));
        Assert.Throws<ToolError>(() => m.Tools.Preview(new BulkOp { Op = "엉뚱" }));
    }

    [Fact]
    public void Rename_ToAppOnlyName_Blocks()
    {
        using var t = new TestRepo();
        TestRepo.Write(Path.Combine(t.AppData, "recipes.json"), "[" + TestRepo.RecipeJson("mine", "정원 산책") + "]");
        Assert.Contains("정원 산책", Assert.Throws<ToolError>(() => Make(t).Tools.Preview(new BulkOp { Op = "rename", From = "공원", To = "정원" })).Message);
    }

    [Fact]
    public void Apply_TokenBoundToOperation()
    {
        using var t = new TestRepo();
        var m = Make(t);
        var token = TokenOf(m.Tools.Preview(Replace("smile", "smirk"), ["n1"]));
        var before = t.Snapshot();
        Assert.Throws<ToolError>(() => m.Tools.Apply(Replace("smile", "smirk"), token));
        Assert.Throws<ToolError>(() => m.Tools.Apply(Replace("smile", "umbrella"), token, ["n1"]));
        Assert.Equal(before, t.Snapshot());
    }

    [Fact]
    public void AppOnly_IsSkipped_OrRejectedWhenNamed()
    {
        using var t = new TestRepo();
        TestRepo.Write(Path.Combine(t.AppData, "recipes.json"), "[" + TestRepo.RecipeJson("mine", "내 것") + "]");
        var m = Make(t);
        Assert.DoesNotContain("mine", m.Tools.Preview(Replace("smile", "smirk")));
        Assert.Contains("앱", Assert.Throws<ToolError>(() => m.Tools.Preview(Replace("smile", "smirk"), ["mine"])).Message);
    }
}
