using DanbooruTagGen.Core.Models;
using DanbooruTagGen.Core.Workbench;
using DanbooruTagGen.Core.Workbench.Reading;
using DanbooruTagGen.Tests.Reading;

namespace DanbooruTagGen.Tests;

public class CoherenceCheckTests
{
    private const string Premise = "An adult woman offered herself as the bride of a giant dragon";
    private const string Altar = "The woman lies on her back on the stone altar";
    private const string Cave = "The woman kneels in a dark cave";
    private const string Behind = "The woman bends forward as the dragon takes her from behind";

    private static readonly IReadOnlyDictionary<string, Pool> NoPools = new Dictionary<string, Pool>();
    private static readonly IReadOnlySet<string> NoneOk = new HashSet<string>();

    // 슬롯: 0 고정 · 1 장면 · 2 체위 축 · 3 장소 축 · 4 전제 축 · 5 꺼진 축
    private static Recipe Build()
    {
        var recipe = new Recipe { Name = "시험" };
        var fixedSlot = new FixedSlot { Label = "고정" };
        fixedSlot.Tags.Add($"({Premise}:1.3)");
        fixedSlot.Tags.Add("1woman");
        recipe.Slots.Add(fixedSlot);

        var bundle = new AlternativeSlot { Label = "장면" };
        var altar = new AlternativeGroup { Label = "제단", Weight = 1 };
        altar.Tags.Add($"({Altar}:1.7)");
        altar.Tags.Add("lying");
        var cave = new AlternativeGroup { Label = "동굴", Weight = 1 };
        cave.Tags.Add($"({Cave}:1.7)");
        var off = new AlternativeGroup { Label = "꺼짐", Weight = 0 };
        off.Tags.Add("standing");
        bundle.Groups.Add(altar);
        bundle.Groups.Add(cave);
        bundle.Groups.Add(off);
        recipe.Slots.Add(bundle);

        recipe.Slots.Add(Axis("체위", $"({Behind}:1.3)", "2::doggystyle"));
        recipe.Slots.Add(Axis("장소", "forest", "beach", "temple"));
        recipe.Slots.Add(Axis(SentenceAssembler.PremiseLabel, "A woman walks into the dragon's lair alone"));
        var disabled = Axis("꺼진 축", "smile");
        disabled.IsEnabled = false;
        recipe.Slots.Add(disabled);
        return recipe;
    }

    private static RandomPoolSlot Axis(string label, params string[] candidates)
    {
        var axis = new RandomPoolSlot { Label = label, MinCount = 1, MaxCount = 1, ChancePercent = 100 };
        foreach (var c in candidates) axis.Tags.Add(c);
        return axis;
    }

    // 볼 축 목록: 켜진 축만(전제 축은 컨셉 자체라 뺀다), 후보 수와 함께. 기본으로 고르는 것은 이름에 "체위"가 든 축.
    [Fact]
    public void Axes_ListsEnabledAxesAndSuggestsThePoseAxis()
    {
        var axes = CoherenceCheck.Axes(Build(), NoPools, null);
        Assert.Equal(new[] { (2, "체위 축", 2, true), (3, "장소 축", 3, false) },
            axes.Select(a => (a.Slot, a.Where, a.Options, a.Suggested)));
    }

    // 이름으로 알 수 없으면 후보 대부분의 분류(태그 사전의 체위 분류)로 고른다
    [Fact]
    public void Axes_SuggestsByContentWhenTheNameSaysNothing()
    {
        var recipe = new Recipe { Name = "시험" };
        recipe.Slots.Add(Axis("변주 A", "doggystyle", "missionary"));
        recipe.Slots.Add(Axis("변주 B", "forest", "beach"));
        var lookup = new FakeTagLookup().Add("doggystyle", 100, "체위").Add("missionary", 100, "체위").Add("forest", 100, "배경");
        Assert.Equal(new[] { true, false }, CoherenceCheck.Axes(recipe, NoPools, lookup).Select(a => a.Suggested));
    }

