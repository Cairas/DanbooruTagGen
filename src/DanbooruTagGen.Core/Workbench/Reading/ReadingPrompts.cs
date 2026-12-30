namespace DanbooruTagGen.Core.Workbench.Reading;

/// <summary>언어 모델에게 묻는 글. 실험(Qwen3-VL 8B)에서 마지막으로 쓴 판을 옮겼다. 고칠 때 지킬 것:
/// 따라 쓸 예문을 넣지 않는다(그대로 베낀다), 값은 문자열 하나로 받는다(목록을 허락하면 같은 말을 되풀이하다 끊긴다),
/// 영어로 쓰라고 분명히 말한다(안 그러면 중국어로 답하기도 한다), 성인·나이 지시를 빼지 않는다,
/// 여자의 생김새(머리 · 눈 · 피부색 · 체형 · 동물 귀 같은 몸 특징)는 캐릭터 쪽에서 정하니 쓰지 말라는 지시를 빼지 않는다(사용자 결정 2026-12-22).</summary>
public static class ReadingPrompts
{
    /// <summary>여러 줄 원문 글의 줄바꿈을 \n으로 — 원문 문자열은 소스 파일의 줄바꿈을 따라, 받은 곳(CRLF로 받은 저장소)에 따라 질문 글이 달라졌다(2026-12-29 AF).</summary>
    private static string Lf(string text) => text.ReplaceLineEndings("\n");

    public const string System =
        "You analyze images from adult manga and adult picture sets for a tool that turns reference images into image-generation prompts. " +
        "Describe what is visible plainly and concretely, including sexual content, without euphemism or moralizing. " +
        "Every character is an adult: call them women and men, never girls, boys, children or any word for a young person, " +
        "and never mention anyone's age.";

    // 장면 문장은 이 묘사만 보고 쓴다(그림은 보지 않는다) — 짧으면 문장도 대략적이 된다. 그래서 길고 자세하게, 담을 것을 하나하나 든다.
    private static readonly string PageAsk = Lf("""
        This is one image: a page of a manga (often translated into Korean) or a single illustration. Reply with JSON only:
        {
          "text": ["every speech bubble, narration box and written note, verbatim, in reading order"],
          "page_type": "sex scene" | "story/setup" | "cover/extra",
          "scene": "@DETAIL@",
          "story_ko": "1-2 Korean sentences: what happens in the story here, judged mainly from the dialogue and narration"
        }
        If the image has no text, "text" is an empty list. In "scene" use no names and do not quote the dialogue.
        @NOLOOKS@ @INSIDE@@CLEAR@
        """);

    // 그림을 다시 읽지 않고 대사만 — 그림 묘사는 그림 묘사 모델이 따로 한다.
    private static readonly string PageTextAsk = Lf("""
        This is one image: a page of a manga (often translated into Korean) or a single illustration. Reply with JSON only:
        {
          "text": ["every speech bubble, narration box and written note, verbatim, in reading order"],
          "page_type": "sex scene" | "story/setup" | "cover/extra",
          "story_ko": "1-2 Korean sentences: what happens in the story here, judged mainly from the dialogue and narration"
        }
        If the image has no text, "text" is an empty list.
        """);

    private const string Detail =
        "a detailed English description, one plain string of about 80 to 150 words: what each visible person is doing; " +
        "their body positions and where their hands are (only hands you can see; each person has two); each piece of clothing and how undressed they are; " +
        "accessories, objects, the place and the background; the camera angle and framing. " +
        "On a manga page describe the largest panel in detail and the other panels in a few words";

    // 자세히(설계 2026-12-27 N): 장면 문장이 구도 · 자리 · 팔다리까지 쓰려면 묘사에 그것이 있어야 한다 — 구도와 그림 속 자리 · 보는 쪽을 먼저.
    // O(사용자 2026-12-27 "구도랑 신체 부분을 좀 세세하게 나누어서"): 구도는 프레임이 몸을 자르는 곳 · 카메라 높이까지, 자세는 부위마다(몸 전체 · 가슴과 골반 방향 ·
    // 기울임 · 머리와 시선 · 팔 · 다리와 무게), 사람끼리 닿는 곳까지. 글이 길어져 80~180 → 150~250낱말.
    private const string DetailFramed =
        "a detailed English description, one plain string of about 150 to 250 words: the composition first (how the picture is framed, where the frame cuts the bodies, the camera angle and height, " +
        "and where each visible person is in the picture); then for each person what they are doing and their pose part by part (overall position; which way the chest and hips face; " +
        "any lean or arch of the back; how the head is turned and where they look; where each arm is and how it bends; where each leg is and what holds up their weight); " +
        "where their hands are and what they touch (only hands you can see; each person has two) and where the people touch each other; " +
        "each piece of clothing and how undressed they are; accessories, objects, the place and the background, with what is in front and behind. " +
        "On a manga page describe the largest panel in detail and the other panels in a few words";

    // 그림 묘사 모델(JoyCaption)은 JSON 틀을 배우지 않았다 — 글 그대로 받는다. "adult"는 묘사에 옮겨 적으면 버려지는 낱말이라 쓰지 않는다.
    // 돌려 말하기 · 애매한 말 · 분위기 · 군말 줄은 JoyCaption Beta One이 배운 추가 옵션 글 그대로다(모델 카드, 설계 2026-12-25) — 고쳐 쓰면 배운 대로 따르지 않는다.
    private static readonly string CaptionAsk = Lf("""
        Write a long detailed description for this image, in English, as one paragraph with no lists or headings.
        Describe what each visible person is doing, their body positions and where their hands are, each piece of clothing and how undressed they are, accessories, objects, the place and the background, and the camera angle and framing.@FRAMING@
        If it is a manga page, describe the largest panel in detail and the other panels in a few words.@CLEAR@
        Do NOT use polite euphemisms—lean into blunt, casual phrasing. Do NOT use any ambiguous language.
        @PEOPLE@
        @NOLOOKS@
        @INSIDE@
        Do not mention the mood/feeling/etc of the image.
        Do not quote or mention any text in the image. Do not mention the art style or the image resolution.
        Your response will be used by a text-to-image model, so avoid useless meta phrases like "This image shows…", "You are looking at...", etc.
        """);

    // "within N words"는 JoyCaption이 배운 꼴이라 그대로 둔다. 문장 수와 순서는 Qwen 장면 문장과 같게(설계 2026-12-24).
    // 배운 추가 옵션 중 "blunt, casual phrasing"은 "formal tone" 틀과 어긋나 넣지 않는다(설계 2026-12-25).
    private static readonly string CaptionLineAsk = Lf("""
        Write a descriptive caption for this image in a formal tone within @WORDS@ words, in English, as @SENTENCES@ short sentences in one paragraph with no lists or headings.
        @ORDER@
        Describe only what is visible: do not mention anything that is absent or missing, and do not guess.
        If it is a manga page, describe only the largest panel.
        Describe sexual content plainly, without euphemism. Do NOT use any ambiguous language.
        @PEOPLE@
        @NOLOOKS@
        @INSIDE@
        Do not mention the mood/feeling/etc of the image.
        Do not quote or mention any text in the image. Do not mention the art style or the image resolution.
        Your response will be used by a text-to-image model, so avoid useless meta phrases like "This image shows…", "You are looking at...", etc.
        """);

    private const string CaptionLineOrder =
        "First describe what each visible person is doing and where their bodies are, then where their hands are and what they touch, then their clothing as it is seen and how undressed they are, the main objects, the place, and the camera angle.";

    // JoyCaption Beta One이 배운 추가 옵션 글 그대로(샷 종류 · 시점 높이, 공식 데모 코드 — 설계 2026-12-27 N). 그림 속 자리 · 보는 쪽 · 팔다리는 앱이 정한 글.
    private const string ShotType =
        "Mention whether the image depicts an extreme close-up, close-up, medium close-up, medium shot, cowboy shot, medium wide shot, wide shot, or extreme wide shot.";
    private const string Vantage = "Explicitly specify the vantage height (eye-level, low-angle worm’s-eye, bird’s-eye, drone, rooftop, etc.).";
    private const string CaptionFraming = "\n" + ShotType + " " + Vantage + " Say where each person is in the picture and where the frame cuts their body. " +
        "For each person, describe the pose part by part: the overall position, which way the chest and hips face, any lean or arch of the back, " +
        "how the head is turned and where they look, where each arm is and how it bends, where each leg is, and what holds up their weight.";

    // 켜진 축이 고르는 칸은 뺀다(CaptionOrder): 시점 축이면 샷 종류 · 카메라 각도 · 그림 속 자리 · 카메라 쪽 몸 방향 · 시선, 자세 · 체위 축이면 부위별 자세.
    private const string CaptionLineFramedOrder =
        "First describe @FRAME@what each visible person is doing@POSE@, then where their hands are and what they touch, then their clothing as it is seen and how undressed they are, " +
        "then the main objects and the place, with @PLACES@.";
    private const string CaptionFrame = "the camera angle, where each person is in the picture and where the frame cuts their bodies, then ";
    private const string CaptionPose = " and their pose part by part (the overall position, @FACING@how the head is turned@GAZE@, where each arm and each leg is)";

