using DanbooruTagGen.Core.Generation;
using DanbooruTagGen.Core.Models;
using DanbooruTagGen.Core.Tokenization;
using DanbooruTagGen.Mcp.Services;
using DanbooruTagGen.Mcp.Tools;

namespace DanbooruTagGen.Mcp.Tests;

public class CheckTests
{
    private sealed class NoFooter : IFooter { public string Line(string tool) => "-"; }

    private static (Library Lib, CheckRunner Check, SampleRunner Sample, CheckTools Tools, OutputTools Output) Make(TestRepo t)
    {
        var lib = new Library(t.Paths);
        var check = new CheckRunner(lib);
        var sample = new SampleRunner(lib);
        var reply = new Reply(t.Paths, new WriteGate(t.Paths), new NoFooter());
        return (lib, check, sample, new CheckTools(lib, check, reply), new OutputTools(lib, sample, reply));
    }

    private static string Simple(string id, string tags, string extraSlots = "") =>
        $$"""{"id":"{{id}}","name":"{{id}}","slots":[{"type":"fixed","label":"기본","tags":[{{tags}}]}{{extraSlots}}]}""";

    private const string BrokenPool = """,{"type":"randomPool","label":"끊김","tags":[],"poolId":"없는-풀","minCount":1,"maxCount":1}""";

    private static IReadOnlyList<CheckIssue> Issues(TestRepo t, string json, bool deep = false)
    {
        t.AddRecipe("preset-r-n9", "", json);
        var m = Make(t);
        return m.Check.Issues(m.Lib.Find("preset-r-n9").Recipe, m.Lib.Get().Pools, m.Lib.Get(), deep);
    }

    /// <summary>앱의 생성 탭과 같은 조건: 모델이 Anima이고 끄지 않았을 때만 작가 이름 앞에 @를 붙인다.</summary>
    [Theory]
    [InlineData("{}", false)]
    [InlineData("{\"outputModel\":0,\"markArtists\":true}", false)]
    [InlineData("{\"outputModel\":1}", true)]
    [InlineData("{\"outputModel\":1,\"markArtists\":false}", false)]
    public void Settings_MarkArtists_OnlyForAnima(string json, bool expected) =>
        Assert.Equal(expected, AppSettings.Parse(json).Options.MarkArtists);

    [Theory]
    [InlineData(1, "@some painter")]
    [InlineData(0, "some painter")]
    public void Sample_MarksArtistsLikeTheApp(int model, string expected)
    {
        using var t = new TestRepo();
        File.AppendAllText(Path.Combine(t.Data, "danbooru.csv"), "\nsome_painter,1,900,\"\"\n");
        TestRepo.Write(t.SettingsPath, File.ReadAllText(t.SettingsPath).Replace("\"lastOutputDir\"", $"\"outputModel\": {model}, \"lastOutputDir\""));
        t.AddRecipe("preset-r-n9", "", Simple("preset-r-n9", "\"1girl\",\"some_painter\""));
        var m = Make(t);

        var (result, _) = m.Sample.Run(m.Lib.Find("preset-r-n9").Recipe, m.Lib.Get().Pools, m.Lib.Get(), 1, 1);

        Assert.Equal($"1girl, {expected}", Assert.Single(result.Lines));
    }

    [Fact]
    public void Clean_HasNoBlocking()
    {
        using var t = new TestRepo();
        var m = Make(t);
        Assert.DoesNotContain(m.Check.Issues(m.Lib.Find("n1").Recipe, m.Lib.Get().Pools, m.Lib.Get()), i => i.Blocking);
    }

    [Theory]
    [InlineData("\"1girl\",\"smlie\"", "UnknownTag", "smlie")]
    [InlineData("\"1girl\",\"handshake\"", "MissingPartner", "handshake")]
    [InlineData("\"1girl\",\"(smile:1,2)\"", "MalformedSyntax", "(smile:1,2)")]
    [InlineData("\"day\",\"night\"", "항상 모순", "시간|day,night")]
    public void Blocking_Kinds(string tags, string kind, string subject)
    {
        using var t = new TestRepo();
        // 문법이 깨진 문자열은 사전에도 없어서 Core가 두 가지로 지적한다 — 하나로 세지 않는다.
        Assert.Contains(Issues(t, Simple("preset-r-n9", tags)), i => i.Blocking && (i.Kind, i.Subject) == (kind, subject));
    }

    [Fact]
    public void Blocking_CannotGenerate()
    {
        using var t = new TestRepo();
        var issue = Assert.Single(Issues(t, Simple("preset-r-n9", "\"1girl\"", BrokenPool)), i => i.Blocking);
        Assert.Equal("생성 불가", issue.Kind);
        Assert.Contains("없는-풀", issue.Message);
    }

    [Fact]
    public void NotBlocking_Kinds()
    {
        using var t = new TestRepo();
        var issues = Issues(t, Simple("preset-r-n9", "\"1girl\"",
            """,{"type":"randomPool","label":"손","tags":["her hands gripping the rail","implies:n9_L1"],"minCount":1,"maxCount":1}"""), deep: true);
        Assert.Contains(issues, i => i.Kind == "AnchorlessPhrase" && !i.Blocking);
        Assert.Contains(issues, i => i.Kind == "UnusedMarker" && !i.Blocking);
        Assert.Contains(issues, i => i.Kind == "조합 빠듯" && !i.Blocking);
        Assert.DoesNotContain(issues, i => i.Blocking);
    }

    [Fact]
    public void NeverAppearing_IsWarning()
    {
        using var t = new TestRepo();
        var issues = Issues(t, Simple("preset-r-n9", "\"1girl\",\"day\"",
            """,{"type":"randomPool","label":"때","tags":["night","smile","smirk","park"],"minCount":1,"maxCount":1}"""), deep: true);
        Assert.Contains(issues, i => i.Kind == "안 나옴" && i.Subject.Contains("night") && !i.Blocking);
    }

