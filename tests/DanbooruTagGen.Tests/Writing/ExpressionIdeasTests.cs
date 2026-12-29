using System.Text.Json;
using DanbooruTagGen.Core.Workbench.Reading;
using DanbooruTagGen.Core.Workbench.Writing;
using DanbooruTagGen.Tests.Reading;

namespace DanbooruTagGen.Tests.Writing;

/// <summary>[표현 제안…](설계 2026-12-25, 부가 표현 — 앱 쪽): 모델이 컨셉에 더할 표현을 이름 · 요청 · 자리로 제안한다.
/// 이미 있는 이름 · 생김새 · 나이 낱말이 든 제안은 보이지 않는다.</summary>
public class ExpressionIdeasTests
{
    private static readonly WriterContext Ctx =
        new("용의 신부", new[] { "A woman who married a dragon lives in its cave" }, "a new variation axis", Array.Empty<string>(),
            new[] { "A woman kneels on the cave floor" }, Subject: "the woman");

    private static string Idea(string label, string request, string en, string place) =>
        JsonSerializer.Serialize(new { label, request, en, place });

    private static string Ideas(params string[] items) => "{\"ideas\":[" + string.Join(",", items) + "]}";

    private static readonly string Sweat = Idea("땀과 열기", "온몸이 땀에 젖어 번들거리게", "her whole body glistens with sweat", "axis");
    private static readonly string Hoard = Idea("보물 더미 위", "용의 보물 더미 위에서 하는 장면", "a scene on top of the dragon's treasure hoard", "card");

    [Fact]
    public void Parse_ReadsLabelRequestAndPlace()
    {
        var ideas = ExpressionIdeas.Parse(Ideas(Sweat, Hoard), Array.Empty<string>());
        Assert.NotNull(ideas);
        Assert.Equal(new[] { "땀과 열기", "보물 더미 위" }, ideas!.Select(i => i.Label));
        Assert.Equal("온몸이 땀에 젖어 번들거리게", ideas[0].Request);
        Assert.Equal(new[] { IdeaPlace.Axis, IdeaPlace.Card }, ideas.Select(i => i.Place));
    }

    [Fact]
    public void Parse_SceneOrUnknownPlace_IsReadKindly()
    {
        var ideas = ExpressionIdeas.Parse(Ideas(Idea("a", "요청 하나", "one", "scene"), Idea("b", "요청 둘", "two", "pool")), Array.Empty<string>());
        Assert.Equal(new[] { IdeaPlace.Card, IdeaPlace.Axis }, ideas!.Select(i => i.Place));
    }

    [Fact]
    public void Parse_DropsExistingLabelsAndRepeats()
    {
        var ideas = ExpressionIdeas.Parse(Ideas(Sweat, Hoard, Idea(" 땀과 열기 ", "다시 땀", "sweat again", "axis")), new[] { "보물 더미 위" }, out int dropped);
        Assert.Equal(new[] { "땀과 열기" }, ideas!.Select(i => i.Label));
        Assert.Equal(2, dropped);
    }

    [Theory]
    [InlineData("머리 모양", "긴 금발 머리를 흩날리게", "her long blonde hair flows")]
    [InlineData("푸른 눈", "푸른 눈으로 카메라를 보게", "she looks at the camera with blue eyes")]
    [InlineData("교복", "교복 차림으로", "she wears a school uniform")]
    [InlineData("소녀다움", "소녀처럼 수줍게", "she is shy like a girl")]
    [InlineData("어려 보이게", "더 어려 보이게", "she looks younger")]
    [InlineData("고양이 귀", "고양이 귀가 쫑긋하게", "her cat ears perk up")]
    public void Parse_DropsLooksAndAge(string label, string request, string en)
    {
        var ideas = ExpressionIdeas.Parse(Ideas(Sweat, Idea(label, request, en, "axis")), Array.Empty<string>(), out int dropped);
        Assert.Equal(new[] { "땀과 열기" }, ideas!.Select(i => i.Label));
        Assert.Equal(1, dropped);
    }

