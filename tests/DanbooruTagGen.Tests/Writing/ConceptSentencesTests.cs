using DanbooruTagGen.Core.Models;
using DanbooruTagGen.Core.Workbench;
using DanbooruTagGen.Core.Workbench.Reading;
using DanbooruTagGen.Core.Workbench.Writing;

namespace DanbooruTagGen.Tests.Writing;

/// <summary>[모두에 요청…](설계 2026-12-25): 컨셉에 든 문장을 자리와 함께 모은다. 태그는 빼고 문장만.</summary>
public class ConceptSentencesTests
{
    private const string Premise = "(A woman who married a dragon lives in his cave:1.3)";
    private const string FixedLine = "(she always wears a red silk ribbon around her neck:1.1)";
    private const string AxisLine = "(she looks over her shoulder at the viewer with a blush:1.2)";
    private const string CardLine = "(the woman kneels on a fur rug by the fire and smiles:1.2)";

    private static Recipe Recipe() => new()
    {
        Slots =
        {
            new FixedSlot { Label = "고정", Tags = { "1girl", Premise, FixedLine } },
            new RandomPoolSlot { Label = SentenceAssembler.PremiseLabel, Tags = { "(A woman who serves a dragon as his bride in the mountains:1.3)" } },
            new AlternativeSlot { Label = "장면", Groups = { new AlternativeGroup { Label = "난롯가", Tags = { "kneeling", CardLine } }, new AlternativeGroup { Label = "빈 카드" } } },
            new RandomPoolSlot { Label = "표정", Tags = { "smile", AxisLine } },
        },
    };

    [Fact]
    public void Of_CollectsSentencesWithTheirPlaces()
    {
        var found = ConceptSentences.Of(Recipe());
        Assert.Equal(new[] { Premise, FixedLine, "(A woman who serves a dragon as his bride in the mountains:1.3)", CardLine, AxisLine }, found.Select(s => s.Raw));
        Assert.Equal(new[] { ConceptPlace.Premise, ConceptPlace.Fixed, ConceptPlace.Premise, ConceptPlace.Card, ConceptPlace.Axis }, found.Select(s => s.Place));
        Assert.Equal(new[] { "전제", "고정 줄", "전제", "장면 '난롯가'", "변주 축 '표정'" }, found.Select(s => s.Where));
        Assert.Equal(new TagLocation(2, 0), found[3].At);
        Assert.Equal(new TagLocation(3), found[4].At);
    }

    [Fact]
    public void Of_EmptyRecipe_Nothing() => Assert.Empty(ConceptSentences.Of(new Recipe()));
}