    // 남자 쪽 태그가 없으면 남자 줄을 꺼내지 않는다 — "about the man/men: -"만으로도 없는 남자를 지어냈다(설계 2026-12-25 D).
    private static readonly string HintNote = Lf("""

        Tags from an image tagger for this image, grouped by whose feature they most likely are:
        people: @PEOPLE@@CAST@
        about the woman/women: @WOMEN@@MEN@
        other (anyone, or the setting): @OTHER@
        The tags are usually right about what is visible (clothing, accessories, body marks, setting) but cannot tell what is happening. Use them to get those details right in "scene", and keep each feature on the person it belongs to.
        """);

    // 그림대로 보강(설계 2026-12-25): 담을 것을 하나하나 들면 흔히 같이 나오는 것 · 확신 없는 것을 지어낸다(묘사 연구) — 확실히 보이는 것만, 애매하면 빼게.
    // 태거가 틀린 태그도 사실처럼 옮기지 않게. 끄면 이 문장들은 들어가지 않는다(요청은 글자 하나 다르지 않다).
    private const string FaithfulScene =
        "In \"scene\" mention only what you can clearly see: leave out anything too small, hidden or unclear to be sure of, instead of guessing.";
    private const string FaithfulTags = "If a tag does not match what you see in the image, leave it out.";
    private const string FaithfulCaption =
        "Mention only what you can clearly see: leave out anything too small, hidden or unclear to be sure of, instead of guessing.";

    private static readonly string FactsAsk = Lf("""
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
        """);

    private static readonly string DialogueIntro = Lf("""
        Below is the transcribed text (speech bubbles, narration, letters) of ONE adult manga, in page order - page by page, or summarized part by part.
        Read all of it, then answer about the story AS A WHOLE, using only the text.
        """);

    private static readonly string PictureIntro = Lf("""
        Below are descriptions of every picture of ONE adult picture set (or a manga with almost no text), in order - picture by picture, or summarized part by part.
        Read all of them, then answer about the situation common to the pictures, using only the picture descriptions.
        """);

    private static readonly string ChunkAsk = Lf("""
        Below are notes on SOME consecutive pages or pictures of ONE adult manga or picture set, in order (transcribed text or picture descriptions).
        Summarize what happens in them, using only the notes: who the main woman is, where she is, who she is with, what she does, how the scenes reach the viewer (filming, watching, letters), and how she or what she wears changes.
        Write ENGLISH. Reply with JSON only:
        {"summary": "at most 150 English words, one plain string"}
        Notes:
        @NOTES@
        """);

    private static readonly string PremiseAsk = Lf("""
        Facts about an adult story told in pictures:
        @FACTS@

        Reply with JSON only:
        {
         "premise_en": "ONE English sentence (max 40 words) for an image generator. It must hold for every sex picture of this story: who the woman is, @WEARS@, who her partners are, and how the pictures reach the viewer (who is filming, watching or receiving them - not the camera angle). The place, pose and sexual position change from picture to picture, so do not describe a pose, a sexual position, a place or background, an expression, or a camera angle. Leave out single episodes. @NOLOOKS@ No names, no dialogue, no quotation marks, no age or words about age.",
         "premise_ko": "the same sentence in Korean"
        }
        """);

    private static readonly string LineAsk = Lf("""
        Story premise (it is already in every prompt, do not repeat it): @PREMISE@

        One page of this story:
        dialogue/narration: @TEXT@
        picture: @SCENE@@SEEN@@TAGS@@CAST@@GLOSS@

        Reply with JSON only:
        {
         "nude_or_sex": true only if the main picture shows the woman's bare breasts or genitals, or a sexual act; a kiss, a clothed touch, or a page that is mostly other people talking is false,
         "line": "if true: @LENGTH@ telling an image generator what to draw for this moment. First what she is doing@POSE@ and where everyone's bodies are; then where each visible hand is and what it touches (each person has only two hands; leave out hands you cannot see); then @WEARS@@PROPS@,@EXPRESSION@@CAMERA@ and anything she does toward the camera or the viewer. Use plain, concrete words. Mention only people, objects and actions that @SHOWN@ shows; the premise and the tags do not add anyone to this picture. Only things that can be seen. @PLAIN@ @NOLOOKS@@ELSEWHERE@ No abstract or moral words (taboo, betrayal, violation, illicit, forbidden, secret). No names, no dialogue. @ADULT@ If false: empty string",
         "line_ko": "the same sentence in Korean, or empty string"
        }
        """);

    // 서로 다른 그림: 전제가 따로 없으니 누구인지 · 차림 · 장소까지 이 문장들에 담는다(시험 60장: 옷·인물 58, 장소 58, 행동 60).
    // 생김새(머리 · 눈 · 몸 특징)는 캐릭터 쪽에서 정하므로 빼라고 한다. "누구와 있는지"를 물으면 혼자인 그림마다 "alone"이 붙고(20장 중 7),
    // 혼자면 쓰지 말라고 하면 더 늘었다(15) — 보이는 사람 모두를 쓰라고만 한다(0).
    private static readonly string PictureAsk = Lf("""
        The picture stands on its own; it has nothing to do with any other picture.
        picture: @SCENE@@SEEN@@TAGS@@CAST@@GLOSS@

        Reply with JSON only:
        {
         "line": "@LENGTH@ telling an image generator what to draw. First who she is and what she is doing@POSE@, with everyone in the picture and what they do; then where each visible hand is and what it touches (each person has only two hands; leave out hands you cannot see), and where the bodies are; then @WEARS@ and how undressed she is,@PROPS@@EXPRESSION@@CAMERA@ and where. Use plain, concrete words. Mention only people, objects and actions that @SHOWN@ shows. Only things that can be seen. @PLAIN@ @NOLOOKS@@ELSEWHERE@ Do not mention the drawing style or the light. No abstract or moral words. No names, no dialogue. @ADULT@",
         "line_ko": "the same sentence in Korean"
        }
        """);

    // 자세히 · 아주 자세히(설계 2026-12-27 N — 사용자: "글이 너무 짧고 그림을 60%쯤만 따른다"): 차례를 못 박는다 — 구도 · 그림 속 자리 → 그녀의 몸 놓임 · 보는 쪽 · 팔다리
    // → 다른 사람마다 한 문장(자리와 하는 일) → 손 → 옷 → 소품 → 장소(앞 · 뒤). Anima 안내: 첫 문장은 사람을 그림 안에 두고, 사람마다 한 문장, 위치 말(left · right · foreground)이 통한다.
    // 켜진 축이 고르는 칸은 뺀다(@FRAME@ · @BODY@ · @PLACES@ — Fill). 혼자인 그림이면 다른 사람 문장을 꺼내지 않는다(@OTHERS@).
    private static readonly string LineFramedAsk = Lf("""
        Story premise (it is already in every prompt, do not repeat it): @PREMISE@

        One page of this story:
        dialogue/narration: @TEXT@
        picture: @SCENE@@SEEN@@TAGS@@CAST@@GLOSS@

        Reply with JSON only:
        {
         "nude_or_sex": true only if the main picture shows the woman's bare breasts or genitals, or a sexual act; a kiss, a clothed touch, or a page that is mostly other people talking is false,
         "line": "if true: @LENGTH@ telling an image generator what to draw for this moment, in this order. @FRAME@what she is doing@BODY@.@OTHERS@ Then where each visible hand is and what it touches (each person has only two hands; leave out hands you cannot see). Then @WEARS@,@EXPRESSION@@PROPS@ and anything she does toward the camera or the viewer. Last, the place: what is around her, in front of her and behind her. Use plain, concrete words, and @PLACES@. Mention only people, objects and actions that @SHOWN@ shows; the premise and the tags do not add anyone to this picture. Only things that can be seen. @PLAIN@ @NOLOOKS@@ELSEWHERE@ No abstract or moral words (taboo, betrayal, violation, illicit, forbidden, secret). No names, no dialogue. @ADULT@ If false: empty string",
         "line_ko": "the same sentence in Korean, or empty string"
        }
        """);

    private static readonly string PictureFramedAsk = Lf("""
        The picture stands on its own; it has nothing to do with any other picture.
        picture: @SCENE@@SEEN@@TAGS@@CAST@@GLOSS@

        Reply with JSON only:
        {
         "line": "@LENGTH@ telling an image generator what to draw, in this order. @FRAME@who she is and what she is doing@BODY@.@OTHERS@ Then where each visible hand is and what it touches (each person has only two hands; leave out hands you cannot see). Then @WEARS@ and how undressed she is,@EXPRESSION@@PROPS@. Last, the place: what is around her, in front of her and behind her. Use plain, concrete words, and @PLACES@. Mention only people, objects and actions that @SHOWN@ shows. Only things that can be seen. @PLAIN@ @NOLOOKS@@ELSEWHERE@ Do not mention the drawing style or the light. No abstract or moral words. No names, no dialogue. @ADULT@",
         "line_ko": "the same sentence in Korean"
        }
        """);

