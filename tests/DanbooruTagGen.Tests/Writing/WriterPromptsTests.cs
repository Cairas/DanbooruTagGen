using DanbooruTagGen.Core.Workbench.Reading;
using DanbooruTagGen.Core.Workbench.Writing;

namespace DanbooruTagGen.Tests.Writing;

/// <summary>문장 만들기의 묻는 글(설계 2026-12-25): 여자의 생김새는 쓰지 말고, 몸과 행위는 돌려 말하지 말고 바로 이름으로.</summary>
public class WriterPromptsTests
{
    // 문장 분석 줄 말로 고치기(설계 2026-12-30 AK): 긴 줄은 한 문장 25낱말이 아니라 지금 길이를 지킨다
    [Fact]
    public void Refine_ShortLine_StaysOneShortSentence() =>
        Assert.Contains("ONE English sentence of at most 25 words", WriterPrompts.Refine(new WriterCandidate("A woman smiles at the camera", "뜻"), "더 크게 웃게", "웃는 장면", Ctx));

    [Fact]
    public void Refine_KeepLength_CopiesTheRestAndKeepsTheRules()
    {
        var prompt = WriterPrompts.Refine(new WriterCandidate("A woman kneels on a bed. Her hands grip the sheet.", "뜻"), "더 야하게", "scene", Ctx, keepLength: true);
        Assert.Contains("about 11 words in 2 sentences", prompt);
        Assert.Contains("unless the requested change asks to make it shorter or longer", prompt);
        Assert.Contains("copy every other sentence and detail of the original", prompt);
        Assert.Contains("never girl or boy", prompt);
        Assert.Contains("Do not describe the woman's looks", prompt);
        Assert.DoesNotContain("at most 25 words", prompt);
        Assert.DoesNotContain("much shorter than the original", prompt);
    }

    [Fact]
    public void RefineSchemaFor_GrowsWithTheLimit()
    {
        Assert.Equal(WriterPrompts.RefineSchema, WriterPrompts.RefineSchemaFor(WriterFilter.MaxWords));
        var schema = WriterPrompts.RefineSchemaFor(140);
        Assert.Contains("\"en\":{\"type\":\"string\",\"maxLength\":1400}", schema);
        Assert.Contains("\"ko\":{\"type\":\"string\",\"maxLength\":840}", schema);
        using var _ = System.Text.Json.JsonDocument.Parse(schema);
    }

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

    // 컨셉 바탕(설계 2026-12-29 AG): 축이 맡은 칸은 요청이 묻지 않으면 쓰지 않고, 그림 바탕의 축은 장면이 비워 둔 것만
    private const string OwnedNote = "Other parts of the prompt already choose";
    private const string PictureNote = "come from reference pictures";

    private static WriterContext Card(Elsewhere owned, int pictures = 0, int written = 1) =>
        Ctx with { Base = new ConceptBase(owned, pictures, written) };

    private static WriterContext Axis(Elsewhere owned, int pictures = 0, int written = 1) =>
        Ctx with { Base = new ConceptBase(owned, pictures, written), ForAxis = true };

    private static string Batch(WriterContext ctx) => WriterPrompts.Batch("더 격하게", ctx, Array.Empty<string>(), 5);

    [Fact]
    public void Card_OwnedParts_AreLeftAlone_UnlessAsked()
    {
        var prompt = Batch(Card(Elsewhere.Expression | Elsewhere.Position));
        Assert.Contains(OwnedNote + " her facial expression and the sex position", prompt);
        Assert.Contains("do not describe them unless the request asks for them", prompt);
        Assert.DoesNotContain(OwnedNote, Batch(Card(Elsewhere.None)));
        Assert.DoesNotContain(OwnedNote, Batch(Ctx));
    }

    [Fact]
    public void OwnedNote_NamesClothingAndProps()
    {
        var prompt = Batch(Card(Elsewhere.Clothing | Elsewhere.Props | Elsewhere.Viewpoint));
        Assert.Contains(OwnedNote + " the camera angle and framing, her clothing and accessories and props, toys and body decorations;", prompt);
    }

    [Fact]
    public void NewScenes_DifferOnlyInWhatNoAxisChooses()
    {
        static string Scenes(Elsewhere owned) => Batch(Card(owned) with { Focus = WriterFocus.Scenes });
        Assert.Contains("leaves open: pose, place, expression or framing.", Scenes(Elsewhere.None));
        Assert.Contains("leaves open: place, expression or framing.", Scenes(Elsewhere.Pose));
        Assert.Contains("leaves open: place, expression or framing.", Scenes(Elsewhere.Position));
        Assert.Contains("leaves open: pose, place or expression.", Scenes(Elsewhere.Viewpoint));
        Assert.Contains("leaves open: place or what happens.", Scenes(Elsewhere.Expression | Elsewhere.Viewpoint | Elsewhere.Pose));
    }

    [Fact]
    public void Premise_KeepsOnlyClothingAndProps()
    {
        static string Premise(Elsewhere owned) => Batch(Card(owned) with { Focus = WriterFocus.Premise });
        Assert.Contains(OwnedNote + " her clothing and accessories;", Premise(Elsewhere.Clothing | Elsewhere.Expression));
        Assert.DoesNotContain(OwnedNote, Premise(Elsewhere.Expression | Elsewhere.Pose));   // 전제는 원래 표정 · 자세를 쓰지 않는다
    }

    [Fact]
    public void Axis_FromPictures_AddsOnlyWhatScenesLeaveOpen()
    {
        Assert.Contains(PictureNote, Batch(Axis(Elsewhere.None, pictures: 2, written: 1)));
        Assert.Contains("unless the request asks for them, a sentence here does not state any of them", Batch(Axis(Elsewhere.None, pictures: 2, written: 1)));
        Assert.DoesNotContain(PictureNote, Batch(Axis(Elsewhere.None, pictures: 1, written: 2)));
        Assert.DoesNotContain(PictureNote, Batch(Card(Elsewhere.None, pictures: 2, written: 0)));   // 카드는 제 장면이다
        Assert.Contains(OwnedNote + " the sex position", Batch(Axis(Elsewhere.Position)));
    }

    [Fact]
    public void SpreadAndRefine_CarryTheSameNotes()
    {
        var axis = Axis(Elsewhere.Expression, pictures: 3, written: 0);
        var spread = WriterPrompts.Spread("", axis, Array.Empty<string>(), Directions);
        Assert.Contains(OwnedNote + " her facial expression", spread);
        Assert.Contains(PictureNote, spread);
        var refine = WriterPrompts.Refine(new WriterCandidate("She trembles", "뜻"), "더 세게", "떨림", Card(Elsewhere.Pose));
        Assert.Contains(OwnedNote + " her body pose", refine);
        // 다듬기에서 사용자의 말은 "Requested change"다 — 고칠 말이 시킨 자세 · 표정은 막지 않는다
        Assert.Contains("do not describe them unless the requested change or the original request asks for them", refine);
        Assert.Contains("unless the requested change or the original request asks for them, a sentence here",
            WriterPrompts.Refine(new WriterCandidate("She trembles", "뜻"), "다른 자세로", "떨림", Axis(Elsewhere.None, pictures: 2, written: 0)));
    }

    [Fact]
    public void ConceptOff_StillCarriesTheNotes()
    {
        var prompt = Batch(Axis(Elsewhere.Viewpoint, pictures: 1, written: 0) with { ShowConcept = false });
        Assert.Contains(OwnedNote + " the camera angle and framing", prompt);
        Assert.Contains(PictureNote, prompt);
    }
}
