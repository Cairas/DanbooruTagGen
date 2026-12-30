using System.Text.RegularExpressions;
using DanbooruTagGen.Core.Workbench;
using DanbooruTagGen.Core.Workbench.Reading;

namespace DanbooruTagGen.Tests.Reading;

/// <summary>옷 · 부가 요소 선택이 장면 문장 · 전제 · JoyCaption · 고치기 질문에 닿는가(설계 2026-12-28 Q).</summary>
public class ConceptPartsPromptTests
{
    private const string AsSeen = "what she wears as it is seen (name what is bare rather than what is missing)";
    private const string Bare = "which parts of her body are bare (do not name any garment or accessory)";
    private const string NoClothing = "Do not name or describe her clothing or accessories; they are chosen separately.";
    private const string NoProps = "Do not mention props, toys or body decorations";
    private static readonly ConceptWords Words = new("maid, apron", "dildo");

    private static readonly SceneLength[] Sizes = [SceneLength.Short, SceneLength.Detailed, SceneLength.Full];

    /// <summary>장면 문장 질문 넷(서로 다른 그림 · 이어지는 작품 × 짧게 · 자세히).</summary>
    private static IEnumerable<(string Name, string Ask)> SceneAsks(Elsewhere elsewhere, ConceptWords? concept)
    {
        foreach (var size in Sizes)
        {
            yield return ($"Picture {size}", ReadingPrompts.Picture("a woman sits", "sitting", elsewhere, seen: false, size: size, concept: concept));
            yield return ($"Picture seen {size}", ReadingPrompts.Picture("a woman sits", "", elsewhere, seen: true, size: size, concept: concept));
            yield return ($"Line {size}", ReadingPrompts.Line("premise", "", "a woman sits", "sitting", elsewhere, size: size, concept: concept));
        }
    }

    [Fact]
    public void SceneAsks_NoChoice_AsBefore()
    {
        foreach (var (name, ask) in SceneAsks(Elsewhere.None, null))
        {
            Assert.True(ask.Contains(AsSeen), name);
            Assert.True(ask.Contains("notable props"), name);
            Assert.False(ask.Contains(NoClothing) || ask.Contains(NoProps), name);
        }
        // 빈 낱말은 고르지 않은 것과 같다
        Assert.Equal(SceneAsks(Elsewhere.None, null).Select(a => a.Ask), SceneAsks(Elsewhere.None, ConceptWords.None).Select(a => a.Ask));
    }

    private const string CoreAsk = "This set of pictures is about: sweat, after sex. Make that the clearest part of the text: say plainly how it shows in this picture, " +
        "only as far as the picture shows it, and give it more words than anything else; keep small details short.";
    private const string CaptionCore = "This set of pictures is about: sweat, after sex. Describe in detail how it shows in this image, if it does.";

    /// <summary>컨셉 핵심(설계 2026-12-30 AN): 장면 문장 · JoyCaption 질문 모두에 한 줄. 없으면 예전 그대로.</summary>
    [Fact]
    public void Asks_WithTheCore_MakeItTheClearestPart()
    {
        var core = ConceptWords.None with { Core = "sweat, after sex" };
        foreach (var (name, ask) in SceneAsks(Elsewhere.None, core))
            Assert.True(ask.Contains(CoreAsk) && !ask.Contains(CaptionCore), name);
        foreach (var size in Sizes)
        {
            Assert.Contains(CaptionCore, ReadingPrompts.Caption(size: size, core: core.Core));
            Assert.Contains(CaptionCore, ReadingPrompts.CaptionLine(size: size, concept: core));
            Assert.Equal(ReadingPrompts.Caption(size: size), ReadingPrompts.Caption(size: size, core: " "));
            Assert.Equal(ReadingPrompts.CaptionLine(size: size), ReadingPrompts.CaptionLine(size: size, concept: ConceptWords.None));
        }
        Assert.DoesNotContain("This set of pictures", ReadingPrompts.Picture("a woman sits", "sitting"));
    }

    [Fact]
    public void SceneAsks_LeaveClothing_AsksOnlyWhatIsBare()
    {
        foreach (var (name, ask) in SceneAsks(Elsewhere.Clothing, Words))
        {
            Assert.True(ask.Contains(Bare), name);
            Assert.True(ask.Contains(NoClothing), name);
            Assert.False(ask.Contains("what she wears"), name);
            Assert.False(ask.Contains("maid, apron"), name);    // 빼기가 이긴다
            Assert.True(ask.Contains("dildo"), name);            // 부가 요소는 따로
        }
    }

