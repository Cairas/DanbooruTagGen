using System.Globalization;
using DanbooruTagGen.Core.Models;
using DanbooruTagGen.Core.Persistence;
using DanbooruTagGen.Core.Workbench;
using DanbooruTagGen.Core.Workbench.Reading;

namespace DanbooruTagGen.Tests.Reading;

public class SentenceAssemblerTests
{
    // 장면 문장은 짧은 문장 2~3개다(2026-12-24) — 가중치 꼴 하나로 들어가고 끝 마침표만 떼인다(속 마침표는 남는다)
    [Fact]
    public void ManySentences_OneWeightedTag_OnlyLastPeriodDropped()
    {
        var en = LineFinish.En("A woman kneels on the bed. Her hands grip the sheets. A lamp stands by the window.");
        Assert.Equal("A woman kneels on the bed. Her hands grip the sheets. A lamp stands by the window", en);
        Assert.Equal("(A woman kneels on the bed. Her hands grip the sheets. A lamp stands by the window:1.7)",
            SentenceAssembler.Weighted(en!, SentenceAssembler.SceneWeight));
    }

    /// <summary>고정 슬롯 하나(태그 a), 장면 묶음 하나(카드 c1·c2), 이미지 i1→c1, i2→c2.</summary>
    private static (Recipe Recipe, WorkbenchMeta Meta, FixedSlot Fixed, AlternativeSlot Scenes) Setup(bool withFixed = true)
    {
        var recipe = new Recipe();
        var fixedSlot = new FixedSlot { Label = "고정", Tags = { "a" } };
        if (withFixed) recipe.Slots.Add(fixedSlot);
        var scenes = new AlternativeSlot
        {
            Label = "장면",
            Groups = { new AlternativeGroup { Label = "c1", Tags = { "x" } }, new AlternativeGroup { Label = "c2", Tags = { "y" }, Weight = 3 } },
        };
        recipe.Slots.Add(scenes);
        var meta = new WorkbenchMeta
        {
            Images = { TagJudgeTests.Image("p1"), TagJudgeTests.Image("p2") },
        };
        meta.Images[0].Id = "i1";
        meta.Images[1].Id = "i2";
        meta.SceneLinks.Add(new SceneLink(0, 0, "c1", "i1"));
        meta.SceneLinks.Add(new SceneLink(0, 1, "c2", "i2"));
        return (recipe, meta, fixedSlot, scenes);
    }

    private static SentencePlan Plan(string? premise, params (string Id, string Line)[] lines) =>
        new(premise is null ? Array.Empty<PremiseCandidate>() : new[] { new PremiseCandidate(premise, "전제") },
            lines.ToDictionary(l => l.Id, l => new SceneLine(true, l.Line, "뜻")),
            new HashSet<string>());

    private static SentencePlan Premises(params string[] premises) =>
        new(premises.Select(p => new PremiseCandidate(p, "뜻 " + p)).ToList(), new Dictionary<string, SceneLine>(), new HashSet<string>());

    private static RandomPoolSlot PremiseSlot(Recipe recipe) =>
        Assert.Single(recipe.Slots.OfType<RandomPoolSlot>(), s => s.Label == SentenceAssembler.PremiseLabel);

    [Fact]
    public void Apply_New_PremiseFrontOfFixed_LinesFrontOfCards()
    {
        var (recipe, meta, fixedSlot, scenes) = Setup();
        var result = SentenceAssembler.Apply(recipe, meta, Plan("p", ("i1", "l")));
        Assert.Equal(new[] { "(p:1.3)", "a" }, fixedSlot.Tags);
        Assert.Equal(new[] { "(l:1.7)", "x" }, scenes.Groups[0].Tags);
        Assert.Equal(new[] { "y" }, scenes.Groups[1].Tags);
        Assert.Equal(2, meta.AutoSentences.Count);
        Assert.Contains(new AutoSentence(null, "(p:1.3)", "전제"), meta.AutoSentences);
        Assert.Contains(new AutoSentence("i1", "(l:1.7)", "뜻"), meta.AutoSentences);
        Assert.Equal(new SentenceApplyResult(1, 1, 0, 0), result);
    }

    [Fact]
    public void Apply_NoFixedSlot_CreatesOne()
    {
        var (recipe, meta, _, _) = Setup(withFixed: false);
        SentenceAssembler.Apply(recipe, meta, Plan("p"));
        var created = Assert.IsType<FixedSlot>(recipe.Slots[0]);
        Assert.Equal(new[] { "(p:1.3)" }, created.Tags);
    }

    [Fact]
    public void Apply_NotNudeLine_NotPlaced()
    {
        var (recipe, meta, _, scenes) = Setup();
        var plan = new SentencePlan(Array.Empty<PremiseCandidate>(), new Dictionary<string, SceneLine> { ["i1"] = new(false, "", "") }, new HashSet<string>());
        Assert.Equal(0, SentenceAssembler.Apply(recipe, meta, plan).LinesPlaced);
        Assert.Equal(new[] { "x" }, scenes.Groups[0].Tags);
        Assert.Empty(meta.AutoSentences);
    }

