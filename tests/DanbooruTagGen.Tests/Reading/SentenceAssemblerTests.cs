using System.Globalization;
using DanbooruTagGen.Core.Models;
using DanbooruTagGen.Core.Persistence;
using DanbooruTagGen.Core.Workbench;
using DanbooruTagGen.Core.Workbench.Reading;

namespace DanbooruTagGen.Tests.Reading;

public class SentenceAssemblerTests
{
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
        new(premise is null ? null : new PremiseCandidate(premise, "전제"),
            lines.ToDictionary(l => l.Id, l => new SceneLine(true, l.Line, "뜻")),
            new HashSet<string>());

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
        Assert.Equal(new SentenceApplyResult(true, 1, 0, 0), result);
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
        var plan = new SentencePlan(null, new Dictionary<string, SceneLine> { ["i1"] = new(false, "", "") }, new HashSet<string>());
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
        Assert.Equal(new SentenceApplyResult(false, 0, 1, 0), result);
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
        Assert.False(result.PremisePlaced);
        Assert.Equal(new[] { "(old:1.3)", "a" }, fixedSlot.Tags);
    }

    [Fact]
    public void Apply_DisableIds_TurnsCardOff_Reversible()
    {
        var (recipe, meta, _, scenes) = Setup();
        var plan = new SentencePlan(null, new Dictionary<string, SceneLine>(), new HashSet<string> { "i2", "nope" });
        Assert.Equal(1, SentenceAssembler.Apply(recipe, meta, plan).CardsDisabled);
        Assert.Equal(0, scenes.Groups[1].Weight);
        Assert.Equal(3, meta.DisabledGroupWeights[SceneGroups.Key(0, 1)]);
        Assert.Equal(1, scenes.Groups[0].Weight);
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
            WorkbenchStore.SaveMeta(root, "r", meta);
            var back = WorkbenchStore.LoadMeta(root, "r")!;
            Assert.Equal(meta.AutoSentences, back.AutoSentences);
            Assert.Equal(@"C:\pages\000001.webp", back.Images[0].SourcePath);
            Assert.Equal(new[] { "대사" }, back.Images[0].Reading!.Text);
            Assert.True(back.Images[0].Reading!.AdultFixed);
            Assert.Null(back.Images[1].Reading);
        }
        finally
        {
            if (Directory.Exists(root)) Directory.Delete(root, recursive: true);
        }
    }
}
