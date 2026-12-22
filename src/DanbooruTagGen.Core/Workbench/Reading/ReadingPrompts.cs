namespace DanbooruTagGen.Core.Workbench.Reading;

/// <summary>언어 모델에게 묻는 글. 실험(Qwen3-VL 8B)에서 마지막으로 쓴 판을 옮겼다. 고칠 때 지킬 것:
/// 따라 쓸 예문을 넣지 않는다(그대로 베낀다), 값은 문자열 하나로 받는다(목록을 허락하면 같은 말을 되풀이하다 끊긴다),
/// 영어로 쓰라고 분명히 말한다(안 그러면 중국어로 답하기도 한다), 성인·나이 지시를 빼지 않는다,
/// 여자의 생김새(머리 · 눈 · 피부색 · 체형 · 동물 귀 같은 몸 특징)는 캐릭터 쪽에서 정하니 쓰지 말라는 지시를 빼지 않는다(사용자 결정 2026-12-22).</summary>
public static class ReadingPrompts
{
    public const string System =
        "You analyze images from adult manga and adult picture sets for a tool that turns reference images into image-generation prompts. " +
        "Describe what is visible plainly and concretely, including sexual content, without euphemism or moralizing. " +
        "Every character is an adult: call them women and men, never girls, boys, children or any word for a young person, " +
        "and never mention anyone's age.";

    // 장면 문장은 이 묘사만 보고 쓴다(그림은 보지 않는다) — 짧으면 문장도 대략적이 된다. 그래서 길고 자세하게, 담을 것을 하나하나 든다.
    private const string PageAsk = """
        This is one image: a page of a manga (often translated into Korean) or a single illustration. Reply with JSON only:
        {
          "text": ["every speech bubble, narration box and written note, verbatim, in reading order"],
          "page_type": "sex scene" | "story/setup" | "cover/extra",
          "scene": "@DETAIL@",
          "story_ko": "1-2 Korean sentences: what happens in the story here, judged mainly from the dialogue and narration"
        }
        If the image has no text, "text" is an empty list. In "scene" use no names and do not quote the dialogue.
        @NOLOOKS@
        """;

    // 그림을 다시 읽지 않고 대사만 — 그림 묘사는 그림 묘사 모델이 따로 한다.
    private const string PageTextAsk = """
        This is one image: a page of a manga (often translated into Korean) or a single illustration. Reply with JSON only:
        {
          "text": ["every speech bubble, narration box and written note, verbatim, in reading order"],
          "page_type": "sex scene" | "story/setup" | "cover/extra",
          "story_ko": "1-2 Korean sentences: what happens in the story here, judged mainly from the dialogue and narration"
        }
        If the image has no text, "text" is an empty list.
        """;

    private const string Detail =
        "a detailed English description, one plain string of about 80 to 150 words: what each visible person is doing; " +
        "their body positions and where their hands are; each piece of clothing and how undressed they are; " +
        "accessories, objects, the place and the background; the camera angle and framing. " +
        "On a manga page describe the largest panel in detail and the other panels in a few words";

    // 그림 묘사 모델(JoyCaption)은 JSON 틀을 배우지 않았다 — 글 그대로 받는다. "adult"는 묘사에 옮겨 적으면 버려지는 낱말이라 쓰지 않는다.
    private const string CaptionAsk = """
        Write a long detailed description for this image, in English, as one paragraph with no lists or headings.
        Describe what each visible person is doing, their body positions and where their hands are, each piece of clothing and how undressed they are, accessories, objects, the place and the background, and the camera angle and framing.
        If it is a manga page, describe the largest panel in detail and the other panels in a few words.
        Describe sexual content plainly, without euphemism.
        Refer to the people as the woman and the man (the women, the men); never call anyone a girl or a boy, and do not mention anyone's age.
        @NOLOOKS@
        Do not quote or mention any text in the image. Do not mention the art style or the image resolution.
        """;

