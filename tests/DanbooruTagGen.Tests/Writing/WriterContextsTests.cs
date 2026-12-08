using DanbooruTagGen.Core.Models;
using DanbooruTagGen.Core.Workbench.Writing;

namespace DanbooruTagGen.Tests.Writing;

public class WriterContextsTests
{
    private const string Scene = "A woman kneels on a bed and smiles at the camera";
    private const string Premise = "A woman who married a dragon lives in its mountain cave";
    private const string AxisLine = "Soft morning light falls across the woman and the bed";
    private const string FixedNote = "The woman wears a long white bridal veil over her hair";

    private static (Recipe Recipe, AlternativeSlot Bundle, AlternativeGroup Card, RandomPoolSlot Axis) Build()
    {
        var recipe = new Recipe { Name = "용의 신부" };
        var fixedSlot = new FixedSlot { Label = "고정" };
        fixedSlot.Tags.Add($"({Premise}:1.3)");
        fixedSlot.Tags.Add($"({FixedNote}:1.7)");
        fixedSlot.Tags.Add("1woman");
        recipe.Slots.Add(fixedSlot);

        var bundle = new AlternativeSlot { Label = "장면" };
        var card = new AlternativeGroup { Label = "침대", Weight = 1 };
        card.Tags.Add($"({Scene}:1.7)");
        card.Tags.Add("smile");
        bundle.Groups.Add(card);
        recipe.Slots.Add(bundle);

        var axis = new RandomPoolSlot { Label = "빛" };
        axis.Tags.Add($"({AxisLine}:1.3)");
        axis.Tags.Add("sunlight");
        recipe.Slots.Add(axis);
        return (recipe, bundle, card, axis);
    }

    [Theory]
    [InlineData("(A woman smiles at the camera:1.7)", "A woman smiles at the camera")]
    [InlineData("smile", "smile")]
    [InlineData("(smile:1.2)", "smile")]
    public void TextOf_RemovesWeight(string raw, string expected) =>
        Assert.Equal(expected, WriterContexts.TextOf(raw));

    [Fact]
    public void Card_GivesCardContentPremisesAndAllSentences()
    {
        var (recipe, _, card, _) = Build();
        var ctx = WriterContexts.For(recipe, new WriteToCard(card));

        Assert.Equal("용의 신부", ctx.RecipeName);
        Assert.Equal(new[] { Premise }, ctx.Premises);   // 1.3 문장만 전제로 본다 — 1.7 고정 문장은 전제가 아니다
        Assert.Contains("침대", ctx.TargetDescription);
        Assert.Equal(new[] { Scene, "smile" }, ctx.TargetContent);
        Assert.Equal(new[] { Premise, FixedNote, Scene, AxisLine }, ctx.Existing);   // 태그는 빼고 문장만
    }

    [Fact]
    public void PremiseAxis_SentencesArePremises()
    {
        var (recipe, _, _, _) = Build();
        var premiseAxis = new RandomPoolSlot { Label = "전제" };
        premiseAxis.Tags.Add("(A woman offers herself to a huge dragon as its bride:1.3)");
        recipe.Slots.Insert(0, premiseAxis);

        var ctx = WriterContexts.For(recipe, new WriteToPremise());

        Assert.Equal(new[] { "A woman offers herself to a huge dragon as its bride", Premise }, ctx.Premises);
        Assert.Equal(ctx.Premises, ctx.TargetContent);
    }

    [Fact]
    public void Axis_GivesAxisContent()
    {
        var (recipe, _, _, axis) = Build();
        var ctx = WriterContexts.For(recipe, new WriteToAxis(axis));

        Assert.Contains("빛", ctx.TargetDescription);
        Assert.Equal(new[] { AxisLine, "sunlight" }, ctx.TargetContent);
    }

    [Fact]
    public void ConceptOff_HidesPlaceContentButKeepsExistingForTheFilter()
    {
        var (recipe, _, card, _) = Build();
        var ctx = WriterContexts.For(recipe, new WriteToCard(card), showConcept: false);

        Assert.False(ctx.ShowConcept);
        Assert.Empty(ctx.TargetContent);
        Assert.DoesNotContain("concept", ctx.TargetDescription);
        Assert.Contains(Scene, ctx.Existing);
    }

    [Fact]
    public void Subject_ComesFromFixedTagsAndPremise()
    {
        var (recipe, _, card, _) = Build();
        Assert.Equal("the woman", WriterContexts.For(recipe, new WriteToCard(card), showConcept: false).Subject);

        var men = new Recipe { Name = "x" };
        var slot = new FixedSlot { Label = "고정" };
        slot.Tags.Add("1boy");
        men.Slots.Add(slot);
        Assert.Equal("the man", WriterContexts.For(men, new WriteToNewAxis(), showConcept: false).Subject);

        Assert.Null(WriterContexts.For(new Recipe { Name = "y" }, new WriteToNewAxis(), showConcept: false).Subject);
    }