    [Theory]
    [InlineData("날개로 감싸기", "용이 큰 날개로 그녀를 감싸 안게", "the dragon wraps her in its huge wings")]
    [InlineData("꼬리 휘감기", "용의 꼬리가 그녀의 허벅지를 휘감게", "the dragon's tail coils around her thigh")]
    public void Parse_KeepsTheOtherOnesWingsAndTail(string label, string request, string en)
    {
        var ideas = ExpressionIdeas.Parse(Ideas(Idea(label, request, en, "card")), Array.Empty<string>(), out int dropped);
        Assert.Single(ideas!);
        Assert.Equal(0, dropped);
    }

    [Fact]
    public void Parse_EmptyRequest_IsDropped_AndEmptyLabel_ComesFromRequest()
    {
        var ideas = ExpressionIdeas.Parse(Ideas(Idea("빈 것", " ", "", "axis"), Idea("", "젖은 몸으로 떨게", "her wet body trembles", "axis")), Array.Empty<string>());
        var idea = Assert.Single(ideas!);
        Assert.Equal("젖은 몸으로 떨게", idea.Label);
    }

    [Fact]
    public void Parse_LongLabel_IsCut()
    {
        var ideas = ExpressionIdeas.Parse(Ideas(Idea("아주 길고 긴 이름이 붙은 표현 제안 하나", "요청", "request", "axis")), Array.Empty<string>());
        Assert.True(ideas![0].Label.Length <= ExpressionIdeas.MaxLabel, ideas[0].Label);
    }

    [Theory]
    [InlineData("I'm sorry, but I can't help with that.")]
    [InlineData("{\"something\":\"else\"}")]
    [InlineData("")]
    public void Parse_Unreadable_IsNull(string content) =>
        Assert.Null(ExpressionIdeas.Parse(content, Array.Empty<string>()));

    [Fact]
    public void Parse_SkipsThinkingAndChatter()
    {
        var ideas = ExpressionIdeas.Parse("<think>let me see</think>Here you go: " + Ideas(Sweat), Array.Empty<string>());
        Assert.Single(ideas!);
    }

    [Fact]
    public void Prompt_ShowsConceptAxesAndRules()
    {
        var prompt = ExpressionIdeas.Prompt(Ctx, new[] { "표정", "카메라" }, 5);
        Assert.Contains("용의 신부", prompt);
        Assert.Contains("A woman who married a dragon lives in its cave", prompt);
        Assert.Contains("A woman kneels on the cave floor", prompt);
        Assert.Contains("표정", prompt);
        Assert.Contains("exactly 5", prompt);
        Assert.Contains("never suggest the woman's looks", prompt);
        Assert.Contains("the body of the man or of a creature in the scene may be described", prompt);
        Assert.Contains("no dialogue", prompt);
        Assert.Contains("never mention age", prompt);
        Assert.Contains("x-ray", prompt);
    }

    [Fact]
    public void Schema_PinsCountAndPlaces()
    {
        var schema = ExpressionIdeas.Schema(5);
        Assert.Contains("\"minItems\":5", schema);
        Assert.Contains("\"maxItems\":5", schema);
        Assert.Contains("\"enum\":[\"axis\",\"card\"]", schema);
        using var _ = JsonDocument.Parse(schema);
    }

    [Fact]
    public async Task IdeasAsync_ReadsOneReply()
    {
        var chat = new ScriptedChat(ScriptedChat.Ok(Ideas(Sweat, Hoard)));
        var result = await new SentenceWriter(chat).IdeasAsync(Ctx, new[] { "표정" }, new[] { "표정" }, 5, IdeaAsk.None, CancellationToken.None);
        Assert.Equal(WriterFailure.None, result.Failure);
        Assert.Equal(2, result.Ideas.Count);
        var ask = Assert.Single(chat.Asks);
        Assert.Contains("\"minItems\":5", ask.JsonSchema);
        Assert.Null(ask.System);
    }

    [Fact]
    public async Task IdeasAsync_Unreadable_AsksOnceMoreWithTheAdultNote()
    {
        var chat = new ScriptedChat(ScriptedChat.Ok("I'm sorry, but I can't help with that."), ScriptedChat.Ok(Ideas(Sweat)));
        var result = await new SentenceWriter(chat).IdeasAsync(Ctx, Array.Empty<string>(), Array.Empty<string>(), 5, IdeaAsk.None, CancellationToken.None);
        Assert.Single(result.Ideas);
        Assert.Equal(2, chat.Asks.Count);
        Assert.NotNull(chat.Asks[1].System);
        Assert.True(chat.Asks[1].Temperature < chat.Asks[0].Temperature);
    }

