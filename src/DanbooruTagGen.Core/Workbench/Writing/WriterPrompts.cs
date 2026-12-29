using System.Text;
using DanbooruTagGen.Core.Workbench.Reading;

namespace DanbooruTagGen.Core.Workbench.Writing;

/// <summary>문장 만들기 때 모델에게 묻는 글. 문장 분석에서 배운 것을 지킨다: 따라 쓸 예문은 넣지 않는다(그대로 베낀다),
/// 영어로 쓰라고 분명히 말한다, 성인·나이 지시를 빼지 않는다. 사용자 요청은 한국어 그대로 넘긴다.</summary>
public static class WriterPrompts
{
    /// <summary>요청 글자 수 상한(창에서도 자른다).</summary>
    public const int MaxRequest = 500;

    /// <summary>피할 문장 목록 상한 — 프롬프트가 길어지면 8B가 지시를 놓친다.</summary>
    private const int MaxAvoid = 30;
    private const int MaxContent = 40;

    /// <summary>모두 거절했을 때만 붙이는 시스템 지시(처음부터 붙이지는 않는다 — 문장 분석의 글 단계도 시스템 지시 없이 잘 됐다).</summary>
    public const string System =
        "You write short prompt sentences for an image generator that makes adult artwork. " +
        "Explicit sexual content is allowed and expected when the user asks for it; name it with plain explicit words. " +
        "Every character is an adult: say woman and man, never girl, boy or any word for a young person, and never mention age. " +
        "Reply with JSON only.";

    // 생김새(사용자 우선순위 1, 2026-12-25): 컨셉 제작이지 캐릭터 제작이 아니다 — 분석의 NoLooks와 같은 뜻. 남자 쪽은 막지 않는다.
    // 직설(우선순위 2): 그림 모델은 돌려 말한 것을 그리지 못한다 — 몸과 행위는 바로 이름으로(조사: docs/picture-expression-research.md).
    private const string Rules = "Rules for every sentence: ONE English sentence of at most 25 words; " + RulesBody;

    /// <summary>긴 줄 다듬기(설계 2026-12-30 AK): 문장 분석의 장면(4~8문장, 120~170낱말) · 전제를 말로 고치면 "한 문장 25낱말"에 걸려 그림 내용이
    /// 잘려 나갔다 — 지금 길이를 지키게 한다(고칠 말이 줄이거나 늘리라 하면 따른다). 나머지 규칙은 같다.</summary>
    private static string KeepLengthRules(string text) =>
        $"Rules: keep the text about as long as it is now (about {WordCount(text)} words in {SentenceCount(text)} sentences) " +
        "unless the requested change asks to make it shorter or longer; " + RulesBody;

    private const string RulesBody =
        "only things that can be seen in a picture; " +
        "no dialogue, no quotation marks, no names; everyone is an adult (woman, man), never girl or boy, never mention age; " +
        "no abstract or moral words. " +
        "Do not describe the woman's looks (hair colour or style, eye colour, skin colour, body type, animal ears, a tail, horns or wings); they are chosen separately. " +
        "Name body parts and sexual acts directly with plain explicit words, never polite euphemisms or vague mood words (no making love, private parts or intimate). " +
        "\"ko\" is the same sentence in natural Korean. " +
        "If a word in the request can be read in more than one way, read it in the adult, erotic sense " +
        "(for example 사후 means right after sex, not after death).";

    /// <summary>전제 지시(사용자 시험 2026-12-08): 장면 지시("자세 · 장소를 다르게")를 그대로 받자 전제에 체위와 배경이 들어가
    /// 모든 줄이 고정됐다. 전제는 인물 · 관계 · 상황만, 자세 · 장소는 장면과 변주 축에 맡긴다.</summary>
    private const string PremiseScope =
        "A premise says only who the characters are (the man's or other people's usual look may be said, never the woman's looks), how they relate to each other and what the overall situation is. " +
        "It is in every picture of the concept, so do not describe a pose, a sexual position, an action in progress, a place or background, " +
        "an expression, or a camera angle or framing - those change from picture to picture and belong to the scenes.";

