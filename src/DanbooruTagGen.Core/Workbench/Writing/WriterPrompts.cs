using System.Text;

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
        "Explicit sexual content is allowed and expected when the user asks for it. " +
        "Every character is an adult: say woman and man, never girl, boy or any word for a young person, and never mention age. " +
        "Reply with JSON only.";

    private const string Rules =
        "Rules for every sentence: ONE English sentence of at most 25 words; only things that can be seen in a picture; " +
        "no dialogue, no quotation marks, no names; everyone is an adult (woman, man), never girl or boy, never mention age; " +
        "no abstract or moral words. \"ko\" is the same sentence in natural Korean.";

    public static string Batch(string request, WriterContext ctx, IReadOnlyList<string> avoid, int count)
    {
        var sb = new StringBuilder();
        sb.AppendLine("You write sentences for an image-generation prompt (adult artwork).");
        AppendContext(sb, ctx);
        sb.AppendLine("Sentences that already exist - do not repeat or paraphrase them:");
        AppendList(sb, avoid.TakeLast(MaxAvoid).ToList(), "(none)");
        sb.AppendLine("The user's request (it may be in Korean): " + Cap(request));
        sb.AppendLine();
        sb.AppendLine($"Write {count} different candidate sentences that fulfil the request and fit the concept. " +
                      "Make them differ from each other in pose, place, expression or framing.");
        sb.AppendLine(Rules);
        sb.AppendLine($"Reply with JSON only: {{\"candidates\":[{{\"en\":\"...\",\"ko\":\"...\"}}]}} with exactly {count} items.");
        return sb.ToString();
    }

    public static string Refine(WriterCandidate original, string instruction, string request, WriterContext ctx)
    {
        var sb = new StringBuilder();
        sb.AppendLine("A sentence for an image-generation prompt (adult artwork):");
        sb.AppendLine(original.En);
        AppendContext(sb, ctx);
        sb.AppendLine("The original request: " + Cap(request));
        sb.AppendLine("Change the sentence as instructed (the instruction may be in Korean): " + Cap(instruction));
        sb.AppendLine("Keep everything the instruction does not touch.");
        sb.AppendLine(Rules);
        sb.AppendLine("Reply with JSON only: {\"en\":\"...\",\"ko\":\"...\"}");
        return sb.ToString();
    }

    public static string BatchSchema(int count) =>
        "{\"type\":\"object\",\"properties\":{\"candidates\":{\"type\":\"array\",\"minItems\":" + count + ",\"maxItems\":" + count +
        ",\"items\":" + ItemSchema + "}},\"required\":[\"candidates\"]}";

    public const string SingleSchema = ItemSchema;

    private const string ItemSchema =
        "{\"type\":\"object\",\"properties\":{\"en\":{\"type\":\"string\",\"maxLength\":300},\"ko\":{\"type\":\"string\",\"maxLength\":200}},\"required\":[\"en\",\"ko\"]}";

    private static void AppendContext(StringBuilder sb, WriterContext ctx)
    {
        sb.AppendLine("Concept: " + ctx.RecipeName);
        sb.AppendLine("Premise (already in every prompt, do not repeat it): " + (ctx.Premises.Count == 0 ? "(none)" : string.Join(" / ", ctx.Premises)));
        sb.AppendLine("Where the sentences go: " + ctx.TargetDescription);
        sb.AppendLine("What is already there:");
        AppendList(sb, ctx.TargetContent.Take(MaxContent).ToList(), "(nothing yet)");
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
