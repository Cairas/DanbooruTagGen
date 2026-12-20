using DanbooruTagGen.Core.Models;
using DanbooruTagGen.Core.Persistence;
using Xunit;

namespace DanbooruTagGen.Tests;

public sealed class TrashStoreTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "dtg_trash_" + Guid.NewGuid().ToString("N"));
    private string Trash => Path.Combine(_root, "trash");
    private string Workbench => Path.Combine(_root, "workbench");
    private static readonly DateTime Now = new(2026, 12, 20, 9, 0, 0);

    public void Dispose()
    {
        try { Directory.Delete(_root, recursive: true); } catch (IOException) { }
    }

    [Fact]
    public void RecipeComesBackWithItsWorkbenchFiles()
    {
        var recipe = new Recipe { Id = "r1", Name = "하나", Slots = { new FixedSlot { Label = "고정", Tags = { "smile" } } } };
        var thumb = WorkbenchStore.ThumbPath(Workbench, "r1", "img");
        Directory.CreateDirectory(Path.GetDirectoryName(thumb)!);
        File.WriteAllText(thumb, "jpg");
        File.WriteAllText(Path.Combine(Workbench, "r1", "meta.json"), "{}");

        TrashStore.Put(Trash, recipe, Workbench, Now);
        Assert.True(File.Exists(thumb));   // 원본은 지우지 않는다(작업대에 열려 있을 수 있다)
        WorkbenchStore.DeleteAll(Workbench, "r1");

        var entry = Assert.Single(TrashStore.List(Trash));
        Assert.Equal(("하나", "r1", true, true, Now), (entry.Name, entry.Id, entry.IsRecipe, entry.HasWorkbenchFiles, entry.Item.At));
        Assert.Equal("smile", ((FixedSlot)entry.Item.Recipe!.Slots[0]).Tags[0]);
        TrashStore.RestoreWorkbenchFiles(entry, Workbench);
        Assert.Equal("jpg", File.ReadAllText(thumb));
        TrashStore.Remove(entry);
        Assert.Empty(TrashStore.List(Trash));
    }

    [Fact]
    public void RestoringFillsInMissingWorkbenchFilesWithoutOverwriting()
    {
        Directory.CreateDirectory(Path.Combine(Workbench, "r1"));
        var meta = Path.Combine(Workbench, "r1", "meta.json");
        var other = Path.Combine(Workbench, "r1", "other.txt");
        File.WriteAllText(meta, "옛");
        File.WriteAllText(other, "x");
        TrashStore.Put(Trash, new Recipe { Id = "r1" }, Workbench, Now);
        File.WriteAllText(meta, "지금");
        File.Delete(other);
        TrashStore.RestoreWorkbenchFiles(TrashStore.List(Trash)[0], Workbench);
        Assert.Equal("지금", File.ReadAllText(meta));
        Assert.Equal("x", File.ReadAllText(other));
    }

    [Fact]
    public void ListIsNewestFirstAndSkipsBrokenItems()
    {
        TrashStore.Put(Trash, new Recipe { Id = "a", Name = "가" }, Workbench, Now);
        TrashStore.Put(Trash, new Pool { Id = "p", Name = "풀" }, Now.AddMinutes(1));
        TrashStore.Put(Trash, new Recipe { Id = "b", Name = "나" }, Workbench, Now);   // 같은 초
        Directory.CreateDirectory(Path.Combine(Trash, "20261220-090500_1"));
        File.WriteAllText(Path.Combine(Trash, "20261220-090500_1", "item.json"), "{");
        var list = TrashStore.List(Trash);
        Assert.Equal(3, list.Count);
        Assert.Equal(("풀", false), (list[0].Name, list[0].IsRecipe));
        Assert.Equal(new[] { "a", "b" }, list.Skip(1).Select(e => e.Id).Order());
    }

    [Fact]
    public void PruneDropsOnlyOldItems()
    {
        TrashStore.Put(Trash, new Pool { Id = "old" }, Now.AddDays(-TrashStore.KeepDays - 1));
        TrashStore.Put(Trash, new Pool { Id = "new" }, Now.AddDays(-TrashStore.KeepDays + 1));
        Directory.CreateDirectory(Path.Combine(Trash, "사용자가 만든 폴더"));
        Assert.Equal(1, TrashStore.Prune(Trash, Now));
        Assert.Equal("new", Assert.Single(TrashStore.List(Trash)).Id);
        Assert.True(Directory.Exists(Path.Combine(Trash, "사용자가 만든 폴더")));
        Assert.Equal(0, TrashStore.Prune(Path.Combine(_root, "없음"), Now));
    }
}