    [Fact]
    public void Premise_AlwaysShowsConcept()
    {
        var (recipe, _, _, _) = Build();
        Assert.True(WriterContexts.For(recipe, new WriteToPremise(), showConcept: false).ShowConcept);
    }

    [Fact]
    public void NewPlaces_HaveNoContent()
    {
        var (recipe, bundle, _, _) = Build();

        Assert.Empty(WriterContexts.For(recipe, new WriteToNewCard(bundle)).TargetContent);
        Assert.Empty(WriterContexts.For(recipe, new WriteToNewAxis()).TargetContent);
        Assert.NotEqual(WriterContexts.For(recipe, new WriteToNewCard(bundle)).TargetDescription,
                        WriterContexts.For(recipe, new WriteToNewAxis()).TargetDescription);
    }

    // 장면 넓히기는 카드가 씨앗이다 — 컨셉 섞기를 꺼도 카드 내용은 보인다
    [Fact]
    public void Context_SpreadCard_ShowsSceneEvenWithConceptOff()
    {
        var (recipe, bundle, card, _) = Build();
        var ctx = WriterContexts.For(recipe, new SpreadCard(bundle, card), showConcept: false);
        Assert.False(ctx.ShowConcept);
        Assert.Equal(new[] { Scene, "smile" }, ctx.Scene);
        var prompt = WriterPrompts.Spread("", ctx, Array.Empty<string>(), WriterDirections.Moment);
        Assert.DoesNotContain("용의 신부", prompt);
        Assert.DoesNotContain(Premise, prompt);
        Assert.Contains(Scene, prompt);
        Assert.Contains("smile", prompt);
        Assert.Same(WriterDirections.Moment, WriterDirections.For(new SpreadCard(bundle, card)));
    }

    private const string SceneVariety = "only in what the request leaves open";
    private const string PremiseBan = "do not describe a pose";

    [Fact]
    public void Batch_Premise_LeavesPoseAndPlaceToScenes()
    {
        var (recipe, _, _, _) = Build();
        var ctx = WriterContexts.For(recipe, new WriteToPremise());
        Assert.True(ctx.IsPremise);
        var prompt = WriterPrompts.Batch("x", ctx, Array.Empty<string>(), 5);
        Assert.Contains(PremiseBan, prompt);
        Assert.DoesNotContain(SceneVariety, prompt);
    }

    [Fact]
    public void Batch_NewCard_StillVariesPoseAndPlace()
    {
        var (recipe, bundle, _, _) = Build();
        var ctx = WriterContexts.For(recipe, new WriteToNewCard(bundle));
        Assert.False(ctx.IsPremise);
        var prompt = WriterPrompts.Batch("x", ctx, Array.Empty<string>(), 5);
        Assert.Contains(SceneVariety, prompt);
        Assert.DoesNotContain(PremiseBan, prompt);
    }

    [Fact]
    public void Refine_Premise_LeavesPoseAndPlaceToScenes()
    {
        var (recipe, _, _, _) = Build();
        var ctx = WriterContexts.For(recipe, new WriteToPremise());
        Assert.Contains(PremiseBan, WriterPrompts.Refine(new WriterCandidate("A woman lies on a bed in a cave", "동굴 침대"), "더 짧게", "x", ctx));
    }

    private const string RequestVariety = "only inside the request";

    [Fact]
    public void Focus_ByTarget()
    {
        var (recipe, bundle, card, axis) = Build();
        Assert.Equal(WriterFocus.Premise, WriterContexts.For(recipe, new WriteToPremise()).Focus);
        Assert.Equal(WriterFocus.Scenes, WriterContexts.For(recipe, new WriteToNewCard(bundle)).Focus);
        Assert.Equal(WriterFocus.Request, WriterContexts.For(recipe, new WriteToCard(card)).Focus);
        Assert.Equal(WriterFocus.Request, WriterContexts.For(recipe, new WriteToAxis(axis)).Focus);
        Assert.Equal(WriterFocus.Request, WriterContexts.For(recipe, new WriteToNewAxis()).Focus);
        Assert.Equal(WriterFocus.Request, WriterContexts.For(recipe, new WriteToNewAxis(), showConcept: false).Focus);
    }

    [Fact]
    public void Batch_Axis_VariesOnlyInsideRequest()
    {
        var (recipe, _, _, _) = Build();
        var prompt = WriterPrompts.Batch("x", WriterContexts.For(recipe, new WriteToNewAxis()), Array.Empty<string>(), 5);
        Assert.Contains(RequestVariety, prompt);
        Assert.DoesNotContain("pose, place, expression or framing", prompt);
    }

    [Fact]
    public void Batch_AxisConceptOff_VariesOnlyInsideRequest()
    {
        var (recipe, _, _, _) = Build();
        var prompt = WriterPrompts.Batch("x", WriterContexts.For(recipe, new WriteToNewAxis(), showConcept: false), Array.Empty<string>(), 5);
        Assert.Contains(RequestVariety, prompt);
        Assert.DoesNotContain("expression, gaze, posture or body details", prompt);
    }
}
