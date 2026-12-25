using DanbooruTagGen.Core.Persistence;
using DanbooruTagGen.Core.Workbench;
using DanbooruTagGen.Core.Workbench.Reading;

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
        meta.ClashOk.Add(CoherenceCheck.OkKey(new LinePart("장면 › 제단", "lying"), new LinePart("체위 축", "standing")));
        return meta;
    }

    /// <summary>지난 문장 분석은 레시피를 저장하지 않아도 그 레시피 폴더에 따로 남는다(창을 취소만 했을 때도 다음에 다시 열게).</summary>
    [Fact]
    public void Analysis_SaveLoad_RoundTrip()
    {
        Assert.Null(WorkbenchStore.LoadAnalysis(_root, "r1"));
        var saved = new DanbooruTagGen.Core.Workbench.Reading.SavedAnalysis(ImagesKind.Separate, new DateTime(2026, 12, 22, 9, 30, 0), null, [],
            new Dictionary<string, DanbooruTagGen.Core.Workbench.Reading.SceneLine> { ["i1"] = new(true, "A baker sets bread on a counter", "빵을 놓는다") }, "")
            { Edited = ["i1"], Direct = true, Seen = true, Unseen = new Dictionary<string, IReadOnlyList<string>> { ["i1"] = ["a red lamp"] } };
        WorkbenchStore.SaveAnalysis(_root, "r1", saved);
        var back = WorkbenchStore.LoadAnalysis(_root, "r1")!;
        Assert.Equal(["a red lamp"], back.Unseen["i1"]);   // 그림과 맞대보기가 짚은 곳 — 다시 열어도 확인할 것으로
        Assert.Equal((saved.Kind, saved.At), (back.Kind, back.At));
        Assert.Equal(saved.Lines["i1"], back.Lines["i1"]);
        Assert.Equal(["i1"], back.Edited);
        Assert.True(back.Direct);   // JoyCaption만으로 받은 결과
        Assert.True(back.Seen);     // 문장 쓸 때 그림도 보았다 — 다시 열어도 [다시 받기]가 그림을 본다
    }

    /// <summary>읽은 내용 지우기: 지난 결과 파일도 지운다(다시 열어도 돌아오지 않게). 없어도 오류가 아니다.</summary>
    [Fact]
    public void DeleteAnalysis_RemovesFile_MissingIsFine()
    {
        var saved = new DanbooruTagGen.Core.Workbench.Reading.SavedAnalysis(ImagesKind.Story, DateTime.Now, null, [],
            new Dictionary<string, DanbooruTagGen.Core.Workbench.Reading.SceneLine>(), "");
        WorkbenchStore.SaveAnalysis(_root, "r1", saved);
        Assert.Empty(WorkbenchStore.LoadAnalysis(_root, "r1")!.Unseen);   // 맞대보지 않은 결과 · 예전 파일
        WorkbenchStore.DeleteAnalysis(_root, "r1");
        Assert.Null(WorkbenchStore.LoadAnalysis(_root, "r1"));
        WorkbenchStore.DeleteAnalysis(_root, "r1");
        WorkbenchStore.DeleteAnalysis(_root, "none");
    }

    /// <summary>레시피를 열 때 고르는 지난 결과: 파일이 기록 것보다 새로우면 파일, 지운 뒤면 지운 때보다 오래된 것은 버린다 —
    /// 기록(meta.json)에 남은 옛 결과가 지운 뒤 다시 열 때 돌아오지 않게. 지운 뒤 새로 돌린 결과는 남는다.</summary>
    [Fact]
    public void PickAnalysis_FileNewerWins_ClearedDropsOlder()
    {
        SavedAnalysis At(DateTime at) => new(ImagesKind.Story, at, null, [], new Dictionary<string, SceneLine>(), "");
        var kept = At(DateTime.Now.AddHours(-2));
        Assert.Same(kept, WorkbenchStore.PickAnalysis(_root, "r1", kept));          // 파일도 지운 적도 없으면 기록 것
        Assert.Null(WorkbenchStore.PickAnalysis(_root, "r1", null));
        var older = At(DateTime.Now.AddHours(-3));
        WorkbenchStore.SaveAnalysis(_root, "r1", older);
        Assert.Same(kept, WorkbenchStore.PickAnalysis(_root, "r1", kept));          // 파일이 더 오래되면 기록 것
        var newer = At(DateTime.Now.AddHours(-1));
        WorkbenchStore.SaveAnalysis(_root, "r1", newer);
        Assert.Equal(newer.At, WorkbenchStore.PickAnalysis(_root, "r1", kept)?.At); // 파일이 더 새로우면 파일

        WorkbenchStore.DeleteAnalysis(_root, "r1");
        Assert.Null(WorkbenchStore.PickAnalysis(_root, "r1", kept));                // 지운 뒤에는 기록에 남은 옛 결과도 버린다
        var after = At(DateTime.Now.AddMinutes(1));
        WorkbenchStore.SaveAnalysis(_root, "r1", after);
        Assert.Equal(after.At, WorkbenchStore.PickAnalysis(_root, "r1", kept)?.At); // 지운 뒤 새로 돌린 결과는 남는다
        Assert.Same(after, WorkbenchStore.PickAnalysis(_root, "r1", after));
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
        Assert.Equal(meta.ClashOk, back.ClashOk);   // 어긋난 조합에서 괜찮다고 한 짝
        Assert.True(File.Exists(Path.Combine(WorkbenchStore.DirFor(_root, "r1"), "meta.json")));
    }

    // 거의 같은 장면에서 괜찮다고 한 짝도 저장된다
    [Fact]
    public void SameSceneOk_round_trips()
    {
        var meta = SampleMeta();
        meta.SameSceneOk.Add(SameScenes.OkKey(new LinePart("장면 › 제단", "lying"), new LinePart("장면 › 제물", "lying down")));
        WorkbenchStore.SaveMeta(_root, "r1", meta);
        var back = WorkbenchStore.LoadMeta(_root, "r1");
        Assert.NotNull(back);
        Assert.Equal(meta.SameSceneOk, back.SameSceneOk);
    }

    // 카드마다 읽은 큰 자세 · 장소도 저장된다(다시 열면 카드에 그대로 보인다)
    [Fact]
    public void SceneLabels_round_trip()
    {
        var meta = SampleMeta();
        meta.SceneLabels = new(StringComparer.Ordinal) { ["lying; bedroom"] = new SceneLabel("lying on back", "bedroom"), ["night"] = new SceneLabel("none", "none") };
        WorkbenchStore.SaveMeta(_root, "r1", meta);
        var back = WorkbenchStore.LoadMeta(_root, "r1");
        Assert.NotNull(back);
        Assert.Equal(meta.SceneLabels, back.SceneLabels);
    }

    [Fact]
    public void LoadMeta_Missing_ReturnsNull() => Assert.Null(WorkbenchStore.LoadMeta(_root, "nope"));

    private string WriteThumb(string recipeId, string fileName)
    {
        var path = Path.Combine(Path.GetDirectoryName(WorkbenchStore.ThumbPath(_root, recipeId, "x"))!, fileName);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, "jpg");
        return path;
    }

    [Fact]
    public void PruneThumbnails_DeletesUnreferencedAndLeftoverTemp_KeepsReferenced()
    {
        WorkbenchStore.SaveMeta(_root, "r1", SampleMeta());
        var keep = WriteThumb("r1", "a.jpg");
        var drop = WriteThumb("r1", "b.jpg");
        var temp = WriteThumb("r1", "a.jpg.tmp");

        int removed = WorkbenchStore.PruneThumbnails(_root, "r1", new[] { "a" });

        Assert.Equal(2, removed);
        Assert.True(File.Exists(keep));
        Assert.False(File.Exists(drop));
        Assert.False(File.Exists(temp));
    }

    [Fact]
    public void PruneThumbnails_NothingLeft_RemovesRecipeFolder()
    {
        WriteThumb("r2", "x.jpg");

        WorkbenchStore.PruneThumbnails(_root, "r2", Array.Empty<string>());

        Assert.False(Directory.Exists(WorkbenchStore.DirFor(_root, "r2")));
    }

    [Fact]
    public void PruneThumbnails_FolderWithMeta_IsKept()
    {
        WorkbenchStore.SaveMeta(_root, "r3", SampleMeta());
        WriteThumb("r3", "y.jpg");

        WorkbenchStore.PruneThumbnails(_root, "r3", Array.Empty<string>());

        Assert.NotNull(WorkbenchStore.LoadMeta(_root, "r3"));
        Assert.False(Directory.Exists(Path.GetDirectoryName(WorkbenchStore.ThumbPath(_root, "r3", "y"))));
    }

    [Fact]
    public void MetaExists_TrueEvenWhenCorrupt()
    {
        Assert.False(WorkbenchStore.MetaExists(_root, "r4"));
        Directory.CreateDirectory(WorkbenchStore.DirFor(_root, "r4"));
        File.WriteAllText(Path.Combine(WorkbenchStore.DirFor(_root, "r4"), "meta.json"), "{ broken");
        Assert.Null(WorkbenchStore.LoadMeta(_root, "r4"));
        Assert.True(WorkbenchStore.MetaExists(_root, "r4"));
    }

    [Fact]
    public void DeleteAll_RemovesRecipeFolder()
    {
        WorkbenchStore.SaveMeta(_root, "gone", SampleMeta());
        WriteThumb("gone", "a.jpg");
        WorkbenchStore.SaveMeta(_root, "other", SampleMeta());
        var otherThumb = WriteThumb("other", "b.jpg");

        WorkbenchStore.DeleteAll(_root, "gone");

        Assert.False(Directory.Exists(WorkbenchStore.DirFor(_root, "gone")));
        Assert.NotNull(WorkbenchStore.LoadMeta(_root, "other"));
        Assert.True(File.Exists(otherThumb));
    }

    [Fact]
    public void DeleteAll_MissingFolder_DoesNothing()
    {
        WorkbenchStore.DeleteAll(_root, "never-made");
        Assert.False(Directory.Exists(WorkbenchStore.DirFor(_root, "never-made")));
    }

    [Fact]
    public void PruneThumbnails_MissingFolder_DoesNothing() =>
        Assert.Equal(0, WorkbenchStore.PruneThumbnails(_root, "never-made", Array.Empty<string>()));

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
        Assert.Equal(draft.Recipe.Id, WorkbenchStore.LoadDraftRecipeId(_root));
        WorkbenchStore.DeleteDraft(_root);
        Assert.Null(WorkbenchStore.LoadDraftRecipeId(_root));
        Assert.Null(WorkbenchStore.LoadDraft(_root));
        WorkbenchStore.DeleteDraft(_root); // 없어도 조용히
    }

    [Fact]
    public void LoadImageIds_ReadsOnlyIds_AndTellsMissingFromEmpty()
    {
        Assert.Null(WorkbenchStore.LoadImageIds(_root, "r"));
        var meta = SampleMeta();
        WorkbenchStore.SaveMeta(_root, "r", meta);
        Assert.NotEmpty(meta.Images);
        Assert.Equal(meta.Images.Select(i => i.Id), WorkbenchStore.LoadImageIds(_root, "r"));
        WorkbenchStore.SaveMeta(_root, "r", new WorkbenchMeta());
        Assert.Empty(WorkbenchStore.LoadImageIds(_root, "r")!);
        File.WriteAllText(Path.Combine(WorkbenchStore.DirFor(_root, "r"), "meta.json"), "{ broken");
        Assert.Null(WorkbenchStore.LoadImageIds(_root, "r"));   // 손상 — 썸네일을 지우면 안 된다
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