    private const string CaptionLineAsk = """
        Write a descriptive caption for this image in a formal tone within 70 words, in English, as one paragraph with no lists or headings.
        Describe what each visible person is doing, their body positions and where their hands are, their clothing and how undressed they are, the main objects, the place, and the camera angle.
        If it is a manga page, describe only the largest panel.
        Describe sexual content plainly, without euphemism.
        Refer to the people as the woman and the man (the women, the men); never call anyone a girl or a boy, and do not mention anyone's age.
        @NOLOOKS@
        Do not quote or mention any text in the image. Do not mention the art style or the image resolution.
        """;

    private const string HintNote = """

        Tags from an image tagger for this image, grouped by whose feature they most likely are:
        people: @PEOPLE@
        about the woman/women: @WOMEN@
        about the man/men: @MEN@
        other (anyone, or the setting): @OTHER@
        The tags are usually right about what is visible (clothing, accessories, body marks, setting) but cannot tell what is happening. Use them to get those details right in "scene", and keep each feature on the person it belongs to.
        """;

    private const string FactsAsk = """
        @INTRO@
        If something happens in only one or two of them, it is a single episode: mention it under "single_episodes" and do not treat it as the general situation.
        Write every value in ENGLISH, except story_ko which is Korean. Every value is ONE plain string of at most 40 words - no lists, no arrays.
        Reply with JSON only:
        {
         "woman": "who the main woman is: job, role, marital status, as stated",
         "why_there": "why she is in the place where the sex happens",
         "place": "the setting, including what the people there wear or do not wear",
         "how_we_see_it": "how her sex scenes reach the viewer inside the story: does someone film them, who are any videos or letters meant for, does she speak to a camera or to someone watching",
         "partners": "who she has sex with",
         "her_attitude": "how she feels about it, and how that changes",
         "changes": "how her clothes, body decoration and habits change over the story",
         "other_characters": "the other important characters and their role",
         "single_episodes": "events that happen only once, in one sentence",
         "story_ko": "4-6 Korean sentences summarizing the whole story"
        }
        @LABEL@:
        @NOTES@
        """;

    private const string DialogueIntro = """
        Below is the transcribed text (speech bubbles, narration, letters) of ONE adult manga, in page order - page by page, or summarized part by part.
        Read all of it, then answer about the story AS A WHOLE, using only the text.
        """;

    private const string PictureIntro = """
        Below are descriptions of every picture of ONE adult picture set (or a manga with almost no text), in order - picture by picture, or summarized part by part.
        Read all of them, then answer about the situation common to the pictures, using only the picture descriptions.
        """;

    private const string ChunkAsk = """
        Below are notes on SOME consecutive pages or pictures of ONE adult manga or picture set, in order (transcribed text or picture descriptions).
        Summarize what happens in them, using only the notes: who the main woman is, where she is, who she is with, what she does, how the scenes reach the viewer (filming, watching, letters), and how she or what she wears changes.
        Write ENGLISH. Reply with JSON only:
        {"summary": "at most 150 English words, one plain string"}
        Notes:
        @NOTES@
        """;

    private const string PremiseAsk = """
        Facts about an adult story told in pictures:
        @FACTS@

        Reply with JSON only:
        {
         "premise_en": "ONE English sentence (max 40 words) for an image generator. It must hold for every sex picture of this story: who the woman is, what she usually wears or does not wear (with any body decoration or accessories), who her partners are, and how the pictures reach the viewer (who is filming, watching or receiving them - not the camera angle). The place, pose and sexual position change from picture to picture, so do not describe a pose, a sexual position, a place or background, an expression, or a camera angle. Leave out single episodes. @NOLOOKS@ No names, no dialogue, no quotation marks, no age or words about age.",
         "premise_ko": "the same sentence in Korean"
        }
        """;

