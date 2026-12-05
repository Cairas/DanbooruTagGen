using System.Text.RegularExpressions;
using DanbooruTagGen.Mcp.Services;
using DanbooruTagGen.Mcp.Tools;

namespace DanbooruTagGen.Mcp.Tests;

public class DeleteTests
{
    private sealed class NoFooter : IFooter { public string Line(string tool) => "-"; }

    private static (TestKit Kit, SafetyTools Tools, ConfirmTokens Tokens) Make(TestRepo t)
    {
        var k = new TestKit(t);
        var tokens = new ConfirmTokens();
        return (k, new SafetyTools(k.History, k.Publisher, new Remover(t.Paths, k.Lib, k.Publisher, k.Trash, k.Work), tokens, new Reply(t.Paths, k.Gate, new NoFooter())), tokens);
    }

    private static string TokenOf(string text) => Regex.Match(text, "확인 번호: ([0-9a-f]+)").Groups[1].Value;

    [Fact]
    public void Preview_WritesNothing()
    {
        using var t = new TestRepo();
        var before = t.Snapshot();
        var text = Make(t).Tools.DeletePreview(["n1"]);
        Assert.Equal(before, t.Snapshot());
        Assert.Contains("공원 산책", text);
        Assert.NotEqual("", TokenOf(text));
    }

    [Fact]
    public void Delete_RemovesBoth_AndKeepsInTrash()
    {
        using var t = new TestRepo();
        var m = Make(t);
        var text = t.ReadSource("preset-r-n1");
        m.Tools.DeleteApply(TokenOf(m.Tools.DeletePreview(["n1", "n2"])), ["n1", "n2"]);
        foreach (var id in new[] { "preset-r-n1", "preset-r-n2" })
        {
            Assert.False(File.Exists(t.SourcePath(id)));
            Assert.False(File.Exists(t.OutputPath(id)));
        }
        Assert.Equal(new[] { "preset-r-n1", "preset-r-n2" }, m.Kit.Trash.List().Select(x => x.RecipeId).Order());
        Assert.Equal(text, File.ReadAllText(m.Kit.Trash.List().Single(x => x.RecipeId == "preset-r-n1").File));
        Assert.Single(m.Kit.Lib.Get().Recipes);
        Assert.Single(m.Kit.History.List(null, 10));
    }

    [Fact]
    public void Apply_BadTokens_Reject()
    {
        using var t = new TestRepo();
        var m = Make(t);
        var token = TokenOf(m.Tools.DeletePreview(["n1"]));
        var before = t.Snapshot();
        Assert.Throws<ToolError>(() => m.Tools.DeleteApply("", ["n1"]));
        Assert.Throws<ToolError>(() => m.Tools.DeleteApply("ffffff", ["n1"]));
        Assert.Throws<ToolError>(() => m.Tools.DeleteApply(token, ["n2"]));
        Assert.Throws<ToolError>(() => m.Tools.DeleteApply(token, ["n1", "n2"]));
        Assert.Equal(before, t.Snapshot());
    }

    [Fact]
    public void Token_IsOneUse()
    {
        using var t = new TestRepo();
        var m = Make(t);
        var token = TokenOf(m.Tools.DeletePreview(["n1"]));
        m.Tools.DeleteApply(token, ["n1"]);
        m.Kit.Publisher.Undo(null);
        Assert.Throws<ToolError>(() => m.Tools.DeleteApply(token, ["n1"]));
        Assert.True(File.Exists(t.SourcePath("preset-r-n1")));
    }

    [Fact]
    public void Token_ContentChanged_Rejects()
    {
        using var t = new TestRepo();
        var m = Make(t);
        var token = TokenOf(m.Tools.DeletePreview(["n1"]));
        foreach (var f in new[] { t.SourcePath("preset-r-n1"), t.OutputPath("preset-r-n1") }) TestRepo.Write(f, t.ReadSource("preset-r-n1").Replace("walking", "reading"));
        Assert.Contains("바뀌었", Assert.Throws<ToolError>(() => m.Tools.DeleteApply(token, ["n1"])).Message);
        Assert.True(File.Exists(t.SourcePath("preset-r-n1")));
    }

    [Fact]
    public void Token_Expires()
    {
        var now = new DateTime(2026, 1, 1);
        var tokens = new ConfirmTokens(() => now);
        var token = tokens.Issue("delete", "a", "h");
        now = now.AddMinutes(11);
        Assert.Contains("지났", Assert.Throws<ToolError>(() => tokens.Redeem(token, "delete", "a", "h")).Message);
    }

    [Fact]
    public void Token_OtherOperation_Rejects()
    {
        var tokens = new ConfirmTokens();
        var token = tokens.Issue("delete", "a", "h");
        Assert.Throws<ToolError>(() => tokens.Redeem(token, "bulk", "a", "h"));
    }

    [Fact]
    public void Preview_ShowsReferences()
    {
        using var t = new TestRepo();
        TestRepo.Write(Path.Combine(t.AppData, "batch-presets.json"),
            """[{"id":"b","name":"자주 쓰는 묶음","entries":[{"recipeId":"preset-r-n3","recipeName":"실내 독서"}]}]""");
        var text = Make(t).Tools.DeletePreview(["n3"]);
        Assert.Contains("앱 일괄 생성 묶음 1개에 들어 있음", text);
        Assert.DoesNotContain("자주 쓰는 묶음", text);
        Assert.Contains("[축] 조명", text);
    }