    [Fact]
    public void Apply_Rerun_ReplacesUnchanged()
    {
        var (recipe, meta, _, scenes) = Setup();
        SentenceAssembler.Apply(recipe, meta, Plan(null, ("i1", "old")));
        var result = SentenceAssembler.Apply(recipe, meta, Plan(null, ("i1", "new")));
        Assert.Equal(new[] { "(new:1.7)", "x" }, scenes.Groups[0].Tags);
        Assert.Single(meta.AutoSentences);
        Assert.Equal("(new:1.7)", meta.AutoSentences[0].Text);
        Assert.Equal(1, result.LinesPlaced);
    }

    [Fact]
    public void Apply_Rerun_KeepsUserEditedLine()
    {
        var (recipe, meta, _, scenes) = Setup();
        SentenceAssembler.Apply(recipe, meta, Plan(null, ("i1", "old")));
        scenes.Groups[0].Tags[0] = "(old, but mine:1.7)";
        var result = SentenceAssembler.Apply(recipe, meta, Plan(null, ("i1", "new")));
        Assert.Equal(new[] { "(old, but mine:1.7)", "x" }, scenes.Groups[0].Tags);
        Assert.Equal(new SentenceApplyResult(0, 0, 1, 0), result);
        Assert.Equal("(old:1.7)", Assert.Single(meta.AutoSentences).Text);
    }

    [Fact]
    public void Apply_Rerun_UserDeletedLine_StaysDeleted()
    {
        var (recipe, meta, _, scenes) = Setup();
        SentenceAssembler.Apply(recipe, meta, Plan(null, ("i1", "old")));
        scenes.Groups[0].Tags.RemoveAt(0);
        Assert.Equal(1, SentenceAssembler.Apply(recipe, meta, Plan(null, ("i1", "new"))).LinesKeptByUser);
        Assert.Equal(new[] { "x" }, scenes.Groups[0].Tags);
    }

    [Fact]
    public void Apply_Premise_RecordedMissing_InsertsFront()
    {
        var (recipe, meta, fixedSlot, _) = Setup();
        SentenceAssembler.Apply(recipe, meta, Plan("old"));
        fixedSlot.Tags.Remove("(old:1.3)");
        SentenceAssembler.Apply(recipe, meta, Plan("new"));
        Assert.Equal(new[] { "(new:1.3)", "a" }, fixedSlot.Tags);
        Assert.Equal("(new:1.3)", Assert.Single(meta.AutoSentences).Text);
    }

    [Fact]
    public void Apply_Premise_RecordedMoved_ReplacedInPlace()
    {
        var (recipe, meta, fixedSlot, scenes) = Setup();
        SentenceAssembler.Apply(recipe, meta, Plan("old"));
        fixedSlot.Tags.Remove("(old:1.3)");
        scenes.Groups[1].Tags.Add("(old:1.3)");
        SentenceAssembler.Apply(recipe, meta, Plan("new"));
        Assert.Equal(new[] { "a" }, fixedSlot.Tags);
        Assert.Equal(new[] { "y", "(new:1.3)" }, scenes.Groups[1].Tags);
    }

    [Fact]
    public void Apply_NoPremise_LeavesOldPremise()
    {
        var (recipe, meta, fixedSlot, _) = Setup();
        SentenceAssembler.Apply(recipe, meta, Plan("old"));
        var result = SentenceAssembler.Apply(recipe, meta, Plan(null));
        Assert.Equal(0, result.PremisesPlaced);
        Assert.Equal(new[] { "(old:1.3)", "a" }, fixedSlot.Tags);
    }

    [Fact]
    public void Apply_SeveralPremises_OnePickedPerLine_BeforeFixed()
    {
        var (recipe, meta, fixedSlot, _) = Setup();
        var result = SentenceAssembler.Apply(recipe, meta, Premises("p1", "p2", "p3"));
        var slot = PremiseSlot(recipe);
        Assert.Same(slot, recipe.Slots[0]);
        Assert.Same(fixedSlot, recipe.Slots[1]);
        Assert.Equal(new[] { "(p1:1.3)", "(p2:1.3)", "(p3:1.3)" }, slot.Tags);
        Assert.Equal((1, 1, 100), (slot.MinCount, slot.MaxCount, slot.ChancePercent));
        Assert.Equal(new[] { "a" }, fixedSlot.Tags);
        Assert.Equal(3, result.PremisesPlaced);
        Assert.Equal(3, meta.AutoSentences.Count(a => a.ImageId is null));
        Assert.Contains(new AutoSentence(null, "(p2:1.3)", "뜻 p2"), meta.AutoSentences);
    }

    [Fact]
    public void Apply_Rerun_SeveralPremises_ReplacedInSameSlot()
    {
        var (recipe, meta, _, _) = Setup();
        SentenceAssembler.Apply(recipe, meta, Premises("p1", "p2", "p3"));
        SentenceAssembler.Apply(recipe, meta, Premises("n1", "n2"));
        Assert.Equal(new[] { "(n1:1.3)", "(n2:1.3)" }, PremiseSlot(recipe).Tags);
        Assert.Equal(2, meta.AutoSentences.Count(a => a.ImageId is null));
    }