    // 체위 축이 없으면 모든 축을 고른다(아무것도 안 고른 채 시작하지 않게)
    [Fact]
    public void Axes_SuggestsEveryAxisWhenNoneIsAboutPoses()
    {
        var recipe = new Recipe { Name = "시험" };
        recipe.Slots.Add(Axis("장소", "forest"));
        recipe.Slots.Add(Axis("표정", "smile"));
        Assert.All(CoherenceCheck.Axes(recipe, NoPools, null), a => Assert.True(a.Suggested));
    }

    // 계획: 장면은 켜진 카드(비중 0은 뺀다), 후보는 고른 축의 것만. 글에는 가중치 문법이 없고 자리(슬롯 · 카드)를 안다.
    // 고정 줄 내용은 배경으로(인원 태그가 여러 명인지 알려 준다).
    [Fact]
    public void Plan_ScenesAreLiveCardsAndOptionsComeFromChosenAxes()
    {
        var plan = CoherenceCheck.Plan(Build(), NoPools, new[] { 2 });

        Assert.Equal(new[] { Premise, "1woman" }, plan.Background);
        Assert.Equal(new[] { new LinePart("장면 › 제단", $"{Altar}; lying", 1, 0), new LinePart("장면 › 동굴", Cave, 1, 1) }, plan.Scenes);
        var axis = Assert.Single(plan.Axes);
        Assert.Equal("체위 축", axis.Where);
        Assert.Equal(new[] { new LinePart("체위 축", Behind, 2), new LinePart("체위 축", "doggystyle", 2) }, axis.Options);
        Assert.Equal(4, plan.Pairs);
    }

    // 후보는 10개씩 나눠 묻는다(8B 모델이 긴 목록의 중간을 건너뛰지 않게). 괜찮다고 해 둔 짝은 묻지 않는다.
    [Fact]
    public void Questions_SplitOptionsAndLeaveOutPairsMarkedOk()
    {
        var recipe = Build();
        recipe.Slots[2] = Axis("체위", Enumerable.Range(1, 23).Select(i => $"pose {i}").ToArray());
        var plan = CoherenceCheck.Plan(recipe, NoPools, new[] { 2 });

        Assert.Equal(new[] { 10, 10, 3, 10, 10, 3 }, CoherenceCheck.Questions(plan, NoneOk).Select(q => q.Options.Count));

        var ok = new HashSet<string> { CoherenceCheck.OkKey(plan.Scenes[0], plan.Axes[0].Options[22]) };
        var questions = CoherenceCheck.Questions(plan, ok);
        Assert.Equal(new[] { 10, 10, 2, 10, 10, 3 }, questions.Select(q => q.Options.Count));
        Assert.DoesNotContain(questions.Where(q => q.Scene == plan.Scenes[0]).SelectMany(q => q.Options), o => o.Text == "pose 23");
    }

    [Fact]
    public void Prompt_ShowsBackgroundSceneLabelAndNumberedOptions()
    {
        var plan = CoherenceCheck.Plan(Build(), NoPools, new[] { 2 });
        var prompt = CoherenceCheck.Prompt(plan.Background, plan.Scenes[0], new SceneLabel("lying on back", "stone altar"), plan.Axes[0].Options);

        Assert.Contains(Premise + ", 1woman", prompt);
        Assert.Contains($"{Altar}; lying", prompt);
        Assert.Contains("The scene's body posture: lying on back. The scene's place: stone altar.", prompt);   // 장면 자세는 정해 준다
        Assert.Contains("[1] " + Behind, prompt);
        Assert.Contains("[2] doggystyle (posture: on all fours)", prompt);   // 체위 태그에는 뜻을 붙인다
        Assert.Contains("more than one person", prompt);   // 여러 명이면 사람마다 다른 것은 모순이 아니다
        Assert.DoesNotContain(Cave, prompt);   // 그 장면 하나만
    }

