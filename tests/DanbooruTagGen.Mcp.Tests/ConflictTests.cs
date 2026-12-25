using System.Text;
using System.Text.RegularExpressions;
using DanbooruTagGen.Mcp.Services;
using DanbooruTagGen.Mcp.Tools;

namespace DanbooruTagGen.Mcp.Tests;

public class ConflictTests
{
    private sealed class NoFooter : IFooter { public string Line(string tool) => "-"; }

    private static (TestKit Kit, ConflictTools Tools) Make(TestRepo t)
    {
        var k = new TestKit(t);
        return (k, new ConflictTools(t.Paths, k.Lib, new ConflictEditor(t.Paths, k.Gate, k.Lib), k.Ready, k.Publisher, new ConfirmTokens(), k.Work, k.Gate, new Reply(t.Paths, k.Gate, new NoFooter())));
    }

    private static string TokenOf(string text) => Regex.Match(text, "확인 번호: ([0-9a-f]+)").Groups[1].Value;
    private static ConflictEdit Add(string text, string? after = null) => new() { Op = "add", Text = text, AfterLabel = after };

    [Fact]
    public void Search_ByLabelTagAndSpacing()
    {
        using var t = new TestRepo();
        var m = Make(t);
        Assert.Contains("2  시간|day,night", m.Tools.Search("시간"));
        Assert.Contains("머리 길이", m.Tools.Search("long hair"));
        Assert.DoesNotContain("시간", m.Tools.Search("long_hair"));
        Assert.Contains("없습니다", m.Tools.Search("낙타"));
    }

    [Fact]
    public void Search_TagIsWholeMember()
    {
        using var t = new TestRepo();
        File.AppendAllText(t.Paths.ConflictsFile, "다른 것|day_dream,nightmare\n");
        var text = Make(t).Tools.Search("night");
        Assert.Contains("시간", text);
        Assert.DoesNotContain("nightmare", text);
    }

    [Fact]
    public void Edit_KeepsOtherLines()
    {
        using var t = new TestRepo();
        var big = new StringBuilder("# 머리말\n");
        for (int i = 0; i < 10000; i++) big.Append($"규칙 {i}|tag_{i}a,tag_{i}b\n");
        foreach (var f in new[] { t.Paths.ConflictsFile, Path.Combine(t.Output, "conflicts.csv") }) TestRepo.Write(f, big.ToString());
        var m = Make(t);
        ConflictEdit[] edits = [new() { Op = "replace", Line = 5001, Expected = "규칙 4999|tag_4999a,tag_4999b", Text = "규칙 4999|tag_4999a,tag_4999c" }];
        m.Tools.Edit(edits, TokenOf(m.Tools.Edit(edits)));
        Assert.Equal(big.ToString().Replace("tag_4999b", "tag_4999c"), File.ReadAllText(t.Paths.ConflictsFile));
    }

    [Fact]
    public void Edit_AddRemoveReplace_Together()
    {
        using var t = new TestRepo();
        var m = Make(t);
        ConflictEdit[] edits =
        [
            Add("표정|smile,smirk", "시간"), Add("# 메모"), Add("빛|sunlight vs candle,lamp"),
            new() { Op = "remove", Line = 4, Expected = "자세|sitting,standing,walking" },
            new() { Op = "replace", Line = 3, Expected = "머리 길이|short_hair,long_hair|character", Text = "머리 길이|short_hair,long_hair" },
        ];
        m.Tools.Edit(edits, TokenOf(m.Tools.Edit(edits)));
        Assert.Equal("# 시험용 규칙\n시간|day,night\n표정|smile,smirk\n머리 길이|short_hair,long_hair\n# 메모\n빛|sunlight vs candle,lamp\n", File.ReadAllText(t.Paths.ConflictsFile));
        Assert.Equal(File.ReadAllText(t.Paths.ConflictsFile), File.ReadAllText(Path.Combine(t.Output, "conflicts.csv")));
        Assert.Equal(4, m.Kit.Lib.Get().Conflicts.Count);
    }

    [Fact]
    public void Preview_WritesNothing()
    {
        using var t = new TestRepo();
        var before = t.Snapshot();
        Make(t).Tools.Edit([Add("표정|smile,smirk")]);
        Assert.Equal(before, t.Snapshot());
    }

