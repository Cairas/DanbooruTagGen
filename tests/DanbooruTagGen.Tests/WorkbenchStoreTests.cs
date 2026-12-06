using DanbooruTagGen.Core.Persistence;
using DanbooruTagGen.Core.Workbench;

namespace DanbooruTagGen.Tests;

public sealed class WorkbenchStoreTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "dtg-wb-" + Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        if (Directory.Exists(_root)) Directory.Delete(_root, recursive: true);
    }

    private static WorkbenchMeta SampleMeta()
    {
        var img = TagJudgeTests.Image("a", ("maid", .9f));
        var meta = new WorkbenchMeta { AnalysisBorn = true, Images = { img }, SceneLinks = { new SceneLink(0, 0, "a", img.Id) } };
        meta.Pin("maid");
        return meta;
    }

    [Fact]
    public void Meta_SaveLoad_RoundTrip()
    {
        var meta = SampleMeta();
        WorkbenchStore.SaveMeta(_root, "r1", meta);
        var back = WorkbenchStore.LoadMeta(_root, "r1");
        Assert.NotNull(back);
        Assert.Equal(meta.SceneLinks, back.SceneLinks);
        Assert.Equal(meta.Images[0].Id, back.Images[0].Id);
        Assert.True(back.IsPinned("maid"));
        Assert.True(File.Exists(Path.Combine(WorkbenchStore.DirFor(_root, "r1"), "meta.json")));
    }

    [Fact]
    public void LoadMeta_Missing_ReturnsNull() => Assert.Null(WorkbenchStore.LoadMeta(_root, "nope"));

    [Fact]
    public void DirFor_RejectsPathLikeIds()
    {
        Assert.Throws<ArgumentException>(() => WorkbenchStore.DirFor(_root, "..\\evil"));
        Assert.Throws<ArgumentException>(() => WorkbenchStore.DirFor(_root, ""));
    }

    [Fact]
    public void Draft_SaveLoadDelete()
    {
        Assert.Null(WorkbenchStore.LoadDraft(_root));
        var draft = new WorkbenchDraft(WorkbenchDocumentTests.Everything(), SampleMeta(), "{\"original\":1}");
        WorkbenchStore.SaveDraft(_root, draft);
        var back = WorkbenchStore.LoadDraft(_root);
        Assert.NotNull(back);
        Assert.Equal(WorkbenchDocument.Serialize(draft.Recipe), WorkbenchDocument.Serialize(back.Recipe));
        Assert.Equal(draft.OriginalJson, back.OriginalJson);
        Assert.Equal(draft.Meta.SceneLinks, back.Meta.SceneLinks);
        WorkbenchStore.DeleteDraft(_root);
        Assert.Null(WorkbenchStore.LoadDraft(_root));
        WorkbenchStore.DeleteDraft(_root); // 없어도 조용히
    }

    [Fact]
    public void CopyAll_CopiesMetaAndThumbs()
    {
        WorkbenchStore.SaveMeta(_root, "from", SampleMeta());
        var thumb = WorkbenchStore.ThumbPath(_root, "from", "img1");
        Assert.Equal(Path.Combine(WorkbenchStore.DirFor(_root, "from"), "thumbs", "img1.jpg"), thumb);
        Directory.CreateDirectory(Path.GetDirectoryName(thumb)!);
        File.WriteAllBytes(thumb, new byte[] { 1, 2, 3 });

        WorkbenchStore.CopyAll(_root, "from", "to");
        Assert.NotNull(WorkbenchStore.LoadMeta(_root, "to"));
        Assert.Equal(new byte[] { 1, 2, 3 }, File.ReadAllBytes(WorkbenchStore.ThumbPath(_root, "to", "img1")));
        Assert.True(File.Exists(thumb)); // 원본은 그대로

        WorkbenchStore.CopyAll(_root, "missing", "to2"); // 원본이 없으면 아무 일도 없다
        Assert.Null(WorkbenchStore.LoadMeta(_root, "to2"));
    }
}
