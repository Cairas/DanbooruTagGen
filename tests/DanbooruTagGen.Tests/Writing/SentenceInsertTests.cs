using DanbooruTagGen.Core.Models;
using DanbooruTagGen.Core.Workbench;
using DanbooruTagGen.Core.Workbench.Writing;

namespace DanbooruTagGen.Tests.Writing;

public class SentenceInsertTests
{
    private const string S1 = "A woman kneels on a bed and smiles at the camera";
    private const string S2 = "A woman stands by a window in soft morning light";
    private const string P1 = "A woman who married a dragon lives in its mountain cave";
    private const string P2 = "A woman offers herself to a huge dragon as its bride";

    private static string W(string s, string weight) => $"({s}:{weight})";

    private static (Recipe Recipe, AlternativeSlot Bundle, AlternativeGroup Card) WithCard(params string[] tags)
    {
        var recipe = new Recipe();
        var bundle = new AlternativeSlot { Label = "장면" };
        var card = new AlternativeGroup { Label = "c1", Weight = 1 };
        foreach (var t in tags) card.Tags.Add(t);
        bundle.Groups.Add(card);
        recipe.Slots.Add(bundle);
        return (recipe, bundle, card);
    }

    private static FixedSlot Fixed(params string[] tags)
    {
        var slot = new FixedSlot { Label = "고정" };
        foreach (var t in tags) slot.Tags.Add(t);
        return slot;
    }

    [Fact]
    public void Card_InsertsAfterExistingSentences()
    {
        var (recipe, _, card) = WithCard(W(S1, "1.7"), "smile");
        var result = SentenceInsert.Apply(recipe, new WorkbenchMeta(), new WriteToCard(card), new[] { S2 });
        Assert.Equal(new[] { W(S1, "1.7"), W(S2, "1.7"), "smile" }, card.Tags);
        Assert.Equal(new InsertResult(1, null), result);
    }

    [Fact]
    public void NewCard_OneCardPerSentence_WeightOne_UniqueLabels()
    {
        var (recipe, bundle, _) = WithCard("smile");
        SentenceInsert.Apply(recipe, new WorkbenchMeta(), new WriteToNewCard(bundle), new[] { S1, S2 });
        Assert.Equal(3, bundle.Groups.Count);
        Assert.Equal("c1", bundle.Groups[0].Label);
        Assert.NotEqual(bundle.Groups[1].Label, bundle.Groups[2].Label);
        Assert.All(bundle.Groups.Skip(1), g => Assert.Equal(1, g.Weight));
        Assert.Equal(new[] { W(S1, "1.7") }, bundle.Groups[1].Tags);
        Assert.Equal(new[] { W(S2, "1.7") }, bundle.Groups[2].Tags);
    }

    [Fact]
    public void Axis_AddsCandidatesAt13()
    {
        var recipe = new Recipe();
        var axis = new RandomPoolSlot { Label = "표정" };
        axis.Tags.Add("smile");
        recipe.Slots.Add(axis);
        SentenceInsert.Apply(recipe, new WorkbenchMeta(), new WriteToAxis(axis), new[] { S1 });
        Assert.Equal(new[] { "smile", W(S1, "1.3") }, axis.Tags);
    }

    [Fact]
    public void NewAxis_AppendedLabelMinMax1Chance100()
    {
        var (recipe, _, _) = WithCard("smile");
        recipe.Slots.Insert(0, Fixed("1girl"));
        recipe.Slots.Add(new RandomPoolSlot { Label = SentenceInsert.NewAxisLabel });
        var result = SentenceInsert.Apply(recipe, new WorkbenchMeta(), new WriteToNewAxis(), new[] { S1 });
        var axis = Assert.IsType<RandomPoolSlot>(recipe.Slots[^1]);
        Assert.Equal(SentenceInsert.NewAxisLabel + " 2", axis.Label);
        Assert.Equal((1, 1, 100), (axis.MinCount, axis.MaxCount, axis.ChancePercent));
        Assert.Equal(new[] { W(S1, "1.3") }, axis.Tags);
        Assert.Null(result.ShiftedFrom);
    }

