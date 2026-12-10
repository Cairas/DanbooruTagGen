using DanbooruTagGen.Mcp.Services;

namespace DanbooruTagGen.Mcp.Tests;

public class WriteGateTests
{
    [Theory]
    [InlineData("home", @"drafts\a.json")]
    [InlineData("home", @"rules\한글 룰.md")]
    [InlineData("repo", @"data\presets\recipes\a.json")]
    [InlineData("repo", @"data\presets\pools.json")]
    [InlineData("repo", @"data\conflicts.csv")]
    [InlineData("repo", @"src\DanbooruTagGen.App\bin\Release\net10.0-windows\data\presets\recipes\a.json")]
    [InlineData("repo", @"src\DanbooruTagGen.App\bin\Release\net10.0-windows\data\conflicts.csv")]
    public void Allows(string root, string relative)
    {
        using var t = new TestRepo();
        var path = Path.Combine(root == "home" ? t.Home : t.Repo, relative);
        new WriteGate(t.Paths).WriteText(path, "내용\n");
        Assert.Equal("내용\n", File.ReadAllText(path));
        Assert.NotEqual(0xEF, File.ReadAllBytes(path)[0]);
    }

    [Theory]
    [InlineData("repo", @"data\requires.csv")]
    [InlineData("repo", @"data\ko-categories.csv")]
    [InlineData("repo", @"data\danbooru.csv")]
    [InlineData("repo", @"mcp\rules\00-core.md")]
    [InlineData("repo", @".gitignore")]
    [InlineData("repo", @"data\presets\..\requires.csv")]
    [InlineData("repo", @"data\presets2\a.json")]
    [InlineData("repo", @"src\DanbooruTagGen.App\bin\Release\net10.0-windows\data\requires.csv")]
    [InlineData("repo", @"src\DanbooruTagGen.App\bin\Verify\net10.0-windows\data\presets\recipes\a.json")]
    [InlineData("app", "recipes.json")]
    [InlineData("app", "settings.json")]
    [InlineData("app", @"mcp2\a.json")]
    [InlineData("root", "x.txt")]
    public void Rejects(string root, string relative)
    {
        using var t = new TestRepo();
        var path = Path.Combine(root switch { "repo" => t.Repo, "app" => t.AppData, _ => t.Root }, relative);
        var before = t.Snapshot();
        Assert.Throws<ToolError>(() => new WriteGate(t.Paths).WriteText(path, "x"));
        Assert.Throws<ToolError>(() => new WriteGate(t.Paths).Delete(path));
        Assert.Throws<ToolError>(() => new WriteGate(t.Paths).Move(t.SourcePath("preset-r-n1"), path));
        Assert.Equal(before, t.Snapshot());
    }

    [Theory]
    [InlineData(@"data\presets\recipes\a.json")]
    [InlineData("")]
    public void Rejects_RelativePath(string path)
    {
        using var t = new TestRepo();
        Assert.Throws<ToolError>(() => new WriteGate(t.Paths).WriteText(path, "x"));
    }

    [Fact]
    public void Rejects_JunctionLeadingOutside()
    {
        using var t = new TestRepo();
        var outside = Directory.CreateDirectory(Path.Combine(t.Root, "밖")).FullName;
        TestRepo.Junction(Path.Combine(t.Data, "presets", "recipes", "link"), outside);
        Assert.Throws<ToolError>(() => new WriteGate(t.Paths).WriteText(Path.Combine(t.Data, "presets", "recipes", "link", "a.json"), "x"));
        Assert.Empty(Directory.GetFiles(outside));
    }

    [Fact]
    public void Rejects_AlternateDataStream()
    {
        using var t = new TestRepo();
        Assert.Throws<ToolError>(() => new WriteGate(t.Paths).WriteText(Path.Combine(t.Data, "presets", "pools.json") + ":hidden", "x"));
    }

    [Fact]
    public void WriteFailure_KeepsOriginal()
    {
        using var t = new TestRepo();
        var path = t.SourcePath("preset-r-n1");
        var before = t.Snapshot();
        using (new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.None))
            Assert.ThrowsAny<Exception>(() => new WriteGate(t.Paths).WriteText(path, "새 내용"));
        Assert.Equal(before, t.Snapshot());
    }

    [Fact]
    public void Write_LeavesNoTempFiles()
    {
        using var t = new TestRepo();
        var before = t.Snapshot();
        new WriteGate(t.Paths).WriteText(t.SourcePath("preset-r-n1"), "새 내용");
        new WriteGate(t.Paths).WriteText(Path.Combine(t.Data, "conflicts.csv"), "새 규칙");
        Assert.Equal(before.Keys.Order(), t.Snapshot().Keys.Order());
    }

    [Fact]
    public void AppendLine_OnlyHome()
    {
        using var t = new TestRepo();
        var gate = new WriteGate(t.Paths);
        var log = Path.Combine(t.Home, "logs", "a.log");
        gate.AppendLine(log, "하나");
        gate.AppendLine(log, "둘");
        Assert.Equal("하나\n둘\n", File.ReadAllText(log));
        Assert.Throws<ToolError>(() => gate.AppendLine(Path.Combine(t.Data, "conflicts.csv"), "x"));
    }

    [Fact]
    public void Lock_IsCrossProcess()
    {
        using var t = new TestRepo();
        using (new WriteGate(t.Paths).Lock())
        {
            var ex = Assert.Throws<ToolError>(() => new WriteGate(t.Paths).Lock(300));
            Assert.Contains("다른 세션", ex.Message);
        }
        using (new WriteGate(t.Paths).Lock(300)) { }
    }

    [Fact]
    public void ExportTarget_RejectsRepoAndAppData()
    {
        using var t = new TestRepo();
        var gate = new WriteGate(t.Paths);
        var outside = Directory.CreateDirectory(Path.Combine(t.Root, "와일드카드")).FullName;
        gate.EnsureExportTarget(Path.Combine(outside, "a.txt"));
        Assert.Throws<ToolError>(() => gate.EnsureExportTarget(Path.Combine(t.Repo, "a.txt")));
        Assert.Throws<ToolError>(() => gate.EnsureExportTarget(Path.Combine(t.AppData, "a.txt")));
        Assert.Throws<ToolError>(() => gate.EnsureExportTarget(Path.Combine(t.Root, "없는 폴더", "a.txt")));
        Assert.Throws<ToolError>(() => gate.EnsureExportTarget("a.txt"));
        var sneaky = Path.Combine(t.Root, "몰래");
        TestRepo.Junction(sneaky, t.Data);
        Assert.Throws<ToolError>(() => gate.EnsureExportTarget(Path.Combine(sneaky, "presets", "a.txt")));
    }

    /// <summary>다른 프로그램(백신·검색 색인 등)이 방금 쓴 파일을 잠깐 열고 있으면 바꿔 끼우기가 "바꿀 파일을 제거할 수 없습니다"로
    /// 실패한다. 예전엔 0.24초만 기다려서 반영이 통째로 실패했다(bin\Verify의 레시피 사본, 2026-12-04). 1초 남짓은 기다려야 한다.</summary>
    [Fact]
    public void WaitsOutABriefLockByAnotherProgram()
    {
        using var t = new TestRepo();
        var path = Path.Combine(t.Repo, "data", "presets", "recipes", "a.json");
        var gate = new WriteGate(t.Paths);
        gate.WriteText(path, "전");
        var holder = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read);
        var release = new Thread(() => { Thread.Sleep(1200); holder.Dispose(); });
        release.Start();
        gate.WriteText(path, "후");
        release.Join();
        Assert.Equal("후", File.ReadAllText(path));
    }
}
