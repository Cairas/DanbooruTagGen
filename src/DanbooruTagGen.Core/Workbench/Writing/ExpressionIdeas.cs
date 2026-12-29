using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using DanbooruTagGen.Core.Workbench.Reading;

namespace DanbooruTagGen.Core.Workbench.Writing;

/// <summary>제안이 들어갈 자리: 새 변주 축(어느 장면에나 붙는 작은 변화) 또는 새 장면 카드.</summary>
public enum IdeaPlace { Axis, Card }

/// <summary>[표현 제안…]의 제안 하나: 한국어 이름(새 축 · 카드의 이름이 된다), 문장 만들기에 줄 한국어 요청, 자리.</summary>
public sealed record ExpressionIdea(string Label, string Request, IdeaPlace Place)
{
    /// <summary>이 컨셉에 왜 맞는지 한국어 한 줄(설계 2026-12-29 AG — 창이 요청 아래 보인다). 없거나 한국어가 아니면 빈 문자열.</summary>
    public string Why { get; init; } = "";

    /// <summary>창이 받은 차례로 붙이는 번호(1부터 — 새 묶음이 위로 와도 바뀌지 않아 의견 칸의 "2번"이 늘 같은 제안이다. 설계 2026-12-30 AI). 0이면 아직 없음.</summary>
    public int No { get; init; }
}

/// <summary>[다시 제안]에 함께 주는 것(설계 2026-12-30 AI): 보이는 제안(번호 포함 — 되풀이하지 말라고 알린다)과 의견 칸 글.</summary>
public sealed record IdeaAsk(IReadOnlyList<ExpressionIdea> Shown, string Feedback)
{
    public static IdeaAsk None { get; } = new([], "");
}

/// <summary>제안 한 번의 결과. <see cref="Dropped"/>: 이미 있는 이름 · 겹침 · 생김새 · 나이 낱말로 뺀 수.
/// <see cref="Failure"/>는 답을 끝내 못 읽었을 때만 None이 아니다.</summary>
public sealed record IdeasResult(IReadOnlyList<ExpressionIdea> Ideas, int Dropped, WriterFailure Failure)
{
    /// <summary>뺀 것 가운데 이름이나 요청이 한국어가 아니었던 수(<see cref="Dropped"/>에 든다 — 설계 2026-12-29 AF).</summary>
    public int NotKorean { get; init; }

    /// <summary>무엇을 기준으로 제안했는지(<see cref="ConceptBase.Describe"/>) — 작업대가 붙이고 창이 상태 줄 끝에 보인다. 없으면 빈 문자열.</summary>
    public string Basis { get; init; } = "";
}

/// <summary>[표현 제안…](설계 2026-12-25, 부가 표현 — 앱 쪽): 컨셉을 보이고 아직 없는 표현을 이름 · 요청 · 자리로 받는다.
/// 고르면 문장 만들기가 그 자리와 요청으로 열린다 — 넣는 것은 늘 사람이 고른 문장이다(자율 정책 C: 보이기만 한다).
/// 생김새(사용자 우선순위 1) · 나이 낱말이 든 제안은 보이지 않는다(<see cref="LookWords"/> · <see cref="SentenceGuard"/>).</summary>
public static partial class ExpressionIdeas
{
    public const int DefaultCount = 5;

    /// <summary>이름 글자 수 상한(새 축 이름과 같다 — <see cref="SentenceInsert.AxisLabelOf"/>).</summary>
    public const int MaxLabel = 16;

    private const int MaxExisting = 30;

    /// <summary>까닭 글자 수 상한(창의 한 줄).</summary>
    public const int MaxWhy = 80;

    /// <summary>의견 칸 글자 수 상한.</summary>
    public const int MaxFeedback = 300;

    /// <summary>프롬프트에 싣는 보인 제안 수 상한: 의견이 번호로 가리킨 것 + 가장 최근 것.</summary>
    public const int MaxShownInPrompt = 30;