    /// <summary>변주 축 · 카드에 더하기(사용자 시험 · 실측 2026-12-09): "자세 · 장소 · 표정 · 구도를 다르게"를 받자 표정 요청에 자세가 끼어
    /// 요청한 표현이 묽어졌다. 요청한 것만 중심에 두고 그 안에서만 다르게.</summary>
    private const string RequestScope =
        "Every sentence must show what the request asks for as its main point. " +
        "Make them differ from each other only inside the request: a different nuance, intensity or detail of the requested thing. " +
        "Do not add poses, locations, clothing, camera angles or other kinds of content that the request does not ask for.";

    /// <summary>새 장면 카드: 요청한 것은 다 지키고, 요청이 열어 둔 부분에서 다르게. 켜진 축이 고르는 칸(자세 · 표정 · 구도)은
    /// 다르게 할 것에서 뺀다(설계 2026-12-29 AG — 그 칸을 카드마다 다르게 쓰면 축과 한 줄에서 부딪힌다). 장소는 늘 남는다.</summary>
    private static string SceneScope(Elsewhere owned)
    {
        var open = new List<string>(4);
        if (!owned.HasFlag(Elsewhere.Pose) && !owned.HasFlag(Elsewhere.Position)) open.Add("pose");
        open.Add("place");
        if (!owned.HasFlag(Elsewhere.Expression)) open.Add("expression");
        if (!owned.HasFlag(Elsewhere.Viewpoint)) open.Add("framing");
        if (open.Count == 1) open.Add("what happens");
        return "Every sentence must keep everything the request asks for. " +
               "Make them differ from each other only in what the request leaves open: " + Or(open) + ".";
    }

    // 컨셉 바탕(설계 2026-12-29 AG): 다른 곳이 고르는 칸 — 분석 쪽(NoExpression 등)과 같은 뜻이지만 요청이 시킨 것은 막지 않는다.
    private static readonly (Elsewhere Flag, string En)[] OwnedParts =
    [
        (Elsewhere.Expression, "her facial expression"),
        (Elsewhere.Viewpoint, "the camera angle and framing"),
        (Elsewhere.Pose, "her body pose"),
        (Elsewhere.Position, "the sex position"),
        (Elsewhere.Clothing, "her clothing and accessories"),
        (Elsewhere.Props, "props, toys and body decorations"),
    ];

    /// <summary>그림 바탕의 축(설계 2026-12-29 AG): 그림에서 온 장면은 자세 · 구도 · 옷 · 장소를 자세히 정한다 — 축은 시키지 않으면 그것을 말하지 않는다.</summary>
    private static string PictureScenes(string asks) =>
        "Most scenes of this concept come from reference pictures and already describe the body pose, the framing, the clothing and the place in detail; " +
        $"unless {asks} asks for them, a sentence here does not state any of them and adds only what such a scene leaves open.";

    private const string RequestAsks = "the request";

    /// <summary>다듬기에서 사용자의 말은 "Requested change"다 — 고칠 말이 시킨 것도 막지 않는다.</summary>
    private const string ChangeAsks = "the requested change or the original request";

    /// <summary>자리 규칙: 맡은 칸(전제는 옷 · 소품만 — 나머지는 전제 지시가 이미 뺀다), 그림 바탕의 축이면 그림 문구. 모두 <paramref name="asks"/>가 시키면 막지 않는다.</summary>
    private static void AppendBase(StringBuilder sb, WriterContext ctx, string asks = RequestAsks)
    {
        var owned = ctx.IsPremise ? ctx.Base.Owned & (Elsewhere.Clothing | Elsewhere.Props) : ctx.Base.Owned;
        var parts = OwnedNames(owned);
        if (parts.Count > 0)
            sb.AppendLine("Other parts of the prompt already choose " + And(parts) + $"; do not describe them unless {asks} asks for them.");
        if (ctx.ForAxis && ctx.Base.FromPictures) sb.AppendLine(PictureScenes(asks));
    }