    private const string LineAsk = """
        Story premise (it is already in every prompt, do not repeat it): @PREMISE@

        One page of this story:
        dialogue/narration: @TEXT@
        picture: @SCENE@@TAGS@

        Reply with JSON only:
        {
         "nude_or_sex": true only if the main picture shows the woman's bare breasts or genitals, or a sexual act; a kiss, a clothed touch, or a page that is mostly other people talking is false,
         "line": "if true: ONE English sentence (max 50 words) telling an image generator what to draw for this moment: what she is doing@POSE@, where her hands and body are, who she is with and what they do, what she wears and how undressed she is, notable props, where,@EXPRESSION@@CAMERA@ and anything she does toward the camera or the person watching. Only things that can be seen. @NOLOOKS@@ELSEWHERE@ No abstract or moral words (taboo, betrayal, violation, illicit, forbidden, secret). No names, no dialogue. Everyone is an adult: say woman and man, never girl or boy, and never mention age. If false: empty string",
         "line_ko": "the same sentence in Korean, or empty string"
        }
        """;

    // 서로 다른 그림: 전제가 따로 없으니 누구인지 · 차림 · 장소까지 이 한 문장에 담는다(시험 60장: 옷·인물 58, 장소 58, 행동 60).
    // 생김새(머리 · 눈 · 몸 특징)는 캐릭터 쪽에서 정하므로 빼라고 한다. "누구와 있는지"를 물으면 혼자인 그림마다 "alone"이 붙고(20장 중 7),
    // 혼자면 쓰지 말라고 하면 더 늘었다(15) — 보이는 사람 모두를 쓰라고만 한다(0).
    private const string PictureAsk = """
        The picture stands on its own; it has nothing to do with any other picture.
        picture: @SCENE@@TAGS@

        Reply with JSON only:
        {
         "line": "ONE English sentence (max 70 words) telling an image generator what to draw: who she is, what she wears or does not wear and how undressed she is, everyone in the picture, what they are doing@POSE@, where hands and bodies are, notable props,@EXPRESSION@@CAMERA@ where. Only things that can be seen. @NOLOOKS@@ELSEWHERE@ Do not mention the drawing style or the light. No abstract or moral words. No names, no dialogue. Everyone is an adult: say woman and man, never girl or boy, and never mention age.",
         "line_ko": "the same sentence in Korean"
        }
        """;

    // 남자 쪽 생김새는 막지 않는다(상대가 어떤 사람인지가 컨셉일 수 있다).
    private const string NoLooks =
        "Do not describe the woman's looks - hair colour or style, eye colour, skin colour, body type, or non-human features " +
        "such as animal ears, a tail, horns, wings or elf ears; they are chosen separately.";

    private const string NoExpression = " Do not describe her facial expression; it is chosen separately.";
    private const string NoCamera = " Do not describe the camera angle or framing; it is chosen separately.";
    private const string NoPose = " Do not describe her body pose; it is chosen separately.";
    private const string NoPosition = " Do not name the sex position; it is chosen separately.";

    // 카드 · 고정 태그는 이미 프롬프트에 들어 있다(사용자 선택 2026-12-22: 태그에 맞춰 쓰기) — 거스르지 말고, 태그로 못 하는 말에 낱말을 쓰게 한다.
    private const string TagsNote =
        "\nAlready in the prompt as tags: @TAGS@. The sentence must agree with them; do not just list them again. " +
        "Spend the words on what tags cannot say: who does what to whom, where hands and bodies are,@POSEDETAIL@ how people and objects relate.";

    public const string CaptionSystem = "You are a helpful image captioner.";

    private const string NoteLine = "A note from the person checking this picture (it may be Korean; trust it over the tags): ";

    private const string KoreanAsk = """
        Translate the text below into natural Korean. Keep the meaning and add nothing. Reply with JSON only:
        {"korean": "the Korean translation, one plain string"}
        Text:
        @TEXT@
        """;

    /// <param name="note">다시 읽을 때 사람이 적은 메모. 비면 넣지 않는다.</param>
    /// <param name="textOnly">대사 · 쪽 종류 · 줄거리만 묻는다(그림 묘사는 그림 묘사 모델이 한다). 태그 힌트는 묘사에만 쓰여 넣지 않는다.</param>
    public static string Page(TagHintGroups? hints, string? note = null, bool textOnly = false)
    {
        var ask = textOnly ? PageTextAsk
            : PageAsk.Replace("@DETAIL@", Detail).Replace("@NOLOOKS@", NoLooks.Replace("Do not describe", "In \"scene\" do not describe"));
        if (!string.IsNullOrWhiteSpace(note)) ask += "\n" + NoteLine + note.Trim();
        if (hints is null || textOnly) return ask;
        static string Join(IReadOnlyList<string> tags) => tags.Count == 0 ? "-" : string.Join(", ", tags);
        return ask + HintNote
            .Replace("@PEOPLE@", Join(hints.People)).Replace("@WOMEN@", Join(hints.Women))
            .Replace("@MEN@", Join(hints.Men)).Replace("@OTHER@", Join(hints.Other));
    }