    // O(사용자 2026-12-27 "구도랑 신체 부분을 좀 세세하게 나누어서"): 구도는 프레임이 자르는 곳 · 카메라 높이 · 그림 속 자리까지, 자세는 부위마다.
    // 시점 축이면 카메라 쪽 몸 방향(@FACING@)과 시선(@GAZE@)도 뺀다 — 태그 사전에서 looking at viewer · looking back은 시점 칸이다.
    private const string Framed =
        "First the composition: how the picture is framed (close-up, upper body, cowboy shot, full body or a wide view) and where the frame cuts her body, " +
        "the camera angle and height (eye level, from above, from below, from behind or from the side), and where she is in the picture (left, center or right, near or far). Next, ";
    private const string BodyPlaced =
        ", then her pose part by part: her overall position (standing, sitting, kneeling, squatting, on all fours, lying on her back, front or side, bent over); " +
        "@FACING@whether she leans forward or arches her back; how her head is turned or tilted@GAZE@; " +
        "where each arm is and how it bends; where each leg is (straight, bent, spread apart, crossed or raised) and what holds up her weight";
    private const string Facing = "which way her chest and hips face (toward the camera, away from it, or to the side); ";
    private const string Gaze = " and where she looks";
    private const string OthersOwn =
        " Then give each other person who is in the picture a sentence of their own: @THEIRPLACE@@THEIRBODY@ and what they do to her.";
    private const string InPicture = "say where things are in the picture (left, right, center, foreground, background)";
    private const string ToHer = "say where things are in relation to her";

    // 남자 쪽 생김새는 막지 않는다(상대가 어떤 사람인지가 컨셉일 수 있다).
    private const string NoLooks =
        "Do not describe the woman's looks - hair colour or style, eye colour, skin colour, body type, or non-human features " +
        "such as animal ears, a tail, horns, wings or elf ears; they are chosen separately.";

    // 몸속 보기(설계 2026-12-25): x-ray · cross-section은 프로젝트에서 쓰지 않기로 했다(concept-creation-workflow 2026-08-02).
    // 묘사가 몸속을 말하면 그림 모델이 몸에 뚫린 구멍처럼 그린다(사용자가 본 "가슴에 구멍") — 겉에서 본 몸만.
    private const string NoInside =
        "Describe the bodies from the outside: if the picture has an x-ray, cross-section or cutaway view of the inside of a body, leave that view out, " +
        "and do not describe any hole or opening in the body that belongs to it. " +
        // 벌어진 구멍의 안쪽을 말하면 그것도 몸속 보기가 된다(설계 2026-12-25 D)
        "If a hole is open (gaping or held open), describe only how its opening looks from the outside, not what is inside it.";

    // 여럿이면 옷 · 특징이 사람 사이로 번진다(Anima 안내, docs/picture-expression-research.md) — 누구의 것인지 밝히게.
    // 남자를 예로 드는 괄호는 남자가 있을 때만, 여자 혼자면 넣지 않는다(설계 2026-12-25 D — 예로 든 남자를 지어냈다).
    private const string Whose = "When there are several people, make clear whose body part, clothing or action each detail is.";
    private const string WhoseWithMen = " (the woman's, the man's)";

    private static string WhoseFor(PictureCast? cast) => cast?.Kind switch
    {
        CastKind.WomanAlone => "",
        CastKind.WithMen => " " + Whose.TrimEnd('.') + WhoseWithMen + ".",
        _ => " " + Whose,
    };

    /// <summary>그림 속 사람 문장(설계 2026-12-25 D): 태거가 확신할 때만(<see cref="PictureCast"/>). 모르면 빈 글 — 아무 말도 하지 않는다.</summary>
    public static string CastLine(PictureCast? cast) => cast?.Kind switch
    {
        CastKind.WomanAlone => "Only one person is in this picture: the woman. Describe only her; every hand you describe is hers.",
        CastKind.WomenOnly => $"The people in this picture are women only ({string.Join(", ", cast.People)}). Describe only them; every hand you describe belongs to one of them.",
        CastKind.WithMen => $"People in this picture: {string.Join(", ", cast.People)}.",
        _ => "",
    };

    private static string CastNote(PictureCast? cast) => CastLine(cast) is { Length: > 0 } line ? "\n" + line : "";

    // JoyCaption의 사람 줄: 혼자면 배운 옵션 꼴("If there is a person/character in the image you must refer to them as {name}."),
    // 남자가 있을 때만 남자를 부르는 지금 줄, 모르면 둘 다 있다고 전제하지 않는다.
    private const string PeopleWithMen = "Refer to the people as the woman and the man (the women, the men); never call anyone a girl or a boy, and do not mention anyone's age.";

    private static string CaptionPeople(PictureCast? cast) => cast?.Kind switch
    {
        CastKind.WomanAlone => "If there is a person/character in the image you must refer to them as the woman. She is the only person in the image; never call her a girl, and do not mention her age.",
        CastKind.WomenOnly => "Refer to the people as the woman or the women; there are only women in the image. Never call anyone a girl, and do not mention anyone's age.",
        CastKind.WithMen => PeopleWithMen,
        _ => "Refer to each person as a woman or a man; never call anyone a girl or a boy, and do not mention anyone's age.",
    };

    // JoyCaption Beta One은 태그를 함께 받도록 배웠지만 공식 질문 틀은 찾지 못했다(docs/picture-expression-research.md 5절) — 이 글은 앱이 정한 것이라 첫 창에서 끌 수 있다.
    private const string CaptionTagsLine = "Booru tags from an automatic tagger for this image (they can be wrong: use only the ones that match what you see): ";

    /// <summary>사람 줄과, 태그가 있으면 그 아래 태그 줄 · 헷갈리는 낱말의 풀이(<see cref="TagGlossary.Note"/>). 태그가 비면 사람 줄만 — 요청은 전과 같다.</summary>
    private static string CaptionPeopleAndTags(PictureCast? cast, string tags, string? core = null) =>
        CaptionPeople(cast) + (string.IsNullOrWhiteSpace(tags) ? "" : "\n" + CaptionTagsLine + tags.Trim() + "." + TagGlossary.Note(TagGlossary.Split(tags)))
        + CoreLine(CaptionCoreNote, core);

    private const string AdultWords = "Everyone is an adult: say woman and man, never girl or boy, and never mention age.";
    private const string AdultWomen = "Everyone is an adult: say woman, never girl, and never mention age.";

    private const string NoExpression = " Do not describe her facial expression; it is chosen separately.";
    private const string NoCamera = " Do not describe the camera angle or framing; it is chosen separately.";
    private const string NoPose = " Do not describe her body pose; it is chosen separately.";
    private const string NoPosition = " Do not name the sex position; it is chosen separately.";
    // 옷 · 부가 요소 빼기(사용자 지적 2026-12-28 Q): 옷 축 · 캐릭터 쪽에서 정한다. 벗은 정도는 그림이라 남긴다.
    private const string NoClothing = " Do not name or describe her clothing or accessories; they are chosen separately. Say only which parts of her body are bare and how undressed she is.";
    private const string NoProps = " Do not mention props, toys or body decorations (tattoos, makeup, writing on the body); they are chosen separately.";

    // 옷을 묻는 자리(@WEARS@)와 소품을 묻는 자리(@PROPS@). 그림대로면 예전 글 그대로다.
    private const string WearsAsSeen = "what she wears as it is seen (name what is bare rather than what is missing)";
    private const string WearsBare = "which parts of her body are bare (do not name any garment or accessory)";
    /// <summary>컨셉 것: 고정 태그의 옷 낱말 — 모든 줄에 같은 옷이 들어가니 같은 말로 부르게 한다.</summary>
    private const string WearsConcept = "what she wears as it is seen, calling her outfit by these words: @WORDS@ (name what is bare rather than what is missing)";
    private const string PremiseWearsAsSeen = "what she usually wears as it is seen - name what is bare rather than what is missing (with any body decoration or accessories)";
    private const string PremiseWearsConcept = "what she wears in every picture, calling it by these words: @WORDS@ - name what is bare rather than what is missing (with any body decoration or accessories)";
    private const string PremiseWearsBare = "how bare she usually is - name what is bare, never a garment or accessory";
    private const string PropsConcept = " (the concept's own props and body decorations, in every picture: @WORDS@ - call them by these words)";