    [Fact]
    public void Apply_Rerun_OneThenSeveral_MovesOutOfFixed()
    {
        var (recipe, meta, fixedSlot, _) = Setup();
        SentenceAssembler.Apply(recipe, meta, Premises("old"));
        SentenceAssembler.Apply(recipe, meta, Premises("n1", "n2"));
        Assert.Equal(new[] { "a" }, fixedSlot.Tags);
        Assert.Equal(new[] { "(n1:1.3)", "(n2:1.3)" }, PremiseSlot(recipe).Tags);
    }

    [Fact]
    public void Apply_Rerun_SeveralThenOne_StaysInRandomSlot()
    {
        var (recipe, meta, fixedSlot, _) = Setup();
        SentenceAssembler.Apply(recipe, meta, Premises("p1", "p2"));
        SentenceAssembler.Apply(recipe, meta, Premises("only"));
        Assert.Equal(new[] { "(only:1.3)" }, PremiseSlot(recipe).Tags);
        Assert.Equal(new[] { "a" }, fixedSlot.Tags);
    }

    [Fact]
    public void Apply_Rerun_UserEditedPremise_Kept()
    {
        var (recipe, meta, _, _) = Setup();
        SentenceAssembler.Apply(recipe, meta, Premises("p1", "p2"));
        PremiseSlot(recipe).Tags[1] = "(my own:1.3)";
        SentenceAssembler.Apply(recipe, meta, Premises("n1", "n2"));
        Assert.Equal(new[] { "(n1:1.3)", "(n2:1.3)", "(my own:1.3)" }, PremiseSlot(recipe).Tags);
    }

    [Fact]
    public void Apply_SeveralPremises_NoFixedSlot_SlotFirst()
    {
        var (recipe, meta, _, scenes) = Setup(withFixed: false);
        SentenceAssembler.Apply(recipe, meta, Premises("p1", "p2"));
        Assert.Same(PremiseSlot(recipe), recipe.Slots[0]);
        Assert.Same(scenes, recipe.Slots[1]);
        Assert.Empty(recipe.Slots.OfType<FixedSlot>());
    }

    [Fact]
    public void Apply_DisableIds_TurnsCardOff_Reversible()
    {
        var (recipe, meta, _, scenes) = Setup();
        var plan = new SentencePlan(Array.Empty<PremiseCandidate>(), new Dictionary<string, SceneLine>(), new HashSet<string> { "i2", "nope" });
        Assert.Equal(1, SentenceAssembler.Apply(recipe, meta, plan).CardsDisabled);
        Assert.Equal(0, scenes.Groups[1].Weight);
        Assert.Equal(3, meta.DisabledGroupWeights[SceneGroups.Key(0, 1)]);
        Assert.Equal(1, scenes.Groups[0].Weight);
    }

    private static SentencePlan ClearPlan() => new(Array.Empty<PremiseCandidate>(), new Dictionary<string, SceneLine>(), new HashSet<string>()) { ClearPremises = true };

    [Fact]
    public void Apply_ClearPremises_RemovesAutoOnes_AndTheEmptySlot()
    {
        var (recipe, meta, fixedSlot, scenes) = Setup();
        SentenceAssembler.Apply(recipe, meta, Premises("p1", "p2"));
        var result = SentenceAssembler.Apply(recipe, meta, ClearPlan());
        Assert.Equal(new Slot[] { fixedSlot, scenes }, recipe.Slots);
        Assert.DoesNotContain(meta.AutoSentences, a => a.ImageId is null);
        Assert.Equal((2, 0), (result.PremisesRemoved, result.PremisesLeft));

        SentenceAssembler.Apply(recipe, meta, Plan("one", ("i1", "l")));
        SentenceAssembler.Apply(recipe, meta, ClearPlan());
        Assert.Equal(new[] { "a" }, fixedSlot.Tags);
        Assert.Equal(new[] { "(l:1.7)", "x" }, scenes.Groups[0].Tags);   // 장면 문장은 그대로
    }

    [Fact]
    public void Apply_ClearPremises_KeepsEditedOnes_AndCountsThem()
    {
        var (recipe, meta, _, _) = Setup();
        SentenceAssembler.Apply(recipe, meta, Premises("p1", "p2"));
        PremiseSlot(recipe).Tags[1] = "(my own:1.3)";
        var result = SentenceAssembler.Apply(recipe, meta, ClearPlan());
        Assert.Equal(new[] { "(my own:1.3)" }, PremiseSlot(recipe).Tags);
        Assert.Equal((1, 1), (result.PremisesRemoved, result.PremisesLeft));
    }

