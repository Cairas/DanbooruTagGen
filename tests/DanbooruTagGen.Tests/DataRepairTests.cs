using DanbooruTagGen.Core.Models;
using DanbooruTagGen.Core.Persistence;
using Xunit;

namespace DanbooruTagGen.Tests;

public sealed class DataRepairTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "dtg_repair_" + Guid.NewGuid().ToString("N"));
    private string Data => Path.Combine(_root, "data");
    private string Backups => Path.Combine(_root, "backups");
    private string RecipesFile => Path.Combine(Data, "recipes.json");
    private static readonly DateTime Now = new(2026, 12, 20, 9, 0, 0);
    private static readonly Dictionary<string, Type> Types = new() { ["recipes.json"] = typeof(List<Recipe>), ["pools.json"] = typeof(List<Pool>) };

    public DataRepairTests()
    {
        Directory.CreateDirectory(Data);
        RecipeLibraryStore.Save(new[] { new Recipe { Id = "r1", Name = "하나" } }, RecipesFile);
    }

    public void Dispose()
    {
        try { Directory.Delete(_root, recursive: true); } catch (IOException) { }
    }

    [Fact]
    public void HealthyAndMissingFilesAreNotReported() =>
        Assert.Empty(DataRepair.Find(Data, Backups, Types));   // pools.json은 없다

    [Theory]
    [InlineData("")]
    [InlineData("[{\"id\":\"r1\"")]
    [InlineData("\0\0\0\0")]
    [InlineData("null")]
    [InlineData("{\"id\":\"목록이 아님\"}")]
    public void UnreadableFileIsReportedWithoutABackup(string text)
    {
        File.WriteAllText(RecipesFile, text);
        var broken = Assert.Single(DataRepair.Find(Data, Backups, Types));
        Assert.Equal("recipes.json", broken.Name);
        Assert.NotEmpty(broken.Reason);
        Assert.Null(broken.Good);
    }

    [Fact]
    public void NewestBackupThatStillHoldsAGoodCopyIsChosenAndRestored()
    {
        BackupStore.CreateSnapshot(Data, Backups, "옛", Now.AddDays(-2));
        RecipeLibraryStore.Save(new[] { new Recipe { Id = "r1" }, new Recipe { Id = "r2" } }, RecipesFile);
        var good = BackupStore.CreateSnapshot(Data, Backups, "좋은", Now.AddDays(-1));
        File.WriteAllText(RecipesFile, "[{");
        BackupStore.CreateSnapshot(Data, Backups, "손상된 뒤", Now.AddHours(-1));   // 손상본이 든 백업은 건너뛴다

        var broken = Assert.Single(DataRepair.Find(Data, Backups, Types));
        Assert.Equal(good, broken.Good?.Path);

        var aside = DataRepair.RestoreFromBackup(broken, Data, Now);
        Assert.Equal("[{", File.ReadAllText(aside));
        Assert.Equal(new[] { "r1", "r2" }, RecipeLibraryStore.Load(RecipesFile).Select(r => r.Id));
        Assert.Empty(DataRepair.Find(Data, Backups, Types));
    }

    [Fact]
    public void SettingAsideKeepsTheBrokenFileUnderAnotherName()
    {
        File.WriteAllText(RecipesFile, "[{");
        var aside = DataRepair.SetAside(Data, "recipes.json", Now);
        Assert.False(File.Exists(RecipesFile));
        Assert.Equal("[{", File.ReadAllText(aside));
    }
}
