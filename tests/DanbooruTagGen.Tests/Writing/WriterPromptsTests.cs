using DanbooruTagGen.Core.Workbench.Writing;

namespace DanbooruTagGen.Tests.Writing;

/// <summary>문장 만들기의 묻는 글(설계 2026-12-25): 여자의 생김새는 쓰지 말고, 몸과 행위는 돌려 말하지 말고 바로 이름으로.</summary>
public class WriterPromptsTests
{
    private static readonly WriterContext Ctx =
        new("용의 신부", new[] { "A woman who married a dragon" }, "a new scene card", Array.Empty<string>(), Array.Empty<string>());

    private static readonly WriterDirection[] Directions = { new("before", "직전", "the moment just before") };

    public static TheoryData<string> Prompts() => new()
    {
        WriterPrompts.Batch("카메라를 보며 웃는 장면", Ctx, Array.Empty<string>(), 5),
        WriterPrompts.Spread("", Ctx, Array.Empty<string>(), Directions),
        WriterPrompts.Refine(new WriterCandidate("A woman smiles at the camera", "뜻"), "더 크게 웃게", "웃는 장면", Ctx),
    };

    [Theory]
    [MemberData(nameof(Prompts))]
    public void EveryPrompt_AsksForNoLooks(string prompt) =>
        Assert.Contains("Do not describe the woman's looks", prompt);

    [Theory]
    [MemberData(nameof(Prompts))]
    public void EveryPrompt_AsksForPlainExplicitWords(string prompt) =>
        Assert.Contains("never polite euphemisms", prompt);

    [Fact]
    public void System_AsksForPlainWords() => Assert.Contains("plain explicit words", WriterPrompts.System);

    [Fact]
    public void Premise_KeepsOnlyOtherPeoplesLooks()
    {
        var prompt = WriterPrompts.Batch("유부녀와 이웃 남자", Ctx with { Focus = WriterFocus.Premise }, Array.Empty<string>(), 5);
        Assert.Contains("never the woman's looks", prompt);
        Assert.DoesNotContain("(with their usual look)", prompt);
    }
}
