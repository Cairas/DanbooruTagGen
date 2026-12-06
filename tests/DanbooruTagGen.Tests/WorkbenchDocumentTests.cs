using DanbooruTagGen.Core.Models;
using DanbooruTagGen.Core.Persistence;
using DanbooruTagGen.Core.Workbench;

namespace DanbooruTagGen.Tests;

public class WorkbenchDocumentTests
{
    /// <summary>레시피 형식의 기능을 전부 담은 합성 레시피.</summary>
    internal static Recipe Everything() => new()
    {
        Id = "r-everything",
        Name = "모든 기능",
        Category = "시험",
        Labels = { "라벨1", "라벨2" },
        DefaultLineCount = 37,
        Slots =
        {
            new FixedSlot { Label = "고정", Tags = { "1girl", "(maid:1.2)", "a long sentence, with comma" } },
            new FixedSlot { Label = "꺼짐", IsEnabled = false, Tags = { "off" } },
            new RandomPoolSlot
            {
                Label = "포즈", Tags = { "2::kneeling", "sitting, implies:n1_a", "(smile:1.1~1.3)", "0::never" },
                PoolId = "p1", ExtraPoolIds = { "p2", "p3" }, MinCount = 0, MaxCount = 2, ChancePercent = 50,
            },
            new AlternativeSlot
            {
                Label = "장면",
                Groups =
                {
                    new AlternativeGroup { Label = "꺼진 카드", Weight = 0, Tags = { "beach" } },
                    new AlternativeGroup { Label = "두 배", Weight = 2, Tags = { "bedroom", "night" } },
                },
            },
        },
    };

    [Fact]
    public void Open_SaveWithoutEdits_IsByteIdentical()
    {
        var r = Everything();
        var doc = WorkbenchDocument.Open(r, null);
        Assert.Equal(WorkbenchDocument.Serialize(r), WorkbenchDocument.Serialize(doc.Recipe));
        Assert.NotSame(r, doc.Recipe);
        Assert.False(doc.Meta.AnalysisBorn);
        Assert.Equal(0, doc.ChangeCount);
    }

    [Fact]
    public void Open_EveryBundledRecipe_IsByteIdentical()
    {
        var dir = RecipesDir();
        if (dir is null) return;
        var recipes = RecipeLibraryStore.LoadBundledDirectory(dir);
        Assert.NotEmpty(recipes);
        foreach (var r in recipes)
            Assert.Equal(WorkbenchDocument.Serialize(r), WorkbenchDocument.Serialize(WorkbenchDocument.Open(r, null).Recipe));
    }

    private static string? RecipesDir()
    {
        for (var dir = new DirectoryInfo(AppContext.BaseDirectory); dir != null; dir = dir.Parent)
        {
            var candidate = Path.Combine(dir.FullName, "data", "presets", "recipes");
            if (Directory.Exists(candidate)) return candidate;
        }
        return null;
    }

    private static FixedSlot Fixed(WorkbenchDocument d) => (FixedSlot)d.Recipe.Slots[0];

    [Fact]
    public void FromDraft_KeepsStoredOriginalAndCountsAsUnsaved()
    {
        var stored = Everything();
        var doc = WorkbenchDocument.Open(stored, null);
        Fixed(doc).Tags.Add("smile");
        doc.Commit("편집");
        var draft = new WorkbenchDraft(doc.Recipe, doc.Meta, doc.OriginalJson);

        var restored = WorkbenchDocument.FromDraft(draft);

        Assert.Equal(doc.OriginalJson, restored.OriginalJson);
        Assert.Contains("smile", Fixed(restored).Tags);
        Assert.True(restored.ChangeCount >= 1);
        Assert.False(restored.StoredChanged(stored));
        Assert.False(restored.CanUndo);
        Fixed(restored).Tags.Add("blush");
        Assert.DoesNotContain("blush", draft.Recipe.Slots.OfType<FixedSlot>().First().Tags);
    }

