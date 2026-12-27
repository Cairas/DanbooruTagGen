using DanbooruTagGen.Core.Workbench;
using DanbooruTagGen.Core.Workbench.Reading;

namespace DanbooruTagGen.Tests.Reading;

/// <summary>장면 문장 길이(설계 2026-12-27 N): 사용자가 본 "고치면 글이 너무 짧다 · 그림을 60%쯤만 따른다".
/// 짧게는 예전 질문 그대로(견주기), 자세히 · 아주 자세히는 더 길게, 구도 → 자세 → 다른 사람 → 손 → 옷 → 장소 차례로 위치 말과 함께 묻는다.
/// 고치기는 길이를 지키게 묻고, 많이 짧아진 답은 받지 않고 그 수를 짚어 다시 묻는다.</summary>
public class SceneLengthTests
{
    // 사용자(2026-12-27 O): "자세히에서 구도랑 신체 부분을 좀 세세하게 나누어서" — 구도는 프레임이 몸을 자르는 곳 · 카메라 높이까지, 자세는 부위마다.
    private const string Frame = "First the composition: how the picture is framed (close-up, upper body, cowboy shot, full body or a wide view) and where the frame cuts her body, " +
        "the camera angle and height (eye level, from above, from below, from behind or from the side), and where she is in the picture (left, center or right, near or far).";
    private const string Position = "then her pose part by part: her overall position (standing, sitting, kneeling, squatting, on all fours, lying on her back, front or side, bent over); ";
    private const string Facing = "which way her chest and hips face (toward the camera, away from it, or to the side); ";
    private const string Limbs = "where each arm is and how it bends; where each leg is (straight, bent, spread apart, crossed or raised) and what holds up her weight";
    private const string Body = Position + Facing + "whether she leans forward or arches her back; how her head is turned or tilted and where she looks; " + Limbs;
    private const string Others = "Then give each other person who is in the picture a sentence of their own: where they are in the picture and in relation to her, how their body is placed, and what they do to her.";
    private const string Places = "say where things are in the picture (left, right, center, foreground, background)";
    private const string ShotType = "Mention whether the image depicts an extreme close-up, close-up, medium close-up, medium shot, cowboy shot, medium wide shot, wide shot, or extreme wide shot.";
    private const string Vantage = "Explicitly specify the vantage height (eye-level, low-angle worm’s-eye, bird’s-eye, drone, rooftop, etc.).";

    [Fact]
    public void Sizes_ShortIsTheOldLength_DefaultIsDetailed()
    {
        Assert.Equal(SceneLength.Detailed, SceneLengths.Default);
        Assert.Equal((60, 50, 80, "2 or 3"), (SceneLength.Short.Words(story: false), SceneLength.Short.Words(story: true), SceneLength.Short.MostWords(), SceneLength.Short.Sentences()));
        Assert.Equal((120, 110, 140, "4 to 6"), (SceneLength.Detailed.Words(false), SceneLength.Detailed.Words(true), SceneLength.Detailed.MostWords(), SceneLength.Detailed.Sentences()));
        Assert.Equal((170, 160, 190, "5 to 8"), (SceneLength.Full.Words(false), SceneLength.Full.Words(true), SceneLength.Full.MostWords(), SceneLength.Full.Sentences()));
        // 문장마다 25낱말 — 가장 많은 문장 수로 한도를 다 쓸 수 있다
        foreach (var size in new[] { SceneLength.Detailed, SceneLength.Full })
            Assert.True(int.Parse(size.Sentences().Split(' ')[^1]) * ReadingPrompts.SentenceWords >= size.Words(story: false));
        Assert.Equal(SceneLength.Detailed, SceneLengths.Known((SceneLength)7));   // 설정 파일의 모르는 값
        Assert.Equal(SceneLength.Full, SceneLengths.Known(SceneLength.Full));
    }