    // 카드 · 고정 태그는 이미 프롬프트에 들어 있다(사용자 선택 2026-12-22: 태그에 맞춰 쓰기) — 거스르지 말고, 태그로 못 하는 말에 낱말을 쓰게 한다.
    // "맞춰라"고 하면 태그에 있는 사람(전제의 상대 등)을 그림에 없어도 더했다 — 거스르지 말라고만 하고 더하지 말라고 한다(2026-12-24).
    private const string TagsNote =
        "\nAlready in the prompt as tags: @TAGS@. Do not contradict them and do not just list them again; they do not add anyone or anything to this picture. " +
        "Spend the words on what tags cannot say: who does what to whom, where hands and bodies are,@POSEDETAIL@ how people and objects relate.";

    // 컨셉 핵심(설계 2026-12-30 AN — 사용자: "그림에 대한 표현으로 컨셉을 더 잘 표현"): 모든 그림에 늘 있는 컨셉의 것을 가장 또렷하게, 가장 많은 낱말로.
    // 차례(구도 먼저 등)는 그대로 두고 비중만 정한다. 그림에 없는 것을 지어내지 않게 "그림이 보여 주는 만큼"을 붙인다.
    private const string CoreNote =
        "\nThis set of pictures is about: @CORE@. Make that the clearest part of the text: say plainly how it shows in this picture, only as far as the picture shows it, " +
        "and give it more words than anything else; keep small details short.";

    // JoyCaption 쪽(설명 · 카드 문장): 배운 틀을 흐리지 않게 한 줄만.
    private const string CaptionCoreNote = "\nThis set of pictures is about: @CORE@. Describe in detail how it shows in this image, if it does.";

    /// <summary>컨셉 핵심 줄(<see cref="ConceptWords.Core"/>) — 없으면 빈 글(질문은 예전 그대로).</summary>
    private static string CoreLine(string note, string? core) => string.IsNullOrWhiteSpace(core) ? "" : note.Replace("@CORE@", core.Trim());

    // 문장 쓸 때 그림도 보기(설계 2026-12-24): 묘사는 다른 모델(JoyCaption 등)이 쓴 것이라 틀릴 수 있다 — 그림과 다르면 그림을 따른다.
    private const string Seen =
        "\nThe picture itself is attached. This description was written by another model and can be wrong: where the two disagree, follow the picture.";

    /// <summary>한 문장의 낱말 한도. 문장 수와 합친 한도는 고른 길이(<see cref="SceneLength"/>)가 정한다 — 짧게는 예전(사용자 결정 2026-12-24) 그대로
    /// 2~3문장, 이어지는 작품 50 · 서로 다른 그림과 JoyCaption만 60낱말(전제가 따로 없어 더 담는다).</summary>
    public const int SentenceWords = 25;

    // 없는 것을 말하면 그림 모델이 그것을 그려 넣는다(docs/tagqna-tips.md) — 보이는 것만, 추측 없이.
    private const string Plain = "Do not say what is absent (not, no, without, nothing) and do not guess (seems, appears, maybe, possibly).";

    private static string Length(SceneLength size, bool story) =>
        $"{size.Sentences()} short English sentences (each at most {SentenceWords} words, at most {size.Words(story)} words in total)";

    /// <summary>말로 고치기에 줄 "무엇을 쓰는 글인지"(장면 문장의 꼴과 길이). <paramref name="story"/>: 이어지는 작품.</summary>
    public static string SceneRequest(bool story, SceneLength size = SceneLengths.Default) =>
        $"this picture's scene, as {size.Sentences()} short sentences of at most {size.Words(story)} words in total";