    /// <summary>맡은 칸의 영어 이름(<see cref="ExpressionIdeas"/>도 쓴다).</summary>
    internal static IReadOnlyList<string> OwnedNames(Elsewhere owned) => OwnedParts.Where(p => owned.HasFlag(p.Flag)).Select(p => p.En).ToList();

    private static string Or(IReadOnlyList<string> items) => Join(items, " or ");

    internal static string And(IReadOnlyList<string> items) => Join(items, " and ");

    private static string Join(IReadOnlyList<string> items, string last) =>
        items.Count <= 1 ? string.Concat(items) : string.Join(", ", items.Take(items.Count - 1)) + last + items[^1];

    private const string ConceptOnAdds = "Use the concept to stay consistent, but do not add characters, creatures, places or objects that the request does not ask for.";
    private const string ConceptOffAdds = "Do not add characters, creatures, locations, objects or story details that the request does not mention.";

    /// <summary>요청 줄과, 요청에 든 체위 · 표현 낱말의 뜻(<see cref="WriterGlossary"/>).</summary>
    private static void AppendRequest(StringBuilder sb, string request)
    {
        sb.AppendLine("The user's request (it may be in Korean): " + Cap(request));
        var words = WriterGlossary.For(Cap(request));
        if (words.Count > 0)
            sb.AppendLine("Meaning of words in the request: " + string.Join("; ", words.Select(w => $"{w.Word} = {w.Meaning}")));
    }

    /// <param name="overused">받은 후보에 너무 자주 나온 낱말(<see cref="WriterRepeats.Overused"/>) — 다른 말을 쓰라고만 하고 거르지는 않는다.</param>
    public static string Batch(string request, WriterContext ctx, IReadOnlyList<string> avoid, int count, IReadOnlyList<string>? banned = null,
        IReadOnlyList<string>? overused = null)
    {
        var sb = new StringBuilder();
        sb.AppendLine("You write sentences for an image-generation prompt (adult artwork).");
        AppendContext(sb, ctx);
        if (ctx.ShowConcept)
        {
            // 컨셉을 섞지 않을 때는 피할 문장도 보이지 않는다 — 거기 든 컨셉 낱말을 가져다 쓴다. 겹침은 앱이 받은 뒤 거른다.
            sb.AppendLine("Sentences that already exist - do not repeat or paraphrase them:");
            AppendList(sb, avoid.TakeLast(MaxAvoid).ToList(), "(none)");
        }
        AppendRequest(sb, request);
        if (overused is { Count: > 0 })
            sb.AppendLine("These words are used too often already, describe the same thing with other visible details instead: " + string.Join(", ", overused) + ".");
        if (banned is { Count: > 0 })
            sb.AppendLine("Never use these words in any form: " + string.Join(", ", banned.Select(FormsText)) + ". Find other words for the same idea.");
        sb.AppendLine();
        sb.AppendLine(ctx.Focus switch
        {
            WriterFocus.Premise => $"Write {count} different candidate premises that fulfil the request. " + PremiseScope + " " +
                                   "Make them differ from each other in how they set up the characters, their relationship or the situation.",
            WriterFocus.Scenes => $"Write {count} different candidate sentences that fulfil the request" + (ctx.ShowConcept ? " and fit the concept. " : ". ") +
                                  SceneScope(ctx.Base.Owned) + " " + (ctx.ShowConcept ? ConceptOnAdds : ConceptOffAdds),
            _ => $"Write {count} different candidate sentences. " + RequestScope + " " +
                 (ctx.ShowConcept ? "Use the concept only to stay consistent." : ConceptOffAdds),
        });
        AppendBase(sb, ctx);
        sb.AppendLine(Rules);
        sb.AppendLine("First write in \"understood\" what the request asks for, in one line of plain English.");
        sb.AppendLine($"Reply with JSON only: {{\"understood\":\"...\",\"candidates\":[{{\"en\":\"...\",\"ko\":\"...\"}}]}} with exactly {count} items.");
        return sb.ToString();
    }

