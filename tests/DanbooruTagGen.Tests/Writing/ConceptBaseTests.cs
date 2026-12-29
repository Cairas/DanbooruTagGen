using DanbooruTagGen.Core.Models;
using DanbooruTagGen.Core.Workbench;
using DanbooruTagGen.Core.Workbench.Reading;
using DanbooruTagGen.Core.Workbench.Writing;

namespace DanbooruTagGen.Tests.Writing;

/// <summary>컨셉 바탕(설계 2026-12-29 AG): 축이 맡은 칸 · 그림 카드 / 글 카드 — 문장 만들기 · 고치기 · 제안이 쓴다.</summary>
public class ConceptBaseTests
{
    /// <summary>묶음 하나에 그림이 이어진 카드 <paramref name="pictures"/>장 + 글 카드 <paramref name="written"/>장, 그리고 세지 않을 것(비중 0 카드 · 빈 카드 · 꺼진 묶음).</summary>
    private static (Recipe Recipe, WorkbenchMeta Meta) Build(int pictures, int written)
    {
        var recipe = new Recipe { Name = "시험" };
        var meta = new WorkbenchMeta();
        var bundle = new AlternativeSlot { Label = "장면" };
        for (int i = 0; i < pictures; i++)
        {
            bundle.Groups.Add(new AlternativeGroup { Label = $"그림 {i}", Weight = 1, Tags = { "(A woman kneels on a bed:1.7)" } });
            meta.SceneLinks.Add(new SceneLink(0, i, $"그림 {i}", $"img{i}"));
        }
        for (int i = 0; i < written; i++)
            bundle.Groups.Add(new AlternativeGroup { Label = $"글 {i}", Weight = 1, Tags = { "(She sits by the window:1.7)" } });
        bundle.Groups.Add(new AlternativeGroup { Label = "꺼짐", Weight = 0, Tags = { "(An off card:1.7)" } });
        bundle.Groups.Add(new AlternativeGroup { Label = "빈 카드", Weight = 1 });
        recipe.Slots.Add(bundle);
        recipe.Slots.Add(new AlternativeSlot
        {
            Label = "꺼진 묶음", IsEnabled = false,
            Groups = { new AlternativeGroup { Label = "x", Weight = 1, Tags = { "(A card in an off bundle:1.7)" } } },
        });
        return (recipe, meta);
    }

    [Fact]
    public void CountCards_PictureLinkedVsWritten_OnlyLiveCards()
    {
        var (recipe, meta) = Build(2, 1);
        Assert.Equal((2, 1), ConceptBase.CountCards(recipe, meta));
        Assert.Equal((0, 0), ConceptBase.CountCards(Build(0, 0).Recipe, new WorkbenchMeta()));
    }

    [Fact]
    public void CountCards_CardWithTwoPictures_CountsOnce()
    {
        var (recipe, meta) = Build(1, 0);
        meta.SceneLinks.Add(new SceneLink(0, 0, "그림 0", "another"));
        Assert.Equal((1, 0), ConceptBase.CountCards(recipe, meta));
    }

    [Fact]
    public void CountCards_LinkToMissingCard_IsWritten()
    {
        var (recipe, meta) = Build(0, 1);
        meta.SceneLinks.Add(new SceneLink(0, 5, "없는 카드", "img"));
        Assert.Equal((0, 1), ConceptBase.CountCards(recipe, meta));
    }

    [Theory]
    [InlineData(0, 0, false)]
    [InlineData(1, 1, true)]
    [InlineData(1, 2, false)]
    [InlineData(2, 1, true)]
    [InlineData(0, 3, false)]
    public void FromPictures_WhenPictureCardsAreAtLeastHalf(int pictures, int written, bool expected) =>
        Assert.Equal(expected, new ConceptBase(Elsewhere.None, pictures, written).FromPictures);

    [Theory]
    [InlineData(0, 3, 1, "그림에서 온 장면 3장 기준 — 그림이 정한 자세 · 구도는 건드리지 않는 제안입니다.")]
    [InlineData(0, 1, 2, "글로 쓴 장면 기준(글 2장 · 그림 1장) 제안입니다.")]
    [InlineData(0, 0, 0, "")]
    [InlineData((int)(Elsewhere.Expression | Elsewhere.Clothing), 0, 0, "이미 다른 곳에서 고르는 것(표정 · 옷)은 제안하지 않습니다.")]
    [InlineData((int)Elsewhere.Expression, 2, 0, "그림에서 온 장면 2장 기준 — 그림이 정한 자세 · 구도는 건드리지 않는 제안입니다. 이미 다른 곳에서 고르는 것(표정)은 제안하지 않습니다.")]
    public void Describe_SaysWhatTheIdeasAreBasedOn(int owned, int pictures, int written, string expected) =>
        Assert.Equal(expected, new ConceptBase((Elsewhere)owned, pictures, written).Describe());

    [Fact]
    public void OwnedKo_NamesEachPart()
    {
        Assert.Equal("", ConceptBase.OwnedKo(Elsewhere.None));
        Assert.Equal("표정 · 구도 · 카메라 · 자세 · 체위 · 옷 · 소품",
            ConceptBase.OwnedKo(Elsewhere.Expression | Elsewhere.Viewpoint | Elsewhere.Pose | Elsewhere.Position | Elsewhere.Clothing | Elsewhere.Props));
    }
}