    [Fact]
    public void ShortPrompts_AreTheOldOnes()
    {
        foreach (var ask in new[] { ReadingPrompts.Picture("scene", "office", size: SceneLength.Short), ReadingPrompts.Line("p", "", "scene", "office", size: SceneLength.Short) })
        {
            Assert.Contains("2 or 3 short English sentences (each at most 25 words", ask);
            Assert.Contains("Use plain, concrete words.", ask);
            Assert.DoesNotContain("how the picture is framed", ask);
            Assert.DoesNotContain("sentence of their own", ask);
            Assert.DoesNotContain("foreground", ask);
        }
        Assert.Contains("First who she is and what she is doing and their pose, with everyone in the picture", ReadingPrompts.Picture("scene", size: SceneLength.Short));
        Assert.Contains("First what she is doing and her pose and where everyone's bodies are", ReadingPrompts.Line("p", "", "scene", size: SceneLength.Short));
        Assert.DoesNotContain("cowboy shot", ReadingPrompts.CaptionLine(size: SceneLength.Short));
        Assert.Contains("within 60 words, in English, as 2 or 3 short sentences", ReadingPrompts.CaptionLine(size: SceneLength.Short));
        Assert.DoesNotContain("vantage", ReadingPrompts.Caption(size: SceneLength.Short));
        Assert.DoesNotContain("which way they face", ReadingPrompts.Page(null, size: SceneLength.Short));
        foreach (var ask in new[] { ReadingPrompts.Page(null, size: SceneLength.Short), ReadingPrompts.Caption(size: SceneLength.Short), ReadingPrompts.CaptionLine(size: SceneLength.Short),
                     ReadingPrompts.Picture("scene", size: SceneLength.Short), ReadingPrompts.Line("p", "", "scene", size: SceneLength.Short) })
            Assert.DoesNotContain("part by part", ask);
        Assert.Equal("this picture's scene, as 2 or 3 short sentences of at most 60 words in total", ReadingPrompts.SceneRequest(story: false, SceneLength.Short));
    }

    [Fact]
    public void DetailedPicture_FramesFirst_ThenBody_OthersHandsClothesPlace()
    {
        var ask = ReadingPrompts.Picture("scene", "office");
        Assert.Contains("4 to 6 short English sentences (each at most 25 words, at most 120 words in total) telling an image generator what to draw, in this order.", ask);
        Assert.Contains(Frame + " Next, who she is and what she is doing, " + Body + ". " + Others, ask);
        Assert.Contains("Then where each visible hand is and what it touches (each person has only two hands; leave out hands you cannot see).", ask);
        Assert.Contains("and how undressed she is, her expression, and notable props. Last, the place: what is around her, in front of her and behind her.", ask);
        Assert.Contains("Use plain, concrete words, and " + Places + ".", ask);
        Assert.Contains("Mention only people, objects and actions that the picture description shows.", ask);
        Assert.Contains("Already in the prompt as tags: office.", ask);
        Assert.Contains("Do not say what is absent", ask);
        Assert.Equal(1, Count(ask, "Mention only people"));

        var full = ReadingPrompts.Picture("scene", size: SceneLength.Full);
        Assert.Contains("5 to 8 short English sentences (each at most 25 words, at most 170 words in total)", full);
        Assert.Contains(Frame, full);
        Assert.Contains("this picture's scene, as 5 to 8 short sentences of at most 160 words in total", ReadingPrompts.SceneRequest(story: true, SceneLength.Full));
    }

    [Fact]
    public void DetailedLine_SameOrder_ForTheStory()
    {
        var ask = ReadingPrompts.Line("premise", "", "scene", "office");
        Assert.Contains("if true: 4 to 6 short English sentences (each at most 25 words, at most 110 words in total) telling an image generator what to draw for this moment, in this order.", ask);
        Assert.Contains(Frame + " Next, what she is doing, " + Body + ". " + Others, ask);
        Assert.Contains("notable props and where they are, and anything she does toward the camera or the viewer. Last, the place", ask);
        Assert.Contains("the premise and the tags do not add anyone to this picture", ask);
        Assert.Contains("If false: empty string", ask);
    }

