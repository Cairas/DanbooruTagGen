using DanbooruTagGen.Core.Generation;
using DanbooruTagGen.Core.Workbench.Writing;

namespace DanbooruTagGen.Tests.Writing;

public class BulkStrengthTests
{
    private const string S = "A woman kneels on a bed and smiles, looking back";
    private const string Named = @"makima \(chainsaw man\), a woman with long red hair and ringed yellow eyes";

    [Theory]
    [InlineData("smile", "(smile:1.2)")]
    [InlineData("long hair", "(long hair:1.2)")]
    [InlineData("(smile:1.5)", "(smile:1.2)")]
    [InlineData("3::smile", "3::(smile:1.2)")]
    [InlineData(@"chi-chi \(dragon ball\)", @"(chi-chi \(dragon ball\):1.2)")]
    [InlineData("tsunade_(naruto)", "(tsunade_(naruto):1.2)")]
    [InlineData(Named, "(" + Named + ":1.2)")]
    [InlineData("(" + Named + ":1.4)", "(" + Named + ":1.2)")]
    [InlineData("(" + S + ":1.3), bite_mark", "(" + S + ":1.2), bite_mark")]
    [InlineData(":d", "(:d:1.2)")]
    public void Set_ChangesOneSentenceOrOneTag(string raw, string expected)
    {
        Assert.Equal(expected, BulkStrength.With(raw, 1.2));
        Assert.Equal(1.2, BulkStrength.Of(expected));
        Assert.Equal(TagKey.Keys(raw), TagKey.Keys(expected));   // 판정 키는 그대로
    }

    [Theory]
    [InlineData("(smile:1.2~1.5)")]
    [InlineData("smile, blush")]
    [InlineData("(smile:1.2), blush")]
    [InlineData("smile, implies:happy")]
    [InlineData("(" + S + ":1.2), (A man stands by the open door at night:1.2)")]
    [InlineData(":(")]
    [InlineData(":)")]
    [InlineData("((smile))")]
    [InlineData("")]
    public void Skips_WhatHasNoSingleStrength(string raw) => Assert.Null(BulkStrength.With(raw, 1.2));

    [Theory]
    [InlineData("(smile:1.2)", "smile")]
    [InlineData("2::(smile:1.2)", "2::smile")]
    [InlineData("(" + S + ":1.3)", S)]
    [InlineData("(" + Named + ":1.3)", Named)]
    [InlineData("(" + S + ":1.3), bite_mark", "(" + S + ":1), bite_mark")]   // 벗기면 동반 태그가 문장에 붙는다 — 괄호를 남긴다
    public void One_RemovesTheBracketsWhenSafe(string raw, string expected) => Assert.Equal(expected, BulkStrength.With(raw, 1));

    [Fact]
    public void Plan_StepsEachFromItsOwnValue_AndReportsSkips()
    {
        var raws = new List<string> { "smile", "(blush:1.5)", "a_tag, b_tag", "(tears:2)" };
        var result = BulkStrength.Plan(raws, null, StrengthChange.Up);
        Assert.Equal((1, 1), (result.Skipped, result.AtLimit));
        BulkStrength.Apply(raws, result.Edits);
        Assert.Equal(["(smile:1.1)", "(blush:1.6)", "a_tag, b_tag", "(tears:2)"], raws);
    }

    [Fact]
    public void Report_CountsChangedSkippedAndAtLimit()
    {
        Assert.Equal("세기 1개 바꿈 · 1개 건너뜀(묶음이거나 바꾸면 같은 후보가 둘이 됨) · 1개는 이미 그 값이거나 끝(0.5~2.0)",
            BulkStrength.Report(BulkStrength.Plan(["smile", "smile, wink", "(blush:2)"], null, StrengthChange.Up)));
        Assert.Equal("세기를 바꾼 것이 없습니다", BulkStrength.Report(BulkStrength.Plan([], null, StrengthChange.Up)));
    }

    [Fact]
    public void Plan_OnlyPicked()
    {
        var raws = new List<string> { "smile", "blush" };
        BulkStrength.Apply(raws, BulkStrength.Plan(raws, [1], StrengthChange.Set, 1.4).Edits);
        Assert.Equal(["smile", "(blush:1.4)"], raws);
    }

    /// <summary>장면 카드 · 고정 줄: 기본은 문장만이라 태그는 그대로다.</summary>
    [Fact]
    public void Targets_AreSentencesUnlessTagsAreAsked()
    {
        var card = new List<string> { "(a woman leans over the desk with a tired smile:1.7)", "smile", "(desk:1.1)" };
        Assert.Equal([0], BulkStrength.Targets(card, withTags: false));
        Assert.Equal([0, 1, 2], BulkStrength.Targets(card, withTags: true));
        BulkStrength.Apply(card, BulkStrength.Plan(card, BulkStrength.Targets(card, false), StrengthChange.Down).Edits);
        Assert.Equal(["(a woman leans over the desk with a tired smile:1.6)", "smile", "(desk:1.1)"], card);
    }

    [Theory]
    [InlineData("(a woman leans over the desk with a tired smile:1.7)", "a woman leans over the desk with a tired smile")]
    [InlineData("smile", "smile")]
    [InlineData("(desk:1.1)", "desk")]
    public void TextOf_DropsTheStrength(string raw, string text) => Assert.Equal(text, BulkStrength.TextOf(raw));

    [Fact]
    public void Sum_AddsEveryPlace()
    {
        var a = BulkStrength.Plan(["smile", "(smile:1.2)"], null, StrengthChange.Set, 1.2);
        var b = BulkStrength.Plan(["blush"], null, StrengthChange.Up);
        var sum = BulkStrength.Sum([a, b]);
        Assert.Equal((1, 1, 1), (sum.Edits.Count, sum.Skipped, sum.AtLimit));
    }

    [Fact]
    public void Plan_NeverMakesTwoIdenticalCandidates()
    {
        var raws = new List<string> { "smile", "(smile:1.2)" };
        var result = BulkStrength.Plan(raws, null, StrengthChange.Set, 1.2);
        Assert.Empty(result.Edits);
        Assert.Equal(1, result.Skipped);
    }

    [Fact]
    public void Undo_RestoresWhatWasNotEditedSince()
    {
        var raws = new List<string> { "smile", "blush", "tears" };
        var edits = BulkStrength.Plan(raws, null, StrengthChange.Set, 1.3).Edits;
        BulkStrength.Apply(raws, edits);
        raws.RemoveAt(0);
        raws[0] = "(blush:1.8)";
        Assert.Equal(1, BulkStrength.Undo(raws, edits));
        Assert.Equal(["(blush:1.8)", "tears"], raws);
    }

    [Theory]
    [InlineData("1.35", 1.35)]
    [InlineData(" 0.5 ", 0.5)]
    [InlineData("2.1", null)]
    [InlineData("0.4", null)]
    [InlineData("세게", null)]
    public void Parse_OnlyInRange(string text, double? expected) => Assert.Equal(expected, BulkStrength.Parse(text));

    [Fact]
    public void SentenceStep_WorksOnNamedSentences()   // 전에는 \( 때문에 포기했다
    {
        Assert.Equal("(" + Named + ":1.1)", SentenceStrength.Step(Named, 1));
        Assert.Null(SentenceStrength.Of(@"chi-chi \(dragon ball\)"));   // 이름만 있으면 문장이 아니다
    }
}