    // 전제가 하나면 고정 칸에 들어간다 — 거기서 고친 것도 남은 것으로 알린다
    [Fact]
    public void Apply_ClearPremises_EditedInFixedSlot_Counted()
    {
        var (recipe, meta, fixedSlot, _) = Setup();
        SentenceAssembler.Apply(recipe, meta, Premises("a woman who works in an office"));
        fixedSlot.Tags[0] = "(a woman who works in a small library:1.3)";
        var result = SentenceAssembler.Apply(recipe, meta, ClearPlan());
        Assert.Equal(2, fixedSlot.Tags.Count);
        Assert.Equal((0, 1), (result.PremisesRemoved, result.PremisesLeft));
    }

    [Fact]
    public void Apply_ClearPremises_NothingToClear_LeavesRecipeAlone()
    {
        var (recipe, meta, _, _) = Setup();
        recipe.Slots.Add(new RandomPoolSlot { Label = SentenceAssembler.PremiseLabel });   // 사용자가 비워 둔 칸
        var result = SentenceAssembler.Apply(recipe, meta, ClearPlan());
        Assert.Equal(3, recipe.Slots.Count);
        Assert.Equal((0, 0), (result.PremisesRemoved, result.PremisesLeft));
    }

    // 만화처럼 읽었을 때 "이야기 쪽"이라고 꺼진 카드만 되돌린다. 문장이 들어간 뒤 꺼진 카드는 사용자가 끈 것이다.
    [Fact]
    public void CardsOffAsStory_OnlyOffCardsWithoutSentence()
    {
        var (recipe, meta, _, scenes) = Setup();
        SceneGroups.Disable(scenes.Groups[1], SceneGroups.Key(0, 1), meta);
        Assert.Empty(SentenceAssembler.CardsOffAsStory(recipe, meta));   // 문장 분석을 한 적이 없다 — 사용자가 끈 것

        SentenceAssembler.Apply(recipe, meta, Plan("p", ("i1", "l")));
        SceneGroups.Disable(scenes.Groups[0], SceneGroups.Key(0, 0), meta);
        var off = SentenceAssembler.CardsOffAsStory(recipe, meta);
        Assert.Equal(new[] { "i2" }, off);

        var plan = new SentencePlan(Array.Empty<PremiseCandidate>(), new Dictionary<string, SceneLine>(), new HashSet<string>()) { EnableImageIds = off };
        Assert.Equal(1, SentenceAssembler.Apply(recipe, meta, plan).CardsEnabled);
        Assert.Equal(3, scenes.Groups[1].Weight);
        Assert.Equal(0, scenes.Groups[0].Weight);
    }

    [Fact]
    public void Weighted_InvariantCulture()
    {
        var saved = CultureInfo.CurrentCulture;
        try
        {
            CultureInfo.CurrentCulture = new CultureInfo("de-DE");
            Assert.Equal("(x:1.7)", SentenceAssembler.Weighted("x", SentenceAssembler.SceneWeight));
            Assert.Equal("(x:1.3)", SentenceAssembler.Weighted("x", SentenceAssembler.PremiseWeight));
        }
        finally { CultureInfo.CurrentCulture = saved; }
    }

    [Fact]
    public void Meta_SaveLoad_KeepsSentencesAndReadings()
    {
        var root = Path.Combine(Path.GetTempPath(), "dtg-wb-" + Guid.NewGuid().ToString("N"));
        try
        {
            var (_, meta, _, _) = Setup();
            meta.AutoSentences.Add(new AutoSentence(null, "(p:1.3)", "전제"));
            meta.Images[0].SourcePath = @"C:\pages\000001.webp";
            meta.Images[0].Reading = new ImageReading { Text = { "대사" }, Scene = "s", AdultFixed = true };
            meta.ImagesKind = ImagesKind.Separate;
            WorkbenchStore.SaveMeta(root, "r", meta);
            var back = WorkbenchStore.LoadMeta(root, "r")!;
            Assert.Equal(meta.AutoSentences, back.AutoSentences);
            Assert.Equal(@"C:\pages\000001.webp", back.Images[0].SourcePath);
            Assert.Equal(new[] { "대사" }, back.Images[0].Reading!.Text);
            Assert.True(back.Images[0].Reading!.AdultFixed);
            Assert.Null(back.Images[1].Reading);
            Assert.Equal(ImagesKind.Separate, back.ImagesKind);
        }
        finally
        {
            if (Directory.Exists(root)) Directory.Delete(root, recursive: true);
        }
    }
    // ── 고치기 도구: 사람이 고친 문장 ──

    [Fact]
    public void ByUserLine_IsKeptOnNextApply()
    {
        var (recipe, meta, _, scenes) = Setup();
        SentenceAssembler.Apply(recipe, meta, Plan(null, ("i1", "old")));
        Assert.Equal(1, SentenceAssembler.PlaceUserLine(recipe, meta, "i1", "mine", "내 것"));
        var result = SentenceAssembler.Apply(recipe, meta, Plan(null, ("i1", "new")));
        Assert.Equal(new[] { "(mine:1.7)", "x" }, scenes.Groups[0].Tags);
        Assert.Equal(new SentenceApplyResult(0, 0, 1, 0), result);
        Assert.Equal(new AutoSentence("i1", "(mine:1.7)", "내 것", true), Assert.Single(meta.AutoSentences));
    }

