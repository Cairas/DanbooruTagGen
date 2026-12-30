using DanbooruTagGen.Core.Workbench.Reading;

namespace DanbooruTagGen.Tests.Reading;

public class ReadingParserTests
{
    // 한국어여야 할 답에 한자 · 가나가 섞이면 받지 않는다(설계 2026-12-29 AF — Qwen이 중국어로 답하기도 한다)
    [Theory]
    [InlineData("그녀는 침대에 누워 있다", true)]
    [InlineData("그녀는 LED 불빛 아래 서 있다", true)]
    [InlineData("그녀는 床에 누워 있다", false)]
    [InlineData("彼女はベッドに", false)]
    [InlineData("她躺在床上", false)]
    [InlineData("a woman lies on a bed", false)]
    [InlineData("", false)]
    public void IsKorean_RejectsHanAndKana(string text, bool korean) => Assert.Equal(korean, ReadingParser.IsKorean(text));

    [Fact]
    public void Line_DropsChineseMeaning()
    {
        var line = ReadingParser.Line("""{"nude_or_sex":true,"line":"A woman lies on a bed.","line_ko":"一个女人躺在床上"}""");
        Assert.Equal("A woman lies on a bed.", line!.En);
        Assert.Equal("", line.Ko);
        Assert.Equal("", ReadingParser.Picture("""{"line":"A woman lies on a bed.","line_ko":"她躺在床上"}""")!.Ko);
        Assert.Equal("침대에 누운 여자", ReadingParser.Line("""{"nude_or_sex":true,"line":"A woman lies on a bed.","line_ko":"침대에 누운 여자"}""")!.Ko);
    }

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
        Assert.DoesNotContain("about the man", ReadingPrompts.Page(hints));   // 남자 쪽 태그가 없으면 남자 줄을 꺼내지 않는다(설계 D)
        Assert.Contains("about the man/men: penis", ReadingPrompts.Page(hints with { Men = new[] { "penis" } }));
        Assert.Contains("about the man/men: -", ReadingPrompts.Page(hints with { Cast = WithMen }));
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
        Assert.Contains("where, her expression, the camera angle, and anything", ReadingPrompts.Line("pr", "", "sc", size: SceneLength.Short));
        Assert.Contains("notable props, her expression, the camera angle, and where.", ReadingPrompts.Picture("sc", size: SceneLength.Short));
        Assert.Contains("(name what is bare rather than what is missing), her expression, notable props", ReadingPrompts.Line("pr", "", "sc"));
        Assert.Contains("how undressed she is, her expression, and notable props.", ReadingPrompts.Picture("sc"));
        foreach (var size in new[] { SceneLength.Short, SceneLength.Detailed })
            foreach (var p in new[] { ReadingPrompts.Line("pr", "", "sc", "", Elsewhere.Expression, size: size), ReadingPrompts.Picture("sc", "", Elsewhere.Expression, size: size) })
            {
                Assert.DoesNotContain("her expression", p);
                Assert.Contains("Do not describe her facial expression; it is chosen separately.", p);
            }
        Assert.Contains("where, the camera angle, and anything", ReadingPrompts.Line("pr", "", "sc", "", Elsewhere.Expression, size: SceneLength.Short));
        Assert.Contains("notable props, the camera angle, and where.", ReadingPrompts.Picture("sc", "", Elsewhere.Expression, size: SceneLength.Short));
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

    /// <summary>ToriiGate(설계 2026-12-30 AO): 만든 이의 make_user_query(이름 없이) 그대로 — 짧게면 short 틀, 그 밖에는 long 틀, 태그가 있으면 그 칸.</summary>
    [Fact]
    public void ToriiCaption_IsTheAuthorsFormat()
    {
        Assert.Equal("# Captioning format:\nMake a caption for given image with natural text. Use 2 to 5 paragraphs. Make your description long and vivid, mentioning all the details.\n\n"
            + "# Booru tags for the image\n[spread legs, sitting]\n\n# Characters on picture:\nAvoid to guess names for characters.\n",
            ReadingPrompts.ToriiCaption("spread legs, sitting", SceneLength.Full));
        Assert.Equal("# Captioning format:\nThe caption for image should be quite short without long purple prose and slop. Cover main objects and details.\n\n"
            + "# Characters on picture:\nAvoid to guess names for characters.\n", ReadingPrompts.ToriiCaption(" ", SceneLength.Short));
        Assert.Equal(ReadingPrompts.ToriiCaption(size: SceneLength.Detailed), ReadingPrompts.ToriiCaption());
        Assert.Equal("You are image captioning expert. Describe user's picture according to requested format and instructions.", ReadingPrompts.ToriiSystem);
    }