    // 장면을 못 읽었으면 자세를 정해 주지 않고 묻는다
    [Fact]
    public void Prompt_WithoutLabelLeavesThePostureToTheModel()
    {
        var plan = CoherenceCheck.Plan(Build(), NoPools, new[] { 2 });
        Assert.DoesNotContain("The scene's body posture", CoherenceCheck.Prompt(plan.Background, plan.Scenes[0], null, plan.Axes[0].Options));
    }

    // 장면 읽기는 그 장면 글만 보고, 근거 문구를 먼저 옮겨 적게 한다
    [Fact]
    public void ScenePrompt_AsksForTheWordsFirst()
    {
        var prompt = CoherenceCheck.ScenePrompt(new LinePart("장면 › 동굴", Cave));
        Assert.Contains(Cave, prompt);
        Assert.Contains("copy the exact words", prompt);
        Assert.Contains("lying on back, lying on side", prompt);
    }

    [Theory]
    [InlineData("lying on back", "on all fours", true)]
    [InlineData("standing", "standing", false)]
    [InlineData("none", "standing", false)]       // 장면에 자세가 없으면 어떤 자세든 된다
    [InlineData("kneeling", "none", false)]
    [InlineData("lying curled", "standing", false)]   // 정해진 낱말이 아니면 견주지 않는다(모델 판정만)
    public void PosturesDiffer_OnlyBetweenTwoKnownPostures(string scene, string option, bool differ) =>
        Assert.Equal(differ, CoherenceCheck.PosturesDiffer(scene, option));

    /// <summary>장면 읽기는 <paramref name="scene"/>로(장면 글을 받아 답), 후보 질문은 <paramref name="options"/>로(질문 글을 받아 답) 답하는 가짜 모델.</summary>
    private static ScriptedChat Chat(Func<string, string> scene, Func<string, string> options) =>
        new((ask, _) => ScriptedChat.Ok(ask.JsonSchema == CoherenceCheck.SceneSchema ? scene(ask.User) : options(ask.User)));

    /// <summary>장면 글에서 자세를 그대로 읽는 장면 답: 제단은 누움, 동굴은 무릎.</summary>
    private static string Scenes(string user) =>
        user.Contains(Altar) ? """{"words":"lies on her back","pose":"lying on back","place":"stone altar"}"""
        : user.Contains(Cave) ? """{"words":"kneels","pose":"kneeling","place":"dark cave"}"""
        : """{"words":"","pose":"none","place":"none"}""";

    /// <summary>후보 질문 답: 질문에 든 후보 수만큼, 정해 준 자세 · 판정으로.</summary>
    private static string Options(params (string Pose, bool Fits)[] judgments) =>
        "{\"options\":[" + string.Join(",", judgments.Select((j, i) =>
            $"{{\"option\":{i + 1},\"pose\":\"{j.Pose}\",\"place\":\"none\",\"fits\":{(j.Fits ? "true" : "false")}}}")) + "]}";

    private static string AllFit(string user) =>
        user.Contains("[3]") ? Options(("none", true), ("none", true), ("none", true)) : Options(("none", true), ("none", true));

    private static Task<CoherenceResult> Check(ScriptedChat chat) =>
        CoherenceCheck.CheckAsync(chat, CoherenceCheck.Plan(Build(), NoPools, new[] { 2, 3 }), NoneOk, null, CancellationToken.None);