    // 한국어 요청 · 이름의 생김새: 문장 거름(StripKo)은 "금발의 여자" 꼴만 보지만, 제안은 짧은 말이라 낱말만 봐도 된다.
    // 맨 "꼬리 · 뿔 · 날개"는 넣지 않는다 — 용의 날개 · 꼬리처럼 상대 쪽 표현이 많다(누구 것인지는 영어 줄을 LookWords가 가린다).
    [GeneratedRegex(@"머리카락|머리칼|머리\s*모양|머리\s*색|헤어|금발|흑발|은발|백발|적발|단발|장발|포니테일|트윈테일|양갈래|눈동자|" +
                    @"(?:푸른|파란|새파란|붉은|빨간|검은|까만|초록|녹색|금색|은색|보라|보랏빛|갈색|회색|황금빛)\s*(?:색\s*)?눈|눈\s*색|" +
                    @"피부\s*색|피부\s*톤|까무잡잡|가무잡잡|구릿빛|몸매|체형|글래머|" +
                    @"(?:고양이|여우|강아지|늑대|토끼|동물|짐승|엘프|악마)\s*(?:귀|꼬리|뿔|날개)|뾰족한\s*귀")]
    private static partial Regex KoLooks();

    [GeneratedRegex(@"\s+")]
    private static partial Regex Spaces();

    [GeneratedRegex(@"\d+")]
    private static partial Regex Digits();

    /// <param name="ask">보인 제안과 의견(설계 2026-12-30 AI). 없으면 둘 다 싣지 않는다.</param>
    public static string Prompt(WriterContext ctx, IReadOnlyList<string> axisLabels, int count, IdeaAsk? ask = null)
    {
        var sb = new StringBuilder();
        sb.AppendLine("You help build a concept for an image generator that makes adult artwork. Each prompt of the concept is the premise plus one scene card plus one entry from each variation axis.");
        sb.AppendLine("Concept: " + ctx.RecipeName);
        sb.AppendLine("Premise (in every prompt): " + (ctx.Premises.Count == 0 ? "(none)" : string.Join(" / ", ctx.Premises)));
        if (ctx.Subject is { } subject) sb.AppendLine($"The pictures are mainly about {subject}.");
        sb.AppendLine("Variation axes already there: " + (axisLabels.Count == 0 ? "(none)" : string.Join(", ", axisLabels)));
        sb.AppendLine("Sentences already in the concept:");
        var existing = ctx.Existing.TakeLast(MaxExisting).ToList();
        if (existing.Count == 0) sb.AppendLine("- (none)");
        foreach (var s in existing) sb.AppendLine("- " + s);
        sb.AppendLine();
        sb.AppendLine($"Suggest exactly {count} kinds of expression that this concept does not have yet and that would make its pictures richer and more varied.");
        sb.AppendLine("Each idea is either \"axis\" (a small visible variation that fits any scene of the concept) or \"card\" (a new scene of the concept: a moment, a place or an act).");
        AppendBase(sb, ctx.Base);
        sb.AppendLine("Spread the ideas over different kinds: " + string.Join(", ", Kinds(ctx.Base)) + ".");
        AppendAsk(sb, ask ?? IdeaAsk.None);
        sb.AppendLine("Rules: only things that can be seen in a picture; no dialogue, no written text; everyone is an adult (woman, man), never girl or boy, never mention age; " +
                      "never suggest the woman's looks (hair, eye colour, skin colour, body type, animal ears, a tail, horns or wings) - they are chosen separately, " +
                      "but the body of the man or of a creature in the scene may be described; " +
                      "no x-ray, cross-section or other views of the inside of a body; name body parts and sexual acts plainly, never with euphemisms.");
        sb.AppendLine("\"label\" is a short name of at most 12 characters and \"request\" is one direct, concrete line that asks a sentence writer for this expression, " +
                      "both in " + KoreanOnly + ". " +
                      "\"en\" is the same request in English. \"place\" is \"axis\" or \"card\". " +
                      "\"why\" is one short line in Korean (Hangul only) that says why this idea fits this concept and its place.");
        sb.AppendLine($"Reply with JSON only: {{\"ideas\":[{{\"label\":\"...\",\"request\":\"...\",\"en\":\"...\",\"place\":\"axis\",\"why\":\"...\"}}]}} with exactly {count} items.");
        return sb.ToString();
    }

    /// <summary>바탕(설계 2026-12-29 AG): 맡은 칸은 제안하지 않고, 그림 바탕이면 축은 장면이 비워 둔 것만, 글 바탕이면 새 장면도 넉넉히.</summary>
    private static void AppendBase(StringBuilder sb, ConceptBase basis)
    {
        if (WriterPrompts.OwnedNames(basis.Owned) is { Count: > 0 } owned)
            sb.AppendLine("These are already chosen elsewhere in the concept - do not suggest them: " + WriterPrompts.And(owned) + ".");
        if (basis.FromPictures)
            sb.AppendLine("Most scenes of this concept come from reference pictures and already describe the body pose, the framing, the clothing and the place in detail: " +
                          "an axis idea must not change or add any of these and adds only what such scenes leave open; a card idea is a new scene that will be written from words.");
        else if (basis.PictureCards + basis.WrittenCards > 0)
            sb.AppendLine("The scenes of this concept are short sentences written from words, so axis ideas may add details they leave open and card ideas may add new moments, places or acts.");
    }