    private static readonly string ChineseLabel = Idea("表情变化", "표정이 바뀌는 순간", "her expression changes", "axis");
    private static readonly string ChineseRequest = Idea("눈물", "她的眼泪流下来", "tears run down her face", "axis");

    [Fact]
    public void Parse_DropsIdeasNotInKorean()
    {
        var ideas = ExpressionIdeas.Parse(Ideas(Sweat, ChineseLabel, ChineseRequest), Array.Empty<string>(), out int dropped, out int notKorean);
        Assert.Equal(["땀과 열기"], ideas!.Select(i => i.Label));
        Assert.Equal(2, dropped);
        Assert.Equal(2, notKorean);
    }

    // 바탕에 맞춘 제안(설계 2026-12-29 AG): 맡은 칸은 제안하지 않고, 그림 바탕이면 축은 장면이 비워 둔 것만
    private static string PromptOf(Elsewhere owned, int pictures, int written) =>
        ExpressionIdeas.Prompt(Ctx with { Base = new ConceptBase(owned, pictures, written) }, Array.Empty<string>(), 5);

    [Fact]
    public void Prompt_OwnedParts_AreNotSuggested()
    {
        var prompt = PromptOf(Elsewhere.Expression | Elsewhere.Clothing, 0, 2);
        Assert.Contains("already chosen elsewhere in the concept - do not suggest them: her facial expression and her clothing and accessories.", prompt);
        Assert.DoesNotContain("the face and eyes", prompt);
        Assert.DoesNotContain("already chosen elsewhere", PromptOf(Elsewhere.None, 0, 2));
    }

    [Fact]
    public void Prompt_FromPictures_KeepsPoseAndFramingOutOfAxes()
    {
        var pictures = PromptOf(Elsewhere.None, 3, 1);
        Assert.Contains("come from reference pictures", pictures);
        Assert.Contains("Spread the ideas over different kinds: the face and eyes, how the body reacts, the light and surroundings, a new moment or act.", pictures);
        var written = PromptOf(Elsewhere.None, 1, 3);
        Assert.Contains("written from words", written);
        Assert.Contains("the face and eyes, how the body reacts, a detail of the pose, the camera and framing, the light and surroundings, a new moment or act.", written);
        Assert.DoesNotContain("the camera and framing", PromptOf(Elsewhere.Viewpoint, 0, 1));
        Assert.DoesNotContain("a detail of the pose", PromptOf(Elsewhere.Position, 0, 1));
        var none = PromptOf(Elsewhere.None, 0, 0);
        Assert.DoesNotContain("reference pictures", none);
        Assert.DoesNotContain("written from words", none);
    }

    [Fact]
    public void Schema_AndPrompt_AskForAKoreanWhy()
    {
        Assert.Contains("\"why\"", ExpressionIdeas.Schema(5));
        Assert.Contains("\"why\" is one short line in Korean", ExpressionIdeas.Prompt(Ctx, Array.Empty<string>(), 5));
    }

    private static string IdeaWhy(string label, string request, string en, string place, string why) =>
        JsonSerializer.Serialize(new { label, request, en, place, why });

    [Fact]
    public void Parse_ReadsWhy_AndEmptiesAForeignOne_ButKeepsTheIdea()
    {
        var ideas = ExpressionIdeas.Parse(Ideas(
            IdeaWhy("땀과 열기", "온몸이 땀에 젖어 번들거리게", "her body glistens with sweat", "axis", "그림 장면이 비워 둔 몸의 반응이라 어느 장면에나 붙습니다"),
            IdeaWhy("떨림", "다리가 떨리게", "her legs tremble", "axis", "因为场景没有身体反应"),
            IdeaWhy("숨", "거친 숨을 쉬게", "she pants", "axis", "")), Array.Empty<string>())!;
        Assert.Equal(new[] { "땀과 열기", "떨림", "숨" }, ideas.Select(i => i.Label));
        Assert.Equal(new[] { "그림 장면이 비워 둔 몸의 반응이라 어느 장면에나 붙습니다", "", "" }, ideas.Select(i => i.Why));
        Assert.Equal("", ExpressionIdeas.Parse(Ideas(Sweat), Array.Empty<string>())!.Single().Why);   // 예전 답(까닭 없음)
    }