    [Fact]
    public void PlaceUserLine_ReplacesOldAutoText_AndInsertsWhenNone()
    {
        var (recipe, meta, _, scenes) = Setup();
        SentenceAssembler.Apply(recipe, meta, Plan(null, ("i1", "old")));
        Assert.Equal(1, SentenceAssembler.PlaceUserLine(recipe, meta, "i1", "fixed", "고침"));
        Assert.Equal(new[] { "(fixed:1.7)", "x" }, scenes.Groups[0].Tags);

        Assert.Equal(1, SentenceAssembler.PlaceUserLine(recipe, meta, "i2", "second", "둘째"));
        Assert.Equal(new[] { "(second:1.7)", "y" }, scenes.Groups[1].Tags);
        Assert.Equal(2, meta.AutoSentences.Count);
        Assert.All(meta.AutoSentences, a => Assert.True(a.ByUser));

        // 손으로 바꿔 기록 글이 카드에 없으면 맨 앞에 넣는다(사람이 넣으라고 했다). 같은 글은 두 번 넣지 않는다
        scenes.Groups[0].Tags[0] = "(by hand:1.7)";
        SentenceAssembler.PlaceUserLine(recipe, meta, "i1", "again", "다시");
        SentenceAssembler.PlaceUserLine(recipe, meta, "i1", "again", "다시");
        Assert.Equal(new[] { "(again:1.7)", "(by hand:1.7)", "x" }, scenes.Groups[0].Tags);

        Assert.Equal(0, SentenceAssembler.PlaceUserLine(recipe, meta, "nope", "x y z", ""));   // 연결된 카드가 없다
    }

    private const string Old = "A woman reads a book by the window", Fixed = "A woman reads a book on the sofa",
        ByHand = "A woman sits on a bench in the park", Again = "A woman waters the plants on the balcony";

    /// <summary>[세기 한 번에]로 세기만 바꾼 문장: 기록 글과 달라도 본문이 같으면 그 자리에서 본문만 바꾼다(전에는 둘이 되고 1.7로 돌아갔다).</summary>
    [Fact]
    public void PlaceUserLine_AfterStrengthChange_KeepsStrengthInPlace()
    {
        var (recipe, meta, _, scenes) = Setup();
        SentenceAssembler.Apply(recipe, meta, Plan(null, ("i1", Old)));
        scenes.Groups[0].Tags[0] = $"({Old}:1.2)";
        meta.SceneLinks.Add(new SceneLink(0, 1, "c2", "i1"));   // 같은 그림이 카드 둘에
        scenes.Groups[1].Tags.Insert(0, $"({Old}:1.4)");

        Assert.Equal(2, SentenceAssembler.PlaceUserLine(recipe, meta, "i1", Fixed, "고침"));
        Assert.Equal(new[] { $"({Fixed}:1.2)", "x" }, scenes.Groups[0].Tags);
        Assert.Equal(new[] { $"({Fixed}:1.4)", "y" }, scenes.Groups[1].Tags);
        Assert.Equal(new AutoSentence("i1", $"({Fixed}:1.2)", "고침", true), Assert.Single(meta.AutoSentences));
    }

    /// <summary>창에 보인 문장(<c>current</c>)을 바꾼다 — 손으로 고쳐 기록과 달라도 그 자리에.</summary>
    [Fact]
    public void PlaceUserLine_Current_ReplacesThatSentence()
    {
        var (recipe, meta, _, scenes) = Setup();
        SentenceAssembler.Apply(recipe, meta, Plan(null, ("i1", Old)));
        scenes.Groups[0].Tags[0] = $"({ByHand}:1.5)";
        Assert.Equal(1, SentenceAssembler.PlaceUserLine(recipe, meta, "i1", Again, "다시", current: ByHand));
        Assert.Equal(new[] { $"({Again}:1.5)", "x" }, scenes.Groups[0].Tags);
        Assert.Equal(new AutoSentence("i1", $"({Again}:1.5)", "다시", true), Assert.Single(meta.AutoSentences));
    }

    /// <summary>문장 확인 창에서 고른 세기로 넣는다 — 새로 넣는 것도, 전에 자동으로 넣은 것을 바꾸는 것도.</summary>
    [Fact]
    public void Apply_LineWeight_ForNewAndReplacedLines()
    {
        var (recipe, meta, _, scenes) = Setup();
        SentenceAssembler.Apply(recipe, meta, Plan(null, ("i1", Old)));
        SentenceAssembler.Apply(recipe, meta, Plan(null, ("i1", Fixed), ("i2", Again)) with { LineWeight = 1.3 });
        Assert.Equal(new[] { $"({Fixed}:1.3)", "x" }, scenes.Groups[0].Tags);
        Assert.Equal(new[] { $"({Again}:1.3)", "y" }, scenes.Groups[1].Tags);
        Assert.Contains(new AutoSentence("i2", $"({Again}:1.3)", "뜻"), meta.AutoSentences);
    }