    /// <summary>켜진 축이 고르는 칸은 문장에서 뺀다 — 구도 축이면 구도 · 그림 속 자리, 자세 · 체위 축이면 몸 놓임(한 줄에 자세가 둘이 된다).</summary>
    [Fact]
    public void Detailed_LeavesOutWhatTheAxesChoose()
    {
        // 시점 축: 구도 · 그림 속 자리에 더해 카메라 쪽 몸 방향과 시선도 뺀다(태그 사전에서 looking at viewer · looking back은 시점 칸)
        var camera = ReadingPrompts.Picture("scene", elsewhere: Elsewhere.Viewpoint);
        Assert.DoesNotContain("the composition", camera);
        Assert.DoesNotContain("foreground", camera);
        Assert.DoesNotContain("chest and hips", camera);
        Assert.DoesNotContain("where she looks", camera);
        Assert.Contains("First who she is and what she is doing, " + Position + "whether she leans forward or arches her back; how her head is turned or tilted; " + Limbs + ".", camera);
        Assert.Contains("a sentence of their own: where they are in relation to her, how their body is placed, and what they do to her.", camera);
        Assert.Contains("Use plain, concrete words, and say where things are in relation to her.", camera);
        Assert.Contains("Do not describe the camera angle or framing; it is chosen separately.", camera);

        foreach (var axis in new[] { Elsewhere.Pose, Elsewhere.Position })
        {
            var posed = ReadingPrompts.Line("p", "", "scene", elsewhere: axis);
            Assert.DoesNotContain("part by part", posed);
            Assert.DoesNotContain("how their body is placed", posed);
            Assert.Contains("Next, what she is doing. Then give each other person who is in the picture a sentence of their own: where they are in the picture and in relation to her and what they do to her.", posed);
        }
        // 표정 축은 얼굴만 — 시선은 그대로 묻는다
        var noFace = ReadingPrompts.Picture("scene", elsewhere: Elsewhere.Expression);
        Assert.Contains("and how undressed she is, and notable props.", noFace);
        Assert.Contains(Body, noFace);

        // 혼자인 그림: 다른 사람 문장을 꺼내지 않는다(예로 든 사람을 지어낸다 — 설계 2026-12-25 D)
        var alone = ReadingPrompts.Picture("scene", cast: PictureCast.Of(TagJudgeTests.Image("a", ("1girl", .95f), ("solo", .9f))));
        Assert.DoesNotContain("sentence of their own", alone);
        Assert.Contains(Body + ". Then where each visible hand is", alone);
    }

    [Fact]
    public void DetailedCaptions_AskForTheShotAndWhereEveryoneIs()
    {
        var line = ReadingPrompts.CaptionLine();
        Assert.Contains("Write a descriptive caption for this image in a formal tone within 120 words, in English, as 4 to 6 short sentences in one paragraph", line);
        Assert.Contains(ShotType + "\nFirst describe the camera angle, where each person is in the picture and where the frame cuts their bodies, " +
                        "then what each visible person is doing and their pose part by part (the overall position, which way the chest and hips face, how the head is turned and where they look, where each arm and each leg is), " +
                        "then where their hands are and what they touch", line);
        Assert.Contains("then the main objects and the place, with what is in the foreground and the background.", line);
        Assert.Contains("within 170 words", ReadingPrompts.CaptionLine(size: SceneLength.Full));

        var long_ = ReadingPrompts.Caption();
        Assert.Contains("the camera angle and framing.\n" + ShotType + " " + Vantage + " Say where each person is in the picture and where the frame cuts their body. " +
                        "For each person, describe the pose part by part: the overall position, which way the chest and hips face, any lean or arch of the back, " +
                        "how the head is turned and where they look, where each arm is and how it bends, where each leg is, and what holds up their weight.\nIf it is a manga page", long_);

        var page = ReadingPrompts.Page(null);
        Assert.Contains("about 150 to 250 words: the composition first (how the picture is framed, where the frame cuts the bodies, the camera angle and height, and where each visible person is in the picture); " +
                        "then for each person what they are doing and their pose part by part (overall position; which way the chest and hips face; any lean or arch of the back; how the head is turned and where they look; " +
                        "where each arm is and how it bends; where each leg is and what holds up their weight); " +
                        "where their hands are and what they touch (only hands you can see; each person has two) and where the people touch each other;", page);
        Assert.Contains("accessories, objects, the place and the background, with what is in front and behind.", page);
        Assert.Contains("about 80 to 150 words", ReadingPrompts.Page(null, size: SceneLength.Short));
        Assert.Equal(ReadingPrompts.Page(null, textOnly: true), ReadingPrompts.Page(null, textOnly: true, size: SceneLength.Short));
    }

