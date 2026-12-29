using System.Text.Json;
using DanbooruTagGen.Core.Models;
using DanbooruTagGen.Core.Workbench.Reading;
using DanbooruTagGen.Core.Workbench.Writing;

namespace DanbooruTagGen.Tests.Writing;

public class WriterSpreadTests
{
    private static WriterContext Ctx(bool showConcept) =>
        new("용의 신부", new[] { "A woman who married a dragon lives in its mountain cave" }, "where they go",
            Array.Empty<string>(), Array.Empty<string>(), ShowConcept: showConcept, Subject: "the woman");

    [Fact]
    public void SpreadSchema_RequiresEveryDirectionInOrder()
    {
        using var doc = JsonDocument.Parse(WriterPrompts.SpreadSchema(WriterDirections.Neighbors));
        var required = doc.RootElement.GetProperty("required").EnumerateArray().Select(e => e.GetString()!).ToList();
        Assert.Equal(new[] { "understood", "same", "before", "after", "place", "pose", "reaction" }, required);
        var props = doc.RootElement.GetProperty("properties").EnumerateObject().Select(p => p.Name).ToList();
        Assert.Equal(required, props);   // 서버는 속성 순서대로 쓰게 한다
    }

    [Fact]
    public void Spread_ParsesInDirectionOrder_WithLabels()
    {
        const string reply = """
            {"understood":"x","after":{"en":"She lies still afterwards","ko":"가"},"same":{"en":"She kneels on the bed","ko":"나"},
             "place":{"ko":"다"}}
            """;
        var items = WriterParser.Spread(reply, WriterDirections.Neighbors)!;
        Assert.Equal(new[] { "그대로", "직전", "직후", "다른 장소", "다른 자세", "다른 반응" }, items.Select(i => i.Direction));
        Assert.Equal("She kneels on the bed", items[0].En);
        Assert.Equal("", items[1].En);              // 빠진 칸
        Assert.Equal("She lies still afterwards", items[2].En);
        Assert.Equal("", items[3].En);              // en 없는 칸
    }

    // 맡은 칸을 바꾸는 방향은 뺀다(설계 2026-12-29 AG) — 그 칸은 축이 고르니 한 줄에서 부딪힌다
    private static IReadOnlyList<string> Keys(WriterTarget target, Elsewhere owned, int pictures = 0, int written = 1) =>
        WriterDirections.For(target, new ConceptBase(owned, pictures, written))!.Select(d => d.Key).ToList();

    private static readonly SpreadCard Sibling = new(new AlternativeSlot(), new AlternativeGroup());

    [Theory]
    [InlineData(Elsewhere.Viewpoint, "camera")]
    [InlineData(Elsewhere.Expression, "face")]
    [InlineData(Elsewhere.Pose, "pose_detail")]
    [InlineData(Elsewhere.Position, "pose_detail")]
    public void Moment_DropsWhatAnAxisChooses(Elsewhere owned, string key)
    {
        Assert.DoesNotContain(key, Keys(new WriteToNewAxis(), owned));
        Assert.DoesNotContain(key, Keys(Sibling, owned));
        Assert.Contains("body", Keys(new WriteToNewAxis(), owned));
    }

    [Fact]
    public void Neighbors_DropPoseAndReaction_WhenAxesChooseThem()
    {
        var bundle = new WriteToNewCard(new AlternativeSlot());
        Assert.Equal(new[] { "same", "before", "after", "place", "reaction" }, Keys(bundle, Elsewhere.Position));
        Assert.Equal(new[] { "same", "before", "after", "place", "pose" }, Keys(bundle, Elsewhere.Expression));
        Assert.Equal(WriterDirections.Neighbors.Select(d => d.Key), Keys(bundle, Elsewhere.Viewpoint | Elsewhere.Clothing));
    }

    [Fact]
    public void Axis_FromPictures_DropsCameraAndPoseDetail_ButSiblingsKeepThem()
    {
        Assert.Equal(new[] { "face", "body", "surroundings" }, Keys(new WriteToNewAxis(), Elsewhere.None, pictures: 2, written: 1));
        Assert.Equal(WriterDirections.Moment.Select(d => d.Key), Keys(Sibling, Elsewhere.None, pictures: 2, written: 0));
        Assert.Equal(WriterDirections.Moment.Select(d => d.Key), Keys(new WriteToNewAxis(), Elsewhere.None, pictures: 1, written: 2));
    }