    /// <summary>카드에 문장이 없으면 받은 세기로 맨 앞에 — 있던 문장을 바꿀 때는 그 문장의 세기를 지킨다.</summary>
    [Fact]
    public void PlaceUserLine_NewLine_UsesWeight()
    {
        var (recipe, meta, _, scenes) = Setup();
        Assert.Equal(1, SentenceAssembler.PlaceUserLine(recipe, meta, "i2", Again, "다시", weight: 1.2));
        Assert.Equal(new[] { $"({Again}:1.2)", "y" }, scenes.Groups[1].Tags);

        SentenceAssembler.Apply(recipe, meta, Plan(null, ("i1", Old)));
        SentenceAssembler.PlaceUserLine(recipe, meta, "i1", Fixed, "고침", weight: 1.2);
        Assert.Equal(new[] { $"({Fixed}:1.7)", "x" }, scenes.Groups[0].Tags);
    }

    /// <summary>다시 연 확인 창에서 지금 고친 줄은 전에 사람이 고친 것으로 표시된 줄이어도 넣는다. 고치지 않은 줄은 전처럼 지킨다.</summary>
    [Fact]
    public void Apply_Overwrite_ReplacesLineFixedByHandBefore()
    {
        var (recipe, meta, _, scenes) = Setup();
        SentenceAssembler.Apply(recipe, meta, Plan(null, ("i1", Old), ("i2", Again)));
        SentenceAssembler.MarkByUser(meta, $"({Old}:1.7)", $"({Old}:1.7)");
        SentenceAssembler.MarkByUser(meta, $"({Again}:1.7)", $"({Again}:1.7)");

        var result = SentenceAssembler.Apply(recipe, meta, Plan(null, ("i1", Fixed), ("i2", ByHand)) with { Overwrite = new HashSet<string> { "i1" } });

        Assert.Equal(new[] { $"({Fixed}:1.7)", "x" }, scenes.Groups[0].Tags);
        Assert.Equal(new[] { $"({Again}:1.7)", "y" }, scenes.Groups[1].Tags);
        Assert.Equal((1, 1), (result.LinesPlaced, result.LinesKeptByUser));
    }

    [Fact]
    public void CurrentLine_FindsByBody_OrSingleSentence_OrNull()
    {
        var (recipe, meta, _, scenes) = Setup();
        SentenceAssembler.Apply(recipe, meta, Plan(null, ("i1", Old)));
        scenes.Groups[0].Tags[0] = $"({Old}:1.2)";
        Assert.Equal((Old, "뜻"), SentenceAssembler.CurrentLine(recipe, meta, "i1"));   // 세기를 바꿨어도 기록 본문으로

        scenes.Groups[0].Tags[0] = $"({ByHand}:1.7)";
        Assert.Equal((ByHand, ""), SentenceAssembler.CurrentLine(recipe, meta, "i1"));   // 기록과 다르면 하나뿐인 문장

        scenes.Groups[0].Tags.Add($"({Again}:1.7)");
        Assert.Null(SentenceAssembler.CurrentLine(recipe, meta, "i1"));   // 둘이면 어느 것인지 모른다
        Assert.Null(SentenceAssembler.CurrentLine(recipe, meta, "i2"));   // 문장이 없다
        Assert.Null(SentenceAssembler.CurrentLine(recipe, meta, "nope"));   // 이어진 카드가 없다
    }

    [Fact]
    public void MarkByUser_UpdatesRecord()
    {
        var (recipe, meta, _, scenes) = Setup();
        SentenceAssembler.Apply(recipe, meta, Plan("p", ("i1", "old")));
        Assert.True(SentenceAssembler.MarkByUser(meta, "(old:1.7)", "(new:1.7)"));
        Assert.Contains(new AutoSentence("i1", "(new:1.7)", "뜻", true), meta.AutoSentences);
        Assert.True(SentenceAssembler.MarkByUser(meta, "(p:1.3)", "(q:1.3)", "새 뜻"));
        Assert.Contains(new AutoSentence(null, "(q:1.3)", "새 뜻", true), meta.AutoSentences);
        Assert.False(SentenceAssembler.MarkByUser(meta, "(none:1.7)", "(x:1.7)"));
    }

    /// <summary>고친 전제는 기록 글과 같아져도 걷어 내지 않는다(전에는 기록과 달라 남았다).</summary>
    [Fact]
    public void ByUserPremise_SurvivesClearAndReplace()
    {
        var (recipe, meta, fixedSlot, _) = Setup();
        SentenceAssembler.Apply(recipe, meta, Plan("p"));
        fixedSlot.Tags[0] = "(mine:1.3)";
        SentenceAssembler.MarkByUser(meta, "(p:1.3)", "(mine:1.3)");

        SentenceAssembler.Apply(recipe, meta, Plan("other"));
        Assert.Contains("(mine:1.3)", fixedSlot.Tags);
        Assert.Contains(meta.AutoSentences, a => a is { Text: "(mine:1.3)", ByUser: true });

        SentenceAssembler.Apply(recipe, meta, new SentencePlan([], new Dictionary<string, SceneLine>(), new HashSet<string>()) { ClearPremises = true });
        Assert.Contains("(mine:1.3)", fixedSlot.Tags);
        Assert.DoesNotContain("(other:1.3)", fixedSlot.Tags);
        Assert.Contains(meta.AutoSentences, a => a is { Text: "(mine:1.3)", ByUser: true });
    }