    /// <summary>퍼뜨리기: 방향마다 한 문장. 답의 칸이 방향 키라 스키마가 방향을 빠뜨리지 못하게 한다.</summary>
    public static string Spread(string request, WriterContext ctx, IReadOnlyList<string> avoid, IReadOnlyList<WriterDirection> directions)
    {
        var sb = new StringBuilder();
        sb.AppendLine("You write sentences for an image-generation prompt (adult artwork).");
        AppendContext(sb, ctx);
        if (ctx.ShowConcept)
        {
            sb.AppendLine("Sentences that already exist - do not repeat or paraphrase them:");
            AppendList(sb, avoid.TakeLast(MaxAvoid).ToList(), "(none)");
        }
        if (Cap(request).Length > 0) AppendRequest(sb, request);
        else sb.AppendLine("The user's request: (none - just vary the scene)");
        sb.AppendLine();
        sb.AppendLine("Write one sentence for each direction below. Each sentence must follow its own direction and be clearly different from the others.");
        if (ctx.Scene is { Count: > 0 })
            // 실측(2026-12-08): "장면 전체를 한 문장으로"만 주면 구도·주변 방향에서 장면이 빠진 조각("Close-up, low angle…")이 나왔다.
            // 장면 문장을 고쳐 쓰는 일로 못박는다.
            sb.AppendLine("Each answer rewrites the scene sentence: keep who is there, what they are doing and where, " +
                          "and change only what its direction says. Every answer must still show the whole scene in one full sentence " +
                          "and keep everything in the scene true.");
        sb.AppendLine(ctx.ShowConcept
            ? "Use the concept to stay consistent, but do not add characters, creatures or objects that the request or the direction does not call for."
            : "Do not add characters, creatures, objects or story details that the request or the direction does not call for.");
        sb.AppendLine("Directions:");
        foreach (var d in directions) sb.AppendLine($"- \"{d.Key}\": {d.Instruction}");
        AppendBase(sb, ctx);
        sb.AppendLine(Rules);
        sb.AppendLine("First write in \"understood\" what the request asks for, in one line of plain English.");
        sb.AppendLine("Reply with JSON only: {\"understood\":\"...\"" +
                      string.Concat(directions.Select(d => $",\"{d.Key}\":{{\"en\":\"...\",\"ko\":\"...\"}}")) + "}");
        return sb.ToString();
    }

    /// <summary>다듬기. 실측(2026-12-07): 원문을 앞에 두고 "나머지는 그대로"로 끝내면 8B가 원문을 그대로 돌려줬다.
    /// 그래서 바꿀 점을 먼저 영어로 적게 하고(스키마에서 change가 en보다 앞), 원문과 달라야 한다고 못박는다.
    /// <paramref name="repeated"/>: 지난 답이 원문 그대로였다 — 다시 물을 때 그 사실을 알린다.</summary>
    /// <param name="keepLength">긴 줄(문장 분석의 장면 · 전제 — 설계 2026-12-30 AK): 지금 길이를 지키고 고칠 말이 건드리지 않는 것은 그대로 둔다.</param>
    /// <param name="shrank">지난 답이 원문보다 많이 짧았다 — 다시 물을 때 그 사실을 알린다.</param>
    public static string Refine(WriterCandidate original, string instruction, string request, WriterContext ctx, bool repeated = false,
        bool keepLength = false, bool shrank = false)
    {
        var sb = new StringBuilder();
        sb.AppendLine("You rewrite one sentence of an image-generation prompt (adult artwork).");
        AppendContext(sb, ctx);
        if (!ctx.ShowConcept) sb.AppendLine("Do not add characters, creatures, locations or objects that the sentence and the change do not mention.");
        if (ctx.IsPremise) sb.AppendLine("The sentence is the premise. " + PremiseScope);
        sb.AppendLine("The original request: " + Cap(request));
        sb.AppendLine();
        sb.AppendLine("Original sentence: " + original.En);
        sb.AppendLine("Requested change (it may be in Korean): " + Cap(instruction));
        var words = WriterGlossary.For(Cap(request) + " " + Cap(instruction));
        if (words.Count > 0)
            sb.AppendLine("Meaning of words: " + string.Join("; ", words.Select(w => $"{w.Word} = {w.Meaning}")));
        if (repeated) sb.AppendLine("Your last answer repeated the original sentence unchanged. This time you must apply the change.");
        if (shrank) sb.AppendLine("Your last answer was much shorter than the original and lost its details. Keep the original's length and change only what the requested change is about.");
        sb.AppendLine("First write the requested change in plain English in \"change\". Then write the new sentence in \"en\": " +
                      "apply the change fully and keep the other parts of the original. The new sentence must be different from the original.");
        if (keepLength)
            sb.AppendLine("Change only what the requested change is about and copy every other sentence and detail of the original as it is - " +
                          "the original describes a reference picture in detail, and those details must stay.");
        AppendBase(sb, ctx, ChangeAsks);
        sb.AppendLine(keepLength ? KeepLengthRules(original.En) : Rules);
        sb.AppendLine("Reply with JSON only: {\"change\":\"...\",\"en\":\"...\",\"ko\":\"...\"}");
        return sb.ToString();
    }