    // 장면마다 한 번 읽고, 장면마다 축마다 한 번씩 묻는다: 장면 2 + 2장면 × (체위 2개 · 장소 3개) = 질문 4개, 짝 10개
    [Fact]
    public async Task Check_ReadsEachSceneOnceAndAsksEverySceneAgainstEveryOption()
    {
        var chat = Chat(Scenes, AllFit);
        var result = await Check(chat);

        Assert.Empty(result.Clashes);
        Assert.Equal(2, chat.Asks.Count(a => a.JsonSchema == CoherenceCheck.SceneSchema));
        Assert.Equal(4, chat.Asks.Count(a => a.JsonSchema == CoherenceCheck.Schema));
        Assert.Contains(chat.Asks, a => a.JsonSchema == CoherenceCheck.Schema && a.User.Contains(Altar) && a.User.Contains("The scene's body posture: lying on back."));
        Assert.Equal(10, result.Checked);
        Assert.Equal(0, result.Unread);
        Assert.Equal(0, result.Skipped);
    }

    // 모델이 함께 될 수 없다고 한 후보: 번호를 그 후보로 되짚고, 까닭은 앱이 두 자세로 쓴다
    [Fact]
    public async Task Check_MapsOptionNumbersBackAndExplainsWithPostures()
    {
        var chat = Chat(Scenes, user => user.Contains(Altar) && user.Contains(Behind)
            ? Options(("on all fours", false), ("on all fours", false)) : AllFit(user));
        var result = await Check(chat);

        Assert.Equal(new[] { Behind, "doggystyle" }, result.Clashes.Select(c => c.Option.Text));
        var clash = result.Clashes[0];
        Assert.Equal(new LinePart("장면 › 제단", $"{Altar}; lying", 1, 0), clash.Scene);
        Assert.Equal(new LinePart("체위 축", Behind, 2), clash.Option);
        Assert.Equal("자세가 다릅니다 — 장면: 등을 대고 누움 · 후보: 네 발로 엎드림", clash.Why);
        Assert.All(result.Clashes, c => Assert.Equal(ClashKind.Posture, c.Kind));   // 창이 [카드 문장에서 자세 빼기…]를 보일 짝
    }

    // 실측: 모델이 후보 자세를 바로 적고도 "함께 된다"고 판정했다 — 둘 다 정해진 자세이고 다르면 건다
    [Fact]
    public async Task Check_FlagsDifferentPosturesEvenWhenTheModelSaysTheyFit()
    {
        var chat = Chat(Scenes, user => user.Contains(Cave) && user.Contains(Behind)
            ? Options(("on all fours", true), ("kneeling", true)) : AllFit(user));
        var result = await Check(chat);

        var clash = Assert.Single(result.Clashes);
        Assert.Equal(("장면 › 동굴", Behind), (clash.Scene.Where, clash.Option.Text));
        Assert.Equal("자세가 다릅니다 — 장면: 무릎 꿇음 · 후보: 네 발로 엎드림", clash.Why);
    }

    // 실측: 자세가 없는 장면에도 자세를 지어냈다 — 옮겨 적은 근거 문구가 장면 글에 없으면 자세는 none(견주지 않는다)
    [Fact]
    public async Task Check_InventedScenePostureCountsAsNone()
    {
        var chat = Chat(user => """{"words":"she lies on the floor","pose":"lying on back","place":"none"}""",
            user => user.Contains(Behind) ? Options(("on all fours", true), ("on all fours", true)) : AllFit(user));
        var result = await Check(chat);

        Assert.Empty(result.Clashes);
        Assert.All(chat.Asks.Where(a => a.JsonSchema == CoherenceCheck.Schema), a => Assert.Contains("The scene's body posture: none.", a.User));
        Assert.Empty(result.PoseWords);   // 지어낸 근거 문구는 고칠 곳을 고르는 데 쓰지 않는다
    }