    // ── 넣기의 세기(2026-12-23): 고른 세기는 그림 문장 모두에 ──

    /// <summary>사람이 고친 줄은 글을 지키고 세기만 고른 값으로 — 기록 글도 따라간다(전에는 1.7 그대로 건너뛰었다).</summary>
    [Fact]
    public void Apply_ByUserLine_KeepsText_TakesNewWeight()
    {
        var (recipe, meta, _, scenes) = Setup();
        SentenceAssembler.Apply(recipe, meta, Plan(null, ("i1", Old)));
        SentenceAssembler.PlaceUserLine(recipe, meta, "i1", ByHand, "내 것");
        var result = SentenceAssembler.Apply(recipe, meta, Plan(null, ("i1", Fixed)) with { LineWeight = 1.3 });
        Assert.Equal(new[] { $"({ByHand}:1.3)", "x" }, scenes.Groups[0].Tags);
        Assert.Equal((0, 1, 1), (result.LinesPlaced, result.LinesKeptByUser, result.LinesReweighted));
        Assert.Equal(new AutoSentence("i1", $"({ByHand}:1.3)", "내 것", true), Assert.Single(meta.AutoSentences));
    }

    /// <summary>작업대에서 세기만 바꾼 문장도 같은 문장으로 알아보고 바꾼다(전에는 고친 것으로 보고 건너뛰었다).</summary>
    [Fact]
    public void Apply_WeightChangedOnBoard_StillReplaced()
    {
        var (recipe, meta, _, scenes) = Setup();
        SentenceAssembler.Apply(recipe, meta, Plan(null, ("i1", Old)));
        scenes.Groups[0].Tags[0] = $"({Old}:1.5)";
        var result = SentenceAssembler.Apply(recipe, meta, Plan(null, ("i1", Fixed)) with { LineWeight = 1.3 });
        Assert.Equal(new[] { $"({Fixed}:1.3)", "x" }, scenes.Groups[0].Tags);
        Assert.Equal((1, 0), (result.LinesPlaced, result.LinesKeptByUser));
        Assert.Equal($"({Fixed}:1.3)", Assert.Single(meta.AutoSentences).Text);
    }

    /// <summary>자주도 접두와 함께 든 태그는 그대로 — 글과 세기만 바뀐다(고친 줄은 세기만).</summary>
    [Fact]
    public void Apply_PickPrefixAndCompanion_Kept()
    {
        var (recipe, meta, _, scenes) = Setup();
        SentenceAssembler.Apply(recipe, meta, Plan(null, ("i1", Old), ("i2", Again)));
        scenes.Groups[0].Tags[0] = $"2::({Old}:1.7), smile";
        scenes.Groups[1].Tags[0] = $"3::({Again}:1.7), blush";
        SentenceAssembler.MarkByUser(meta, $"({Again}:1.7)", $"({Again}:1.7)");
        SentenceAssembler.Apply(recipe, meta, Plan(null, ("i1", Fixed), ("i2", ByHand)) with { LineWeight = 1.2 });
        Assert.Equal($"2::({Fixed}:1.2), smile", scenes.Groups[0].Tags[0]);
        Assert.Equal($"3::({Again}:1.2), blush", scenes.Groups[1].Tags[0]);
    }

    /// <summary>기록이 없어도 같은 본문이 카드에 있으면 하나 더 넣지 않고 그 문장의 세기를 바꾼다.</summary>
    [Fact]
    public void Apply_NoRecord_SameBodyInCard_NoDuplicate()
    {
        var (recipe, meta, _, scenes) = Setup();
        scenes.Groups[0].Tags.Insert(0, $"({Old}:1.5)");
        var result = SentenceAssembler.Apply(recipe, meta, Plan(null, ("i1", Old)) with { LineWeight = 1.3 });
        Assert.Equal(new[] { $"({Old}:1.3)", "x" }, scenes.Groups[0].Tags);
        Assert.Equal(1, result.LinesPlaced);
        Assert.Equal(new AutoSentence("i1", $"({Old}:1.3)", "뜻"), Assert.Single(meta.AutoSentences));
    }

    /// <summary>확인 창에서 고친 줄은 그 글이 들어갔을 때만 사람이 고친 것으로(기록 글은 자주도 · 태그가 붙어 있어도 된다).</summary>
    [Fact]
    public void MarkLineByUser_OnlyWhenThatTextWentIn()
    {
        var (recipe, meta, _, scenes) = Setup();
        SentenceAssembler.Apply(recipe, meta, Plan(null, ("i1", Old), ("i2", Again)));
        scenes.Groups[0].Tags[0] = $"2::({Old}:1.7), smile";
        SentenceAssembler.Apply(recipe, meta, Plan(null, ("i1", Fixed)) with { LineWeight = 1.3 });

        Assert.True(SentenceAssembler.MarkLineByUser(meta, "i1", Fixed));
        Assert.False(SentenceAssembler.MarkLineByUser(meta, "i2", ByHand));   // 들어간 글이 아니다
        Assert.False(SentenceAssembler.MarkLineByUser(meta, "nope", Fixed));
        Assert.Equal(new AutoSentence("i1", $"2::({Fixed}:1.3), smile", "뜻", true), meta.AutoSentences.Single(a => a.ImageId == "i1"));
        Assert.False(meta.AutoSentences.Single(a => a.ImageId == "i2").ByUser);
    }

