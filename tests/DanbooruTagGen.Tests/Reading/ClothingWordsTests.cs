using DanbooruTagGen.Core.Workbench.Reading;

namespace DanbooruTagGen.Tests.Reading;

/// <summary>사용자 결정(2026-12-28): 옷을 고르지 않으면 빼기 — 참고 그림 캐릭터의 옷이 문장에 남으면 그 옷이 그려진다.
/// 벗은 정도는 컨셉의 것이라 남기고, 남자 쪽 옷은 건드리지 않는다.</summary>
public class ClothingWordsTests
{
    [Theory]
    [InlineData("A woman wearing a white blouse and a navy pleated skirt kneels on the bed.", "A woman kneels on the bed.")]
    [InlineData("She kneels on the bed, wearing black thigh-high stockings.", "She kneels on the bed.")]
    [InlineData("She is wearing a maid outfit with a frilled apron. She smiles.", "She smiles.")]
    [InlineData("A woman in a white bikini lies on the sand.", "A woman lies on the sand.")]
    [InlineData("She is dressed in a nurse uniform.", "")]
    [InlineData("The woman, clad in black lingerie, sits.", "The woman sits.")]
    [InlineData("She wears a red sundress and kneels on the bed.", "She kneels on the bed.")]
    [InlineData("She is wearing a school uniform, kneeling on the bed.", "She is kneeling on the bed.")]
    [InlineData("The woman, who is wearing a black dress, sits on the sofa.", "The woman sits on the sofa.")]
    [InlineData("She kneels on the bed and is wearing white stockings.", "She kneels on the bed.")]
    [InlineData("She is wearing a red dress, and she smiles at the viewer.", "She smiles at the viewer.")]
    [InlineData("A woman in her school uniform and black knee-high socks sits at a desk.", "A woman sits at a desk.")]
    [InlineData("She lies on the bed. She is wearing a black and white maid outfit with lace trim. The man kneels.", "She lies on the bed. The man kneels.")]
    [InlineData("She lies on the bed in a white bikini.", "She lies on the bed.")]
    // 옷 뒤의 without은 그 옷이 아니라 다른 것이 없다는 말 — 옷은 덜고 without 쪽은 남는다
    [InlineData("She kneels on the bed in a red dress without her shoes.", "She kneels on the bed without her shoes.")]
    [InlineData("She smiles in her school uniform, kneeling on the bed.", "She smiles, kneeling on the bed.")]
    public void Strip_RemovesHerClothes(string en, string expected) => Assert.Equal(expected, ClothingWords.Strip(en));

    // 벗은 정도 · 거의 벗은 상태("only a shirt", "naked except for")는 컨셉의 것이다.
    [Theory]
    [InlineData("Her skirt is lifted to show her panties.")]
    [InlineData("She is wearing an unbuttoned shirt.")]
    [InlineData("She kneels while her panties are pulled aside.")]
    [InlineData("She is wearing a skirt pulled up to her waist.")]
    [InlineData("She is wearing only a white shirt.")]
    [InlineData("She is naked except for black stockings.")]
    [InlineData("She takes off her school uniform.")]
    [InlineData("A woman in a torn dress kneels.")]
    [InlineData("She slides her hand in her panties.")]
    [InlineData("His fingers slip under her skirt.")]
    [InlineData("She kneels on the rumpled bed without her shoes by the window.")]
    [InlineData("She sits on the bed without a bra.")]
    [InlineData("She kneels barefoot on the bed.")]
    [InlineData("A woman in a skirt pulled up to her waist kneels.")]
    [InlineData("She kneels on the bed in panties pulled aside.")]
    public void Strip_KeepsUndress(string en)
    {
        Assert.Equal(en, ClothingWords.Strip(en));
        Assert.Empty(ClothingWords.Found(en));
    }

    [Theory]
    [InlineData("A man wearing a suit stands behind her.")]
    [InlineData("She kneels before a man in a black suit.")]
    [InlineData("She unbuttons his shirt.")]
    [InlineData("The man, who is wearing a suit, stands.")]
    public void Strip_LeavesTheMan(string en)
    {
        Assert.Equal(en, ClothingWords.Strip(en));
        Assert.Empty(ClothingWords.Found(en));
    }

    [Theory]
    [InlineData("A woman in a maid cafe pours tea.")]
    [InlineData("She lies on top of the bed.")]
    [InlineData("Her heels dig into his back.")]
    [InlineData("A woman in bed reads.")]
    [InlineData("She works in a dress shop.")]
    [InlineData("")]
    public void Strip_LeavesTheRest(string en)
    {
        Assert.Equal(en, ClothingWords.Strip(en));
        Assert.Empty(ClothingWords.Found(en));
    }

    [Fact]
    public void Found_NamesWhatIsLeft() =>
        Assert.Equal(["school uniform"], ClothingWords.Found("She holds the hem of her school uniform."));

    // "outfit · clothes" 같은 두루 말은 종류가 붙어야 옷 이름이다.
    [Fact]
    public void Found_GenericWordNeedsAKind()
    {
        Assert.Empty(ClothingWords.Found("She smooths her outfit."));
        Assert.Equal(["maid outfit"], ClothingWords.Found("She smooths her maid outfit."));
    }

    // 수백 장을 한 번에 거르므로 되풀이가 많은 글에서도 금방 끝나야 한다.
    [Fact]
    public void Strip_LongRepetitiveText_IsQuick()
    {
        var texts = new[]
        {
            "A woman wearing " + string.Join(" ", Enumerable.Repeat("black", 300)) + " x",
            "A woman in " + string.Join(" and ", Enumerable.Repeat("lace", 300)) + " x",
            "She is wearing " + string.Join(", ", Enumerable.Repeat("a white blouse", 300)) + " x",
        };
        var watch = System.Diagnostics.Stopwatch.StartNew();
        foreach (var t in texts) { ClothingWords.Strip(t); ClothingWords.Found(t); }
        Assert.True(watch.ElapsedMilliseconds < 2000, $"{watch.ElapsedMilliseconds} ms");
    }
}
