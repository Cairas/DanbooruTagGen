using DanbooruTagGen.Core.Models;
using DanbooruTagGen.Core.Tokenization;
using DanbooruTagGen.Mcp.Services;

namespace DanbooruTagGen.Mcp.Tests;

public class LibraryTests
{
    [Theory]
    [InlineData("preset-r-n1")]
    [InlineData("n1")]
    [InlineData("N1")]
    [InlineData("공원")]
    [InlineData("preset-r-n1.json")]
    public void Find_ById_ShortId_Name(string query)
    {
        using var t = new TestRepo();
        Assert.Equal("preset-r-n1", new Library(t.Paths).Find(query).Recipe.Id);
    }

    [Fact]
    public void Find_Ambiguous_ListsCandidates()
    {
        using var t = new TestRepo();
        t.AddRecipe("preset-r-n4", "공원 벤치");
        var ex = Assert.Throws<ToolError>(() => new Library(t.Paths).Find("공원"));
        Assert.Contains("preset-r-n1", ex.Message);
        Assert.Contains("preset-r-n4", ex.Message);
    }

    [Fact]
    public void Find_ExactName_WinsOverPartial()
    {
        using var t = new TestRepo();
        t.AddRecipe("preset-r-n4", "공원 산책 밤");
        Assert.Equal("preset-r-n1", new Library(t.Paths).Find("공원 산책").Recipe.Id);
    }

    [Fact]
    public void Find_Missing_Throws()
    {
        using var t = new TestRepo();
        Assert.Contains("없는것", Assert.Throws<ToolError>(() => new Library(t.Paths).Find("없는것")).Message);
    }

    [Fact]
    public void FindPool_ByIdAndName()
    {
        using var t = new TestRepo();
        var lib = new Library(t.Paths);
        Assert.Equal(TestRepo.PlacePool, lib.FindPool("pool-place").Id);
        Assert.Equal(TestRepo.PlacePool, lib.FindPool("장소").Id);
        Assert.Throws<ToolError>(() => lib.FindPool("[축]"));
    }

    [Fact]
    public void BrokenJson_KeepsLastGood()
    {
        using var t = new TestRepo();
        var lib = new Library(t.Paths);
        Assert.Equal(3, lib.Get().Recipes.Count);
        Assert.Null(lib.Get().Warning);
        File.WriteAllText(t.SourcePath("preset-r-n2"), "{ \"id\": \"preset-r-n2\", ");
        Assert.Equal(3, lib.Get().Recipes.Count);
        Assert.Contains("preset-r-n2.json", lib.Get().Warning);
    }

    [Fact]
    public void BrokenJson_Repaired_ClearsWarning()
    {
        using var t = new TestRepo();
        var lib = new Library(t.Paths);
        lib.Get();
        var good = t.ReadSource("preset-r-n2");
        File.WriteAllText(t.SourcePath("preset-r-n2"), "{");
        Assert.NotNull(lib.Get().Warning);
        File.WriteAllText(t.SourcePath("preset-r-n2"), good);
        Assert.Null(lib.Get().Warning);
    }

    [Fact]
    public void BrokenJson_FirstLoad_Throws()
    {
        using var t = new TestRepo();
        File.WriteAllText(t.SourcePath("preset-r-n2"), "{");
        Assert.Contains("preset-r-n2.json", Assert.Throws<ToolError>(() => new Library(t.Paths).Get()).Message);
    }

    [Fact]
    public void CorruptAppFile_NoBakWritten()
    {
        using var t = new TestRepo();
        foreach (var f in new[] { "hooks.json", "recipes.json", "pools.json" }) TestRepo.Write(Path.Combine(t.AppData, f), "{ broken");
        var before = t.Snapshot();
        var snap = new Library(t.Paths).Get();
        Assert.Equal(3, snap.Recipes.Count);
        Assert.Contains("hooks.json", snap.Warning);
        Assert.Equal(before, t.Snapshot());
    }

    [Fact]
    public void ReloadsWhenChanged()
    {
        using var t = new TestRepo();
        var lib = new Library(t.Paths);
        Assert.Equal(3, lib.Get().Conflicts.Count);
        t.AddRecipe("preset-r-n4", "새 레시피");
        File.AppendAllText(Path.Combine(t.Data, "conflicts.csv"), "표정|smile,smirk\n");
        Assert.Equal(4, lib.Get().Recipes.Count);
        Assert.Equal(4, lib.Get().Conflicts.Count);
    }

    [Fact]
    public void UnchangedFiles_ReuseSnapshot()
    {
        using var t = new TestRepo();
        var lib = new Library(t.Paths);
        Assert.Same(lib.Get(), lib.Get());
    }