    /// <summary>JoyCaption만의 카드 문장도 켜진 축이 고르는 칸은 쓰지 않는다 — Qwen 문장과 같은 규칙(전에는 축을 몰라 시점 축이 있어도 카메라 각도 · 샷 종류를 물었다).</summary>
    [Fact]
    public void CaptionLine_LeavesOutWhatTheAxesChoose()
    {
        var camera = ReadingPrompts.CaptionLine(elsewhere: Elsewhere.Viewpoint);
        Assert.DoesNotContain(ShotType, camera);
        Assert.DoesNotContain("camera angle,", camera);
        Assert.DoesNotContain("where they look", camera);
        Assert.DoesNotContain("chest and hips", camera);
        Assert.Contains("First describe what each visible person is doing and their pose part by part (the overall position, how the head is turned, where each arm and each leg is), then where their hands are", camera);
        Assert.Contains("then the main objects and the place, with what is in front of them and behind them.", camera);
        Assert.Contains("Do not describe the camera angle or framing; it is chosen separately.", camera);

        foreach (var axis in new[] { Elsewhere.Pose, Elsewhere.Position })
        {
            var posed = ReadingPrompts.CaptionLine(elsewhere: axis);
            Assert.DoesNotContain("part by part", posed);
            Assert.Contains(ShotType, posed);
            Assert.Contains("then what each visible person is doing, then where their hands are", posed);
        }
        Assert.Contains("Do not describe her facial expression; it is chosen separately.", ReadingPrompts.CaptionLine(elsewhere: Elsewhere.Expression));
        Assert.Contains("Do not name the sex position; it is chosen separately.", ReadingPrompts.CaptionLine(elsewhere: Elsewhere.Position));

        // 짧게(예전 차례): 시점 축이면 끝의 카메라 각도만 뺀다
        var shortCamera = ReadingPrompts.CaptionLine(size: SceneLength.Short, elsewhere: Elsewhere.Viewpoint);
        Assert.Contains("then their clothing as it is seen and how undressed they are, the main objects and the place.", shortCamera);
        Assert.DoesNotContain("camera angle.", shortCamera.Replace("camera angle or framing", ""));
        Assert.Equal(ReadingPrompts.CaptionLine(size: SceneLength.Short), ReadingPrompts.CaptionLine(size: SceneLength.Short, elsewhere: Elsewhere.None));
        Assert.DoesNotContain("; it is chosen separately", ReadingPrompts.CaptionLine());
    }

    [Fact]
    public async Task CaptionLineAsync_UsesTheAxes()
    {
        var joy = new ScriptedChat(new ChatReply("A woman kneels on the bed.", "stop"));
        await new SentenceReading(joy) { Elsewhere = Elsewhere.Viewpoint }.CaptionLineAsync([1], again: false, CancellationToken.None);
        Assert.Contains("Do not describe the camera angle or framing", joy.Asks[0].User);
    }

    // 추측 말("seems") 하나 — 25낱말
    private const string Seems = "She kneels on the bed by the window and seems to smile at the camera while her hands rest on her knees in the light.";

    [Fact]
    public void FixPrompts_KeepTheLength_UnlessTooLong()
    {
        var issues = LineIssues.Of(Seems);
        var fix = ReadingPrompts.Fix("scene", Seems, issues, SceneLength.Detailed, story: false);
        Assert.Contains("Keep the text about as long as it is now (about 25 words): where you take something out, use those words to say more exactly what the picture shows there. " +
                        "Write 4 to 6 short English sentences (each at most 25 words, at most 120 words in total) in plain, concrete words.", fix);
        Assert.Contains("at most 50 words in total", ReadingPrompts.Fix("scene", Seems, issues, SceneLength.Short, story: true));

        var longText = string.Join(' ', Enumerable.Repeat("word", 141));
        var cut = ReadingPrompts.Fix("scene", longText, LineProblems.Of(longText, null, null), SceneLength.Detailed, story: false);
        Assert.Contains("- It is too long (141 words).", cut);
        Assert.DoesNotContain("Keep the text about as long", cut);

        Assert.Contains("so the text stays about as long (about 25 words).", ReadingPrompts.DropMan("scene", Seems, SceneLength.Detailed, story: false));
        Assert.Equal("\nYour last answer was too short (12 words). Write about 25 words: keep every detail of the text that the picture shows, and describe what is there instead of leaving parts out.",
            ReadingPrompts.Longer(12, 25));
    }

    [Fact]
    public void TooLong_FollowsTheLength()
    {
        string Words(int n) => string.Join(' ', Enumerable.Repeat("word", n));
        Assert.False(LineProblems.Of(Words(140), null, null).TooLong);
        Assert.True(LineProblems.Of(Words(141), null, null).TooLong);
        Assert.True(LineProblems.Of(Words(81), null, null, SceneLength.Short).TooLong);
        Assert.False(LineProblems.Of(Words(190), null, null, SceneLength.Full).TooLong);
        Assert.True(LineProblems.Of(Words(191), null, null, SceneLength.Full).TooLong);

        var image = TagJudgeTests.Image("a");
        Assert.Empty(PictureLineCheck.Find([(image, Words(140))]));
        Assert.Contains(PictureLineCheck.TooLong, PictureLineCheck.Find([(image, Words(141))])[image.Id]);
        Assert.Contains(PictureLineCheck.TooLong, PictureLineCheck.Find([(image, Words(81))], SceneLength.Short)[image.Id]);
    }