    // 자세 말고 다른 까닭(장소 · 상태)으로 함께 될 수 없다는 판정도 건다
    [Fact]
    public async Task Check_KeepsOtherReasonsTheModelGives()
    {
        var chat = Chat(Scenes, user => user.Contains(Altar) && user.Contains("forest")
            ? """{"options":[{"option":1,"pose":"none","place":"forest","fits":false},{"option":2,"pose":"none","place":"none","fits":false},{"option":3,"pose":"none","place":"none","fits":true}]}"""
            : AllFit(user));
        var result = await Check(chat);

        Assert.Equal(new[] { "장소가 다릅니다 — 장면: stone altar · 후보: forest", "함께 그릴 수 없다고 판단했습니다(상태 · 표정 · 장소 등)" },
            result.Clashes.Select(c => c.Why));
        Assert.Equal(new[] { ClashKind.Place, ClashKind.Other }, result.Clashes.Select(c => c.Kind));
    }

    // 못 읽은 답: 장면 읽기는 그 장면을 자세 없이 묻고, 후보 질문은 그 질문의 후보를 확인 못 한 것으로 센다
    [Fact]
    public async Task Check_CountsUnreadReplies()
    {
        var chat = Chat(user => user.Contains(Cave) ? "모르겠습니다" : Scenes(user),
            user => user.Contains("forest") && user.Contains(Altar) ? "몰라요" : AllFit(user));
        var result = await Check(chat);

        Assert.Equal(2, result.Unread);
        Assert.Equal(7, result.Checked);   // 제단 × 장소 3개는 확인하지 못했다
        Assert.Contains(chat.Asks, a => a.JsonSchema == CoherenceCheck.Schema && a.User.Contains(Cave) && !a.User.Contains("The scene's body posture"));
    }

    // 없는 번호와 판정 없는 항목은 버리고, 한 질문에서 같은 번호를 두 번 말해도 한 번
    [Fact]
    public async Task Check_IgnoresBadNumbersAndRepeats()
    {
        var chat = Chat(Scenes, user => user.Contains(Behind) && user.Contains(Altar)
            ? """{"options":[{"option":0,"pose":"standing","place":"none","fits":false},{"option":9,"pose":"standing","place":"none","fits":false},{"option":1,"pose":"standing","place":"none"},{"option":"2","pose":"standing","place":"none","fits":false},{"option":2,"pose":"standing","place":"none","fits":false}]}"""
            : AllFit(user));
        var result = await Check(chat);

        Assert.Equal("doggystyle", Assert.Single(result.Clashes).Option.Text);
    }

    // 짝이 모두 괜찮음이어도 장면은 다 읽는다 — 거의 같은 장면 찾기가 그 자세 · 장소를 쓴다
    [Fact]
    public async Task CheckAsync_reads_every_scene_even_when_all_pairs_are_ok()
    {
        var plan = CoherenceCheck.Plan(Build(), NoPools, new[] { 2, 3 });
        var ok = new HashSet<string>(plan.Scenes.SelectMany(s => plan.Axes.SelectMany(a => a.Options).Select(o => CoherenceCheck.OkKey(s, o))));
        var chat = Chat(Scenes, AllFit);
        var result = await CoherenceCheck.CheckAsync(chat, plan, ok, null, CancellationToken.None);

        Assert.Equal(2, chat.Asks.Count(a => a.JsonSchema == CoherenceCheck.SceneSchema));
        Assert.DoesNotContain(chat.Asks, a => a.JsonSchema == CoherenceCheck.Schema);
        Assert.Equal(10, result.Skipped);
        Assert.Equal(2, result.Labels.Count);
    }

    [Fact]
    public async Task CheckAsync_returns_labels()
    {
        var plan = CoherenceCheck.Plan(Build(), NoPools, new[] { 2, 3 });
        var result = await CoherenceCheck.CheckAsync(Chat(Scenes, AllFit), plan, NoneOk, null, CancellationToken.None);

        Assert.Equal(new SceneLabel("lying on back", "stone altar"), result.Labels[plan.Scenes[0]]);
        Assert.Equal(new SceneLabel("kneeling", "dark cave"), result.Labels[plan.Scenes[1]]);
    }