    /// <summary>보인 제안(번호 · 이름 · 자리 · 요청)과 의견. 의견은 맡은 칸 · 퍼뜨릴 종류 메모보다 앞서지만 규칙(생김새 · 나이 등)은 넘지 못한다.</summary>
    private static void AppendAsk(StringBuilder sb, IdeaAsk ask)
    {
        var shown = ShownForPrompt(ask);
        if (shown.Count > 0)
        {
            sb.AppendLine("Ideas already suggested, numbered as the user sees them - do not repeat them:");
            foreach (var idea in shown)
                sb.AppendLine($"{idea.No}. {idea.Label} ({(idea.Place == IdeaPlace.Card ? "card" : "axis")}) - {idea.Request}");
        }
        if (FeedbackOf(ask.Feedback) is { Length: > 0 } feedback)
            sb.AppendLine($"The user's feedback on these ideas (in Korean; it may refer to ideas by number): \"{feedback.Replace('"', '\'')}\". " +
                          "Follow it - new ideas may go the same way as the ideas it likes, without repeating them - " +
                          "even where it differs from the notes above about what is already chosen and which kinds to spread over, but never break the rules below.");
    }

    /// <summary>실을 보인 제안: 의견이 번호로 가리킨 것 먼저, 남은 자리는 가장 최근 것(번호가 큰 것) — 번호 차례로.</summary>
    internal static IReadOnlyList<ExpressionIdea> ShownForPrompt(IdeaAsk ask)
    {
        var named = Digits().Matches(ask.Feedback ?? "").Select(m => int.TryParse(m.Value, out int n) ? n : -1).ToHashSet();
        var picked = ask.Shown.Where(i => named.Contains(i.No)).OrderBy(i => i.No).Take(MaxShownInPrompt).ToList();
        var latest = ask.Shown.Where(i => !named.Contains(i.No)).OrderByDescending(i => i.No).Take(MaxShownInPrompt - picked.Count);
        return picked.Concat(latest).OrderBy(i => i.No).ToList();
    }

    /// <summary>의견 칸 글: 줄바꿈 · 겹친 빈칸은 한 칸, <see cref="MaxFeedback"/>자까지.</summary>
    public static string FeedbackOf(string? feedback)
    {
        var text = Spaces().Replace(feedback ?? "", " ").Trim();
        return text.Length <= MaxFeedback ? text : text[..MaxFeedback];
    }

    /// <summary>고루 퍼뜨릴 종류: 맡은 칸 · 그림이 정한 칸(자세 디테일 · 구도)은 뺀다.</summary>
    private static IEnumerable<string> Kinds(ConceptBase basis)
    {
        var owned = basis.Owned;
        if (!owned.HasFlag(Elsewhere.Expression)) yield return "the face and eyes";
        yield return "how the body reacts";
        if (!basis.FromPictures && !owned.HasFlag(Elsewhere.Pose) && !owned.HasFlag(Elsewhere.Position)) yield return "a detail of the pose";
        if (!basis.FromPictures && !owned.HasFlag(Elsewhere.Viewpoint)) yield return "the camera and framing";
        yield return "the light and surroundings";
        yield return "a new moment or act";
    }

    public static string Schema(int count) =>
        "{\"type\":\"object\",\"properties\":{\"ideas\":{\"type\":\"array\",\"minItems\":" + count + ",\"maxItems\":" + count + ",\"items\":" +
        "{\"type\":\"object\",\"properties\":{\"label\":{\"type\":\"string\",\"maxLength\":40},\"request\":{\"type\":\"string\",\"maxLength\":200}," +
        "\"en\":{\"type\":\"string\",\"maxLength\":300},\"place\":{\"type\":\"string\",\"enum\":[\"axis\",\"card\"]},\"why\":{\"type\":\"string\",\"maxLength\":160}}," +
        "\"required\":[\"label\",\"request\",\"en\",\"place\",\"why\"]}}},\"required\":[\"ideas\"]}";

    /// <summary>이름 · 요청을 쓸 말(설계 2026-12-29 AF — Qwen이 "Korean"이라고만 하면 중국어로 답하기도 했다).</summary>
    public const string KoreanOnly = "Korean (Hangul only - never Chinese characters, never Chinese or Japanese)";

    /// <summary>모두 한국어가 아니어서 다시 물을 때 붙이는 말.</summary>
    public const string NotKoreanAgain = "Your last answer was not in Korean. Write every label and request in Korean (Hangul) only.";

    public static IReadOnlyList<ExpressionIdea>? Parse(string content, IReadOnlyCollection<string> existingLabels) =>
        Parse(content, existingLabels, out _, out _);

    public static IReadOnlyList<ExpressionIdea>? Parse(string content, IReadOnlyCollection<string> existingLabels, out int dropped) =>
        Parse(content, existingLabels, out dropped, out _);

    /// <summary>제안 목록(뺀 것은 <paramref name="dropped"/>로, 그 가운데 이름이나 요청이 한국어가 아닌 것은 <paramref name="notKorean"/>으로 센다).
    /// 답에 제안 목록이 없으면 null.</summary>
    public static IReadOnlyList<ExpressionIdea>? Parse(string content, IReadOnlyCollection<string> existingLabels, out int dropped, out int notKorean)
    {
        dropped = 0;
        notKorean = 0;
        using var doc = WriterParser.Json(content);
        if (doc is null || ItemsOf(doc.RootElement) is not { } items) return null;

        var seen = existingLabels.Select(Key).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var ideas = new List<ExpressionIdea>();
        foreach (var item in items.EnumerateArray())
        {
            if (item.ValueKind != JsonValueKind.Object) { dropped++; continue; }
            var request = Text(item, "request");
            if (request.Length > WriterPrompts.MaxRequest) request = request[..WriterPrompts.MaxRequest];
            var label = SentenceInsert.AxisLabelOf(Text(item, "label") is { Length: > 0 } named ? named : request);
            var en = Text(item, "en");
            // 요청은 한국어여야 하고, 이름은 한자 · 가나만 막는다(짧은 이름은 "POV"처럼 영어일 수 있다)
            if (ReadingParser.HasHanOrKana(label) || request.Length > 0 && !ReadingParser.IsKorean(request)) { dropped++; notKorean++; continue; }
            if (request.Length == 0 || !seen.Add(Key(label)) || IsLooksOrAge(label, request, en)) { dropped++; continue; }
            ideas.Add(new ExpressionIdea(label, request, PlaceOf(Text(item, "place"))) { Why = WhyOf(Text(item, "why")) });
        }
        return ideas;
    }

    /// <summary>까닭: 한국어이고 생김새 · 나이 낱말이 없을 때만(아니면 빈 문자열 — 제안은 남긴다). 길면 자른다.</summary>
    private static string WhyOf(string why)
    {
        if (why.Length == 0 || !ReadingParser.IsKorean(why) || KoLooks().IsMatch(why) || SentenceGuard.FindBanned(why).Count > 0) return "";
        return why.Length <= MaxWhy ? why : why[..MaxWhy].TrimEnd() + "…";
    }

    private static bool IsLooksOrAge(string label, string request, string en) =>
        LookWords.Has(en) || KoLooks().IsMatch(label + " " + request) || SentenceGuard.FindBanned(string.Join(" ", label, request, en)).Count > 0;

    private static IdeaPlace PlaceOf(string place) =>
        place.Contains("card", StringComparison.OrdinalIgnoreCase) || place.Contains("scene", StringComparison.OrdinalIgnoreCase) ? IdeaPlace.Card : IdeaPlace.Axis;

    private static JsonElement? ItemsOf(JsonElement root)
    {
        if (root.ValueKind == JsonValueKind.Array) return root;
        if (root.ValueKind != JsonValueKind.Object) return null;
        if (root.TryGetProperty("ideas", out var ideas) && ideas.ValueKind == JsonValueKind.Array) return ideas;
        foreach (var p in root.EnumerateObject())
            if (p.Value.ValueKind == JsonValueKind.Array) return p.Value;
        return null;
    }

    private static string Text(JsonElement o, string name)
    {
        foreach (var p in o.EnumerateObject())
            if (string.Equals(p.Name, name, StringComparison.OrdinalIgnoreCase) && p.Value.ValueKind == JsonValueKind.String)
                return Spaces().Replace(p.Value.GetString() ?? "", " ").Trim();
        return "";
    }

    private static string Key(string label) => Spaces().Replace(label ?? "", " ").Trim();
}