    private const string CaptionTagLine = "Booru tags from an automatic tagger for this image (they can be wrong: use only the ones that match what you see): spread legs, sitting.";

    /// <summary>JoyCaption에 태그 · 풀이(설계 2026-12-26 E): 사람 줄 다음에, 풀이는 그 아래. 태그가 없으면 요청은 전과 같다.</summary>
    [Fact]
    public void Caption_WithTags_ListsThemAfterThePeopleLine()
    {
        var cast = PictureCast.Of(TagJudgeTests.Image("p", ("1girl", .9f), ("solo", .9f)));
        foreach (var (ask, plain) in new[] { (ReadingPrompts.Caption(true, cast, "spread legs, sitting"), ReadingPrompts.Caption(true, cast)),
                     (ReadingPrompts.CaptionLine(cast, "spread legs, sitting"), ReadingPrompts.CaptionLine(cast)) })
        {
            Assert.Contains(CaptionTagLine, ask);
            Assert.Contains("\nWhat some of these words mean here: spread legs = the legs are wide apart", ask);
            int people = ask.IndexOf("you must refer to them as the woman", StringComparison.Ordinal), tags = ask.IndexOf(CaptionTagLine, StringComparison.Ordinal);
            Assert.True(people >= 0 && tags > people);
            Assert.Equal(plain, ask.Replace("\n" + CaptionTagLine, "").Replace(TagGlossary.Note(["spread legs", "sitting"]), ""));
        }
    }

