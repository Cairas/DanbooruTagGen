using System.Text.Json;
using DanbooruTagGen.Core.Models;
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