    private static PageNote Note() => new("p", "p", new ImageReading { Scene = "a woman kneels on a bed by a window" });

    [Fact]
    public async Task Reading_AsksForTheChosenLength_WithRoomForIt()
    {
        var reply = ScriptedChat.Ok("""{"nude_or_sex":true,"line":"A woman kneels","line_ko":"여자"}""");
        foreach (var (size, words, picture, story, caption) in new[] { (SceneLength.Short, 60, 520, 400, 400), (SceneLength.Detailed, 120, 880, 760, 700), (SceneLength.Full, 170, 1180, 1060, 950) })
        {
            var chat = new ScriptedChat(reply);
            var reader = new SentenceReading(chat) { Size = size };
            await reader.PictureLinesAsync([Note()], null, CancellationToken.None);
            await reader.LineAsync("premise", Note(), CancellationToken.None);
            Assert.Equal((picture, story), (chat.Asks[0].MaxTokens, chat.Asks[1].MaxTokens));
            Assert.Contains($"at most {words} words in total", chat.Asks[0].User);
            Assert.Contains($"at most {words - 10} words in total", chat.Asks[1].User);

            var joy = new ScriptedChat(new ChatReply("A woman kneels on the bed.", "stop"));
            await new SentenceReading(joy) { Size = size }.CaptionLineAsync([1], again: false, CancellationToken.None);
            Assert.Equal(caption, joy.Asks[0].MaxTokens);
            Assert.Contains($"within {words} words", joy.Asks[0].User);
        }
        Assert.Equal(SceneLength.Detailed, new SentenceReading(new ScriptedChat(reply)).Size);
    }

    /// <summary>JoyCaption 긴 묘사: 자세히부터는 자세를 부위마다 더 물어 글이 길다 — 잘리지 않게 한도를 올린다(짧게는 예전 그대로).</summary>
    [Fact]
    public async Task Describe_HasRoomForTheLongerDescription()
    {
        foreach (var (size, tokens) in new[] { (SceneLength.Short, 700), (SceneLength.Detailed, 900), (SceneLength.Full, 900) })
        {
            var joy = new ScriptedChat(new ChatReply("A woman kneels on the bed.", "stop"));
            await new SentenceReading(joy) { Size = size }.DescribeAsync([1], CancellationToken.None);
            Assert.Equal(tokens, joy.Asks[0].MaxTokens);
        }
    }

    // 고친 답: 23낱말(받음), 19낱말(예전 60%면 받았다 — 이제 85%에 못 미쳐 짧다)
    private const string Kept = "She kneels on the bed by the window and smiles at the camera while her hands rest on her knees in the light.";
    private const string Shrunk = "She kneels on the bed by the window and smiles at the camera with her hands on her knees.";

    private static ScriptedChat FixChat(Func<ChatAsk, string> line) => new((ask, _) => ask.User.Contains("Translate", StringComparison.Ordinal)
        ? ScriptedChat.Ok("""{"korean": "뜻"}""") : ScriptedChat.Ok($$"""{"line": "{{line(ask)}}"}"""));

