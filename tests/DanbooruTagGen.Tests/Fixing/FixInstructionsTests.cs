using DanbooruTagGen.Core.Fixing;

namespace DanbooruTagGen.Tests.Fixing;

public class FixInstructionsTests
{
    [Fact]
    public void Used_MovesToFront_KeepsTen_IgnoresSaved()
    {
        var list = new FixInstructions(["더 짧게"], []);
        for (int i = 1; i <= 12; i++) list.Used($"말 {i}");
        Assert.Equal(FixInstructions.MaxRecent, list.Recent.Count);
        Assert.Equal("말 12", list.Recent[0]);
        Assert.DoesNotContain("말 1", list.Recent);

        list.Used("  말 5 ");
        Assert.Equal("말 5", list.Recent[0]);
        Assert.Single(list.Recent, r => r == "말 5");

        list.Used("말 7".ToUpperInvariant());   // 대소문자만 다른 것은 같은 말
        Assert.Single(list.Recent, r => r.Equals("말 7", StringComparison.OrdinalIgnoreCase));

        list.Used("더 짧게");
        list.Used("   ");
        Assert.DoesNotContain("더 짧게", list.Recent);
        Assert.Equal(10, list.Recent.Count);
    }

    [Fact]
    public void Save_RemovesFromRecent_KeepsThirty()
    {
        var list = new FixInstructions([], ["밝게", "어둡게"]);
        list.Save("밝게");
        Assert.Equal(["밝게"], list.Saved);
        Assert.Equal(["어둡게"], list.Recent);

        // 다 찼으면 더 넣지 않는다 — 저장해 둔 말을 몰래 지우지 않는다
        for (int i = 0; i < 40; i++) list.Save($"저장 {i}");
        Assert.Equal(FixInstructions.MaxSaved, list.Saved.Count);
        Assert.Equal(30, list.Saved.Count);
        Assert.Equal("밝게", list.Saved[0]);
        Assert.False(list.Save("하나 더"));
        Assert.True(list.Save("밝게"));   // 이미 있는 말은 그대로 둔다

        list.Remove("어둡게");
        Assert.Empty(list.Recent);
        list.Remove(list.Saved[0]);
        Assert.Equal(29, list.Saved.Count);
    }

    [Fact]
    public void Load_DropsBlanksAndDuplicates()
    {
        var list = new FixInstructions(["a", "A", " "], ["a", "b", "", "b"]);
        Assert.Equal(["a"], list.Saved);
        Assert.Equal(["b"], list.Recent);
    }
}