    // 사용자: 만든 문장은 장면 카드가 아니라 랜덤 풀처럼 들어가야 한다 — 새 축이 기본 자리, 이름은 요청에서
    [Fact]
    public void NewAxis_NamedAfterRequest()
    {
        var (recipe, _, _) = WithCard("smile");
        SentenceInsert.Apply(recipe, new WorkbenchMeta(), new WriteToNewAxis(SentenceInsert.AxisLabelOf("사후에 멍한 표정")), new[] { S1, S2 });
        var axis = Assert.IsType<RandomPoolSlot>(recipe.Slots[^1]);
        Assert.Equal("사후에 멍한 표정", axis.Label);
        Assert.Equal(2, axis.Tags.Count);
    }

    [Theory]
    [InlineData("  사후에   멍한\n표정  ", "사후에 멍한 표정")]
    [InlineData("그녀가 땀에 젖어 숨을 몰아쉬는 모습을 더 넣고 싶어", "그녀가 땀에 젖어 숨을 몰아…")]
    [InlineData("", "문장")]
    [InlineData("전제", "문장")]   // 전제 축으로 오해되면 안 된다
    public void AxisLabelOf_ShortensRequest(string request, string expected) =>
        Assert.Equal(expected, SentenceInsert.AxisLabelOf(request));

    [Fact]
    public void Premise_ExistingAxis_AddsThere()
    {
        var recipe = new Recipe();
        var premise = new RandomPoolSlot { Label = "전제", MinCount = 1, MaxCount = 1, ChancePercent = 100 };
        premise.Tags.Add(W(P1, "1.3"));
        recipe.Slots.Add(premise);
        recipe.Slots.Add(Fixed("1girl"));
        SentenceInsert.Apply(recipe, new WorkbenchMeta(), new WriteToPremise(), new[] { P2 });
        Assert.Equal(new[] { W(P1, "1.3"), W(P2, "1.3") }, premise.Tags);
    }

    [Fact]
    public void Premise_OneAndNoPremise_FrontOfFirstFixed()
    {
        var (recipe, _, _) = WithCard("smile");
        var fixedSlot = Fixed("1girl");
        recipe.Slots.Insert(0, fixedSlot);
        var result = SentenceInsert.Apply(recipe, new WorkbenchMeta(), new WriteToPremise(), new[] { P1 });
        Assert.Equal(new[] { W(P1, "1.3"), "1girl" }, fixedSlot.Tags);
        Assert.Null(result.ShiftedFrom);
    }

    [Fact]
    public void Premise_TwoTotal_MovesFixedPremiseIntoPremiseAxis_ReportsShift()
    {
        var (recipe, _, _) = WithCard("smile");
        var fixedSlot = Fixed(W(P1, "1.3"), "1girl");
        recipe.Slots.Insert(0, fixedSlot);
        var result = SentenceInsert.Apply(recipe, new WorkbenchMeta(), new WriteToPremise(), new[] { P2 });
        var axis = Assert.IsType<RandomPoolSlot>(recipe.Slots[0]);
        Assert.Equal("전제", axis.Label);
        Assert.Equal(new[] { W(P1, "1.3"), W(P2, "1.3") }, axis.Tags);
        Assert.Equal(new[] { "1girl" }, fixedSlot.Tags);
        Assert.Equal(new InsertResult(1, 0), result);
    }

    [Fact]
    public void Premise_NoFixedSlot_CreatesFrontFixed()
    {
        var (recipe, _, _) = WithCard("smile");
        var result = SentenceInsert.Apply(recipe, new WorkbenchMeta(), new WriteToPremise(), new[] { P1 });
        var fixedSlot = Assert.IsType<FixedSlot>(recipe.Slots[0]);
        Assert.Equal(new[] { W(P1, "1.3") }, fixedSlot.Tags);
        Assert.Equal(0, result.ShiftedFrom);
    }

    [Fact]
    public void Apply_SkipsBlankAndDuplicates()
    {
        var recipe = new Recipe();
        var axis = new RandomPoolSlot { Label = "문장" };
        axis.Tags.Add(W(S1, "1.3"));
        recipe.Slots.Add(axis);
        var result = SentenceInsert.Apply(recipe, new WorkbenchMeta(), new WriteToAxis(axis), new[] { "", "   ", S1, S2, S2 });
        Assert.Equal(1, result.Placed);
        Assert.Equal(new[] { W(S1, "1.3"), W(S2, "1.3") }, axis.Tags);
    }