    internal static int Words(string text) => text.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries).Length;

    private static string Count(string text) => Words(text).ToString(global::System.Globalization.CultureInfo.InvariantCulture);

    // 자동 다듬기(설계 2026-12-24): 문제 낱말을 짚어 주고 그것만 고치게 한다 — 통째로 다시 쓰면 처음 문장의 자세한 것을 잃는다.
    private static readonly string FixAsk = Lf("""
        Below is the description of one picture and the English text written from it for an image generator. The text has a few problems.
        @KEEPALL@@SEEN@

        picture: @SCENE@
        text: @LINE@@CAST@

        Problems:
        @PROBLEMS@
        Do not add any person, object or action that the picture description does not show.@ELSEWHERE@ @KEEP@Write @LENGTH@ in plain, concrete words.
        @ADULT@
        Reply with JSON only:
        {"line": "the fixed text"}
        """);

    // 고치기는 문제 낱말만 고치라고 해도 문장째 줄여 왔다 — 사용자가 본 "고치면 글이 너무 짧다"(2026-12-27). 지금 낱말 수를 짚고, 뺀 자리는 그림의 것으로 채우게 한다.
    // 너무 길어 줄이라고 할 때는 넣지 않는다.
    private const string KeepLength =
        "Keep the text about as long as it is now (about @COUNT@ words): where you take something out, use those words to say more exactly what the picture shows there. ";

    // 짧게 온 답을 버린 뒤의 질문에만 붙인다(못 쓰는 낱말을 짚는 것과 같은 때에 — Avoid).
    private const string LongerAsk =
        "\nYour last answer was too short (@GOT@ words). Write about @WANT@ words: keep every detail of the text that the picture shows, and describe what is there instead of leaving parts out.";

    /// <summary>짧아서 버린 답(<paramref name="got"/>낱말) 뒤의 질문 끝에 붙일 줄 — <paramref name="want"/>낱말쯤 쓰게.</summary>
    public static string Longer(int got, int want) => LongerAsk
        .Replace("@GOT@", got.ToString(global::System.Globalization.CultureInfo.InvariantCulture))
        .Replace("@WANT@", want.ToString(global::System.Globalization.CultureInfo.InvariantCulture));

    /// <summary>여러 줄을 함께 보낼 때의 크기 어림에 더할 몫 — 짧아서 다시 묻는 질문(<see cref="Longer"/>)까지 덮는다.</summary>
    public static readonly string LongerReserve = Longer(999, 999);

    // [남자 빼고 고치기](설계 2026-12-25 D): 문장만 보고 다듬으면 남는 것이 적어 짧아지고 표현이 바뀌었다 — 그림 설명(그림도 보고 받은 줄이면 그림)과 함께,
    // 남자 몫만 빼고 나머지는 같은 순서 · 같은 말로, 빈 낱말은 그녀가 하는 일 · 몸의 자리에 쓰게 한다(지금 낱말 수를 짚는다 — 설계 2026-12-27 N).
    private static readonly string DropManAsk = Lf("""
        Below is the description of one picture and the English text written from it for an image generator.
        There is no man in this picture: the text, and maybe the description too, wrongly describe one.@SEEN@

        picture: @SCENE@
        text: @LINE@@CAST@

        Rewrite the text without the man: take out the man, his body and hands, and everything only he does.
        Keep everything else as it is - her action, pose, clothing, props, the place and the camera - in the same order and with the same words where you can.
        Use the words you free up to describe more exactly what she does and how her body is placed, as the picture shows, so the text stays about as long (about @COUNT@ words).
        Do not add any person or object that the picture does not show. Write @LENGTH@ in plain, concrete words.
        @ADULT@
        Reply with JSON only:
        {"line": "the fixed text"}
        """);

    /// <summary>[남자 빼고 고치기]: <paramref name="line"/>에서 남자만 빼게 한다. <paramref name="scene"/>: 그 그림의 묘사(생김새를 덜어 낸 것),
    /// <paramref name="seen"/>: 그림을 함께 싣는다(설명과 다르면 그림을 따르게). 길이 규칙은 장면 문장과 같다(<paramref name="size"/>, <paramref name="story"/>).</summary>
    public static string DropMan(string scene, string line, SceneLength size, bool story, PictureCast? cast = null, bool seen = false) => DropManAsk
        .Replace("@SEEN@", seen ? Seen : "")
        .Replace("@CAST@", CastNote(cast))
        .Replace("@ADULT@", AdultWomen)
        .Replace("@LENGTH@", Length(size, story))
        .Replace("@COUNT@", Count(line))
        .Replace("@SCENE@", string.IsNullOrWhiteSpace(scene) ? "(none)" : scene.Trim())
        .Replace("@LINE@", line.Trim());

    // 글에 빠진 것 더하기(설계 2026-12-30 AL — 사용자: "그림을 60%쯤만 따른다"): 맞대보기가 짚은 것만 더하고 나머지는 글자 그대로 둔다 —
    // 통째로 다시 쓰게 하면 다른 자세한 것을 잃는다(고치기에서 본 것). 길이 한도를 넘으면 배경 같은 작은 것을 줄여 자리를 내게 한다.
    private static readonly string AddLeftOutAsk = Lf("""
        Below is the description of one picture and the English text written from it for an image generator. The text leaves out some important things the picture shows.@SEEN@

        picture: @SCENE@
        text: @LINE@@CAST@

        Left out of the text:
        @ITEMS@
        Add each of these to the text in a few plain words, where it fits best. Keep every other sentence and detail of the text as it is, word for word.@ROOM@
        Do not add any other person, object or action, and do not describe her looks (hair, eyes, skin, body type).@ELSEWHERE@ Write @LENGTH@ in plain, concrete words.
        @ADULT@
        Reply with JSON only:
        {"line": "the text with these things added"}
        """);

    /// <summary>[글에 빠진 것 더하기](설계 2026-12-30 AL): <paramref name="line"/>에 <paramref name="items"/>(맞대보기가 짚은 것)를 더하게 한다.
    /// <paramref name="scene"/>: 그 그림의 묘사(생김새를 덜어 낸 것), <paramref name="seen"/>: 그림을 함께 싣는다(설명과 다르면 그림을 따르게).
    /// 더하면 길이 한도(고른 길이 — 글이 이미 넘으면 그 길이)를 넘을 것 같으면 작은 것을 줄여 자리를 내라는 말을 더한다(한 가지에 6낱말쯤으로 본다).</summary>
    public static string AddLeftOut(string scene, string line, IReadOnlyList<string> items, SceneLength size, bool story, PictureCast? cast = null, bool seen = false,
        Elsewhere elsewhere = Elsewhere.None)
    {
        int limit = Math.Max(size.MostWords(), Words(line));
        string room = Words(line) + items.Count * 6 > limit
            ? $" If the text would get longer than {limit.ToString(global::System.Globalization.CultureInfo.InvariantCulture)} words, shorten small details such as the background to make room."
            : "";
        return Adult(AddLeftOutAsk, cast)
            .Replace("@ROOM@", room)
            .Replace("@ELSEWHERE@", ElsewhereNote(elsewhere))
            .Replace("@SEEN@", seen ? Seen : "")
            .Replace("@CAST@", CastNote(cast))
            .Replace("@LENGTH@", Length(size, story))
            .Replace("@ITEMS@", string.Join("\n", items.Select(i => $"- \"{i.Trim()}\"")))
            .Replace("@SCENE@", string.IsNullOrWhiteSpace(scene) ? "(none)" : scene.Trim())
            .Replace("@LINE@", line.Trim());
    }

    private const string FixLooks =
        "- It describes the woman's looks (hair, eyes, skin, body type or non-human features), which are chosen separately: @WORDS@. Take these words out.";

    // 옷이 캐릭터 몫일 때(설계 2026-12-28 R) — 벗은 정도는 컨셉의 것이라 남기게 한다.
    private const string FixClothing = "- These words name her clothing, which is chosen separately: @WORDS@. Take them out; keep how undressed she is.";

    private const string FixAbsent =
        "- It says what is absent or missing: @WORDS@. Say what is visible instead (name what is bare rather than what is missing), or leave that part out.";

    private const string FixVague = "- It guesses or uses vague, abstract or euphemistic words: @WORDS@. Say plainly what is seen, naming body parts and acts directly, or leave that part out.";

    private const string FixInside =
        "- It describes the inside of a body (an x-ray, cross-section or cutaway view): @WORDS@. Take that view out and describe only what is seen from the outside.";

    // 그림과 맞대보기(설계 2026-12-26 E)가 짚은 곳 — 그림을 함께 싣는다(seen).
    private const string FixUnseen = "- It describes things the picture does not show: @WORDS@. Take them out, or change them to what the picture shows.";

    /// <summary>자동 다듬기: <paramref name="line"/>의 문제 낱말(<paramref name="issues"/>)만 고치게 한다. 길이 규칙은 장면 문장과 같다(<paramref name="size"/>, <paramref name="story"/>) —
    /// 너무 길지 않으면 지금 낱말 수를 지키게 한다.
    /// <paramref name="scene"/>: 그 그림의 묘사(생김새를 덜어 낸 것) — 묘사에 없는 것을 더하지 않게.
    /// <paramref name="unseen"/>: 그림과 맞대보기가 짚은 곳(문장에서 베낀 말), <paramref name="seen"/>: 그림을 함께 싣는다(설명과 다르면 그림을 따르게).
    /// 둘 다 없으면 질문은 전과 같다.</summary>
    public static string Fix(string scene, string line, LineIssues issues, SceneLength size, bool story, PictureCast? cast = null, IReadOnlyList<string>? unseen = null, bool seen = false,
        Elsewhere elsewhere = Elsewhere.None) =>
        FixWith(scene, line, ProblemLines(issues, unseen), size, story, cast, seen, trim: false, elsewhere);

    // [문제 고치기](설계 2026-12-26 F)만 쓰는 줄 — 태거에 없는 남자 · 사람 수보다 많은 손 · 너무 긴 글.
    private const string FixMan =
        "- There is no man in this picture, but it describes one. Take out the man, his body and hands, and everything only he does; keep what she does and how her body is placed.";

    private const string FixHands =
        "- It gives @PEOPLE@ in the picture @HANDS@ hands; a person has at most two. Name each hand once and say whose it is, and take out the extra ones.";

    // 너무 길 때(설계 2026-12-27 P): 예전에는 "나머지는 그대로 두라"와 "줄여라"가 한 질문에 같이 있어 모델이 길이를 거의 줄이지 않았다 — 줄일 낱말 수를 짚고,
    // 그대로 둘 것을 사람 · 하는 일 · 몸의 자리로 좁힌다.
    private const string FixLong =
        "- It is too long (@COUNT@ words). Shorten it to about @WANT@ words: keep the people, what they do and how their bodies are placed, and cut the least important details.";

    private const string KeepAll = "Fix only those problems and keep everything else as it is: the same people, actions, clothing, places and details, in the same order.";

    private const string KeepAllButLength = "Fix only those problems, and keep the same people and actions in the same order.";

    /// <summary>[문제 고치기](설계 2026-12-26 F): 줄의 지금 문제(<paramref name="problems"/>)를 모두 짚어 그것만 고치게 한다. 질문의 틀은 자동 다듬기와 같다 —
    /// 문제 낱말 · 그림에 없는 곳뿐이면 그 질문과 똑같다.</summary>
    public static string Fix(string scene, string line, LineProblems problems, SceneLength size, bool story, PictureCast? cast = null, bool seen = false,
        Elsewhere elsewhere = Elsewhere.None)
    {
        var lines = ProblemLines(problems.Issues, problems.Unseen);
        if (problems.Man) lines.Add(FixMan);
        if (problems is { HandsOver: > 0, Persons: int persons })
            lines.Add(FixHands.Replace("@PEOPLE@", People(persons)).Replace("@HANDS@", problems.Hands.ToString()));
        if (problems.TooLong) lines.Add(FixLong.Replace("@COUNT@", problems.Words.ToString()).Replace("@WANT@", size.Words(story).ToString()));
        return FixWith(scene, line, lines, size, story, cast, seen, problems.TooLong, elsewhere);
    }

    private static string People(int persons) => persons == 1 ? "the one person" : $"the {persons} people";

    /// <summary>켜진 축이 고르는 칸(<see cref="Elsewhere"/>) — 고친 글이 그것을 다시 쓰지 않게 한다(설계 2026-12-27 P). 없으면 빈 글.</summary>
    private static string ElsewhereNote(Elsewhere elsewhere) =>
        (elsewhere.HasFlag(Elsewhere.Expression) ? NoExpression : "") + (elsewhere.HasFlag(Elsewhere.Viewpoint) ? NoCamera : "")
        + (elsewhere.HasFlag(Elsewhere.Pose) ? NoPose : "") + (elsewhere.HasFlag(Elsewhere.Position) ? NoPosition : "")
        + (elsewhere.HasFlag(Elsewhere.Clothing) ? NoClothing : "") + (elsewhere.HasFlag(Elsewhere.Props) ? NoProps : "");

    /// <summary>옷을 묻는 말: 빼기면 벗은 정도만, 컨셉 것이면 고정 태그의 낱말로, 아니면 보이는 그대로(예전 글).</summary>
    private static string Wears(Elsewhere elsewhere, ConceptWords? concept) =>
        elsewhere.HasFlag(Elsewhere.Clothing) ? WearsBare
        : concept is { Clothing.Length: > 0 } ? WearsConcept.Replace("@WORDS@", concept.Clothing)
        : WearsAsSeen;

    /// <summary>소품을 묻는 말: 빼기면 없애고, 컨셉 것이면 그 질문의 말(<paramref name="asked"/>)에 고정 태그 낱말을 붙인다.</summary>
    private static string Props(string asked, Elsewhere elsewhere, ConceptWords? concept) =>
        elsewhere.HasFlag(Elsewhere.Props) ? ""
        : concept is { Extras.Length: > 0 } ? asked + PropsConcept.Replace("@WORDS@", concept.Extras)
        : asked;

    // [문제 고치기]를 문장마다(설계 2026-12-27 P): 글 전체를 다시 쓰게 하면 고칠 곳은 하나인데 다른 문장에 새 문제가 끼거나 글이 줄어 답을 버렸다 —
    // 문제 있는 문장만 다시 쓰게 하고, 나머지 문장은 앱이 글자 그대로 둔다.
    private static readonly string FixSentencesAsk = Lf("""
        Below is the description of one picture and the English text written from it for an image generator, one numbered sentence per line. Some sentences have problems.
        Rewrite only the sentences named under Problems and fix only those problems: keep what else they say, in the same order. Do not rewrite the other sentences.@SEEN@

        picture: @SCENE@
        text:
        @SENTENCES@@CAST@

        Problems:
        @PROBLEMS@
        Each new sentence must still fit between the sentences around it. Do not add any person, object or action that the picture description does not show.@ELSEWHERE@
        Write each new sentence in plain, concrete words (at most @MOST@ words), about as long as it is now unless it says to shorten it: where you take something out, use those words to say more exactly what the picture shows there.
        @ADULT@
        Reply with JSON only, with one entry for each sentence you rewrite:
        {"sentences": {"@FIRST@": "the new sentence @FIRST@"}}
        """);

    private const string HandsTogetherLine =
        "- Together they give @PEOPLE@ in the picture @HANDS@ hands; a person has at most two. Name each hand once and say whose it is, and take out the extra ones.";

    private const string ShortenLine =
        "- The whole text is too long (@TEXT@ words; it may have at most @MOST@). Shorten this sentence to about @WANT@ words: keep the people, what they do and how their bodies are placed, and cut the least important details.";

    private const string LongerLine = "- Your last rewrite of it was too short (@GOT@ words). Write about @WANT@ words: keep every detail of it that the picture shows.";

    /// <summary>[문제 고치기]가 고칠 문장 하나(또는 함께 고칠 몇 개 — 0부터 센 자리)와 그 문제 줄들(설계 2026-12-27 P).</summary>
    public sealed record SentenceFix(IReadOnlyList<int> Sentences, IReadOnlyList<string> Lines);

    /// <summary>문장마다 고치기의 질문: 글을 번호 붙인 문장으로 보이고, <paramref name="fixes"/>의 문장만 다시 쓰게 한다. 답은 {"sentences": {"번호": "새 문장"}}.</summary>
    public static string FixSentences(string scene, IReadOnlyList<string> sentences, IReadOnlyList<SentenceFix> fixes, PictureCast? cast = null, bool seen = false,
        Elsewhere elsewhere = Elsewhere.None)
    {
        int first = fixes.SelectMany(f => f.Sentences).DefaultIfEmpty(0).Min() + 1;
        return Adult(FixSentencesAsk, cast)
            .Replace("@SEEN@", seen ? Seen : "")
            .Replace("@CAST@", CastNote(cast))
            .Replace("@ELSEWHERE@", ElsewhereNote(elsewhere))
            .Replace("@MOST@", SentenceWords.ToString(global::System.Globalization.CultureInfo.InvariantCulture))
            .Replace("@FIRST@", first.ToString(global::System.Globalization.CultureInfo.InvariantCulture))
            .Replace("@PROBLEMS@", string.Join("\n", fixes.Select(f => Header(f.Sentences) + "\n" + string.Join("\n", f.Lines))))
            .Replace("@SCENE@", string.IsNullOrWhiteSpace(scene) ? "(none)" : scene.Trim())
            .Replace("@SENTENCES@", string.Join("\n", sentences.Select((s, i) => $"{i + 1}. {s.Trim()}")));
    }

    private static string Header(IReadOnlyList<int> sentences)
    {
        var n = sentences.Select(i => (i + 1).ToString(global::System.Globalization.CultureInfo.InvariantCulture)).ToList();
        return n.Count == 1 ? $"Sentence {n[0]}:" : $"Sentences {string.Join(", ", n.Take(n.Count - 1))} and {n[^1]} together:";
    }

    /// <summary>손을 말하는 문장들을 함께 고칠 때의 줄(<paramref name="persons"/>명에게 <paramref name="hands"/>개의 손).</summary>
    public static string HandsTogether(int persons, int hands) => HandsTogetherLine.Replace("@PEOPLE@", People(persons)).Replace("@HANDS@", hands.ToString());

    /// <summary>글 전체가 너무 길 때 이 문장을 <paramref name="want"/>낱말쯤으로 줄이게 하는 줄.</summary>
    public static string ShortenSentence(int textWords, int most, int want) => ShortenLine
        .Replace("@TEXT@", textWords.ToString()).Replace("@MOST@", most.ToString()).Replace("@WANT@", want.ToString());

    /// <summary>지난 답의 이 문장이 짧아 버렸을 때(<paramref name="got"/>낱말) — <paramref name="want"/>낱말쯤 쓰게.</summary>
    public static string LongerSentence(int got, int want) => LongerLine.Replace("@GOT@", got.ToString()).Replace("@WANT@", want.ToString());

    private static string Quoted(IReadOnlyList<string> found) =>
        string.Join(", ", found.Distinct(StringComparer.OrdinalIgnoreCase).Select(w => "\"" + w + "\""));

    // 못 쓰는 낱말(SentenceGuard)이 든 답은 통째로 버린다 — 짚어 주지 않으면 같은 그림에서 거듭 같은 낱말을 써 "문장을 받지 못했습니다"가 되풀이됐다(사용자, 2026-12-27).
    // 미리 늘어놓지 않는다(따라 쓴다) — 버린 뒤의 질문에만, 그 답에 나온 낱말만 질문 끝에 붙인다.
    private const string AvoidAsk =
        "\nYour last answer could not be used because it had these words: @WORDS@. Write it again without them, in other plain words: say woman or man for a person, and name clothing by its garments.";

    /// <summary>버린 답의 못 쓰는 낱말(<see cref="SentenceGuard.Blocking"/>)을 짚어 다음 질문 끝에 붙일 줄. 낱말이 없으면 빈 글(질문은 전과 같다).</summary>
    public static string Avoid(IReadOnlyList<string> words) => words.Count == 0 ? "" : AvoidAsk.Replace("@WORDS@", Quoted(words));

    // JoyCaption은 대화가 아니라 묘사 모델이다 — 배운 추가 옵션 꼴("Do NOT …")로 짚는다(설계 2026-12-27).
    private const string CaptionAvoidAsk = "\nDo NOT use these words: @WORDS@. Call each person a woman or a man, and name each piece of clothing by what it is.";

    /// <summary>JoyCaption에게 버린 답의 못 쓰는 낱말을 짚는 줄(<see cref="Avoid"/>와 같은 때에). 낱말이 없으면 빈 글.</summary>
    public static string CaptionAvoid(IReadOnlyList<string> words) => words.Count == 0 ? "" : CaptionAvoidAsk.Replace("@WORDS@", Quoted(words));

    /// <summary>여러 줄을 함께 보낼 때의 크기 어림에 더할 몫 — 버린 답을 짚어 다시 묻는 질문(<see cref="Avoid"/>)까지 덮는다.</summary>
    public static readonly string AvoidReserve = Avoid(["school uniforms", "schoolgirls", "teenagers", "students", "younger"]);

    /// <summary>문제 낱말 · 그림에 없는 곳의 줄("- It …")들 — 글 전체에도, 문장 하나에도 쓴다.</summary>
    public static List<string> ProblemLines(LineIssues issues, IReadOnlyList<string>? unseen)
    {
        var problems = new List<string>();
        if (issues.Looks.Count > 0) problems.Add(FixLooks.Replace("@WORDS@", Quoted(issues.Looks)));
        if (issues.Clothing.Count > 0) problems.Add(FixClothing.Replace("@WORDS@", Quoted(issues.Clothing)));
        if (issues.Absent.Count > 0) problems.Add(FixAbsent.Replace("@WORDS@", Quoted(issues.Absent)));
        if (issues.Vague.Count > 0) problems.Add(FixVague.Replace("@WORDS@", Quoted(issues.Vague)));
        if (issues.Inside.Count > 0) problems.Add(FixInside.Replace("@WORDS@", Quoted(issues.Inside)));
        if (unseen is { Count: > 0 }) problems.Add(FixUnseen.Replace("@WORDS@", Quoted(unseen)));
        return problems;
    }

    private static string FixWith(string scene, string line, List<string> problems, SceneLength size, bool story, PictureCast? cast, bool seen, bool trim,
        Elsewhere elsewhere)
    {
        return Adult(FixAsk, cast)
            .Replace("@KEEPALL@", trim ? KeepAllButLength : KeepAll)
            .Replace("@ELSEWHERE@", ElsewhereNote(elsewhere))
            .Replace("@SEEN@", seen ? Seen : "")
            .Replace("@CAST@", CastNote(cast))
            .Replace("@KEEP@", Words(line) > size.MostWords() ? "" : KeepLength.Replace("@COUNT@", Count(line)))
            .Replace("@LENGTH@", Length(size, story))
            .Replace("@PROBLEMS@", string.Join("\n", problems))
            .Replace("@SCENE@", string.IsNullOrWhiteSpace(scene) ? "(none)" : scene.Trim())
            .Replace("@LINE@", line.Trim());
    }

    public const string CaptionSystem = "You are a helpful image captioner.";

    private const string NoteLine = "A note from the person checking this picture (it may be Korean; trust it over the tags): ";

    private static readonly string KoreanAsk = Lf("""
        Translate the text below into natural Korean. Keep the meaning and add nothing. Reply with JSON only:
        {"korean": "the Korean translation, one plain string"}
        Text:
        @TEXT@
        """);

    /// <param name="note">다시 읽을 때 사람이 적은 메모. 비면 넣지 않는다.</param>
    /// <param name="textOnly">대사 · 쪽 종류 · 줄거리만 묻는다(그림 묘사는 그림 묘사 모델이 한다). 태그 힌트는 묘사에만 쓰여 넣지 않는다.</param>
    /// <param name="faithful">그림대로 보강: 장면 묘사에 "확실히 보이는 것만", 태그 힌트에 "안 맞는 태그는 빼라"를 더한다. 대사만 읽기는 그대로.</param>
    /// <param name="size">장면 문장 길이 — 짧게가 아니면 구도 · 그림 속 자리 · 보는 쪽 · 팔다리까지 더 길게 묻는다(설계 2026-12-27 N).</param>
    public static string Page(TagHintGroups? hints, string? note = null, bool textOnly = false, bool faithful = false, SceneLength size = SceneLengths.Default)
    {
        var ask = textOnly ? PageTextAsk
            : PageAsk.Replace("@DETAIL@", Framing(size) ? DetailFramed : Detail).Replace("@NOLOOKS@", NoLooks.Replace("Do not describe", "In \"scene\" do not describe"))
                .Replace("@INSIDE@", NoInside).Replace("@CLEAR@", faithful ? "\n" + FaithfulScene : "");
        if (!string.IsNullOrWhiteSpace(note)) ask += "\n" + NoteLine + note.Trim();
        if (hints is null || textOnly) return ask;
        static string Join(IReadOnlyList<string> tags) => tags.Count == 0 ? "-" : string.Join(", ", tags);
        bool men = hints.Men.Count > 0 || hints.Cast.Kind == CastKind.WithMen;
        return ask + HintNote
            .Replace("@PEOPLE@", Join(hints.People)).Replace("@CAST@", CastNote(hints.Cast)).Replace("@WOMEN@", Join(hints.Women))
            .Replace("@MEN@", men ? "\nabout the man/men: " + Join(hints.Men) : "").Replace("@OTHER@", Join(hints.Other))
            + TagGlossary.Note(hints.Women.Concat(hints.Men).Concat(hints.Other))
            + (faithful ? "\n" + FaithfulTags : "");
    }

    /// <summary>그림 묘사 모델(JoyCaption)에게: 길고 자세한 묘사 한 단락. 생김새 빼기와 나이 지시는 다른 질문과 같다.
    /// <paramref name="faithful"/>: 그림대로 보강 — 만화 쪽 줄 다음에 "확실히 보이는 것만"을 더한다.
    /// <paramref name="cast"/>: 그림 속 사람(태거) — 사람 줄을 거기에 맞춘다(설계 2026-12-25 D).
    /// <paramref name="tags"/>: 그 그림의 태그 낱말(<see cref="TagHints.ForCaption"/>) — 비지 않으면 사람 줄 다음에 싣는다(설계 2026-12-26 E).
    /// <paramref name="size"/>: 짧게가 아니면 배운 옵션 글로 샷 종류 · 시점 높이를, 앱 글로 그림 속 자리 · 보는 쪽 · 팔다리를 더 묻는다(설계 2026-12-27 N).
    /// <paramref name="core"/>: 컨셉 핵심(<see cref="ConceptWords.Core"/>, 설계 2026-12-30 AN) — 비지 않으면 그것이 어떻게 보이는지 자세히 묻는다.</summary>
    public static string Caption(bool faithful = false, PictureCast? cast = null, string tags = "", SceneLength size = SceneLengths.Default, string core = "") =>
        CaptionAsk.Replace("@PEOPLE@", CaptionPeopleAndTags(cast, tags, core)).Replace("@NOLOOKS@", NoLooks).Replace("@INSIDE@", NoInside).Replace("@CLEAR@", faithful ? "\n" + FaithfulCaption : "")
            .Replace("@FRAMING@", Framing(size) ? CaptionFraming : "");

    /// <summary>짧게(예전 질문 그대로)가 아닌가.</summary>
    private static bool Framing(SceneLength size) => SceneLengths.Known(size) != SceneLength.Short;

    /// <summary>ToriiGate의 시스템 말 — 만든 이의 예시 그대로(설계 2026-12-30 AO).</summary>
    public const string ToriiSystem = "You are image captioning expert. Describe user's picture according to requested format and instructions.";

    private const string ToriiLong = "Make a caption for given image with natural text. Use 2 to 5 paragraphs. Make your description long and vivid, mentioning all the details.\n";

    private const string ToriiShort = "The caption for image should be quite short without long purple prose and slop. Cover main objects and details.\n";

    /// <summary>ToriiGate에게: 만든 이가 배운 질문 틀 그대로(그 모델은 틀을 벗어나면 나빠진다고 한다, 설계 2026-12-30 AO) — 짧게면 "short", 그 밖에는 "long" 틀,
    /// 태그(<see cref="TagHints.ForCaption"/>)가 있으면 그 칸, 이름은 짐작하지 말라는 줄. 생김새 빼기 · 나이 지시 · 컨셉 핵심은 싣지 않는다(문장을 쓸 때 앱이 맡는다).</summary>
    public static string ToriiCaption(string tags = "", SceneLength size = SceneLengths.Default) =>
        "# Captioning format:\n" + (Framing(size) ? ToriiLong : ToriiShort) + "\n"
        + (string.IsNullOrWhiteSpace(tags) ? "" : "# Booru tags for the image\n[" + tags.Trim() + "]\n\n")
        + "# Characters on picture:\nAvoid to guess names for characters.\n";

    /// <summary>JoyCaption만: 그림 하나의 카드 문장. 길이는 Qwen의 서로 다른 그림 문장과 같다(같은 조건으로 비교 — 설계 2026-12-22 · 12-24).
    /// 짧게가 아니면 배운 샷 종류 옵션과 구도 · 자리부터의 차례로, 자세는 부위마다 묻는다(설계 2026-12-27 N · O).
    /// <paramref name="elsewhere"/>: 켜진 축이 고르는 칸은 Qwen 문장처럼 쓰지 않게 한다(O — 전에는 축을 몰라 시점 축이 있어도 카메라 각도를 물었다).
    /// <paramref name="concept"/>: 컨셉 것으로 고른 옷 · 부가 요소의 고정 태그 낱말 — 같은 말로 부르게 한다(설계 2026-12-28 Q).</summary>
    public static string CaptionLine(PictureCast? cast = null, string tags = "", SceneLength size = SceneLengths.Default, Elsewhere elsewhere = Elsewhere.None,
        ConceptWords? concept = null) => CaptionLineAsk
        .Replace("@WORDS@", size.Words(story: false).ToString(global::System.Globalization.CultureInfo.InvariantCulture))
        .Replace("@SENTENCES@", size.Sentences())
        .Replace("@ORDER@", CaptionOrder(size, elsewhere, concept))
        .Replace("@PEOPLE@", CaptionPeopleAndTags(cast, tags, concept?.Core)).Replace("@NOLOOKS@", NoLooks).Replace("@INSIDE@", NoInside);

    /// <summary>JoyCaption 카드 문장의 차례와 축이 고르는 칸 빼기. 축이 없으면 짧게는 예전 글 그대로.</summary>
    private static string CaptionOrder(SceneLength size, Elsewhere elsewhere, ConceptWords? concept)
    {
        bool expression = elsewhere.HasFlag(Elsewhere.Expression), camera = elsewhere.HasFlag(Elsewhere.Viewpoint);
        bool posed = elsewhere.HasFlag(Elsewhere.Pose) || elsewhere.HasFlag(Elsewhere.Position);
        string order = !Framing(size)
            ? camera ? CaptionLineOrder.Replace(", the place, and the camera angle.", " and the place.") : CaptionLineOrder
            : (camera ? "" : ShotType + "\n") + CaptionLineFramedOrder
                .Replace("@FRAME@", camera ? "" : CaptionFrame)
                .Replace("@POSE@", posed ? "" : CaptionPose)
                .Replace("@FACING@", camera ? "" : "which way the chest and hips face, ")
                .Replace("@GAZE@", camera ? "" : " and where they look")
                .Replace("@PLACES@", camera ? "what is in front of them and behind them" : "what is in the foreground and the background");
        // 옷 · 부가 요소 빼기(설계 2026-12-28 Q): 옷 대신 벗은 정도, 소품은 묻지 않는다
        if (elsewhere.HasFlag(Elsewhere.Clothing))
            order = order.Replace("then their clothing as it is seen and how undressed they are", "then how undressed they are and which parts of their bodies are bare");
        if (elsewhere.HasFlag(Elsewhere.Props)) order = order.Replace(", the main objects", "").Replace("then the main objects and the place", "then the place");
        string notes = ElsewhereNote(elsewhere)
            + (!elsewhere.HasFlag(Elsewhere.Clothing) && concept is { Clothing.Length: > 0 } ? " Call her outfit by these words: " + concept.Clothing + "." : "")
            + (!elsewhere.HasFlag(Elsewhere.Props) && concept is { Extras.Length: > 0 } ? " Her props and body decorations are: " + concept.Extras + " - call them by these words." : "");
        return notes.Length == 0 ? order : order + "\n" + notes.Trim();
    }

    public static string Facts(string notes, bool pictureMode) => FactsAsk
        .Replace("@INTRO@", pictureMode ? PictureIntro : DialogueIntro)
        .Replace("@LABEL@", pictureMode ? "Picture descriptions" : "Text")
        .Replace("@NOTES@", notes);

    public static string ChunkSummary(string notes) => ChunkAsk.Replace("@NOTES@", notes);

    /// <summary>사실 묻기의 한국어 줄거리가 영어로 올 때가 많다(지시를 어김) — 따로 옮겨 달라고 한다.</summary>
    public static string ToKorean(string text) => KoreanAsk.Replace("@TEXT@", text);

    /// <summary>전제 한 문장. <paramref name="elsewhere"/> · <paramref name="concept"/>: 옷 · 부가 요소 선택(설계 2026-12-28 Q) — 빼기면 옷 대신 벗은 정도와 빼라는 말,
    /// 컨셉 것이면 고정 태그의 낱말로. 둘 다 없으면 예전 질문 그대로.</summary>
    public static string Premise(string factsJson, Elsewhere elsewhere = Elsewhere.None, ConceptWords? concept = null) => PremiseAsk
        .Replace("@WEARS@", (elsewhere.HasFlag(Elsewhere.Clothing) ? PremiseWearsBare
            : concept is { Clothing.Length: > 0 } ? PremiseWearsConcept.Replace("@WORDS@", concept.Clothing) : PremiseWearsAsSeen)
            .Replace("body decoration or accessories", elsewhere.HasFlag(Elsewhere.Props) ? "accessories" : "body decoration or accessories"))
        .Replace("@NOLOOKS@", NoLooks + PartNotes(elsewhere, concept))
        .Replace("@FACTS@", factsJson);

    /// <summary>전제 · JoyCaption에 붙일 옷 · 부가 요소 말(빼기 · 컨셉 것의 소품). 없으면 빈 글.</summary>
    private static string PartNotes(Elsewhere elsewhere, ConceptWords? concept) =>
        (elsewhere.HasFlag(Elsewhere.Clothing) ? NoClothing : "") + (elsewhere.HasFlag(Elsewhere.Props) ? NoProps
            : concept is { Extras.Length: > 0 } ? " Her props and body decorations are the same in every picture: " + concept.Extras + " - call them by these words." : "");

    /// <summary>서로 다른 그림 한 장의 문장. 다른 그림 · 전제 · 대사는 보이지 않는다.
    /// <paramref name="tags"/>: 그 그림의 카드 · 고정 태그 낱말(<see cref="TagHints.Words"/>) — 비면 넣지 않는다.
    /// <paramref name="elsewhere"/>: 레시피의 켜진 축이 고르는 칸 — 문장에 쓰지 않는다(한 줄에서 부딪힌다).
    /// <paramref name="seen"/>: 그 그림을 함께 싣는다 — 묘사와 다르면 그림을 따르라고 한다.
    /// <paramref name="cast"/>: 그림 속 사람(태거, 설계 2026-12-25 D) — 확신할 때만 말하고, 남자를 예로 드는 말은 남자가 있을 때만.
    /// <paramref name="size"/>: 문장 길이 — 짧게는 예전 질문 그대로, 아니면 구도부터 차례를 정해 묻는다(설계 2026-12-27 N).</summary>
    public static string Picture(string scene, string tags = "", Elsewhere elsewhere = Elsewhere.None, bool seen = false, PictureCast? cast = null,
        SceneLength size = SceneLengths.Default, ConceptWords? concept = null) =>
        Fill((Framing(size) ? PictureFramedAsk : PictureAsk).Replace("@LENGTH@", Length(size, story: false)), tags, elsewhere, " and their pose", seen, cast, scene,
            Props(Framing(size) ? " and notable props" : " notable props,", elsewhere, concept), concept).Replace("@SCENE@", scene);

    /// <summary>이어지는 작품 한 쪽의 문장. <paramref name="seen"/> · <paramref name="size"/>는 <see cref="Picture"/>와 같다.</summary>
    public static string Line(string premise, string text, string scene, string tags = "", Elsewhere elsewhere = Elsewhere.None, bool seen = false,
        PictureCast? cast = null, SceneLength size = SceneLengths.Default, ConceptWords? concept = null) =>
        Fill((Framing(size) ? LineFramedAsk : LineAsk).Replace("@LENGTH@", Length(size, story: true)), tags, elsewhere, " and her pose", seen, cast, scene,
            Props(Framing(size) ? " notable props and where they are," : ", notable props and where", elsewhere, concept), concept)
            .Replace("@PREMISE@", premise)
            .Replace("@TEXT@", string.IsNullOrWhiteSpace(text) ? "(none)" : text)
            .Replace("@SCENE@", scene);

    /// <summary>나이 지시: 남자가 없다고 확신하면 남자를 부르지 않는다(girl 금지는 그대로).</summary>
    private static string Adult(string ask, PictureCast? cast) => ask.Replace("@ADULT@", cast?.NoMan == true ? AdultWomen : AdultWords);

    /// <param name="scene">그림 설명 — 헷갈리는 낱말(gaping 등)의 풀이를 찾는 데만 쓴다(<see cref="TagGlossary"/>).</param>
    /// <param name="props">소품을 묻는 말(<see cref="Props"/> — 질문마다 글이 달라 부르는 쪽이 만든다).</param>
    private static string Fill(string ask, string tags, Elsewhere elsewhere, string pose, bool seen, PictureCast? cast, string scene, string props, ConceptWords? concept)
    {
        bool expression = elsewhere.HasFlag(Elsewhere.Expression), camera = elsewhere.HasFlag(Elsewhere.Viewpoint);
        bool posed = elsewhere.HasFlag(Elsewhere.Pose), position = elsewhere.HasFlag(Elsewhere.Position);
        var note = string.IsNullOrWhiteSpace(tags) ? ""
            : TagsNote.Replace("@TAGS@", tags.Trim()).Replace("@POSEDETAIL@", posed ? "" : " details of the pose,");
        return Adult(ask, cast)
            .Replace("@CAST@", CastNote(cast))
            .Replace("@GLOSS@", TagGlossary.Note(TagGlossary.Split(tags), scene))
            .Replace("@SEEN@", seen ? Seen : "")
            .Replace("@SHOWN@", seen ? "the picture" : "the picture description")
            .Replace("@TAGS@", note + CoreLine(CoreNote, concept?.Core))
            .Replace("@PLAIN@", Plain)
            .Replace("@NOLOOKS@", NoLooks + " " + NoInside + WhoseFor(cast))
            .Replace("@POSE@", posed ? "" : pose)
            // 자세히(설계 2026-12-27 N): 구도 축이면 구도 · 그림 속 자리를, 자세 · 체위 축이면 몸 놓임을 뺀다 — 한 줄에 둘이 되면 부딪힌다
            .Replace("@FRAME@", camera ? "First " : Framed)
            .Replace("@BODY@", posed || position ? "" : BodyPlaced)
            .Replace("@FACING@", camera ? "" : Facing)
            .Replace("@GAZE@", camera ? "" : Gaze)
            .Replace("@OTHERS@", cast?.Kind == CastKind.WomanAlone ? "" : OthersOwn)
            .Replace("@THEIRPLACE@", camera ? "where they are in relation to her" : "where they are in the picture and in relation to her")
            .Replace("@THEIRBODY@", posed || position ? "" : ", how their body is placed,")
            .Replace("@PLACES@", camera ? ToHer : InPicture)
            .Replace("@EXPRESSION@", expression ? "" : " her expression,")
            .Replace("@WEARS@", Wears(elsewhere, concept))
            .Replace("@PROPS@", props)
            .Replace("@CAMERA@", camera ? "" : " the camera angle,")
            .Replace("@ELSEWHERE@", ElsewhereNote(elsewhere))
            .Replace(",.", ".");   // 소품을 빼고 표정도 축이면 "how undressed she is,." — 쉼표만 남는다
    }
}