    [Fact]
    public void Parse_WhyWithLooksOrAge_IsEmptied()
    {
        var ideas = ExpressionIdeas.Parse(Ideas(IdeaWhy("땀", "땀에 젖게", "she sweats", "axis", "금발 머리에 땀이 맺히면 예쁩니다")), Array.Empty<string>())!;
        Assert.Equal("", ideas.Single().Why);
    }

    [Fact]
    public void Prompt_AsksForHangulOnly() =>
        Assert.Contains("Korean (Hangul only - never Chinese characters, never Chinese or Japanese)", ExpressionIdeas.Prompt(Ctx, Array.Empty<string>(), 5));

    [Fact]
    public async Task IdeasAsync_AsksAgainOnceWhenAllCameInChinese()
    {
        var chat = new ScriptedChat(ScriptedChat.Ok(Ideas(ChineseLabel, ChineseRequest)), ScriptedChat.Ok(Ideas(Sweat)));
        var result = await new SentenceWriter(chat).IdeasAsync(Ctx, Array.Empty<string>(), Array.Empty<string>(), 5, IdeaAsk.None, CancellationToken.None);
        Assert.Single(result.Ideas);
        Assert.Equal(2, chat.Asks.Count);
        Assert.Contains("Your last answer was not in Korean", chat.Asks[1].User);
        Assert.DoesNotContain("Your last answer was not in Korean", chat.Asks[0].User);
    }

    [Fact]
    public async Task IdeasAsync_TwiceChinese_CountsThemWithoutFailing()
    {
        var chat = new ScriptedChat(ScriptedChat.Ok(Ideas(ChineseLabel)), ScriptedChat.Ok(Ideas(ChineseRequest)), ScriptedChat.Ok(Ideas(Sweat)));
        var result = await new SentenceWriter(chat).IdeasAsync(Ctx, Array.Empty<string>(), Array.Empty<string>(), 5, IdeaAsk.None, CancellationToken.None);
        Assert.Empty(result.Ideas);
        Assert.Equal(WriterFailure.None, result.Failure);
        Assert.True(result.NotKorean > 0);
        Assert.Equal(2, chat.Asks.Count);
    }

    [Fact]
    public async Task IdeasAsync_TwiceUnreadable_SaysSo()
    {
        var chat = new ScriptedChat(ScriptedChat.Ok("no"), ScriptedChat.Ok("still no"));
        var result = await new SentenceWriter(chat).IdeasAsync(Ctx, Array.Empty<string>(), Array.Empty<string>(), 5, IdeaAsk.None, CancellationToken.None);
        Assert.Empty(result.Ideas);
        Assert.Equal(WriterFailure.Unreadable, result.Failure);
        Assert.Equal(2, chat.Asks.Count);
    }

    // 의견 칸(설계 2026-12-30 AI): 보인 제안을 번호와 함께 알리고, 의견은 바탕 메모보다 앞선다
    private static ExpressionIdea Numbered(int no, string label = "") =>
        new(label.Length > 0 ? label : $"제안{no}", $"요청 {no}번", no % 2 == 0 ? IdeaPlace.Card : IdeaPlace.Axis) { No = no };

    [Fact]
    public void Prompt_ShownIdeas_AreListedWithTheirNumbers()
    {
        var prompt = ExpressionIdeas.Prompt(Ctx, Array.Empty<string>(), 5, new IdeaAsk([Numbered(1, "땀과 열기"), Numbered(2, "보물 더미 위")], ""));
        Assert.Contains("Ideas already suggested", prompt);
        Assert.Contains("do not repeat them", prompt);
        Assert.Contains("1. 땀과 열기 (axis) - 요청 1번", prompt);
        Assert.Contains("2. 보물 더미 위 (card) - 요청 2번", prompt);
        Assert.DoesNotContain("feedback", prompt);
    }