    // [카드 문장에서 자세 빼기…](설계 2026-12-25)가 카드의 어느 조각을 고칠지 고르는 근거: 모델이 옮겨 적은 자세 문구(장면 글에 있는 것)
    [Fact]
    public async Task CheckAsync_keeps_the_copied_posture_words()
    {
        var plan = CoherenceCheck.Plan(Build(), NoPools, new[] { 2, 3 });
        var result = await CoherenceCheck.CheckAsync(Chat(Scenes, AllFit), plan, NoneOk, null, CancellationToken.None);

        Assert.Equal("lies on her back", result.PoseWords[plan.Scenes[0]]);
        Assert.Equal("kneels", result.PoseWords[plan.Scenes[1]]);
    }

    private static AlternativeGroup CardAt(int group) => ((AlternativeSlot)Build().Slots[1]).Groups[group];

    // 근거 문구가 든 조각(대소문자 무시) — 문장이든 태그든 그 조각을 고른다(태그면 창이 고치지 않고 알린다)
    [Fact]
    public void PoseEntry_PicksThePieceWithTheWords()
    {
        Assert.Equal(0, CoherenceCheck.PoseEntry(CardAt(0), "LIES ON HER BACK"));
        Assert.Equal(1, CoherenceCheck.PoseEntry(CardAt(0), "lying"));
    }

    // 근거 문구가 없거나 카드에 없으면 고칠 수 있는 문장이 하나뿐일 때 그것
    [Fact]
    public void PoseEntry_FallsBackToTheOnlySentence()
    {
        Assert.Equal(0, CoherenceCheck.PoseEntry(CardAt(1), ""));
        Assert.Equal(0, CoherenceCheck.PoseEntry(CardAt(1), null));
        Assert.Equal(0, CoherenceCheck.PoseEntry(CardAt(1), "not in the card"));
    }

    // 문장이 둘 이상인데 근거 문구로 못 고르면 고르지 않는다(엉뚱한 문장을 고치지 않게)
    [Fact]
    public void PoseEntry_GivesUpWhenSeveralSentencesAndNoWords()
    {
        var card = new AlternativeGroup { Label = "둘", Weight = 1 };
        card.Tags.Add("(The woman kneels in a cave:1.7)");
        card.Tags.Add("(The woman holds a lantern up high:1.3)");

        Assert.Equal(-1, CoherenceCheck.PoseEntry(card, ""));
        Assert.Equal(-1, CoherenceCheck.PoseEntry(card, "stands"));
        Assert.Equal(1, CoherenceCheck.PoseEntry(card, "holds a lantern"));
    }

    // 괜찮다고 해 둔 짝은 묻지도 띄우지도 않고, 뺀 수를 센다
    [Fact]
    public async Task Check_LeavesOutPairsMarkedOk()
    {
        var plan = CoherenceCheck.Plan(Build(), NoPools, new[] { 2, 3 });
        var ok = new HashSet<string> { CoherenceCheck.OkKey(plan.Scenes[0], plan.Axes[0].Options[0]) };
        var chat = Chat(Scenes, user => user.Contains(Altar) && user.Contains("doggystyle") ? Options(("on all fours", false)) : AllFit(user));
        var result = await CoherenceCheck.CheckAsync(chat, plan, ok, null, CancellationToken.None);

        Assert.DoesNotContain(chat.Asks, a => a.User.Contains(Altar) && a.User.Contains(Behind));
        Assert.Equal("doggystyle", Assert.Single(result.Clashes).Option.Text);   // 남은 후보의 번호는 새로 매긴다
        Assert.Equal(1, result.Skipped);
        Assert.Equal(9, result.Checked);
    }