    /// <summary>[다른 말로]로 피할 낱말의 같은 뜻 말을 묻는다(설계 2026-12-11): 낱말을 막아도 yield · give in처럼 같은 뜻이 되풀이됐다.
    /// 뜻 비교 모델은 낱말 하나씩으로는 같은 뜻과 상관없는 낱말을 못 갈라서(실측) 언어 모델에 묻는다.</summary>
    public static string Synonyms(IReadOnlyList<string> words, IReadOnlyList<string> sentences)
    {
        var sb = new StringBuilder();
        sb.AppendLine("These sentences for an image prompt keep repeating some words. For each word below, list up to 6 other English words or short phrases " +
                      "(1-3 words) that these sentences could use to say the same thing here. Only synonyms or near-synonyms with the same meaning, " +
                      "not related ideas, not body parts, not the word itself in another form.");
        sb.AppendLine("Words: " + string.Join(", ", words));
        sb.AppendLine("Sentences:");
        foreach (var s in sentences) sb.AppendLine("- " + s);
        sb.AppendLine("Reply with JSON only: {\"items\":[{\"word\":\"...\",\"same\":[\"...\"]}]}");
        return sb.ToString();
    }

    public const string SynonymsSchema =
        "{\"type\":\"object\",\"properties\":{\"items\":{\"type\":\"array\",\"items\":{\"type\":\"object\",\"properties\":" +
        "{\"word\":{\"type\":\"string\",\"maxLength\":40},\"same\":{\"type\":\"array\",\"maxItems\":6,\"items\":{\"type\":\"string\",\"maxLength\":40}}}," +
        "\"required\":[\"word\",\"same\"]}}},\"required\":[\"items\"]}";

    private static string FormsText(string word)
    {
        var forms = WriterRepeats.FormsOf(word);
        return forms.Count > 1 ? $"{forms[0]} ({string.Join(", ", forms.Skip(1))})" : forms[0];
    }

    public static string BatchSchema(int count) =>
        "{\"type\":\"object\",\"properties\":{\"understood\":{\"type\":\"string\",\"maxLength\":200}," +
        "\"candidates\":{\"type\":\"array\",\"minItems\":" + count + ",\"maxItems\":" + count +
        ",\"items\":" + ItemSchema + "}},\"required\":[\"understood\",\"candidates\"]}";

    /// <summary>퍼뜨리기 답: understood 다음 방향 키마다 후보 하나, 모두 필수(방향 순서대로 쓰게 된다).</summary>
    public static string SpreadSchema(IReadOnlyList<WriterDirection> directions) =>
        "{\"type\":\"object\",\"properties\":{\"understood\":{\"type\":\"string\",\"maxLength\":200}" +
        string.Concat(directions.Select(d => $",\"{d.Key}\":{ItemSchema}")) +
        "},\"required\":[\"understood\"" + string.Concat(directions.Select(d => $",\"{d.Key}\"")) + "]}";

