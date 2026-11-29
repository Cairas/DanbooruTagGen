using System.Text.Json;
using DanbooruTagGen.Mcp.Services;

namespace DanbooruTagGen.Mcp.Tests;

public class DraftGateTests
{
    private sealed record Kit(Library Lib, DraftStore Drafts, DraftEditor Editor, DraftGate Gate);

    private static Kit Make(TestRepo t)
    {
        var gate = new WriteGate(t.Paths);
        var lib = new Library(t.Paths);
        var drafts = new DraftStore(t.Paths, gate, lib);
        return new Kit(lib, drafts, new DraftEditor(lib, drafts, gate), new DraftGate(lib, new CheckRunner(lib)));
    }

    private static DraftOp AddTags(params string[] tags) => new() { Op = "add_tags", Slot = 0, Tags = tags };

    private static List<CheckIssue> Blocking(TestRepo t, string id, DraftOp op, params string[] nl)
    {
        var k = Make(t);
        var d = k.Drafts.From(k.Lib.Find(id));
        var (after, _) = k.Editor.Apply(d.Id, [op], nl);
        return k.Gate.Evaluate(after).Where(i => i.Blocking).ToList();
    }

    [Fact]
    public void CleanEdit_HasNoBlocking()
    {
        using var t = new TestRepo();
        Assert.Empty(Blocking(t, "n1", AddTags("umbrella")));
    }

    [Fact]
    public void UnknownTag_Blocks()
    {
        using var t = new TestRepo();
        var issue = Assert.Single(Blocking(t, "n1", AddTags("smlie")));
        Assert.Equal(("UnknownTag", "smlie"), (issue.Kind, issue.Subject));
        Assert.Empty(Blocking(t, "n1", AddTags("smlie"), "smlie"));
    }

    [Fact]
    public void NewPhrase_BlocksUnlessDeclared()
    {
        using var t = new TestRepo();
        var issue = Assert.Single(Blocking(t, "n1", AddTags("(a quiet look toward the sea:1.2)")));
        Assert.Equal("자연어 미선언", issue.Kind);
        Assert.Contains("nl", issue.Message);
        Assert.Empty(Blocking(t, "n1", AddTags("(a quiet look toward the sea:1.2)"), "a quiet look toward the sea"));
    }

    [Fact]
    public void SpacedRealTag_SuggestsUnderscore()
    {
        using var t = new TestRepo();
        var issue = Assert.Single(Blocking(t, "n1", AddTags("long hair")));
        Assert.Equal("띄어쓴 태그", issue.Kind);
        Assert.Contains("long_hair", issue.Message);
    }

    [Fact]
    public void PreexistingProblem_DoesNotBlock()
    {
        using var t = new TestRepo();
        t.AddRecipe("preset-r-n9", "", TestRepo.RecipeJson("preset-r-n9", "원래 문제").Replace("\"smile\"", "\"smlie\", \"day\", \"night\", \"an old phrase here\""));
        Assert.Empty(Blocking(t, "n9", AddTags("umbrella")));
        Assert.Contains(Blocking(t, "n9", AddTags("wlaking")), i => i.Subject == "wlaking");
    }

    [Fact]
    public void NewDefiniteConflict_Blocks()
    {
        using var t = new TestRepo();
        Assert.Contains(Blocking(t, "n1", AddTags("day", "night")), i => i.Kind == "항상 모순" && i.Subject.StartsWith("시간"));
    }

    [Fact]
    public void MissingPartner_Blocks()
    {
        using var t = new TestRepo();
        Assert.Contains(Blocking(t, "n1", AddTags("handshake")), i => i.Kind == "MissingPartner");
    }

    [Fact]
    public void PoolChange_NewTagIsChecked()
    {
        using var t = new TestRepo();
        Assert.Contains(Blocking(t, "n1", new DraftOp { Op = "pool_add", PoolId = "pool-place", Tags = ["prak"] }), i => i.Subject == "prak");
        Assert.Contains(Blocking(t, "n1", new DraftOp { Op = "pool_add", PoolId = "pool-place", Tags = ["a wide open field"] }), i => i.Kind == "자연어 미선언");
    }

    [Fact]
    public void PoolChange_ChecksOtherRecipes()
    {
        using var t = new TestRepo();
        // n1의 초안에서 조명 풀(n3만 쓴다)에 상대가 필요한 태그를 넣는다.
        var issues = Blocking(t, "n1", new DraftOp { Op = "pool_add", PoolId = "pool-light", Tags = ["handshake"] });
        var issue = Assert.Single(issues, i => i.Kind == "MissingPartner");
        Assert.Contains("preset-r-n3", issue.Message);
    }

    [Fact]
    public void NewRecipe_EverythingIsNew()
    {
        using var t = new TestRepo();
        var k = Make(t);
        var slots = JsonDocument.Parse("""[{"type":"fixed","label":"기본","tags":["1girl","smlie","a brand new phrase"]}]""").RootElement;
        var issues = k.Gate.Evaluate(k.Drafts.New("새 것", "야외", slots)).Where(i => i.Blocking).Select(i => i.Kind).ToHashSet();
        Assert.Equal(new HashSet<string> { "UnknownTag", "자연어 미선언" }, issues);
    }