    [Fact]
    public void Report_MatchesCore()
    {
        using var t = new TestRepo();
        var m = Make(t);
        var lib = m.Lib.Get();
        var recipe = m.Lib.Find("n1").Recipe;
        var expected = RecipeCheckReport.Build(recipe, lib.Pools, lib.Settings.Options with { LineCount = 60, Seed = CheckRunner.Seed }, lib.Conflicts, m.Lib.Tags,
            lib.Requires, [], t => new TagAdvisor(m.Lib.Tags).Suggest(t, 3), true, il: m.Lib.Counter(ModelKind.IL), anima: m.Lib.Counter(ModelKind.Anima)).Text;
        Assert.Equal(expected, m.Check.Report(recipe, lib.Pools, lib, deep: true).Text);
    }

    [Fact]
    public void All_SortsWorstFirst_AndSurvivesBroken()
    {
        using var t = new TestRepo();
        t.AddRecipe("preset-r-n8", "", Simple("preset-r-n8", "\"1girl\",\"smlie\",\"wlak\""));
        t.AddRecipe("preset-r-n9", "", Simple("preset-r-n9", "\"1girl\"", BrokenPool));
        var text = Make(t).Tools.Check(all: true);
        var lines = text.Split('\n').ToList();
        Assert.Contains("5개", lines[0]);
        Assert.True(lines.FindIndex(l => l.Contains("preset-r-n9")) < lines.FindIndex(l => l.Contains("preset-r-n8")));
        Assert.Contains("생성 불가", text);
        Assert.Contains("없는-풀", text);
    }

    [Fact]
    public void Check_ById_VerdictFirst()
    {
        using var t = new TestRepo();
        t.AddRecipe("preset-r-n8", "", Simple("preset-r-n8", "\"1girl\",\"smlie\""));
        var text = Make(t).Tools.Check(["n8"]);
        Assert.StartsWith("preset-r-n8", text);
        Assert.Contains("손볼 것", text.Split('\n')[0]);
        Assert.Contains("smlie", text);
        Assert.Throws<ToolError>(() => Make(t).Tools.Check());
    }

    [Fact]
    public void Sample_Reproducible()
    {
        using var t = new TestRepo();
        var m = Make(t);
        var recipe = m.Lib.Find("n1").Recipe;
        var a = m.Sample.Run(recipe, m.Lib.Get().Pools, m.Lib.Get(), 8, 777);
        var b = m.Sample.Run(recipe, m.Lib.Get().Pools, m.Lib.Get(), 8, 777);
        Assert.Equal(a.Result.Lines, b.Result.Lines);
        Assert.Equal(777, a.Seed);
        Assert.NotEqual(0, m.Sample.Run(recipe, m.Lib.Get().Pools, m.Lib.Get(), 3, null).Seed);
        Assert.Contains("시드 777", m.Output.Sample("n1", 5, 777));
        Assert.Contains("1girl, smile", m.Output.Sample("n1", 5, 777));
    }

    [Fact]
    public void Sample_SkipsAppHooksAndQualityTags()
    {
        using var t = new TestRepo();
        TestRepo.Write(Path.Combine(t.AppData, "hooks.json"),
            """[{"id":"h","name":"우산 훅","isEnabled":true,"kind":0,"placement":1,"tags":["umbrella"]},{"id":"h2","name":"꺼진 훅","isEnabled":false,"kind":0,"tags":["lamp"]}]""");
        File.WriteAllText(t.SettingsPath, File.ReadAllText(t.SettingsPath).Replace("\"qualityTagsEnabled\": false", "\"qualityTagsEnabled\": true"));
        var m = Make(t);
        var recipe = m.Lib.Find("n1").Recipe;
        var lines = m.Sample.Run(recipe, m.Lib.Get().Pools, m.Lib.Get(), 4, 1).Result.Lines;
        // 훅과 품질 태그 문구는 앱의 개인 영역이라 샘플에 넣지 않는다.
        Assert.All(lines, l => Assert.DoesNotContain("masterpiece", l));
        Assert.All(lines, l => Assert.DoesNotContain("umbrella", l));
        Assert.All(lines, l => Assert.DoesNotContain("lamp", l));
        Assert.Equal(3, recipe.Slots.Count);
    }

    [Fact]
    public void Sample_Broken_SaysWhy()
    {
        using var t = new TestRepo();
        t.AddRecipe("preset-r-n9", "", Simple("preset-r-n9", "\"1girl\"", BrokenPool));
        Assert.Contains("없는-풀", Assert.Throws<ToolError>(() => Make(t).Output.Sample("n9")).Message);
    }

    [Fact]
    public void Stats_Variety_Length()
    {
        using var t = new TestRepo();
        var m = Make(t);
        var stats = m.Tools.Stats("n1", 500);
        Assert.Contains("앉음", stats);
        Assert.Contains("명목", stats);
        Assert.Contains("preset-r-n1", m.Tools.Variety(["n1", "n2"]));
        Assert.Contains("preset-r-n2", m.Tools.Variety(["n1", "n2"]));
        Assert.Contains("IL", m.Tools.Length(["n1"]));
        Assert.Contains("Anima", m.Tools.Length(["n1"]));
    }

    [Fact]
    public void Lines_AreBounded()
    {
        using var t = new TestRepo();
        Assert.Throws<ToolError>(() => Make(t).Output.Sample("n1", 0));
        Assert.Throws<ToolError>(() => Make(t).Output.Sample("n1", 100000));
        Assert.Throws<ToolError>(() => Make(t).Tools.Stats("n1", 10_000_000));
    }
}