    /// <summary>다듬기 답: 바꿀 점(영어) → 새 문장 → 뜻. 속성 순서대로 쓰게 된다(서버가 스키마를 문법으로 바꿀 때 순서를 지킨다).
    /// 길이는 장면 문장(2~3문장, 60낱말 남짓)도 담게(2026-12-24 — 영어 300자에서 잘렸다).</summary>
    public const string RefineSchema =
        "{\"type\":\"object\",\"properties\":{\"change\":{\"type\":\"string\",\"maxLength\":200},\"en\":{\"type\":\"string\",\"maxLength\":600},\"ko\":{\"type\":\"string\",\"maxLength\":500}},\"required\":[\"change\",\"en\",\"ko\"]}";

    /// <summary>다듬기 답 형식: 카드 한도(<see cref="WriterFilter.MaxWords"/>)면 <see cref="RefineSchema"/>, 긴 줄이면 한도만큼 넉넉히
    /// (영어 = 한도×10자, 한국어 = 한도×6자 — 600자에서 끊겨 장면이 잘렸다, 설계 2026-12-30 AK).</summary>
    public static string RefineSchemaFor(int maxWords) => maxWords <= WriterFilter.MaxWords ? RefineSchema
        : "{\"type\":\"object\",\"properties\":{\"change\":{\"type\":\"string\",\"maxLength\":200},\"en\":{\"type\":\"string\",\"maxLength\":" + maxWords * 10 +
          "},\"ko\":{\"type\":\"string\",\"maxLength\":" + maxWords * 6 + "}},\"required\":[\"change\",\"en\",\"ko\"]}";

    internal static int WordCount(string text) => text.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries).Length;

    /// <summary>문장 수: 마침표 · 느낌표 · 물음표 뒤 빈칸으로 나눈 조각(끝에 마침표가 없어도 한 문장).</summary>
    internal static int SentenceCount(string text) =>
        Math.Max(1, global::System.Text.RegularExpressions.Regex.Split(text.Trim(), @"(?<=[.!?])\s+").Count(s => s.Trim().Length > 0));

    private const string ItemSchema =
        "{\"type\":\"object\",\"properties\":{\"en\":{\"type\":\"string\",\"maxLength\":300},\"ko\":{\"type\":\"string\",\"maxLength\":200}},\"required\":[\"en\",\"ko\"]}";

    private static void AppendContext(StringBuilder sb, WriterContext ctx)
    {
        if (!ctx.ShowConcept)
        {
            sb.AppendLine("Where the sentences go: " + ctx.TargetDescription);
            if (ctx.Subject is { } subject) sb.AppendLine($"The sentences are about {subject}. Do not add anyone else unless the request asks.");
            AppendScene(sb, ctx);
            return;
        }
        sb.AppendLine("Concept: " + ctx.RecipeName);
        sb.AppendLine("Premise (already in every prompt, do not repeat it): " + (ctx.Premises.Count == 0 ? "(none)" : string.Join(" / ", ctx.Premises)));
        sb.AppendLine("Where the sentences go: " + ctx.TargetDescription);
        if (ctx.Scene is { Count: > 0 })
        {
            AppendScene(sb, ctx);
            return;
        }
        sb.AppendLine("What is already there:");
        AppendList(sb, ctx.TargetContent.Take(MaxContent).ToList(), "(nothing yet)");
    }

    /// <summary>장면 넓히기의 씨앗 카드(문장과 태그). 컨셉 섞기와 상관없이 보인다.</summary>
    private static void AppendScene(StringBuilder sb, WriterContext ctx)
    {
        if (ctx.Scene is not { Count: > 0 } scene) return;
        sb.AppendLine("The scene to vary - everything in it must stay true:");
        AppendList(sb, scene.Take(MaxContent).ToList(), "(empty)");
    }

    private static void AppendList(StringBuilder sb, IReadOnlyList<string> items, string empty)
    {
        if (items.Count == 0) sb.AppendLine("- " + empty);
        foreach (var item in items) sb.AppendLine("- " + item);
    }

    private static string Cap(string text)
    {
        text = (text ?? "").Trim();
        return text.Length <= MaxRequest ? text : text[..MaxRequest];
    }
}