    [Fact]
    public void SceneAsks_ConceptClothing_UsesTheFixedWords()
    {
        foreach (var (name, ask) in SceneAsks(Elsewhere.None, new ConceptWords("maid, apron", "")))
        {
            Assert.True(ask.Contains("calling her outfit by these words: maid, apron"), name);
            Assert.False(ask.Contains("concept's own props"), name);
        }
    }

    [Fact]
    public void SceneAsks_LeaveProps_DropsProps_ConceptPropsNamesThem()
    {
        foreach (var (name, ask) in SceneAsks(Elsewhere.Props, null))
        {
            Assert.False(ask.Contains("notable props"), name);
            Assert.True(ask.Contains(NoProps), name);
            Assert.True(ask.Contains(AsSeen), name);
        }
        foreach (var (name, ask) in SceneAsks(Elsewhere.None, new ConceptWords("", "dildo")))
        {
            Assert.True(ask.Contains("notable props"), name);
            Assert.True(ask.Contains("(the concept's own props and body decorations, in every picture: dildo - call them by these words)"), name);
        }
    }

    [Fact]
    public void Premise_FollowsTheChoice()
    {
        var plain = ReadingPrompts.Premise("{}");
        Assert.Contains("what she usually wears as it is seen - name what is bare rather than what is missing (with any body decoration or accessories)", plain);
        Assert.Equal(plain, ReadingPrompts.Premise("{}", Elsewhere.None, ConceptWords.None));

        var left = ReadingPrompts.Premise("{}", Elsewhere.Clothing | Elsewhere.Props);
        Assert.Contains("how bare she usually is - name what is bare, never a garment or accessory", left);
        Assert.Contains(NoClothing, left);
        Assert.Contains(NoProps, left);
        Assert.DoesNotContain("usually wears", left);

        var concept = ReadingPrompts.Premise("{}", Elsewhere.None, Words);
        Assert.Contains("what she wears in every picture, calling it by these words: maid, apron", concept);
        Assert.Contains("Her props and body decorations are the same in every picture: dildo - call them by these words.", concept);

        var noProps = ReadingPrompts.Premise("{}", Elsewhere.Props, new ConceptWords("maid", ""));
        Assert.Contains("(with any accessories)", noProps);
        Assert.Contains("calling it by these words: maid", noProps);
    }

    [Fact]
    public void CaptionLine_FollowsTheChoice()
    {
        foreach (var size in Sizes)
        {
            var plain = ReadingPrompts.CaptionLine(size: size);
            Assert.Contains("then their clothing as it is seen and how undressed they are", plain);
            Assert.Contains("the main objects", plain);
            Assert.Equal(plain, ReadingPrompts.CaptionLine(size: size, concept: ConceptWords.None));

            var left = ReadingPrompts.CaptionLine(size: size, elsewhere: Elsewhere.Clothing | Elsewhere.Props, concept: Words);
            Assert.Contains("then how undressed they are and which parts of their bodies are bare", left);
            Assert.DoesNotContain("their clothing as it is seen", left);
            Assert.DoesNotContain("main objects", left);
            Assert.Contains(NoClothing, left);
            Assert.DoesNotContain("maid", left);
            Assert.DoesNotContain("dildo", left);

            var concept = ReadingPrompts.CaptionLine(size: size, concept: Words);
            Assert.Contains("Call her outfit by these words: maid, apron.", concept);
            Assert.Contains("Her props and body decorations are: dildo - call them by these words.", concept);

            // 시점 축과 함께여도 소품만 빠진다
            var camera = ReadingPrompts.CaptionLine(size: size, elsewhere: Elsewhere.Viewpoint | Elsewhere.Props);
            Assert.DoesNotContain("main objects", camera);
            Assert.Contains("the place", camera);
        }
    }