    public static IEnumerable<object[]> BadEdits =>
    [
        [new ConflictEdit { Op = "replace", Line = 2, Expected = "다른 내용", Text = "시간|day,night" }],
        [new ConflictEdit { Op = "remove", Line = 2 }],
        [new ConflictEdit { Op = "remove", Line = 99, Expected = "x" }],
        [new ConflictEdit { Op = "add", Text = "라벨만" }],
        [new ConflictEdit { Op = "add", Text = "라벨|하나" }],
        [new ConflictEdit { Op = "add", Text = "day,night" }],
        [new ConflictEdit { Op = "add", Text = "@손:둘|a=1,b=1" }],
        [new ConflictEdit { Op = "add", Text = "양쪽|a,b vs b,c" }],
        [new ConflictEdit { Op = "add", Text = "두 줄|a,b\n셋|c,d" }],
        [new ConflictEdit { Op = "add", Text = "" }],
        [new ConflictEdit { Op = "add", Text = "requires|a|any-of|b" }],
        [new ConflictEdit { Op = "add", Text = "표정|smile,smirk", AfterLabel = "없는 라벨" }],
        [new ConflictEdit { Op = "add", Text = "시간|day,night" }],
        [new ConflictEdit { Op = "엉뚱" }],
    ];

    [Theory]
    [MemberData(nameof(BadEdits))]
    public void Edit_BadInput_Rejects(ConflictEdit edit)
    {
        using var t = new TestRepo();
        var before = t.Snapshot();
        Assert.Throws<ToolError>(() => Make(t).Tools.Edit([Add("표정|smile,smirk"), edit]));
        Assert.Equal(before, t.Snapshot());
        Assert.False(Directory.Exists(t.Paths.Sub("tmp")) && Directory.GetFiles(t.Paths.Sub("tmp")).Length > 0);
    }

    [Fact]
    public void Preview_ListsNewConflicts()
    {
        using var t = new TestRepo();
        var text = Make(t).Tools.Edit([Add("웃음과 사람|1girl,smile"), Add("벤치와 공원|bench,park")]);
        Assert.Contains("항상 모순이 되는 레시피 2개", text);
        Assert.Contains("preset-r-n1", text);
        Assert.Contains("웃음과 사람", text);
        Assert.Contains("가끔 모순이 늘어나는 레시피 2개", text);
    }

    [Fact]
    public void Preview_Replace_OnlyCountsNew()
    {
        using var t = new TestRepo();
        t.AddRecipe("preset-r-n9", "", TestRepo.RecipeJson("preset-r-n9", "원래 모순").Replace("\"smile\"", "\"day\", \"night\""));
        var text = Make(t).Tools.Edit([new ConflictEdit { Op = "replace", Line = 2, Expected = "시간|day,night", Text = "시간|day,night,sunlight" }]);
        Assert.Contains("항상 모순이 되는 레시피 0개", text);
    }

    [Fact]
    public void Preview_WarnsUnknownMembers()
    {
        using var t = new TestRepo();
        var text = Make(t).Tools.Edit([Add("오타|smlie,smirk"), Add("표식|n3_mark,smirk")]);
        Assert.Contains("smlie", text.Split('\n').Single(l => l.Contains("사전에 없는")));
        Assert.DoesNotContain("n3_mark", text.Split('\n').Single(l => l.Contains("사전에 없는")));
    }

    [Fact]
    public void Apply_NeedsMatchingToken()
    {
        using var t = new TestRepo();
        var m = Make(t);
        var token = TokenOf(m.Tools.Edit([Add("표정|smile,smirk")]));
        var before = t.Snapshot();
        Assert.Throws<ToolError>(() => m.Tools.Edit([Add("표정|smile,park")], token));
        Assert.Throws<ToolError>(() => m.Tools.Edit([Add("표정|smile,smirk")], "abcdef"));
        Assert.Equal(before, t.Snapshot());
    }

    [Fact]
    public void Apply_Undoable()
    {
        using var t = new TestRepo();
        var m = Make(t);
        var before = t.Snapshot();
        ConflictEdit[] edits = [Add("표정|smile,smirk")];
        m.Tools.Edit(edits, TokenOf(m.Tools.Edit(edits)));
        m.Kit.Publisher.Undo(null);
        Assert.Equal(before, t.Snapshot());
    }

    [Fact]
    public void Add_FileWithoutTrailingNewline()
    {
        using var t = new TestRepo();
        foreach (var f in new[] { t.Paths.ConflictsFile, Path.Combine(t.Output, "conflicts.csv") }) TestRepo.Write(f, "시간|day,night");
        var m = Make(t);
        ConflictEdit[] edits = [Add("표정|smile,smirk")];
        m.Tools.Edit(edits, TokenOf(m.Tools.Edit(edits)));
        Assert.Equal("시간|day,night\n표정|smile,smirk", File.ReadAllText(t.Paths.ConflictsFile));
    }