    [Fact]
    public void Preview_CorruptBatchPresets_StillWorks()
    {
        using var t = new TestRepo();
        TestRepo.Write(Path.Combine(t.AppData, "batch-presets.json"), "[{\"name\":\"비밀묶음\", 깨짐");
        var before = t.Snapshot();
        var text = Make(t).Tools.DeletePreview(["n3"]);
        Assert.Contains("batch-presets.json", text);
        Assert.DoesNotContain("비밀묶음", text);
        Assert.Equal(before, t.Snapshot());
    }

    [Fact]
    public void Pool_InUse_Rejects_UnlessUsersGoToo()
    {
        using var t = new TestRepo();
        var m = Make(t);
        Assert.Contains("preset-r-n3", Assert.Throws<ToolError>(() => m.Tools.DeletePreview(poolIds: ["pool-light"])).Message);
        m.Tools.DeleteApply(TokenOf(m.Tools.DeletePreview(["n3"], ["조명"])), ["n3"], ["조명"]);
        Assert.False(m.Kit.Lib.Get().Pools.ContainsKey("pool-light"));
        Assert.True(m.Kit.Lib.Get().Pools.ContainsKey("pool-place"));
        Assert.Equal(File.ReadAllText(t.Paths.PoolsFile), File.ReadAllText(Path.Combine(t.Output, "presets", "pools.json")));
    }

    [Fact]
    public void Pool_UsedByHook_Rejects()
    {
        using var t = new TestRepo();
        TestRepo.Write(Path.Combine(t.AppData, "hooks.json"), """[{"id":"h","name":"조명 훅","isEnabled":false,"poolId":"pool-light"}]""");
        var m = Make(t);
        var message = Assert.Throws<ToolError>(() => m.Tools.DeletePreview(["n3"], ["조명"])).Message;
        Assert.Contains("앱 쪽 항목 1개", message);
        Assert.DoesNotContain("조명 훅", message);
    }

    [Fact]
    public void Pool_UsedByAppOnlyRecipe_Rejects()
    {
        using var t = new TestRepo();
        TestRepo.Write(Path.Combine(t.AppData, "recipes.json"), "[" + TestRepo.RecipeJson("mine", "내 것") + "]");
        var m = Make(t);
        var message = Assert.Throws<ToolError>(() => m.Tools.DeletePreview(["n1", "n2"], ["장소"])).Message;
        Assert.Contains("앱 쪽 항목 1개", message);
        Assert.DoesNotContain("mine", message);
    }

    [Fact]
    public void AppOnly_Rejects()
    {
        using var t = new TestRepo();
        TestRepo.Write(Path.Combine(t.AppData, "recipes.json"), "[" + TestRepo.RecipeJson("mine", "내 것") + "]");
        Assert.Contains("앱", Assert.Throws<ToolError>(() => Make(t).Tools.DeletePreview(["mine"])).Message);
    }

    [Fact]
    public void MoreThan3_TellsAppConfirm()
    {
        using var t = new TestRepo();
        for (int i = 4; i < 8; i++) t.AddRecipe($"preset-r-n{i}", $"추가 {i}");
        var m = Make(t);
        Assert.DoesNotContain("⟳", m.Tools.DeletePreview(["n4", "n5", "n6"]));
        Assert.Contains("⟳", m.Tools.DeletePreview(["n4", "n5", "n6", "n7"]));
        // 앱은 레시피와 풀을 합쳐 센다.
        Assert.Contains("⟳", m.Tools.DeletePreview(["n3", "n4", "n5"], ["조명"]));
    }

    [Fact]
    public void Nothing_Rejects()
    {
        using var t = new TestRepo();
        Assert.Throws<ToolError>(() => Make(t).Tools.DeletePreview());
    }

    [Fact]
    public void Delete_IsUndoable()
    {
        using var t = new TestRepo();
        var m = Make(t);
        var before = t.Snapshot();
        m.Tools.DeleteApply(TokenOf(m.Tools.DeletePreview(["n3"], ["조명"])), ["n3"], ["조명"]);
        m.Kit.Publisher.Undo(null);
        Assert.Equal(before, t.Snapshot());
    }

    [Fact]
    public void Restore_SameBytes()
    {
        using var t = new TestRepo();
        var m = Make(t);
        var text = t.ReadSource("preset-r-n1");
        m.Tools.DeleteApply(TokenOf(m.Tools.DeletePreview(["n1"])), ["n1"]);
        Assert.Contains("preset-r-n1", m.Tools.Restore());
        m.Tools.Restore("n1");
        Assert.Equal(text, t.ReadSource("preset-r-n1"));
        Assert.Equal(text, t.ReadOutput("preset-r-n1"));
        Assert.Throws<ToolError>(() => m.Tools.Restore("n1"));
        Assert.Throws<ToolError>(() => m.Tools.Restore("n77"));
    }

    [Fact]
    public void Restore_MissingPool_Rejects()
    {
        using var t = new TestRepo();
        var m = Make(t);
        m.Tools.DeleteApply(TokenOf(m.Tools.DeletePreview(["n3"], ["조명"])), ["n3"], ["조명"]);
        Assert.Contains("pool-light", Assert.Throws<ToolError>(() => m.Tools.Restore("n3")).Message);
    }
}