    [Fact]
    public void Fixes_KeepTheLeftPartsOut()
    {
        var none = new LineIssues([], [], [], []);
        var fix = ReadingPrompts.Fix("scene", "A woman sits.", none, SceneLength.Detailed, story: false, elsewhere: Elsewhere.Clothing | Elsewhere.Props);
        Assert.Contains(NoClothing, fix);
        Assert.Contains(NoProps, fix);
        var sentences = ReadingPrompts.FixSentences("scene", ["A woman sits.", "She smiles."], [new ReadingPrompts.SentenceFix([1], ["- It is vague."])],
            elsewhere: Elsewhere.Clothing);
        Assert.Contains(NoClothing, sentences);
        Assert.DoesNotContain(NoClothing, ReadingPrompts.FixSentences("scene", ["A woman sits."], [new ReadingPrompts.SentenceFix([1], ["- It is vague."])]));
    }

    /// <summary>모든 칸 조합(축 넷 · 옷 · 부가 요소 = 64) × 길이 × 낱말 있음/없음에서 자리표가 남거나 쉼표가 겹치지 않는다.</summary>
    [Fact]
    public void EveryCombination_LeavesNoPlaceholderOrBrokenComma()
    {
        var broken = new Regex(@",\s*[,.]|\.\s*,|@[A-Z]+@");
        var concepts = new ConceptWords?[] { null, Words, new("maid", ""), new("", "dildo") };
        for (int flags = 0; flags < 64; flags++)
        {
            var elsewhere = (Elsewhere)flags;
            foreach (var concept in concepts)
            {
                var asks = SceneAsks(elsewhere, concept).ToList();
                foreach (var size in Sizes)
                    asks.Add(($"Caption {size}", ReadingPrompts.CaptionLine(size: size, elsewhere: elsewhere, concept: concept)));
                asks.Add(("Premise", ReadingPrompts.Premise("{}", elsewhere, concept)));
                foreach (var (name, ask) in asks)
                {
                    var m = broken.Match(ask);
                    Assert.False(m.Success, $"{name} / {elsewhere} / {concept}: \"{(m.Success ? ask.Substring(Math.Max(0, m.Index - 40), Math.Min(80, ask.Length - Math.Max(0, m.Index - 40))) : "")}\"");
                }
            }
        }
    }

    // ───── 읽는 쪽이 질문에 싣는가 ─────

    private static PageNote Note(string name, string scene) => new("id-" + name, name, new ImageReading { Scene = scene, Text = [] });

    [Fact]
    public async Task Reader_PassesConceptAndLeftParts_ToEveryAsk()
    {
        var chat = new ScriptedChat(ScriptedChat.Ok("""{"line":"A woman sits on a bed.","line_ko":"앉는다"}"""));
        var reader = new SentenceReading(chat) { Concept = Words, Elsewhere = Elsewhere.Props };
        await reader.PictureLinesAsync([Note("a", "a woman sits")], null, CancellationToken.None);
        Assert.Contains("calling her outfit by these words: maid, apron", chat.Asks[0].User);
        Assert.Contains(NoProps, chat.Asks[0].User);

        var story = new ScriptedChat(ScriptedChat.Ok("""{"nude_or_sex":true,"line":"A woman kneels on a bed.","line_ko":"무릎 꿇는다"}"""));
        await new SentenceReading(story) { Concept = Words, Elsewhere = Elsewhere.Clothing }.LinesAsync("premise", [Note("a", "a woman kneels")], null, CancellationToken.None);
        Assert.Contains(Bare, story.Asks[0].User);
        Assert.Contains("(the concept's own props and body decorations, in every picture: dildo - call them by these words)", story.Asks[0].User);

        var premise = new ScriptedChat(ScriptedChat.Ok("""{"premise_en":"A maid films herself","premise_ko":"메이드"}"""));
        await new SentenceReading(premise) { Concept = Words }.PremisesAsync(new StoryFacts(new Dictionary<string, string>(), "", "{}"), CancellationToken.None);
        Assert.All(premise.Asks, a => Assert.Contains("calling it by these words: maid, apron", a.User));

        var caption = new ScriptedChat(new ChatReply("The woman sits.", "stop"));
        await new SentenceReading(caption) { Concept = Words, Elsewhere = Elsewhere.Clothing }
            .CaptionLinesAsync([Note("a", "")], (_, _) => Task.FromResult<byte[]?>(new byte[] { 1 }), new LineAnswers(1), null, CancellationToken.None);
        Assert.Contains("which parts of their bodies are bare", caption.Asks[0].User);
        Assert.Contains("Her props and body decorations are: dildo", caption.Asks[0].User);
    }
}
