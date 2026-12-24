using DanbooruTagGen.Core.Workbench.Reading;

namespace DanbooruTagGen.Tests.Reading;

public class ReadingParserTests
{
    [Fact]
    public void Page_ParsesAllFields()
    {
        var r = ReadingParser.Page("""
            {"text":["하나","둘"],"page_type":"sex scene","scene":"A woman kneels.","scene_ko":"여자가 무릎 꿇는다.","story_ko":"줄거리"}
            """);
        Assert.NotNull(r);
        Assert.Equal(new[] { "하나", "둘" }, r.Text);
        Assert.Equal("sex scene", r.PageType);
        Assert.Equal("A woman kneels.", r.Scene);
        Assert.Equal("여자가 무릎 꿇는다.", r.SceneKo);
        Assert.Equal("줄거리", r.StoryKo);
        Assert.False(r.AdultFixed);
    }

    [Fact]
    public void Page_FencedJson_Parses() =>
        Assert.Equal("x", ReadingParser.Page("```json\n{\"scene\":\"x\"}\n```")?.Scene);

    [Fact]
    public void Page_TruncatedJson_Null()
    {
        Assert.Null(ReadingParser.Page("""{"text":["하나","둘"],"scene":"A woman kne"""));
        Assert.Null(ReadingParser.Page("이 이 이 이"));
        Assert.Null(ReadingParser.Page("[1,2]"));
    }

    [Fact]
    public void Page_TextAsString_BecomesOneItem() =>
        Assert.Equal(new[] { "혼자" }, ReadingParser.Page("""{"text":"혼자"}""")?.Text);

    [Fact]
    public void Facts_ArrayValueJoined()
    {
        var f = ReadingParser.Facts("""{"woman":"a nurse","partners":["her husband","his boss"],"story_ko":"요약","n":3}""");
        Assert.NotNull(f);
        Assert.Equal("her husband; his boss", f.Values["partners"]);
        Assert.Equal("a nurse", f.Values["woman"]);
        Assert.Equal("3", f.Values["n"]);
        Assert.Equal("요약", f.StoryKo);
        Assert.False(f.Values.ContainsKey("story_ko"));
        Assert.Contains("his boss", f.Json);
        Assert.DoesNotContain("요약", f.Json);
    }

    [Fact]
    public void Premise_ReadsEnKo()
    {
        var p = ReadingParser.Premise("""{"premise_en":"A wife films herself.","premise_ko":"아내가 자신을 찍는다."}""");
        Assert.Equal(new PremiseCandidate("A wife films herself.", "아내가 자신을 찍는다."), p);
    }

    [Fact]
    public void Line_MissingKeys_FalseAndEmpty()
    {
        var l = ReadingParser.Line("{}");
        Assert.Equal(new SceneLine(false, "", ""), l);
        Assert.Equal(new SceneLine(true, "she kneels", "무릎"), ReadingParser.Line("""{"nude_or_sex":"true","line":"she kneels","line_ko":"무릎"}"""));
    }

    [Fact]
    public void Summary_ReadsText() => Assert.Equal("they meet", ReadingParser.Summary("""{"summary":"they meet"}"""));

    [Fact]
    public void Order_Natural()
    {
        var names = new List<string> { "10", "2", "1", "p10", "p9", "000003", "000011" };
        names.Sort(PageOrder.Compare);
        Assert.Equal(new[] { "1", "2", "000003", "10", "000011", "p9", "p10" }, names);
    }

    [Fact]
    public void Prompts_HaveNoLeftoverPlaceholders()
    {
        var hints = new TagHintGroups(new[] { "one woman" }, new[] { "large breasts" }, Array.Empty<string>(), new[] { "bed" });
        foreach (var p in new[]
                 {
                     ReadingPrompts.Page(hints), ReadingPrompts.Page(null), ReadingPrompts.Facts("[1] a", false), ReadingPrompts.Facts("[1] a", true),
                     ReadingPrompts.ChunkSummary("[1] a"), ReadingPrompts.Premise("{}"), ReadingPrompts.Line("pr", "", "sc"),
                     ReadingPrompts.Picture("sc"), ReadingPrompts.Picture("sc", "", Elsewhere.Expression), ReadingPrompts.Line("pr", "", "sc", "", Elsewhere.Expression),
                     ReadingPrompts.Page(hints, textOnly: true), ReadingPrompts.Caption(),
                     ReadingPrompts.Page(hints, faithful: true), ReadingPrompts.Caption(faithful: true),
                     ReadingPrompts.Line("pr", "", "sc", "office", (Elsewhere)15), ReadingPrompts.Picture("sc", "office", (Elsewhere)15),
                 })
            Assert.DoesNotContain("@", p);
        Assert.Contains("large breasts", ReadingPrompts.Page(hints));
        Assert.Contains("about the man/men: -", ReadingPrompts.Page(hints));
        Assert.DoesNotContain("tagger", ReadingPrompts.Page(null));
        Assert.Contains("descriptions", ReadingPrompts.Facts("[1] a", true));
    }