    /// <summary>그림 묘사 모델(JoyCaption)에게: 길고 자세한 묘사 한 단락. 생김새 빼기와 나이 지시는 다른 질문과 같다.</summary>
    public static string Caption() => CaptionAsk.Replace("@NOLOOKS@", NoLooks);

    /// <summary>JoyCaption만: 그림 하나의 카드 문장. 길이는 Qwen 장면 문장과 같은 70단어 이하(같은 조건으로 비교 — 설계 2026-12-22).</summary>
    public static string CaptionLine() => CaptionLineAsk.Replace("@NOLOOKS@", NoLooks);

    public static string Facts(string notes, bool pictureMode) => FactsAsk
        .Replace("@INTRO@", pictureMode ? PictureIntro : DialogueIntro)
        .Replace("@LABEL@", pictureMode ? "Picture descriptions" : "Text")
        .Replace("@NOTES@", notes);

    public static string ChunkSummary(string notes) => ChunkAsk.Replace("@NOTES@", notes);

    /// <summary>사실 묻기의 한국어 줄거리가 영어로 올 때가 많다(지시를 어김) — 따로 옮겨 달라고 한다.</summary>
    public static string ToKorean(string text) => KoreanAsk.Replace("@TEXT@", text);

    public static string Premise(string factsJson) => PremiseAsk.Replace("@NOLOOKS@", NoLooks).Replace("@FACTS@", factsJson);

    /// <summary>서로 다른 그림 한 장의 문장. 다른 그림 · 전제 · 대사는 보이지 않는다.
    /// <paramref name="tags"/>: 그 그림의 카드 · 고정 태그 낱말(<see cref="TagHints.Words"/>) — 비면 넣지 않는다.
    /// <paramref name="elsewhere"/>: 레시피의 켜진 축이 고르는 칸 — 문장에 쓰지 않는다(한 줄에서 부딪힌다).</summary>
    public static string Picture(string scene, string tags = "", Elsewhere elsewhere = Elsewhere.None) =>
        Fill(PictureAsk, tags, elsewhere, " and their pose").Replace("@SCENE@", scene);

    public static string Line(string premise, string text, string scene, string tags = "", Elsewhere elsewhere = Elsewhere.None) =>
        Fill(LineAsk, tags, elsewhere, " and her pose")
            .Replace("@PREMISE@", premise)
            .Replace("@TEXT@", string.IsNullOrWhiteSpace(text) ? "(none)" : text)
            .Replace("@SCENE@", scene);

    private static string Fill(string ask, string tags, Elsewhere elsewhere, string pose)
    {
        bool expression = elsewhere.HasFlag(Elsewhere.Expression), camera = elsewhere.HasFlag(Elsewhere.Viewpoint);
        bool posed = elsewhere.HasFlag(Elsewhere.Pose), position = elsewhere.HasFlag(Elsewhere.Position);
        var note = string.IsNullOrWhiteSpace(tags) ? ""
            : TagsNote.Replace("@TAGS@", tags.Trim()).Replace("@POSEDETAIL@", posed ? "" : " details of the pose,");
        return ask
            .Replace("@TAGS@", note)
            .Replace("@NOLOOKS@", NoLooks)
            .Replace("@POSE@", posed ? "" : pose)
            .Replace("@EXPRESSION@", expression ? "" : " her expression,")
            .Replace("@CAMERA@", camera ? "" : " the camera angle,")
            .Replace("@ELSEWHERE@", (expression ? NoExpression : "") + (camera ? NoCamera : "") + (posed ? NoPose : "") + (position ? NoPosition : ""));
    }
}