    [Fact]
    public void FromAppOnly_UsesAppRecipeAsBase()
    {
        using var t = new TestRepo();
        TestRepo.Write(Path.Combine(t.AppData, "recipes.json"), "[" + TestRepo.RecipeJson("abc123", "내 것").Replace("\"smile\"", "\"smlie\"") + "]");
        var k = Make(t);
        Assert.DoesNotContain(k.Gate.Evaluate(k.Drafts.From(k.Lib.Find("abc123"))), i => i.Blocking);
    }

    [Fact]
    public void SameNameAsAppOnly_Blocks()
    {
        // 앱은 id가 없으면 이름으로 찾아 갈아 끼운다 — 같은 이름이면 사용자가 앱에서 만든 레시피가 덮인다.
        using var t = new TestRepo();
        TestRepo.Write(Path.Combine(t.AppData, "recipes.json"), "[" + TestRepo.RecipeJson("abc123", "내가 만든 것") + "]");
        var k = Make(t);
        var slots = JsonDocument.Parse("""[{"type":"fixed","label":"기본","tags":["1girl"]}]""").RootElement;
        Assert.Contains(k.Gate.Evaluate(k.Drafts.New("내가 만든 것", "야외", slots)), i => i is { Kind: "이름 겹침", Blocking: true });
        Assert.Contains(Blocking(t, "n1", new DraftOp { Op = "set_meta", Name = "내가 만든 것" }), i => i.Kind == "이름 겹침");
        Assert.DoesNotContain(k.Gate.Evaluate(k.Drafts.From(k.Lib.Find("abc123"))), i => i.Kind == "이름 겹침");
        Assert.Contains(k.Gate.Evaluate(k.Drafts.New("바닷가", "야외", slots)), i => i is { Kind: "이름 겹침", Blocking: false });
        Assert.DoesNotContain(k.Gate.Evaluate(k.Drafts.From(k.Lib.Find("n1"))), i => i.Kind == "이름 겹침");
    }

    [Fact]
    public void TightOrSuppressed_WarnsOnly()
    {
        using var t = new TestRepo();
        var k = Make(t);
        var d = k.Drafts.New("좁음", "야외", JsonDocument.Parse("""[{"type":"fixed","label":"기본","tags":["1girl"]},{"type":"randomPool","label":"표정","tags":["smile","smirk"],"minCount":1,"maxCount":1}]""").RootElement);
        var issues = k.Gate.Evaluate(d, deep: true);
        Assert.Contains(issues, i => i.Kind == "조합 빠듯");
        Assert.DoesNotContain(issues, i => i.Blocking);
    }

    [Fact]
    public void RequireReady_NeedsCheckAndSample()
    {
        using var t = new TestRepo();
        var k = Make(t);
        var d = k.Drafts.From(k.Lib.Find("n1"));
        Assert.Contains("draft_check", Assert.Throws<ToolError>(() => k.Gate.RequireReady(d)).Message);
        d.CheckedHash = d.ContentHash;
        Assert.Contains("draft_sample", Assert.Throws<ToolError>(() => k.Gate.RequireReady(d)).Message);
        d.SampledHash = d.ContentHash;
        k.Gate.RequireReady(d);
        k.Drafts.Save(d);
        var (after, _) = k.Editor.Apply(d.Id, [AddTags("umbrella")], []);
        Assert.Contains("draft_check", Assert.Throws<ToolError>(() => k.Gate.RequireReady(after)).Message);
    }

    [Fact]
    public void RequireReady_ReevaluatesBlocking()
    {
        using var t = new TestRepo();
        var k = Make(t);
        var d = k.Drafts.From(k.Lib.Find("n1"));
        var (after, _) = k.Editor.Apply(d.Id, [AddTags("smlie")], []);
        after.CheckedHash = after.SampledHash = after.ContentHash;
        Assert.Contains("smlie", Assert.Throws<ToolError>(() => k.Gate.RequireReady(after)).Message);
    }

    [Fact]
    public void Mark_DoesNotOverwriteConcurrentEdit()
    {
        using var t = new TestRepo();
        var k = Make(t);
        var d = k.Drafts.From(k.Lib.Find("n1"));
        var checkedHash = d.ContentHash;                                   // 점검을 시작할 때 본 내용
        k.Editor.Apply(d.Id, [AddTags("umbrella")], []);                   // 점검하는 사이 고침
        k.Drafts.Update(d.Id, x => x.CheckedHash = checkedHash);
        var now = k.Drafts.Get(d.Id);
        Assert.Contains("umbrella", now.DocText);
        Assert.False(now.IsChecked);
    }

    [Fact]
    public void Tools_CheckAndSample_MarkDraft()
    {
        using var t = new TestRepo();
        using var c = new StdioClient(t);
        var draft = c.Call("draft_from", new { id = "n1" }).Text.Split('\n')[0].Split(' ')[1];
        c.Call("draft_edit", new { draft, ops = new object[] { new { op = "add_tags", slot = 0, tags = new[] { "smlie" } } } });
        var text = c.Call("draft_check", new { draft }).Text;
        Assert.StartsWith("막는 문제 1건", text);
        Assert.Contains("smlie", text);
        c.Call("draft_edit", new { draft, ops = new object[] { new { op = "replace_tag", slot = 0, from = "smlie", to = "umbrella" } } });
        Assert.StartsWith("막는 문제 없음", c.Call("draft_check", new { draft }).Text);
        text = c.Call("draft_sample", new { draft, lines = 4, seed = 3 }).Text;
        Assert.Contains("umbrella", text);
        Assert.Contains("시드 3", text);
        Assert.Contains("점검 함 · 샘플 함", c.Call("draft_show", new { draft }).Text);
    }
}