    /// <summary>사용자 결정(2026-12-22): 여자의 생김새는 어느 문장에도 쓰지 않는다. 표정은 레시피에 표정 칸이 있으면 쓰지 않는다.</summary>
    [Fact]
    public void Prompts_LeaveOutHerLooks_AndExpressionWhenItHasAColumn()
    {
        foreach (var p in new[] { ReadingPrompts.Page(null), ReadingPrompts.Premise("{}"), ReadingPrompts.Line("pr", "", "sc"), ReadingPrompts.Picture("sc"), ReadingPrompts.Caption() })
            Assert.Contains("the woman's looks - hair colour or style, eye colour, skin colour, body type", p);
        Assert.Contains("In \"scene\" do not describe the woman's looks", ReadingPrompts.Page(null));
        Assert.Contains("where, her expression, the camera angle, and anything", ReadingPrompts.Line("pr", "", "sc"));
        Assert.Contains("notable props, her expression, the camera angle, and where.", ReadingPrompts.Picture("sc"));
        foreach (var p in new[] { ReadingPrompts.Line("pr", "", "sc", "", Elsewhere.Expression), ReadingPrompts.Picture("sc", "", Elsewhere.Expression) })
        {
            Assert.DoesNotContain("her expression", p);
            Assert.Contains("Do not describe her facial expression; it is chosen separately.", p);
        }
        Assert.Contains("where, the camera angle, and anything", ReadingPrompts.Line("pr", "", "sc", "", Elsewhere.Expression));
        Assert.Contains("notable props, the camera angle, and where.", ReadingPrompts.Picture("sc", "", Elsewhere.Expression));
    }

    [Fact]
    public void PremisePrompt_LeavesOutPoseAndPlace()
    {
        var prompt = ReadingPrompts.Premise("{}");
        Assert.DoesNotContain("the setting", prompt);
        Assert.Contains("do not describe a pose", prompt);
    }

    private const string SceneClear = "In \"scene\" mention only what you can clearly see: leave out anything too small, hidden or unclear to be sure of, instead of guessing.";
    private const string TagClear = "If a tag does not match what you see in the image, leave it out.";
    private const string CaptionClear = "Mention only what you can clearly see: leave out anything too small, hidden or unclear to be sure of, instead of guessing.";

    /// <summary>그림대로 보강(설계 2026-12-25): 켜면 묘사 요청에 "확실히 보이는 것만" 문장만 더해지고, 끄면 글자 하나 다르지 않다. 대사만 읽기는 그대로.</summary>
    [Fact]
    public void Prompts_Faithful_AddOnlyTheClearlySeenLines()
    {
        var hints = new TagHintGroups(new[] { "one woman" }, new[] { "large breasts" }, Array.Empty<string>(), new[] { "bed" });
        var page = ReadingPrompts.Page(hints, faithful: true);
        Assert.Contains(SceneClear, page);
        Assert.Contains(TagClear, page);
        Assert.Equal(ReadingPrompts.Page(hints), page.Replace("\n" + SceneClear, "").Replace("\n" + TagClear, ""));
        Assert.Contains(SceneClear, ReadingPrompts.Page(null, faithful: true));
        Assert.DoesNotContain(TagClear, ReadingPrompts.Page(null, faithful: true));
        Assert.Equal(ReadingPrompts.Page(hints, textOnly: true), ReadingPrompts.Page(hints, textOnly: true, faithful: true));
        var caption = ReadingPrompts.Caption(faithful: true);
        Assert.Contains(CaptionClear, caption);
        Assert.Equal(ReadingPrompts.Caption(), caption.Replace("\n" + CaptionClear, ""));
        Assert.DoesNotContain("clearly see", ReadingPrompts.Page(hints) + ReadingPrompts.Caption());
    }

    // JoyCaption Beta One이 배운 추가 옵션(설계 2026-12-25, 모델 카드) — 글자 그대로 넣어야 배운 대로 따른다
    private const string Blunt = "Do NOT use polite euphemisms—lean into blunt, casual phrasing.";
    private const string Unambiguous = "Do NOT use any ambiguous language.";
    private const string NoMood = "Do not mention the mood/feeling/etc of the image.";
    private const string NoMeta = "Your response will be used by a text-to-image model, so avoid useless meta phrases like \"This image shows…\", \"You are looking at...\", etc.";

    [Fact]
    public void CaptionPrompts_UseJoyCaptionsTrainedOptions()
    {
        var caption = ReadingPrompts.Caption();
        foreach (var line in new[] { Blunt, Unambiguous, NoMood, NoMeta }) Assert.Contains(line, caption);
        Assert.DoesNotContain("without euphemism", caption);
        var line60 = ReadingPrompts.CaptionLine();
        foreach (var line in new[] { Unambiguous, NoMood, NoMeta }) Assert.Contains(line, line60);
        Assert.DoesNotContain("casual phrasing", line60);   // 카드 문장은 "formal tone" 틀이다
        Assert.Contains("in a formal tone", line60);
    }

    private const string Inside = "Describe the bodies from the outside: if the picture has an x-ray, cross-section or cutaway view of the inside of a body, leave that view out";

    /// <summary>몸속 보기(x-ray · 단면)는 프로젝트에서 쓰지 않기로 했다(2026-08-02) — 묘사가 몸속을 말하면 그림 모델이 몸에 구멍을 그린다.</summary>
    [Fact]
    public void DescribePrompts_KeepInsideViewsOut()
    {
        foreach (var p in new[] { ReadingPrompts.Page(null), ReadingPrompts.Caption(), ReadingPrompts.CaptionLine(), ReadingPrompts.Line("pr", "", "sc"), ReadingPrompts.Picture("sc") })
            Assert.Contains(Inside, p);
        Assert.DoesNotContain("x-ray", ReadingPrompts.Page(null, textOnly: true));
    }

    /// <summary>여럿이면 특징이 사람 사이로 번진다(Anima 안내) — 누구의 것인지 밝히게.</summary>
    [Fact]
    public void LinePrompts_SayWhoseDetailItIs()
    {
        foreach (var p in new[] { ReadingPrompts.Line("pr", "", "sc"), ReadingPrompts.Picture("sc") })
            Assert.Contains("make clear whose body part, clothing or action each detail is", p);
    }
}
