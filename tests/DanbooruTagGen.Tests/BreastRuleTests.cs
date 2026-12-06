using DanbooruTagGen.Core.Models;
using DanbooruTagGen.Core.Workbench;
using static DanbooruTagGen.Tests.TagJudgeTests;

namespace DanbooruTagGen.Tests;

/// <summary>가슴 크기·breasts 판단(사용자 결정 2026-12-06): 가슴을 직접 다루는 장면이 고정 기준 이상이면 가슴 컨셉 —
/// 이미지마다 가장 확실한 크기 하나만 둔다. 아니면 크기와 breasts는 캐릭터 체형이라 뺀다.</summary>
public class BreastRuleTests
{
    private static IReadOnlyList<TagPlacement> Judge(params AnalyzedImage[] images) =>
        TagJudge.Judge(images, new(), Lookup(), new HashSet<string>());

    private static TagPlacement One(IEnumerable<TagPlacement> ps, string tag) => Assert.Single(ps, p => p.Tag == tag);

    [Fact]
    public void NotBreastConcept_SizeAndBreastsAreExcluded()
    {
        var ps = Judge(
            Image("a", ("grabbing_another's_breast", .9f), ("large_breasts", .9f), ("breasts", .9f)),
            Image("b", ("large_breasts", .9f), ("breasts", .9f)),
            Image("c", ("large_breasts", .9f), ("breasts", .9f)),
            Image("d", ("huge_breasts", .9f), ("breasts", .9f)));
        foreach (var tag in new[] { "large_breasts", "huge_breasts", "breasts" })
        {
            Assert.Equal(WorkbenchColumn.Excluded, One(ps, tag).Column);
            Assert.Equal("가슴 장면 1/4장 · 가슴 컨셉 아님 → 제외", One(ps, tag).Reason);
        }
        Assert.Equal(WorkbenchColumn.Scene, One(ps, "grabbing_another's_breast").Column); // 가슴을 다루는 행위 자체는 그대로
    }

    [Fact]
    public void BreastConcept_EachImageKeepsOnlyItsMostCertainSize()
    {
        var a = Image("a", ("paizuri", .9f), ("large_breasts", .9f), ("huge_breasts", .5f));
        var b = Image("b", ("nipple_tweak", .9f), ("large_breasts", .6f), ("huge_breasts", .8f));
        var c = Image("c", ("paizuri", .9f), ("large_breasts", .9f));
        var ps = Judge(a, b, c);
        var large = One(ps, "large_breasts");
        Assert.Equal(WorkbenchColumn.Scene, large.Column);
        Assert.Equal(new[] { a.Id, c.Id }, large.ImageIds);
        Assert.Equal(new[] { b.Id }, One(ps, "huge_breasts").ImageIds);
        Assert.Equal(WorkbenchColumn.Scene, One(ps, "huge_breasts").Column);
    }

    [Fact]
    public void BreastConcept_SameSizeInEveryImage_IsFixed_AndBreastsGoByFrequency()
    {
        var ps = Judge(
            Image("a", ("paizuri", .9f), ("huge_breasts", .9f), ("breasts", .9f)),
            Image("b", ("paizuri", .9f), ("huge_breasts", .8f), ("breasts", .9f)));
        Assert.Equal(WorkbenchColumn.Fixed, One(ps, "huge_breasts").Column);
        Assert.Equal(WorkbenchColumn.Fixed, One(ps, "breasts").Column);
    }

    [Fact]
    public void BreastConcept_SizeThatIsNeverMostCertain_IsExcluded()
    {
        var ps = Judge(
            Image("a", ("paizuri", .9f), ("large_breasts", .9f), ("huge_breasts", .4f)),
            Image("b", ("paizuri", .9f), ("large_breasts", .8f), ("huge_breasts", .5f)));
        Assert.Equal(WorkbenchColumn.Fixed, One(ps, "large_breasts").Column);
        var huge = One(ps, "huge_breasts");
        Assert.Equal(WorkbenchColumn.Excluded, huge.Column);
        Assert.Equal("이미지마다 더 확실한 가슴 크기가 있음 → 제외", huge.Reason);
    }

    [Fact]
    public void ConceptFollowsFixedRatio()
    {
        // 6장 중 2장이 가슴 장면: 절반 기준(3장)이면 아님, 3분의 1 기준(2장)이면 가슴 컨셉.
        var images = new[]
        {
            Image("a", ("paizuri", .9f), ("large_breasts", .9f)),
            Image("b", ("lactation", .9f), ("large_breasts", .9f)),
            Image("c", ("large_breasts", .9f)),
            Image("d", ("large_breasts", .9f)),
            Image("e", ("large_breasts", .9f)),
            Image("f", ("large_breasts", .9f)),
        };
        Assert.Equal(WorkbenchColumn.Excluded, One(TagJudge.Judge(images, new(), Lookup(), new HashSet<string>()), "large_breasts").Column);
        Assert.Equal(WorkbenchColumn.Fixed, One(TagJudge.Judge(images, new(1 / 3.0), Lookup(), new HashSet<string>()), "large_breasts").Column);
    }

    [Fact]
    public void AppendImages_NotBreastConcept_SizeGoesToExcluded()
    {
        var r = new Recipe { Slots = { new FixedSlot { Label = "고정", Tags = { "maid" } } } };
        var meta = new WorkbenchMeta();
        var img = Image("x", ("large_breasts", .9f), ("beach", .9f));
        meta.Images.Add(img);
        WorkbenchAssembler.AppendImages(r, meta, new[] { img }, 0, Ctx());
        var card = r.Slots.OfType<AlternativeSlot>().Single().Groups.Single();
        Assert.Equal(new[] { "beach" }, card.Tags);
        Assert.Equal("large_breasts", Assert.Single(meta.Excluded).Tag);
    }

    [Fact]
    public void AppendImages_BreastConcept_CardKeepsMostCertainSizeOnly()
    {
        var r = new Recipe { Slots = { new FixedSlot { Label = "고정", Tags = { "maid" } } } };
        var meta = new WorkbenchMeta();
        var img = Image("x", ("paizuri", .9f), ("large_breasts", .5f), ("huge_breasts", .9f));
        meta.Images.Add(img);
        WorkbenchAssembler.AppendImages(r, meta, new[] { img }, 0, Ctx());
        var card = r.Slots.OfType<AlternativeSlot>().Single().Groups.Single();
        Assert.Equal(new[] { "huge_breasts", "paizuri" }, card.Tags.Order());
        Assert.Equal("large_breasts", Assert.Single(meta.Excluded).Tag);
    }

    [Fact]
    public void RuleTags_ExistInTagDictionary()
    {
        var known = File.ReadLines(Path.Combine(RepoRoot(), "data", "danbooru.csv"))
            .Select(line => line.Split(',')[0]).ToHashSet(StringComparer.Ordinal);
        Assert.DoesNotContain(BreastRule.SizeTags.Append(BreastRule.BreastsTag).Concat(BreastRule.FocusTags), t => !known.Contains(t));
    }

    private static WorkbenchContext Ctx() => new(Lookup(), new HashSet<string>(), new Dictionary<string, Pool>());

    private static string RepoRoot()
    {
        for (var dir = new DirectoryInfo(AppContext.BaseDirectory); dir != null; dir = dir.Parent)
            if (File.Exists(Path.Combine(dir.FullName, "data", "danbooru.csv"))) return dir.FullName;
        throw new DirectoryNotFoundException("data/danbooru.csv를 찾지 못했습니다.");
    }
}