    [Fact]
    public void Apply_PinsAndDoesNotRecordAutoSentences()
    {
        var (recipe, _, card) = WithCard("smile");
        var meta = new WorkbenchMeta();
        SentenceInsert.Apply(recipe, meta, new WriteToCard(card), new[] { S1 });
        Assert.True(meta.IsPinned(W(S1, "1.7")));
        Assert.Empty(meta.AutoSentences);
    }

    // 사용자: 변주에 세기(강조)도 고를 수 있어야 한다
    [Fact]
    public void Apply_UsesChosenStrength()
    {
        var (recipe, bundle, card) = WithCard();
        SentenceInsert.Apply(recipe, new WorkbenchMeta(), new WriteToNewAxis(), new[] { S1 }, weight: 1.5);
        SentenceInsert.Apply(recipe, new WorkbenchMeta(), new WriteToCard(card), new[] { S1 }, weight: 1.2);
        SentenceInsert.Apply(recipe, new WorkbenchMeta(), new WriteToNewCard(bundle), new[] { S2 }, weight: 1.0);
        Assert.Equal(new[] { W(S1, "1.5") }, Assert.IsType<RandomPoolSlot>(recipe.Slots[^1]).Tags);
        Assert.Equal(new[] { W(S1, "1.2") }, card.Tags);
        Assert.Equal(new[] { W(S2, "1") }, bundle.Groups[^1].Tags);
    }

    [Fact]
    public void Apply_SameSentenceAtOtherStrength_IsDuplicate()
    {
        var (recipe, bundle, card) = WithCard(W(S1, "1.7"));
        var axis = new RandomPoolSlot { Label = "문장" };
        axis.Tags.Add(W(S2, "1.3"));
        recipe.Slots.Add(axis);
        Assert.Equal(0, SentenceInsert.Apply(recipe, new WorkbenchMeta(), new WriteToAxis(axis), new[] { S2 }, weight: 1.5).Placed);
        Assert.Equal(0, SentenceInsert.Apply(recipe, new WorkbenchMeta(), new WriteToCard(card), new[] { S1 }, weight: 1.2).Placed);
        Assert.Equal(0, SentenceInsert.Apply(recipe, new WorkbenchMeta(), new WriteToNewCard(bundle), new[] { S1 }, weight: 1.0).Placed);
        Assert.Equal(new[] { W(S2, "1.3") }, axis.Tags);
        Assert.Equal(new[] { W(S1, "1.7") }, card.Tags);
        Assert.Single(bundle.Groups);
    }

    // 고정 슬롯의 전제는 1.3으로 알아본다 — 세기를 골라도 전제는 1.3
    [Fact]
    public void Apply_PremiseIgnoresChosenStrength()
    {
        var (recipe, _, _) = WithCard("smile");
        recipe.Slots.Insert(0, Fixed("1girl"));
        SentenceInsert.Apply(recipe, new WorkbenchMeta(), new WriteToPremise(), new[] { P1 }, weight: 1.7);
        Assert.Equal(W(P1, "1.3"), ((FixedSlot)recipe.Slots[0]).Tags[0]);
    }

    [Fact]
    public void Apply_CleansWeightBreakingCharacters()
    {
        var (recipe, _, card) = WithCard();
        SentenceInsert.Apply(recipe, new WorkbenchMeta(), new WriteToCard(card), new[] { "A woman (smiling): looks at the camera on a bed" });
        Assert.Equal(new[] { "(A woman smiling looks at the camera on a bed:1.7)" }, card.Tags);
    }

    // ── 장면 넓히기(형제 카드) · 이웃 장면 카드 이름 ──
    private static (Recipe Recipe, AlternativeSlot Bundle) Cards(params (string Label, int Weight, string[] Tags)[] cards)
    {
        var recipe = new Recipe();
        var bundle = new AlternativeSlot { Label = "장면" };
        foreach (var (label, weight, tags) in cards)
        {
            var g = new AlternativeGroup { Label = label, Weight = weight };
            foreach (var t in tags) g.Tags.Add(t);
            bundle.Groups.Add(g);
        }
        recipe.Slots.Add(bundle);
        return (recipe, bundle);
    }