    [Fact]
    public void Caption_NoTags_Unchanged()
    {
        Assert.Equal(ReadingPrompts.Caption(), ReadingPrompts.Caption(tags: ""));
        Assert.Equal(ReadingPrompts.CaptionLine(), ReadingPrompts.CaptionLine(tags: "  "));
        Assert.DoesNotContain("Booru tags", ReadingPrompts.Caption() + ReadingPrompts.CaptionLine());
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

    private static readonly PictureCast Alone = PictureCast.Of(TagJudgeTests.Image("p", ("1girl", .9f), ("solo", .9f)));
    private static readonly PictureCast Women = PictureCast.Of(TagJudgeTests.Image("p", ("2girls", .9f), ("multiple_girls", .9f)));
    private static readonly PictureCast WithMen = PictureCast.Of(TagJudgeTests.Image("p", ("1girl", .9f), ("1boy", .9f)));

    private const string OldPeople = "Refer to the people as the woman and the man (the women, the men); never call anyone a girl or a boy, and do not mention anyone's age.";

    /// <summary>설계 D: 묻는 글이 남자를 먼저 꺼내면 없는 남자를 지어낸다 — 태거가 확신할 때만 "여자 혼자"라고, 남자는 있을 때만.</summary>
    [Fact]
    public void LinePrompts_SayWhoIsInThePicture()
    {
        foreach (var p in new[] { ReadingPrompts.Line("pr", "", "sc", cast: Alone), ReadingPrompts.Picture("sc", cast: Alone) })
        {
            Assert.Contains("Only one person is in this picture: the woman. Describe only her; every hand you describe is hers.", p);
            Assert.DoesNotContain("whose body part", p);
            Assert.DoesNotContain("the man", p);
            Assert.Contains("say woman, never girl", p);
            Assert.DoesNotContain("@", p);
        }
        Assert.Contains("The people in this picture are women only (two women).", ReadingPrompts.Picture("sc", cast: Women));
        var men = ReadingPrompts.Picture("sc", cast: WithMen);
        Assert.Contains("People in this picture: one woman, one man.", men);
        Assert.Contains("(the woman's, the man's)", men);
        var unknown = ReadingPrompts.Picture("sc");
        Assert.DoesNotContain("People in this picture", unknown);
        Assert.DoesNotContain("(the woman's, the man's)", unknown);   // 모르면 남자를 예로 들지 않는다
        Assert.Contains("make clear whose body part, clothing or action each detail is.", unknown);
        Assert.Contains("toward the camera or the viewer", ReadingPrompts.Line("pr", "", "sc"));
        Assert.DoesNotContain("the person watching", ReadingPrompts.Line("pr", "", "sc"));
    }

    [Fact]
    public void PagePrompt_SaysWhoIsInThePicture()
    {
        var hints = new TagHintGroups(new[] { "one woman" }, new[] { "large breasts" }, Array.Empty<string>(), new[] { "bed" }) { Cast = Alone };
        var page = ReadingPrompts.Page(hints);
        Assert.Contains("people: one woman\nOnly one person is in this picture: the woman.", page);
        Assert.DoesNotContain("about the man", page);
        Assert.DoesNotContain("@", page);
    }

    /// <summary>JoyCaption: 혼자면 배운 옵션 꼴("you must refer to them as ..."), 남자가 있을 때만 지금 줄, 모르면 둘 다 있다고 전제하지 않는다.</summary>
    [Fact]
    public void CaptionPrompts_NameOnlyThePeopleThere()
    {
        foreach (var p in new[] { ReadingPrompts.Caption(cast: Alone), ReadingPrompts.CaptionLine(Alone) })
        {
            Assert.Contains("If there is a person/character in the image you must refer to them as the woman.", p);
            Assert.Contains("She is the only person in the image; never call her a girl, and do not mention her age.", p);
            Assert.DoesNotContain("the man", p);
            Assert.DoesNotContain("@", p);
        }
        Assert.Contains("there are only women in the image", ReadingPrompts.Caption(cast: Women));
        Assert.Contains(OldPeople, ReadingPrompts.Caption(cast: WithMen));
        Assert.Contains(OldPeople, ReadingPrompts.CaptionLine(WithMen));
        foreach (var p in new[] { ReadingPrompts.Caption(), ReadingPrompts.CaptionLine() })
        {
            Assert.Contains("Refer to each person as a woman or a man; never call anyone a girl or a boy, and do not mention anyone's age.", p);
            Assert.DoesNotContain("the woman and the man", p);
        }
    }

    [Fact]
    public void FixPrompt_SaysWhoIsInThePicture()
    {
        var issues = LineIssues.Of("She lies on her back, not moving.");
        Assert.Contains("Only one person is in this picture: the woman.", ReadingPrompts.Fix("sc", "She lies on her back, not moving.", issues, SceneLength.Short, false, Alone));
        Assert.DoesNotContain("Only one person", ReadingPrompts.Fix("sc", "She lies on her back, not moving.", issues, SceneLength.Short, false));
    }

    /// <summary>설계 D: "모든 손이 어디에" 하고 물으면 손을 지어낸다 — 보이는 손만, 한 사람에 둘.</summary>
    [Fact]
    public void Prompts_AskOnlyForVisibleHands()
    {
        foreach (var p in new[] { ReadingPrompts.Line("pr", "", "sc"), ReadingPrompts.Picture("sc") })
        {
            Assert.Contains("where each visible hand is and what it touches (each person has only two hands; leave out hands you cannot see)", p);
            Assert.DoesNotContain("exactly where each hand is", p);
        }
        Assert.Contains("where their hands are (only hands you can see; each person has two)", ReadingPrompts.Page(null, size: SceneLength.Short));
        Assert.Contains("where their hands are and what they touch (only hands you can see; each person has two)", ReadingPrompts.Page(null));
    }

    /// <summary>설계 D: 벌어진 구멍은 겉에서 본 입구 모양만 — 안쪽을 말하면 몸속 보기가 된다.</summary>
    [Fact]
    public void DescribePrompts_KeepOpenHolesToTheirOutside()
    {
        const string outside = "If a hole is open (gaping or held open), describe only how its opening looks from the outside, not what is inside it.";
        foreach (var p in new[] { ReadingPrompts.Page(null), ReadingPrompts.Caption(), ReadingPrompts.CaptionLine(), ReadingPrompts.Line("pr", "", "sc"), ReadingPrompts.Picture("sc") })
            Assert.Contains(outside, p);
    }
}