    [Fact]
    public void EverythingOwned_StillLeavesTwoDirections() =>
        Assert.Equal(new[] { "body", "surroundings" },
            Keys(new WriteToNewAxis(), Elsewhere.Expression | Elsewhere.Viewpoint | Elsewhere.Pose | Elsewhere.Position, pictures: 1, written: 0));

    [Fact]
    public void Skipped_SaysWhichAndWhy()
    {
        var skipped = WriterDirections.Skipped(new WriteToNewAxis(), new ConceptBase(Elsewhere.Viewpoint | Elsewhere.Position, 3, 0));
        Assert.Equal(new[] { ("자세 디테일", "켜진 체위 축이 정함"), ("구도·카메라", "켜진 시점 축이 정함") }, skipped);   // 방향 목록 순서
        var byPictures = WriterDirections.Skipped(new WriteToNewAxis(), new ConceptBase(Elsewhere.None, 3, 0));
        Assert.Equal(new[] { ("자세 디테일", "그림에서 온 장면이 정함"), ("구도·카메라", "그림에서 온 장면이 정함") }, byPictures);
        Assert.Empty(WriterDirections.Skipped(new WriteToNewAxis(), ConceptBase.None));
        Assert.Equal("켜진 자세 · 체위 축이 정함",
            WriterDirections.Skipped(Sibling, new ConceptBase(Elsewhere.Pose | Elsewhere.Position, 0, 1)).Single().Why);
    }

    [Fact]
    public void PlanNote_NamesSkippedDirections()
    {
        Assert.Equal("", new WriterDirectionPlan(WriterDirections.Moment, []).Note);
        Assert.Equal("뺀 방향: 자세 디테일(켜진 체위 축이 정함) · 구도·카메라(그림에서 온 장면이 정함).",
            new WriterDirectionPlan(null, [("자세 디테일", "켜진 체위 축이 정함"), ("구도·카메라", "그림에서 온 장면이 정함")]).Note);
    }

    [Fact]
    public void For_WithoutBase_IsUnchanged() =>
        Assert.Same(WriterDirections.Moment, WriterDirections.For(new WriteToNewAxis()));

    [Fact]
    public void Spread_UnreadableIsNull() =>
        Assert.Null(WriterParser.Spread("not json", WriterDirections.Moment));

    [Fact]
    public void SpreadPrompt_NamesEachDirectionInstruction()
    {
        var off = WriterPrompts.Spread("사후에 멍한 표정", Ctx(showConcept: false), Array.Empty<string>(), WriterDirections.Moment);
        Assert.All(WriterDirections.Moment, d => Assert.Contains(d.Instruction, off));
        Assert.All(WriterDirections.Moment, d => Assert.Contains("\"" + d.Key + "\"", off));
        Assert.DoesNotContain("용의 신부", off);
        Assert.Contains("용의 신부", WriterPrompts.Spread("x", Ctx(showConcept: true), Array.Empty<string>(), WriterDirections.Moment));
    }

    [Fact]
    public void Filter_KeepsDirection()
    {
        var (kept, _) = WriterFilter.Check(new WriterCandidate("A woman sits on the edge of the bed and looks down", "", "직후"), Array.Empty<string>());
        Assert.Equal("직후", kept!.Direction);
    }

    [Fact]
    public void For_PicksListByTarget()
    {
        var bundle = new AlternativeSlot { Label = "장면" };
        Assert.Same(WriterDirections.Neighbors, WriterDirections.For(new WriteToNewCard(bundle)));
        Assert.Same(WriterDirections.Moment, WriterDirections.For(new WriteToNewAxis()));
        Assert.Same(WriterDirections.Moment, WriterDirections.For(new WriteToAxis(new RandomPoolSlot())));
        Assert.Null(WriterDirections.For(new WriteToCard(new AlternativeGroup())));
        Assert.Null(WriterDirections.For(new WriteToPremise()));
    }
}
