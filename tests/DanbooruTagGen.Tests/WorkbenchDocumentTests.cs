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

    /// <summary>고정 기준(설계 2026-12-27 P): 새 컨셉은 '전부'(모든 그림에 나온 태그만 고정) — 절반 이상이면 몇 장에만 나온 행위 · 사람 태그가 모든 줄에 붙었다.
    /// 이미 있는 컨셉은 저장한 기준 그대로, 작업대 정보가 없던 레시피는 예전 처음 값(절반 이상) 그대로.</summary>
    [Fact]
    public void FixedRatio_IsAllForNewConcepts_AndStoredForOthers()
    {
        Assert.Equal(1.0, WorkbenchDocument.CreateNew("새 컨셉").Meta.Settings.FixedRatio);
        Assert.Equal(0.35f, WorkbenchDocument.CreateNew("새 컨셉").Meta.Settings.Threshold);
        Assert.Equal(0.5, WorkbenchDocument.Open(Everything(), null).Meta.Settings.FixedRatio);
        var stored = System.Text.Json.JsonSerializer.Deserialize<WorkbenchMeta>("""{"AnalysisBorn":true,"Settings":{"FixedRatio":0.5,"Threshold":0.35}}""", JsonStore.Options)!;
        Assert.Equal(0.5, WorkbenchDocument.Open(Everything(), stored).Meta.Settings.FixedRatio);
        Assert.Equal(0.5, new SplitSettings().FixedRatio);   // 기준의 처음 값은 그대로(시험 · 계산이 쓴다)
    }

    private static AnalyzedImage Image(string id, params string[] tags) =>
        new() { Id = id, DisplayName = id + ".png", General = tags.ToDictionary(t => t, _ => 0.9f) };

    /// <summary>찍는 형식에서 빠지는 칸이 없어야 한다 — 빠지면 되돌릴 때 말없이 사라진다. 새 칸이 생겨도 잡히게 저장 형식끼리 견준다.</summary>
    [Fact]
    public void Undo_RestoresEverythingThatIsSaved()
    {
        var meta = new WorkbenchMeta
        {
            AnalysisBorn = true, Images = { Image("i1", "smile"), Image("i2", "maid") }, SceneLinks = { new SceneLink(0, 1, "두 배", "i1") },
            AutoPlaced = { new AutoPlacedTag("smile", WorkbenchColumn.Fixed, "이유") }, PinnedTags = { "maid" }, Excluded = { new ExcludedTag("hat", "손으로 뺌", 1) },
            Settings = new SplitSettings { FixedRatio = 1, Threshold = 0.4f }, DisabledGroupWeights = { ["0/0"] = 3 },
            LocalCopyOrigins = { ["포즈"] = "풀" }, ImagesKind = ImagesKind.Separate, AutoSentences = { new DanbooruTagGen.Core.Workbench.Reading.AutoSentence("i1", "a quiet room", "조용한 방") }, ClashOk = { "a" }, SameSceneOk = { "b" },
        };
        meta.Images[0].SourcePath = "C:/a.png";
        var doc = WorkbenchDocument.Open(Everything(), meta);
        var (recipe, before) = (WorkbenchDocument.Serialize(doc.Recipe), Json(doc.Meta));

        doc.Recipe.Slots.Clear();
        doc.Meta.Images.Clear();
        doc.Meta.PinnedTags.Clear();
        doc.Commit("다 지우기");
        doc.Undo();

        Assert.Equal(recipe, WorkbenchDocument.Serialize(doc.Recipe));
        Assert.Equal(before, Json(doc.Meta));
        doc.Redo();
        Assert.Empty(doc.Meta.Images);
    }

    private static string Json(WorkbenchMeta meta) => System.Text.Json.JsonSerializer.Serialize(meta, JsonStore.Options);

    /// <summary>[비우기](사용자 요청 2026-12-27 O "초기 상태로 가는 것"): 내용은 새 컨셉과 같게, 같은 레시피(Id · 이름 · 분류 · 라벨 · 줄 수)는 그대로,
    /// 되돌리기 한 번으로 모두 돌아온다. 되돌리기에 찍지 않는 것(지난 문장 분석 · 읽은 자세 · 장소)은 지우지 않는다 — 지우면 돌아오지 않는다.
    /// 새 칸이 생겨도 잡히게 새 컨셉의 저장 형식과 견준다.</summary>
    [Fact]
    public void Empty_IsANewConceptUnderTheSameName_AndUndoBringsAllBack()
    {
        var meta = new WorkbenchMeta
        {
            AnalysisBorn = false, Images = { Image("i1", "smile"), Image("i2", "maid") }, SceneLinks = { new SceneLink(0, 1, "두 배", "i1") },
            AutoPlaced = { new AutoPlacedTag("smile", WorkbenchColumn.Fixed, "이유") }, PinnedTags = { "maid" }, Excluded = { new ExcludedTag("hat", "손으로 뺌", 1) },
            Settings = new SplitSettings { FixedRatio = 1, Threshold = 0.4f }, DisabledGroupWeights = { ["0/0"] = 3 },
            LocalCopyOrigins = { ["포즈"] = "풀" }, ImagesKind = ImagesKind.Separate, AutoSentences = { new DanbooruTagGen.Core.Workbench.Reading.AutoSentence("i1", "a quiet room", "조용한 방") },
            ClashOk = { "a" }, SameSceneOk = { "b" }, KeptTogether = { ["i1"] = 1, ["i2"] = 1 },
            SceneLabels = { ["a quiet room"] = new SceneLabel("kneeling", "bedroom") },
        };
        var stored = Everything();
        stored.PairBlocks = [new PairBlock("두 배", "kneeling")];
        var doc = WorkbenchDocument.Open(stored, meta);
        var saved = new DanbooruTagGen.Core.Workbench.Reading.SavedAnalysis(ImagesKind.Story, new DateTime(2026, 12, 27), null, [],
            new Dictionary<string, DanbooruTagGen.Core.Workbench.Reading.SceneLine>(), "");
        doc.Meta.LastAnalysis = saved;
        var (recipe, before, images) = (WorkbenchDocument.Serialize(doc.Recipe), Json(doc.Meta), doc.Meta.Images.ToList());

        doc.Empty("비우기");

        var fresh = WorkbenchDocument.CreateNew("모든 기능").Recipe;
        (fresh.Id, fresh.Category, fresh.Labels, fresh.DefaultLineCount) = ("r-everything", "시험", ["라벨1", "라벨2"], 37);
        Assert.Equal(WorkbenchDocument.Serialize(fresh), WorkbenchDocument.Serialize(doc.Recipe));
        Assert.Null(doc.Recipe.PairBlocks);
        var kept = WorkbenchMeta.NewConcept();
        (kept.LastAnalysis, kept.SceneLabels) = (doc.Meta.LastAnalysis, doc.Meta.SceneLabels);
        Assert.Equal(Json(kept), Json(doc.Meta));
        Assert.Same(saved, doc.Meta.LastAnalysis);
        Assert.Single(doc.Meta.SceneLabels);
        Assert.Equal((1, true), (doc.ChangeCount, doc.CanUndo));

        doc.Undo();
        Assert.Equal(recipe, WorkbenchDocument.Serialize(doc.Recipe));
        Assert.Equal(before, Json(doc.Meta));
        Assert.Equal(images, doc.Meta.Images);   // 읽은 결과가 든 같은 그림
        Assert.Same(saved, doc.Meta.LastAnalysis);
        doc.Redo();
        Assert.Empty(doc.Recipe.Slots);
        Assert.Empty(doc.Meta.Images);
    }

    [Fact]
    public void Undo_KeepsWhatWasReadFromPictures()
    {
        var doc = WorkbenchDocument.Open(Everything(), new WorkbenchMeta { Images = { Image("i1", "smile") } });
        Fixed(doc).Tags.Add("apron");
        doc.Commit("태그 추가");
        var reading = new DanbooruTagGen.Core.Workbench.Reading.ImageReading();
        doc.Meta.Images[0].Reading = reading;

        doc.Undo();

        Assert.Same(reading, doc.Meta.Images[0].Reading);
    }

    /// <summary>지난 문장 분석은 되돌리기와 상관없이 남는다(읽은 결과처럼) — 넣기를 되돌려도 모델 없이 창을 다시 열 수 있게.
    /// 임시 저장 · 다시 열기(JSON 왕복)에도 남는다.</summary>
    [Fact]
    public void LastAnalysis_SurvivesUndoRedoPrepareAndDraft()
    {
        var doc = WorkbenchDocument.Open(Everything(), new WorkbenchMeta { Images = { Image("i1", "smile") } });
        Fixed(doc).Tags.Add("apron");
        doc.Commit("태그 추가");
        var facts = new DanbooruTagGen.Core.Workbench.Reading.StoryFacts(new Dictionary<string, string> { ["who"] = "a nurse" }, "간호사 이야기", "{}");
        var saved = new DanbooruTagGen.Core.Workbench.Reading.SavedAnalysis(ImagesKind.Story, new DateTime(2026, 12, 22, 14, 5, 0), facts,
            [new DanbooruTagGen.Core.Workbench.Reading.PremiseCandidate("A nurse works the night shift", "야간 근무")],
            new Dictionary<string, DanbooruTagGen.Core.Workbench.Reading.SceneLine> { ["i1"] = new(true, "A woman reads a book by the window", "창가에서 읽는다") },
            "A nurse works the night shift") { Edited = ["i1"] };
        doc.Meta.LastAnalysis = saved;
        doc.Commit("문장 분석");

        doc.Undo();
        Assert.Same(saved, doc.Meta.LastAnalysis);
        doc.Undo();
        Assert.Same(saved, doc.Meta.LastAnalysis);
        doc.Redo();
        Assert.Same(saved, doc.Meta.LastAnalysis);
        Put(doc, 0, "night");
        Assert.Same(saved, doc.Meta.LastAnalysis);

        var draft = doc.CaptureDraft()();
        Assert.NotNull(draft.Meta.LastAnalysis);
        var back = WorkbenchDocument.FromDraft(draft).Meta.LastAnalysis!;
        Assert.Equal((saved.Kind, saved.At, saved.LinesPremise), (back.Kind, back.At, back.LinesPremise));
        Assert.Equal(saved.Lines["i1"], back.Lines["i1"]);
        Assert.Equal(saved.Premises, back.Premises);
        Assert.Equal(("간호사 이야기", "a nurse"), (back.Facts!.StoryKo, back.Facts.Values["who"]));
        Assert.Equal(["i1"], back.Edited);
    }

    /// <summary>카드마다 읽은 자세 · 장소는 카드 글로 기억하므로 되돌리기 단계에 찍지 않는다 — 편집 · 되돌리기 · 다시 하기를 거쳐도 지금 것이 남고
    /// (글을 되돌리면 그 글의 표시가 다시 보인다), 임시 저장에도 남는다.</summary>
    [Fact]
    public void SceneLabels_SurviveUndoRedoPrepareAndDraft()
    {
        var doc = WorkbenchDocument.Open(Everything(), null);
        Fixed(doc).Tags.Add("apron");
        doc.Commit("태그 추가");
        var labels = new Dictionary<string, SceneLabel>(StringComparer.Ordinal) { ["bedroom; night"] = new("lying on back", "bedroom") };
        doc.Meta.SceneLabels = labels;   // 점검 뒤 — 편집 기록 없이

        Assert.Equal(1, doc.ChangeCount);
        doc.Undo();
        Assert.Same(labels, doc.Meta.SceneLabels);
        doc.Redo();
        Assert.Same(labels, doc.Meta.SceneLabels);
        Put(doc, 0, "night");
        Assert.Same(labels, doc.Meta.SceneLabels);

        var draft = doc.CaptureDraft()();
        Assert.Equal(labels, WorkbenchDocument.FromDraft(draft).Meta.SceneLabels);
    }

    /// <summary>읽은 내용 고치기 · 다시 읽기는 되돌릴 수 있어야 한다 — 이미지 객체는 단계끼리 함께 쓰므로 그 한 장만 사본으로 바꾼다.</summary>
    [Fact]
    public void Undo_BringsBackReadingReplacedByCopy()
    {
        var doc = WorkbenchDocument.Open(Everything(), new WorkbenchMeta { Images = { Image("i1", "smile") } });
        doc.Meta.Images[0].Reading = new DanbooruTagGen.Core.Workbench.Reading.ImageReading { Scene = "before" };
        doc.Commit("그림 읽기");
        var old = doc.Meta.Images[0];
        doc.Meta.Images[0] = old.WithReading(new DanbooruTagGen.Core.Workbench.Reading.ImageReading { Scene = "after" });
        doc.Commit("읽은 내용 고치기");

        Assert.Equal("after", doc.Meta.Images[0].Reading!.Scene);
        Assert.Equal(old.Id, doc.Meta.Images[0].Id);
        Assert.Same(old.General, doc.Meta.Images[0].General);
        doc.Undo();
        Assert.Equal("before", doc.Meta.Images[0].Reading!.Scene);
    }

    /// <summary>끝나는 대로 넣기: 지금까지 끝난 것 전부를 "넣기 전"에서부터 다시 넣는다.</summary>
    private static int Put(WorkbenchDocument doc, int replace, params string[] tags) =>
        doc.Apply(doc.Prepare("넣기", (recipe, _) => { foreach (var t in tags) recipe.Slots.OfType<FixedSlot>().First().Tags.Add(t); }, replace)())!.Value;

    [Fact]
    public void Apply_ReplacingItsOwnStep_StaysOneUndo()
    {
        var doc = WorkbenchDocument.Open(Everything(), null);
        var before = WorkbenchDocument.Serialize(doc.Recipe);

        int first = Put(doc, 0, "a1");
        int second = Put(doc, first, "a1", "a2");

        Assert.NotEqual(first, second);
        Assert.Equal(new[] { "a1", "a2" }, Fixed(doc).Tags.TakeLast(2));
        Assert.Equal(1, Fixed(doc).Tags.Count(t => t == "a1"));
        Assert.Equal(1, doc.ChangeCount);
        Assert.False(doc.Has(first));
        Assert.True(doc.Has(second));
        doc.Undo();
        Assert.Equal(before, WorkbenchDocument.Serialize(doc.Recipe));
        Assert.Equal(0, doc.ChangeCount);
        Assert.False(doc.CanUndo);
        Assert.False(doc.Has(second));
        doc.Redo();
        Assert.Contains("a2", Fixed(doc).Tags);
    }

    [Fact]
    public void Apply_AfterAnotherEdit_IsANewStepOnTop()
    {
        var doc = WorkbenchDocument.Open(Everything(), null);
        int first = Put(doc, 0, "a1");
        Fixed(doc).Tags.Add("mine");
        doc.Commit("그 사이 편집");

        Assert.False(doc.CanReplace(first));
        Put(doc, first, "a2");

        Assert.Equal(new[] { "a1", "mine", "a2" }, Fixed(doc).Tags.TakeLast(3));
        Assert.Equal(3, doc.ChangeCount);
        Assert.True(doc.Has(first));
        doc.Undo();
        Assert.Equal(new[] { "a1", "mine" }, Fixed(doc).Tags.TakeLast(2));
    }

    [Fact]
    public void Apply_RefusesWhenTheDocumentMovedWhileMaking()
    {
        var doc = WorkbenchDocument.Open(Everything(), null);
        var made = doc.Prepare("넣기", (recipe, _) => ((FixedSlot)recipe.Slots[0]).Tags.Add("late"))();
        Fixed(doc).Tags.Add("mine");
        doc.Commit("그 사이 편집");
        Assert.Null(doc.Apply(made));
        Assert.DoesNotContain("late", Fixed(doc).Tags);

        int step = Put(doc, 0, "b1");
        var swap = doc.Prepare("넣기", (recipe, _) => ((FixedSlot)recipe.Slots[0]).Tags.Add("late"), step)();
        doc.MarkSaved();   // 그 상태로 저장했으면 갈아 끼우지 않는다 — 저장한 상태로 돌아갈 수 있어야 한다
        Assert.Null(doc.Apply(swap));
        Assert.Equal(0, doc.ChangeCount);
        Put(doc, step, "b2");
        Assert.Equal(1, doc.ChangeCount);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void ImagesPutInBatches_GiveTheSameConceptAsAllAtOnce(bool analysisBorn)
    {
        var images = Enumerable.Range(0, 9)
            .Select(i => Image("i" + i, "smile", i % 2 == 0 ? "white shirt" : "apron", "tag " + i, i < 3 ? "beach" : "bedroom")).ToList();
        var ctx = new WorkbenchContext(TagJudgeTests.Lookup(), new HashSet<string>(), new Dictionary<string, Pool>());
        WorkbenchDocument Start() => analysisBorn ? WorkbenchDocument.CreateNew("시험") : WorkbenchDocument.Open(Everything(), null);
        void Add(Recipe recipe, WorkbenchMeta meta, int count) => WorkbenchAssembler.AddAnalyzed(recipe, meta, images.Take(count).ToList(), 0, ctx);

        var once = Start();
        once.Recipe.Id = "same";
        Add(once.Recipe, once.Meta, 9);
        var stepwise = Start();
        stepwise.Recipe.Id = "same";
        stepwise.MarkSaved();
        stepwise.Commit("이름");
        int step = 0;
        foreach (int count in new[] { 2, 3, 7, 9 })
            step = stepwise.Apply(stepwise.Prepare("이미지", (r, m) => Add(r, m, count), step)())!.Value;

        Assert.Equal(WorkbenchDocument.Serialize(once.Recipe), WorkbenchDocument.Serialize(stepwise.Recipe));
        Assert.Equal(once.Meta.SceneLinks, stepwise.Meta.SceneLinks);
        Assert.Equal(once.Meta.AutoPlaced, stepwise.Meta.AutoPlaced);
        Assert.Equal(once.Meta.Excluded, stepwise.Meta.Excluded);
        Assert.Equal(2, stepwise.ChangeCount);
    }

    [Fact]
    public void CaptureDraft_IsNotAffectedByLaterEdits()
    {
        var doc = WorkbenchDocument.Open(Everything(), new WorkbenchMeta { Images = { Image("i1", "smile") } });
        Fixed(doc).Tags.Add("apron");
        doc.Commit("태그 추가");
        var build = doc.CaptureDraft();
        Fixed(doc).Tags.Add("later");
        doc.Meta.Images.Clear();

        var draft = build();

        Assert.Contains("apron", ((FixedSlot)draft.Recipe.Slots[0]).Tags);
        Assert.DoesNotContain("later", ((FixedSlot)draft.Recipe.Slots[0]).Tags);
        Assert.Single(draft.Meta.Images);
        Assert.Equal(doc.OriginalJson, draft.OriginalJson);
    }

    [Fact]
    public void ImageTagIndex_FindsImagesByAnySpelling()
    {
        var images = new List<AnalyzedImage> { Image("a", "white shirt", "smile"), Image("b", "smile"), Image("c", "white_shirt") };
        images[1].General["blush"] = 0.2f;
        var index = new ImageTagIndex(images, 0.35f);

        Assert.Equal(new[] { 0, 2 }, index.ImagesWith("(white shirt:1.2)"));
        Assert.Equal(new[] { 0, 1, 2 }, index.ImagesWith("2::smile, white_shirt"));
        Assert.Empty(index.ImagesWith("blush"));
        Assert.DoesNotContain("blush", index.Tags);
        Assert.True(index.IsFor(images.ToList(), 0.35f));
        Assert.False(index.IsFor(images, 0.1f));
        Assert.False(index.IsFor(images.Take(2).ToList(), 0.35f));
    }
}