    [Fact]
    public void Undo_RestoresRecipeAndMeta()
    {
        var doc = WorkbenchDocument.Open(Everything(), null);
        var before = doc.Recipe;
        Fixed(doc).Tags.Add("apron");
        doc.Meta.Pin("apron");
        doc.Commit("태그 추가");
        Assert.Equal(1, doc.ChangeCount);
        Assert.True(doc.CanUndo);

        Assert.True(doc.Undo());
        Assert.NotSame(before, doc.Recipe);
        Assert.DoesNotContain("apron", Fixed(doc).Tags);
        Assert.False(doc.Meta.IsPinned("apron"));
        Assert.Equal(0, doc.ChangeCount);
        Assert.False(doc.CanUndo);
        Assert.False(doc.Undo());
    }

    [Fact]
    public void Redo_AfterUndo()
    {
        var doc = WorkbenchDocument.Open(Everything(), null);
        Fixed(doc).Tags.Add("apron");
        doc.Commit("태그 추가");
        doc.Undo();
        Assert.True(doc.CanRedo);
        Assert.True(doc.Redo());
        Assert.Contains("apron", Fixed(doc).Tags);
        Assert.Equal(1, doc.ChangeCount);
        Assert.False(doc.Redo());
    }

    [Fact]
    public void Commit_ClearsRedo()
    {
        var doc = WorkbenchDocument.Open(Everything(), null);
        Fixed(doc).Tags.Add("a");
        doc.Commit("a");
        doc.Undo();
        Fixed(doc).Tags.Add("b");
        doc.Commit("b");
        Assert.False(doc.CanRedo);
        Assert.Contains("b", Fixed(doc).Tags);
        Assert.DoesNotContain("a", Fixed(doc).Tags);
    }

    [Fact]
    public void History_IsCappedAt100()
    {
        var doc = WorkbenchDocument.Open(Everything(), null);
        for (int i = 0; i < 105; i++)
        {
            Fixed(doc).Tags.Add($"t{i}");
            doc.Commit($"t{i}");
        }
        int undos = 0;
        while (doc.Undo()) undos++;
        Assert.Equal(WorkbenchDocument.HistoryLimit, undos);
        Assert.Contains("t4", Fixed(doc).Tags);
        Assert.DoesNotContain("t5", Fixed(doc).Tags);
    }

    [Fact]
    public void StoredChanged_DetectsExternalEdit()
    {
        var stored = Everything();
        var doc = WorkbenchDocument.Open(stored, null);
        stored.Name = "다른 곳에서 고침";
        Assert.True(doc.StoredChanged(stored));
    }

    [Fact]
    public void StoredChanged_FalseWhenUnchanged()
    {
        var stored = Everything();
        var doc = WorkbenchDocument.Open(stored, null);
        Fixed(doc).Tags.Add("내 편집은 상관없다");
        doc.Commit("x");
        Assert.False(doc.StoredChanged(stored));
    }

    [Fact]
    public void StoredChanged_TrueWhenDeletedElsewhere() =>
        Assert.True(WorkbenchDocument.Open(Everything(), null).StoredChanged(null));

    [Fact]
    public void MarkSaved_ResetsBaselineAndCount()
    {
        var doc = WorkbenchDocument.Open(Everything(), null);
        Fixed(doc).Tags.Add("apron");
        doc.Commit("x");
        doc.MarkSaved();
        Assert.Equal(0, doc.ChangeCount);
        Assert.Equal(WorkbenchDocument.Serialize(doc.Recipe), doc.OriginalJson);
        Assert.False(doc.StoredChanged(WorkbenchDocument.Clone(doc.Recipe)));

        doc.Undo(); // 저장한 상태에서 멀어지면 다시 변경으로 센다
        Assert.Equal(1, doc.ChangeCount);
        Fixed(doc).Tags.Add("other");
        doc.Commit("y"); // 저장한 상태는 이제 다시 갈 수 없다
        Assert.True(doc.ChangeCount > 0);
    }

    [Fact]
    public void CreateNew_HasNoBaseline()
    {
        var doc = WorkbenchDocument.CreateNew("새 컨셉");
        Assert.Null(doc.OriginalJson);
        Assert.Equal("새 컨셉", doc.Recipe.Name);
        Assert.True(doc.Meta.AnalysisBorn);
        Assert.False(doc.StoredChanged(null));
        Assert.NotEqual(WorkbenchDocument.CreateNew("b").Recipe.Id, doc.Recipe.Id);
    }
}