    /// <summary>사용자가 본 "문제를 고치면 글이 너무 짧다"(2026-12-27): 낱말 몇 개만 고치는데 처음의 60%만 되면 받았다. 이제 85% — 짧으면 그 수를 짚어 다시 묻는다.</summary>
    [Fact]
    public async Task FixProblems_RefusesAShrunkAnswer_AndAsksForTheLength()
    {
        var problems = LineProblems.Of(Seems, null, null);
        var chat = FixChat(ask => ask.User.Contains("too short", StringComparison.Ordinal) ? Kept : Shrunk);
        var got = await new SentenceReading(chat).FixProblemsAsync(Note(), Seems, problems, null, story: false, null, CancellationToken.None);
        Assert.Equal(LineFinish.En(Kept), got?.Line?.En);
        var fixes = chat.Asks.Where(a => a.User.Contains("Problems:", StringComparison.Ordinal)).ToList();
        Assert.Equal(2, fixes.Count);
        Assert.DoesNotContain("too short", fixes[0].User);
        Assert.Contains("Your last answer was too short (19 words). Write about 25 words", fixes[1].User);
        Assert.Equal(0.6, fixes[1].Temperature);

        // 끝내 짧게만 오면 문제를 줄인 답 가운데 가장 긴 것을 쓰고 줄었다고 알린다 — 문제를 그대로 남기는 것보다 낫다(화면 점검에서 본 '3번 물음 · 너무 짧아짐')
        const string shorter = "She kneels on the bed by the window and smiles at the camera.";   // 12낱말
        int n = 0;
        var stuck = FixChat(_ => n++ == 1 ? Shrunk : shorter);
        var shrank = await new SentenceReading(stuck).FixProblemsAsync(Note(), Seems, problems, null, false, null, CancellationToken.None);
        Assert.Equal(LineFinish.En(Shrunk), shrank?.Line?.En);
        Assert.False(shrank?.Left.Any);
        Assert.Equal((25, 19), shrank?.Shrunk);
        Assert.Equal(3, stuck.Asks.Count(a => a.User.Contains("Problems:", StringComparison.Ordinal)));

        // 짧은데 문제도 그대로이거나, 받는 하한(22낱말)의 60%(14낱말)보다 짧으면 쓰지 않는다
        foreach (var reply in new[] { "She seems to kneel on the bed by the window and smiles at the camera.", shorter })
        {
            var still = FixChat(_ => reply);
            var none = await new SentenceReading(still).FixProblemsAsync(Note(), Seems, problems, null, false, null, CancellationToken.None);
            Assert.Null(none?.Line);
            Assert.Equal(FixMiss.Short, none?.Miss);
        }
        Assert.Equal(0.6, SentenceReading.ShrunkShare);
        Assert.Null(got?.Shrunk);   // 길게 받았으면 줄었다고 하지 않는다
    }

    /// <summary>남자 · 그림에 없는 곳 · 넘는 손처럼 빼라고 한 문제가 있으면 덜 엄하게(70%), 너무 길어 줄이라고 했으면 고를 길이의 80%.</summary>
    [Fact]
    public async Task FixProblems_CutsAndTrims_HaveTheirOwnFloor()
    {
        const string man = "She kneels on the bed by the window while his hand holds her hip and she smiles at the camera with her hands on her knees.";   // 26낱말
        const string without = "She kneels on the bed by the window and smiles at the camera with both hands resting on her knees.";                       // 20낱말(77%)
        var image = TagJudgeTests.Image("a", ("1girl", .95f), ("solo", .9f));
        var chat = FixChat(_ => without);
        var got = await new SentenceReading(chat).FixProblemsAsync(Note(), man, LineProblems.Of(man, image, null), image, false, null, CancellationToken.None);
        Assert.Equal(LineFinish.En(without), got?.Line?.En);

        var longText = string.Join(' ', Enumerable.Repeat("She kneels on the bed.", 30));   // 150낱말
        string Sentence(int n) => string.Join(' ', Enumerable.Repeat("She kneels on the soft bed by the window.", n));   // 9낱말씩
        var trimmed = FixChat(ask => ask.User.Contains("too short", StringComparison.Ordinal) ? Sentence(11) : Sentence(7));   // 63 → 99(고를 길이 120의 80% = 96 이상)
        var cut = await new SentenceReading(trimmed).FixProblemsAsync(Note(), longText, LineProblems.Of(longText, null, null), null, false, null, CancellationToken.None);
        Assert.Equal(99, cut?.Line?.En.Split(' ').Length);
        Assert.Contains("Your last answer was too short (63 words). Write about 120 words", trimmed.Asks.Where(a => a.User.Contains("Problems:", StringComparison.Ordinal)).ElementAt(1).User);
    }

    [Fact]
    public async Task Mend_RefusesAShrunkAnswer()
    {
        var chat = FixChat(ask => ask.User.Contains("too short", StringComparison.Ordinal) ? Kept : Shrunk);
        var got = await new SentenceReading(chat) { Mend = IssueKinds.All }.MendAsync(Note(), new SceneLine(true, Seems, ""), false, CancellationToken.None);
        Assert.Equal(LineFinish.En(Kept), got?.En);
        Assert.Contains("too short (19 words)", chat.Asks.Where(a => a.User.Contains("Problems:", StringComparison.Ordinal)).Last().User);
    }

    private static int Count(string text, string part) => (text.Length - text.Replace(part, "", StringComparison.Ordinal).Length) / part.Length;
}