    [Fact]
    public void AppOnlyRecipe_StaysInAppSide()
    {
        using var t = new TestRepo();
        TestRepo.Write(Path.Combine(t.AppData, "recipes.json"),
            "[" + TestRepo.RecipeJson("abc123", "내가 만든 것") + "," + TestRepo.RecipeJson("preset-r-n1", "앱 사본") + "]");
        var lib = new Library(t.Paths);
        Assert.Equal(Library.AppOnlyRefusal, Assert.Throws<ToolError>(() => lib.Find("abc123")).Message);
        Assert.Equal(Library.AppOnlyRefusal, Assert.Throws<ToolError>(() => lib.Find("내가 만든 것")).Message);
        Assert.Equal(3, lib.Get().Recipes.Count);
        Assert.Equal(["abc123"], lib.Get().App.Recipes.Select(r => r.Id));
        Assert.Equal("공원 산책", lib.Find("n1").Recipe.Name);
        Assert.Equal(t.SourcePath("preset-r-n1"), lib.Find("n1").Path);
    }

    [Fact]
    public void DeletedBundle_StillInApp_IsNotAppOnly()
    {
        // 번들에서 지웠지만 앱이 아직 동기화하지 않아 앱 목록에 남은 것(시딩 장부에 있음).
        using var t = new TestRepo();
        TestRepo.Write(Path.Combine(t.AppData, "recipes.json"), "[" + TestRepo.RecipeJson("preset-r-n2", "바닷가") + "," + TestRepo.RecipeJson("abc123", "내 것") + "]");
        TestRepo.Write(Path.Combine(t.AppData, "pools.json"), """[{"id":"pool-gone","name":"지운 풀","candidates":["hat"]},{"id":"mine","name":"내 풀","candidates":["hat"]}]""");
        File.WriteAllText(t.SettingsPath, File.ReadAllText(t.SettingsPath).Replace("\"pool-light\"", "\"pool-light\", \"pool-gone\""));
        File.Delete(t.SourcePath("preset-r-n2"));
        var lib = new Library(t.Paths).Get();
        Assert.Equal(new[] { "preset-r-n1", "preset-r-n3" }, lib.Recipes.Select(r => r.Recipe.Id).Order(StringComparer.Ordinal));
        Assert.Equal(["abc123"], lib.App.Recipes.Select(r => r.Id));
        Assert.False(lib.Pools.ContainsKey("pool-gone"));
        Assert.False(lib.App.Pools.ContainsKey("pool-gone"));
        Assert.False(lib.Pools.ContainsKey("mine"));
        Assert.True(lib.App.Pools.ContainsKey("mine"));
    }

    [Fact]
    public void AppPools_StayInAppSide()
    {
        using var t = new TestRepo();
        TestRepo.Write(Path.Combine(t.AppData, "pools.json"),
            """[{"id":"mine","name":"내 풀","candidates":["hat"]},{"id":"pool-place","name":"옛 사본","candidates":["x"]}]""");
        var lib = new Library(t.Paths).Get();
        Assert.False(lib.Pools.ContainsKey("mine"));
        Assert.Equal("내 풀", lib.App.Pools["mine"].Name);
        Assert.Equal("[축] 장소", lib.Pools["pool-place"].Name);
        Assert.Equal(new[] { "pool-light", "pool-place" }, new Library(t.Paths).Get().BundledPoolIds.Order());
    }

    [Fact]
    public void Settings_FollowApp()
    {
        using var t = new TestRepo();
        var s = new Library(t.Paths).Get().Settings;
        Assert.Equal(60, s.LineCount);
        Assert.True(s.Options.LocalConflictFiltering);
        Assert.True(s.Options.StopWhenExhausted);
        Assert.Equal(SamplingMode.Uniform, s.Options.Sampling);
        Assert.Null(s.LastOutputDir);
        Assert.Contains("preset-r-n3", s.SeededIds);
        Assert.Equal("masterpiece", s.QualityTagsText);
    }

    [Fact]
    public void Settings_Missing_UsesDefaults()
    {
        using var t = new TestRepo();
        File.Delete(t.SettingsPath);
        var s = new Library(t.Paths).Get().Settings;
        Assert.Equal(100, s.LineCount);
        Assert.True(s.Options.AvoidConflicts);
        // 단계 표식을 쓰는 레시피는 슬롯 단위 걸러내기 없이는 모순 줄을 낸다 — 앱 기본값과 같이 켬.
        Assert.True(s.Options.LocalConflictFiltering);
        Assert.Empty(s.SeededIds);
    }

    [Fact]
    public void Hash_IgnoresLineEndings()
    {
        Assert.Equal(RecipeDoc.HashOf("a\r\nb"), RecipeDoc.HashOf("a\nb"));
        Assert.NotEqual(RecipeDoc.HashOf("a\nb"), RecipeDoc.HashOf("a\nc"));
        Assert.Equal(12, RecipeDoc.HashOf("a").Length);
    }

    [Fact]
    public void Tags_And_Counter()
    {
        using var t = new TestRepo();
        var lib = new Library(t.Paths);
        Assert.Equal(3000000, lib.Tags.Lookup("smile")!.PostCount);
        Assert.Contains("웃음", lib.Tags.Lookup("smile")!.Aliases);
        Assert.Same(lib.Tags, lib.Tags);
        Assert.True(lib.Counter(ModelKind.IL).Count("a smile") > 0);
    }
}
