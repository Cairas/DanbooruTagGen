using DanbooruTagGen.Core.Models;
using DanbooruTagGen.Core.Workbench.Writing;

namespace DanbooruTagGen.Tests.Writing;

public class SentenceStrengthTests
{
    private const string S = "A woman kneels on a bed and smiles at the camera";

    [Theory]
    [InlineData("(" + S + ":1.7)", 1.7)]
    [InlineData("(" + S + ":1)", 1.0)]
    [InlineData("3::(" + S + ":1.3)", 1.3)]             // 자주도 접두가 있어도
    [InlineData(S, 1.0)]                                 // 괄호 없는 문장
    [InlineData("(" + S + ":1.1), bite_mark", 1.1)]      // 문장 + 동반 태그 묶음
    public void Of_ReadsSentenceStrength(string raw, double expected) =>
        Assert.Equal(expected, SentenceStrength.Of(raw));

    [Theory]
    [InlineData("smile")]
    [InlineData("(smile:1.2)")]                          // 태그는 세기 조절 대상이 아니다
    [InlineData("(" + S + ":1.2~1.5)")]                  // 범위 가중치
    [InlineData("(" + S + ":1.2), (A man stands by the open door at night:1.2)")]   // 문장이 둘
    [InlineData("(" + S + ")")]                          // 숫자 없는 괄호
    public void Of_NullWhenNotAdjustable(string raw) =>
        Assert.Null(SentenceStrength.Of(raw));

    [Theory]
    [InlineData("(" + S + ":1.7)", 1.5, "(" + S + ":1.5)")]
    [InlineData("2::(" + S + ":1.3)", 1.5, "2::(" + S + ":1.5)")]
    [InlineData(S, 1.2, "(" + S + ":1.2)")]
    [InlineData("(" + S + ":1.1), bite_mark", 1.3, "(" + S + ":1.3), bite_mark")]
    [InlineData("(" + S + ":1.3)", 1.0, "(" + S + ":1)")]   // 1이어도 괄호를 남긴다 — 문장 속 쉼표가 태그로 쪼개지지 않게
    public void With_ReplacesOnlyTheWeight(string raw, double weight, string expected) =>
        Assert.Equal(expected, SentenceStrength.With(raw, weight));

    [Fact]
    public void With_NullWhenNotAdjustable() =>
        Assert.Null(SentenceStrength.With("smile", 1.5));

    [Theory]
    [InlineData("(" + S + ":1.3)", 1, "(" + S + ":1.4)")]
    [InlineData("(" + S + ":1.3)", -1, "(" + S + ":1.2)")]
    [InlineData("(" + S + ":1.25)", 1, "(" + S + ":1.35)")]
    [InlineData("(" + S + ":2)", 1, "(" + S + ":2)")]       // 위 끝
    [InlineData("(" + S + ":0.5)", -1, "(" + S + ":0.5)")]  // 아래 끝
    [InlineData("(" + S + ":3)", -1, "(" + S + ":2)")]      // 범위 밖은 끝으로
    public void Step_MovesByTenthWithinBounds(string raw, int direction, string expected) =>
        Assert.Equal(expected, SentenceStrength.Step(raw, direction));

    [Fact]
    public void DefaultFor_SceneIsStrongerThanAxis()
    {
        var bundle = new AlternativeSlot { Label = "장면" };
        Assert.Equal(1.7, SentenceStrength.DefaultFor(new WriteToCard(new AlternativeGroup())));
        Assert.Equal(1.7, SentenceStrength.DefaultFor(new WriteToNewCard(bundle)));
        Assert.Equal(1.3, SentenceStrength.DefaultFor(new WriteToAxis(new RandomPoolSlot())));
        Assert.Equal(1.3, SentenceStrength.DefaultFor(new WriteToNewAxis()));
        Assert.Equal(1.3, SentenceStrength.DefaultFor(new WriteToPremise()));
    }

    [Fact]
    public void DefaultFor_SpreadCard_UsesCardStrength()
    {
        var bundle = new AlternativeSlot { Label = "장면" };
        var card = new AlternativeGroup { Label = "침대" };
        card.Tags.Add("kneeling");
        card.Tags.Add("(" + S + ":1.5)");
        Assert.Equal(1.5, SentenceStrength.DefaultFor(new SpreadCard(bundle, card)));
        Assert.Equal(1.7, SentenceStrength.DefaultFor(new SpreadCard(bundle, new AlternativeGroup { Label = "빈" })));
    }
    private const string T = "A woman sits by the window and reads a letter";

    /// <summary>고치기 도구: 문장만 바꾸고 세기 · 자주도 · 함께 든 태그는 그대로.</summary>
    [Theory]
    [InlineData("(" + S + ":1.7)", "(" + T + ":1.7)")]
    [InlineData("3::(" + S + ":1.3)", "3::(" + T + ":1.3)")]
    [InlineData("(" + S + ":1.1), bite_mark", "(" + T + ":1.1), bite_mark")]
    [InlineData(S, "(" + T + ":1)")]
    public void WithText_KeepsStrength(string raw, string expected)
    {
        Assert.Equal(S, SentenceStrength.TextOf(raw));
        Assert.Equal(expected, SentenceStrength.WithText(raw, T));
    }

    [Theory]
    [InlineData("smile")]
    [InlineData("(" + S + ":1.2), (A man stands by the open door at night:1.2)")]
    public void TextOf_NullWhenNotOneSentence(string raw)
    {
        Assert.Null(SentenceStrength.TextOf(raw));
        Assert.Null(SentenceStrength.WithText(raw, T));
    }

    [Fact]
    public void WithText_Empty_Null() => Assert.Null(SentenceStrength.WithText("(" + S + ":1.7)", "  "));
}