    // 질문들은 한꺼번에 묻지만(서버의 처리 칸), 결과는 장면 · 축 · 후보 순서대로 — 늦게 끝난 질문의 짝이 뒤로 밀리지 않는다
    [Fact]
    public async Task Check_AsksTogetherAndKeepsSceneOrder()
    {
        var chat = new AsyncChat(async (ask, ct) =>
        {
            if (ask.JsonSchema == CoherenceCheck.SceneSchema) return ScriptedChat.Ok("""{"words":"","pose":"none","place":"none"}""");
            await Task.Delay(ask.User.Contains(Altar) ? 150 : 20, ct);   // 첫 장면이 가장 늦게 끝난다
            return ScriptedChat.Ok(ask.User.Contains(Behind)
                ? """{"options":[{"option":2,"pose":"none","place":"none","fits":false},{"option":1,"pose":"none","place":"none","fits":false}]}"""
                : """{"options":[]}""");
        });
        var result = await CoherenceCheck.CheckAsync(chat, CoherenceCheck.Plan(Build(), NoPools, new[] { 2, 3 }), NoneOk, null, CancellationToken.None);

        Assert.True(chat.MaxInFlight > 1);
        Assert.Equal(new[] { ("장면 › 제단", Behind), ("장면 › 제단", "doggystyle"), ("장면 › 동굴", Behind), ("장면 › 동굴", "doggystyle") },
            result.Clashes.Select(c => (c.Scene.Where, c.Option.Text)));
    }

    // 카드에 보일 한국어 자세: 모델이 고르는 큰 자세마다 하나씩, 겹치지 않게
    [Fact]
    public void PostureKo_covers_every_posture()
    {
        Assert.Equal(CoherenceCheck.Postures.Order(), CoherenceCheck.PostureKo.Keys.Order());
        Assert.Equal(CoherenceCheck.Postures.Count, CoherenceCheck.PostureKo.Values.Distinct().Count());
        Assert.Equal("등을 대고 누움", CoherenceCheck.PostureKo["lying on back"]);
        Assert.Equal("들려 있음", CoherenceCheck.PostureKo["held up in the air"]);
    }

    // 카드 표시: 정해진 것만 적고, 둘 다 none이면 아무것도 띄우지 않는다
    [Fact]
    public void LabelNote_shows_only_what_was_read()
    {
        Assert.Equal("자세 등을 대고 누움 · 장소 stone altar", CoherenceCheck.LabelNote(new SceneLabel("lying on back", "stone altar")));
        Assert.Equal("자세 네 발로 엎드림", CoherenceCheck.LabelNote(new SceneLabel("on all fours", "none")));
        Assert.Equal("장소 dark cave", CoherenceCheck.LabelNote(new SceneLabel("none", "dark cave")));
        Assert.Null(CoherenceCheck.LabelNote(new SceneLabel("none", "none")));
        Assert.Null(CoherenceCheck.LabelNote(new SceneLabel("", " ")));
    }

    // 점검 뒤 기억할 표: 이번에 읽은 것으로 덮고, 이번에 못 읽은 카드는 글이 그대로면 지난 것을 두고, 지금 어느 카드에도 없는 글은 지운다
    [Fact]
    public void MergeLabels_overwrites_keeps_unread_and_prunes_gone_text()
    {
        var kept = new Dictionary<string, SceneLabel>(StringComparer.Ordinal)
        {
            ["altar"] = new("kneeling", "none"),
            ["cave"] = new("kneeling", "dark cave"),
            ["gone"] = new("standing", "none"),
        };
        var read = new Dictionary<LinePart, SceneLabel> { [new LinePart("장면 › 제단", "altar", 1, 0)] = new("lying on back", "stone altar") };

        var merged = CoherenceCheck.MergeLabels(kept, read, new HashSet<string>(StringComparer.Ordinal) { "altar", "cave", "new" });

        Assert.Equal(new Dictionary<string, SceneLabel>
        {
            ["altar"] = new("lying on back", "stone altar"),
            ["cave"] = new("kneeling", "dark cave"),
        }, merged);
        Assert.Equal(3, kept.Count);   // 들어온 표는 그대로 둔다(새 표를 돌려준다)
    }
}