    [Fact]
    public void SpreadCard_SiblingsAfterCard_CopyTagsWeightAndLabel()
    {
        var (recipe, bundle) = Cards(("침대", 2, new[] { W(S1, "1.5"), "kneeling" }), ("욕실", 1, new[] { "bathtub" }));
        var result = SentenceInsert.Apply(recipe, new WorkbenchMeta(), new SpreadCard(bundle, bundle.Groups[0]),
            new[] { new Written(S2, "표정·시선"), new Written(P1, "구도·카메라") }, weight: 1.5);
        Assert.Equal(2, result.Placed);
        Assert.Equal(new[] { "침대", "침대 · 2", "침대 · 3", "욕실" }, bundle.Groups.Select(g => g.Label));
        Assert.Equal(new[] { W(S2, "1.5"), "kneeling" }, bundle.Groups[1].Tags);
        Assert.Equal(new[] { W(P1, "1.5"), "kneeling" }, bundle.Groups[2].Tags);
        Assert.All(bundle.Groups.Skip(1).Take(2), g => Assert.Equal(2, g.Weight));
        Assert.Equal(3, SentenceInsert.FamilyOf(bundle, bundle.Groups[0]).Count);
    }

    [Fact]
    public void SpreadCard_FromSibling_CountsFromBaseAfterExistingSiblings()
    {
        var (recipe, bundle) = Cards(("침대", 1, new[] { W(S1, "1.7") }), ("침대 · 2", 1, new[] { W(S2, "1.7") }),
            ("침대 · 3", 1, new[] { W(P2, "1.7") }), ("욕실", 1, new[] { "bathtub" }));
        SentenceInsert.Apply(recipe, new WorkbenchMeta(), new SpreadCard(bundle, bundle.Groups[2]), new[] { new Written(P1, "표정·시선") });
        Assert.Equal(new[] { "침대", "침대 · 2", "침대 · 3", "침대 · 4", "욕실" }, bundle.Groups.Select(g => g.Label));
    }

    [Fact]
    public void SpreadCard_ShiftsLinksOfLaterCards()
    {
        var (recipe, bundle) = Cards(("침대", 1, new[] { W(S1, "1.7") }), ("욕실", 1, new[] { "bathtub" }), ("창가", 0, new[] { "window" }));
        var meta = new WorkbenchMeta();
        meta.SceneLinks.Add(new SceneLink(0, 0, "침대", "img-a"));
        meta.SceneLinks.Add(new SceneLink(0, 1, "욕실", "img-b"));
        meta.DisabledGroupWeights[SceneGroups.Key(0, 2)] = 3;
        SentenceInsert.Apply(recipe, meta, new SpreadCard(bundle, bundle.Groups[0]), new[] { new Written(S2, "표정·시선") });
        Assert.Equal(new[] { 0, 2 }, meta.SceneLinks.Select(l => l.GroupIndex));
        Assert.Equal(3, meta.DisabledGroupWeights[SceneGroups.Key(0, 3)]);
        Assert.False(meta.DisabledGroupWeights.ContainsKey(SceneGroups.Key(0, 2)));
    }

    [Fact]
    public void SpreadCard_SkipsSentenceAlreadyInBundle()
    {
        var (recipe, bundle) = Cards(("침대", 1, new[] { W(S1, "1.7") }), ("욕실", 1, new[] { W(S2, "1.3") }));
        var result = SentenceInsert.Apply(recipe, new WorkbenchMeta(), new SpreadCard(bundle, bundle.Groups[0]), new[] { new Written(S2, "표정·시선") });
        Assert.Equal(0, result.Placed);
        Assert.Equal(2, bundle.Groups.Count);
    }

    [Fact]
    public void NewCard_NamedByRequestAndDirection()
    {
        var (recipe, bundle, _) = WithCard("smile");
        SentenceInsert.Apply(recipe, new WorkbenchMeta(), new WriteToNewCard(bundle, "사후 멍함"),
            new[] { new Written(S1, "직후"), new Written(S2, "직후") });
        Assert.Equal(new[] { "c1", "사후 멍함 · 직후", "사후 멍함 · 직후 2" }, bundle.Groups.Select(g => g.Label));
    }

    [Fact]
    public void NewCard_LabelWithoutDirection_NamedByLabel()
    {
        var (recipe, bundle, _) = WithCard("smile");
        SentenceInsert.Apply(recipe, new WorkbenchMeta(), new WriteToNewCard(bundle, "보물 더미 위"), new[] { new Written(S1), new Written(S2) });
        Assert.Equal(new[] { "c1", "보물 더미 위", "보물 더미 위 2" }, bundle.Groups.Select(g => g.Label));
    }
}