    // ── 그림 문장 세기 한 번에(2026-12-23) ──

    private const string Premise = "A woman lives alone in a small seaside town", Hand = "She hums a quiet song to herself";

    /// <summary>그림 문장: 기록이 있는 그림의 카드에서 본문이 기록과 같은 문장. 태그 · 전제 · 직접 쓴 문장은 아니다. 꺼진 카드의 것도 든다.</summary>
    [Fact]
    public void PictureWeights_OnlyRecordedPictureSentences()
    {
        var (recipe, meta, _, scenes) = Setup();
        SentenceAssembler.Apply(recipe, meta, Plan(Premise, ("i1", Old), ("i2", Again)));
        scenes.Groups[0].Tags.Add($"({Hand}:1.4)");
        scenes.Groups[1].Tags[0] = $"({Again}:1.5)";
        scenes.Groups[1].Weight = 0;
        Assert.Equal(new[] { 1.5, 1.7 }, SentenceAssembler.PictureWeights(recipe, meta).Order());
    }

    /// <summary>그림 문장만 한 값으로 — 자주도 · 함께 든 태그는 그대로, 사람이 고친 것도, 기록 글도 따라간다.</summary>
    [Fact]
    public void SetPictureWeight_ChangesOnlyThose_UpdatesRecords()
    {
        var (recipe, meta, fixedSlot, scenes) = Setup();
        SentenceAssembler.Apply(recipe, meta, Plan(Premise, ("i1", Old), ("i2", Again)));
        SentenceAssembler.PlaceUserLine(recipe, meta, "i2", ByHand, "고침");
        scenes.Groups[0].Tags.Add($"({Hand}:1.7)");
        scenes.Groups[0].Tags[0] = $"2::({Old}:1.7), smile";

        var changed = SentenceAssembler.SetPictureWeight(recipe, meta, 1.2);

        Assert.Equal(new[] { $"2::({Old}:1.2), smile", "x", $"({Hand}:1.7)" }, scenes.Groups[0].Tags);
        Assert.Equal(new[] { $"({ByHand}:1.2)", "y" }, scenes.Groups[1].Tags);
        Assert.Equal(2, changed.Count);
        Assert.Contains($"({Premise}:1.3)", fixedSlot.Tags);
        Assert.Equal($"2::({Old}:1.2), smile", meta.AutoSentences.Single(a => a.ImageId == "i1").Text);
        Assert.Equal(new AutoSentence("i2", $"({ByHand}:1.2)", "고침", true), meta.AutoSentences.Single(a => a.ImageId == "i2"));
    }

    /// <summary>그림 둘이 한 카드에 이어져 있으면 그 카드의 문장은 한 번만 바꾸고 두 기록 모두 따라간다.</summary>
    [Fact]
    public void SetPictureWeight_SharedCard_Once()
    {
        var (recipe, meta, _, scenes) = Setup();
        meta.SceneLinks.Add(new SceneLink(0, 0, "c1", "i3"));
        SentenceAssembler.Apply(recipe, meta, Plan(null, ("i1", Old)));
        meta.AutoSentences.Add(new AutoSentence("i3", $"({Old}:1.7)", ""));

        Assert.Single(SentenceAssembler.PictureWeights(recipe, meta));
        Assert.Single(SentenceAssembler.SetPictureWeight(recipe, meta, 1.4));
        Assert.Equal(new[] { $"({Old}:1.4)", "x" }, scenes.Groups[0].Tags);
        Assert.All(meta.AutoSentences, a => Assert.Equal($"({Old}:1.4)", a.Text));
    }

    /// <summary>이미 그 세기면 바꾸지 않는다. 끝(0.5~2) 밖은 끝으로. 문장을 지운 카드는 건드리지 않는다.</summary>
    [Fact]
    public void SetPictureWeight_SameValue_Clamped_Deleted()
    {
        var (recipe, meta, _, scenes) = Setup();
        SentenceAssembler.Apply(recipe, meta, Plan(null, ("i1", Old), ("i2", Again)));
        scenes.Groups[1].Tags.RemoveAt(0);

        Assert.Empty(SentenceAssembler.SetPictureWeight(recipe, meta, 1.7));
        Assert.Single(SentenceAssembler.SetPictureWeight(recipe, meta, 9));
        Assert.Equal(new[] { $"({Old}:2)", "x" }, scenes.Groups[0].Tags);
        Assert.Equal(new[] { "y" }, scenes.Groups[1].Tags);
    }
}