    [Fact]
    public void Impact_Pool()
    {
        using var t = new TestRepo();
        var m = Make(t);
        var before = t.Snapshot();
        var text = m.Tools.Impact(poolId: "조명", addTags: ["handshake", "smlie"], removeTags: ["candle"]);
        Assert.Contains("레시피 1개", text);
        Assert.Contains("preset-r-n3", text);
        Assert.Contains("handshake", text);
        Assert.Contains("smlie", text);
        Assert.Contains("막는 문제 없음", m.Tools.Impact(poolId: "조명", addTags: ["lamp"]));
        Assert.Contains("없습니다", Assert.Throws<ToolError>(() => m.Tools.Impact(poolId: "조명", removeTags: ["없는것"])).Message);
        Assert.Throws<ToolError>(() => m.Tools.Impact());
        Assert.Equal(before, t.Snapshot());
    }

    [Fact]
    public void Impact_Conflict()
    {
        using var t = new TestRepo();
        Assert.Contains("항상 모순이 되는 레시피 2개", Make(t).Tools.Impact(conflictEdits: [Add("웃음과 사람|1girl,smile")]));
    }

    [Fact]
    public void Proposal_OnlyInHome()
    {
        using var t = new TestRepo();
        var before = t.Snapshot();
        Make(t).Tools.Propose("requires.csv", "requires|handshake|any-of|1boy", "악수 상대");
        Make(t).Tools.Propose(@"..\..\위험/이름.csv", "x", "y");
        Assert.Equal(before, t.Snapshot());
        var files = Directory.GetFiles(t.Paths.Sub("proposals"));
        Assert.Equal(2, files.Length);
        Assert.Contains(files, f => File.ReadAllText(f).Contains("악수 상대") && File.ReadAllText(f).Contains("requires|handshake"));
    }
}

public class ConflictDedupeTests
{
    private sealed class NoFooter : IFooter { public string Line(string tool) => "-"; }

    private static (TestKit Kit, ConflictTools Tools) Make(TestRepo t)
    {
        var k = new TestKit(t);
        return (k, new ConflictTools(t.Paths, k.Lib, new ConflictEditor(t.Paths, k.Gate, k.Lib), k.Ready, k.Publisher, new ConfirmTokens(), k.Work, k.Gate, new Reply(t.Paths, k.Gate, new NoFooter())));
    }

    private static string TokenOf(string text) => Regex.Match(text, "확인 번호: ([0-9a-f]+)").Groups[1].Value;

    private static void Rules(TestRepo t, string text)
    {
        foreach (var f in new[] { t.Paths.ConflictsFile, Path.Combine(t.Output, "conflicts.csv") }) TestRepo.Write(f, text);
    }

    private static readonly ConflictEdit[] Dedupe = [new() { Op = "dedupe" }];

    [Fact]
    public void Dedupe_KeepsTheFirstOfEachSameRule()
    {
        using var t = new TestRepo();
        const string text = "# 시험용 규칙\n시간|day,night\n밤낮|night, day\n머리 길이|short_hair,long_hair|character\n머리|long_hair,short_hair\n"
            + "편|day vs night,umbrella\n편2|umbrella,night vs day\n@체력:3 무리|sitting=2,standing=2\n@체력 : 4 더|sitting=2,standing=2\n@체력:3 같음|standing=2,sitting=2\n";
        Rules(t, text);
        var m = Make(t);
        var preview = m.Tools.Edit(Dedupe);
        Assert.Equal(text, File.ReadAllText(t.Paths.ConflictsFile));
        Assert.Contains("지우는 줄 3개", preview);
        Assert.Contains("- 밤낮|night, day", preview);
        m.Tools.Edit(Dedupe, TokenOf(preview));
        Assert.Equal("# 시험용 규칙\n시간|day,night\n머리 길이|short_hair,long_hair|character\n머리|long_hair,short_hair\n편|day vs night,umbrella\n"
            + "@체력:3 무리|sitting=2,standing=2\n@체력 : 4 더|sitting=2,standing=2\n", File.ReadAllText(t.Paths.ConflictsFile));
        Assert.Contains("없습니다", Assert.Throws<ToolError>(() => m.Tools.Edit(Dedupe)).Message);
        m.Kit.Publisher.Undo(null);
        Assert.Equal(text, File.ReadAllText(t.Paths.ConflictsFile));
    }

    [Fact]
    public void Dedupe_ShowsOnlyTheFirstLines()
    {
        using var t = new TestRepo();
        Rules(t, string.Concat(Enumerable.Range(0, 21).Select(i => $"규칙 {i}|day,night\n")));
        var preview = Make(t).Tools.Edit(Dedupe);
        Assert.Contains("지우는 줄 20개", preview);
        Assert.Contains($"- … 외 {20 - ConflictEditor.ShownLines}줄", preview);
        Assert.DoesNotContain("규칙 20|", preview);
    }
}