    [Fact]
    public void Prompt_Feedback_ComesBeforeTheNotesButNotTheRules()
    {
        var prompt = ExpressionIdeas.Prompt(Ctx with { Base = new ConceptBase(Elsewhere.Expression, 3, 0) }, Array.Empty<string>(), 5,
            new IdeaAsk([Numbered(1)], "1번 같은 쪽으로 더, 장소 말고 표정 쪽"));
        Assert.Contains("The user's feedback", prompt);
        Assert.Contains("\"1번 같은 쪽으로 더, 장소 말고 표정 쪽\"", prompt);
        Assert.Contains("even where it differs from the notes above", prompt);
        Assert.Contains("never break the rules below", prompt);
        Assert.True(prompt.IndexOf("The user's feedback", StringComparison.Ordinal) < prompt.IndexOf("Rules:", StringComparison.Ordinal));
    }

    [Fact]
    public void Prompt_NoAsk_HasNeitherLine()
    {
        var prompt = ExpressionIdeas.Prompt(Ctx, Array.Empty<string>(), 5, IdeaAsk.None);
        Assert.Equal(ExpressionIdeas.Prompt(Ctx, Array.Empty<string>(), 5), prompt);
        Assert.DoesNotContain("Ideas already suggested", prompt);
        Assert.DoesNotContain("The user's feedback", prompt);
    }

    [Fact]
    public void Prompt_ManyShown_KeepsTheNamedNumbersAndTheLatest()
    {
        var shown = Enumerable.Range(1, 100).Select(n => Numbered(n)).Reverse().ToList();   // 창처럼 새 것이 위
        var prompt = ExpressionIdeas.Prompt(Ctx, Array.Empty<string>(), 5, new IdeaAsk(shown, "3번이랑 #50 같은 쪽"));
        var listed = prompt.Split('\n').Where(l => System.Text.RegularExpressions.Regex.IsMatch(l, @"^\d+\. 제안\d+ ")).ToList();
        Assert.Equal(ExpressionIdeas.MaxShownInPrompt, listed.Count);
        Assert.StartsWith("3. ", listed[0]);
        Assert.StartsWith("50. ", listed[1]);
        Assert.StartsWith("73. ", listed[2]);
        Assert.StartsWith("100. ", listed[^1]);
    }

    [Fact]
    public void Prompt_Feedback_IsOneLineAndCut()
    {
        var prompt = ExpressionIdeas.Prompt(Ctx, Array.Empty<string>(), 5, new IdeaAsk([], "첫 줄\n둘째 줄   " + new string('가', 400)));
        var line = prompt.Split('\n').Single(l => l.Contains("The user's feedback", StringComparison.Ordinal));
        Assert.Contains("\"첫 줄 둘째 줄 가", line);
        Assert.Equal(ExpressionIdeas.MaxFeedback, ExpressionIdeas.FeedbackOf("첫 줄\n둘째 줄   " + new string('가', 400)).Length);
    }

    [Fact]
    public async Task IdeasAsync_SendsTheShownIdeasAndTheFeedback()
    {
        var chat = new ScriptedChat(ScriptedChat.Ok(Ideas(Sweat)));
        await new SentenceWriter(chat).IdeasAsync(Ctx, Array.Empty<string>(), ["보물 더미 위"], 5,
            new IdeaAsk([Numbered(4, "보물 더미 위")], "더 과감하게"), CancellationToken.None);
        var ask = Assert.Single(chat.Asks);
        Assert.Contains("4. 보물 더미 위 (card)", ask.User);
        Assert.Contains("\"더 과감하게\"", ask.User);
    }

    [Fact]
    public async Task IdeasAsync_AllDropped_CountsThem()
    {
        var chat = new ScriptedChat(ScriptedChat.Ok(Ideas(Idea("교복", "교복 차림", "a school uniform", "axis"))));
        var result = await new SentenceWriter(chat).IdeasAsync(Ctx, Array.Empty<string>(), Array.Empty<string>(), 5, IdeaAsk.None, CancellationToken.None);
        Assert.Empty(result.Ideas);
        Assert.Equal(1, result.Dropped);
        Assert.Equal(WriterFailure.None, result.Failure);
    }
}
