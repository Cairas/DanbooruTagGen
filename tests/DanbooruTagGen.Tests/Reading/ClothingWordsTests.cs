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
    // "is in a … outfit"도 입은 옷 절이다 — 전에는 in 덜기만 돌아 "She is, kneeling"으로 깨졌다(2026-12-28 T)
    [InlineData("She is in a maid outfit, kneeling.", "She is kneeling.")]
    [InlineData("She is in a red dress and stands by the door.", "She stands by the door.")]
    [InlineData("The woman is in a bunny suit, standing with one hand on her hip.", "The woman is standing with one hand on her hip.")]
    [InlineData("She lies on the bed. She is in a white bikini.", "She lies on the bed.")]
    [InlineData("The woman, who is in a black dress, sits on the sofa.", "The woman sits on the sofa.")]
    [InlineData("She is clad in armor, holding a sword.", "She is holding a sword.")]
    // 곳 · 자리 말이 이어지면 옷만 뺀다
    [InlineData("She is in a black leotard on the stage.", "She is on the stage.")]
    [InlineData("She is in her underwear on the bed.", "She is on the bed.")]
    [InlineData("She is in a red dress in the kitchen.", "She is in the kitchen.")]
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
    // "… and nothing else"는 그 옷 하나만 걸친 상태다
    [InlineData("A woman in a hoodie and nothing else sits on the floor.")]
    [InlineData("She is in a white shirt and nothing else.")]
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
    [InlineData("She is in a dress shop.")]
    [InlineData("She is in a pool, the water up to her waist.")]
    [InlineData("She is in a kneeling position on the floor.")]
    [InlineData("She is in bed with the man.")]
    // 뚜껑 cap — 옷 cap은 her · a 뒤이거나 종류가 붙을 때만(2026-12-28 Z)
    [InlineData("She twists the cap off the bottle.")]
    [InlineData("The cap of the bottle lies on the table.")]
    [InlineData("She opens the bottle cap with her teeth.")]
    [InlineData("")]
    public void Strip_LeavesTheRest(string en)
    {
        Assert.Equal(en, ClothingWords.Strip(en));
        Assert.Empty(ClothingWords.Found(en));
    }

    // be 뒤의 옷이 문장의 술어면 덜 수 없다 — 덜면 "The woman is while …"처럼 깨진다. 그대로 두고 옷 문제로 짚는다(2026-12-28 T).
    [Theory]
    [InlineData("The woman is in a red dress while the man watches.", "red dress")]
    [InlineData("She was in a bikini when the man arrived.", "bikini")]
    [InlineData("She is in a red dress, her hands behind her back.", "red dress")]
    // clad 뒤의 in만 덜면 "She is clad with her legs spread"가 된다(2026-12-28 AA)
    [InlineData("She is clad in a red dress with her legs spread.", "red dress")]
    public void Strip_KeepsWhatItCannotTakeOutWhole_AndNamesIt(string en, string left)
    {
        Assert.Equal(en, ClothingWords.Strip(en));
        Assert.Equal([left], ClothingWords.Found(en));
    }

    // 손에 든 옷 · 벗어 둔 옷 · 남자의 옷 · "pulls her skirt up" 꼴로 벗기는 옷은 입은 옷이 아니라 하는 일이다 — 짚으면 고치기가 그 낱말을 빼 컨셉의 동작이 사라진다(2026-12-28 T).
    [Theory]
    [InlineData("She holds her panties in her hand.")]
    [InlineData("She clutches a pair of panties to her chest.")]
    [InlineData("The man holds her panties up to his face.")]
    [InlineData("Her bra lies on the floor next to the bed.")]
    [InlineData("A pair of panties lies on the floor.")]
    [InlineData("Her panties hang from one ankle.")]
    [InlineData("She sniffs the man's shirt.")]
    [InlineData("She pulls her panties down.")]
    [InlineData("She pulls her skirt up with both hands.")]
    [InlineData("She slides her lace panties down her thighs.")]
    [InlineData("She steps out of her panties.")]
    public void Found_SkipsClothesSheHandles(string en)
    {
        Assert.Equal(en, ClothingWords.Strip(en));
        Assert.Empty(ClothingWords.Found(en));
    }

    // 다른 옷을 벗기는 말이 뒤에 와도 입은 옷은 덜어 낸다 — 벗기는 것은 그 옷이 아니다.
    [Theory]
    [InlineData("She kneels in a red dress, pulling her panties down.", "She kneels, pulling her panties down.")]
    [InlineData("She kneels in a red dress, pulling the man down.", "She kneels, pulling the man down.")]
    public void Strip_OtherGarmentPulled_StillTakesHerDress(string en, string expected) => Assert.Equal(expected, ClothingWords.Strip(en));

    // 입고 있는 옷의 단 · 끈을 잡는 것은 여전히 그 옷이 그려진다(R 설계 그대로).
    [Theory]
    [InlineData("She grips the edge of her skirt.", "skirt")]
    [InlineData("Her skirt flutters in the wind.", "skirt")]
    [InlineData("She holds the hem of her skirt.", "skirt")]
    public void Found_StillNamesWhatSheWears(string en, string left) => Assert.Equal([left], ClothingWords.Found(en));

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
    // 캡션에 흔한데 덜지 못하던 꼴(2026-12-28 Z): 옷 이름 · 꾸밈말이 모자라 목록이 끊기거나, 주어가 "A woman"이거나, 뒤가 "as she …"였다.
    [Theory]
    [InlineData("The woman sits on a wooden chair; she wears a sailor uniform with a red neckerchief and white thigh-high socks.", "The woman sits on a wooden chair.")]
    [InlineData("The woman sits on a chair; she wears a sailor uniform.", "The woman sits on a chair.")]
    [InlineData("A woman wears a bikini top and denim shorts.", "")]
    [InlineData("A young woman wears a bikini top and denim shorts as she leans against a car on a sunny beach.", "A young woman leans against a car on a sunny beach.")]
    [InlineData("She wears a white sundress while she waters the flowers.", "She waters the flowers.")]
    [InlineData("She is wearing black stockings and garter belts, sitting on the edge of a bed with her legs crossed.", "She is sitting on the edge of a bed with her legs crossed.")]
    [InlineData("A woman, dressed in a business suit with a tight pencil skirt, stands by an office window.", "A woman stands by an office window.")]
    [InlineData("The image shows a woman in a nurse outfit with a white cap leaning over a hospital bed.", "The image shows a woman leaning over a hospital bed.")]
    [InlineData("A woman wearing a plaid scarf and a beanie walks through the snow.", "A woman walks through the snow.")]
    [InlineData("She wears a see-through camisole.", "")]
    [InlineData("She is wearing black stockings and lying on a bed.", "She is lying on a bed.")]
    [InlineData("The woman was wearing a black dress and holding a glass of wine.", "The woman was holding a glass of wine.")]
    [InlineData("She wears a white chemise; the man stands behind her.", "The man stands behind her.")]
    [InlineData("She wears a tight jumpsuit, and she kneels on the floor.", "She kneels on the floor.")]
    [InlineData("A girl in a baseball cap sits on the bleachers.", "A girl sits on the bleachers.")]
    [InlineData("She wears a jumpsuit and she smiles.", "She smiles.")]
    [InlineData("She wears a red bikini, while she leans against a car.", "She leans against a car.")]
    [InlineData("She sits on the bed and is wearing a red dress as she smiles.", "She sits on the bed and smiles.")]
    [InlineData("She sits on the bed and wears a red dress while she smiles.", "She sits on the bed and smiles.")]
    [InlineData("She kneels on the bed and is wearing a red dress and smiling at the viewer.", "She kneels on the bed and is smiling at the viewer.")]
    [InlineData("She smiles and is wearing a red dress and kneels on the bed.", "She smiles and kneels on the bed.")]
    [InlineData("She kneels and wears a red dress and smiles.", "She kneels and smiles.")]
    public void Strip_MoreCaptionerClothes(string en, string expected) => Assert.Equal(expected, ClothingWords.Strip(en));

    [Theory]
    [InlineData("She opens the bottle cap with her teeth.")]
    [InlineData("She wears a poncho while the rain falls.")]
    [InlineData("The woman wears a choker as a symbol of submission.")]
    [InlineData("A man wears a cap as he watches her.")]
    [InlineData("She takes off her scarf as she enters the room.")]
    [InlineData("The woman, who is wearing a red dress as she dances, sits down.")]
    [InlineData("A woman wears a smile as she looks at the viewer.")]
    [InlineData("The man wears a black suit as he watches her.")]
    [InlineData("She wears nothing but a smile as she lies on the bed.")]
    public void Strip_LeavesMoreLookalikes(string en) => Assert.Equal(en, ClothingWords.Strip(en));

    // 캡션 모델이 자주 쓰는 옷 이름 · 꾸밈말 — 하나씩 묶어 둔다(빠지면 그 옷이 문장에 남는다).
    [Theory]
    [InlineData("She wears a g-string.")]
    [InlineData("She wears a sports bra.")]
    [InlineData("She wears a neckerchief.")]
    [InlineData("She wears a scarf.")]
    [InlineData("She wears scarves.")]
    [InlineData("She wears a choker.")]
    [InlineData("She wears a beanie.")]
    [InlineData("She wears a camisole.")]
    [InlineData("She wears a chemise.")]
    [InlineData("She wears a babydoll.")]
    [InlineData("She wears a tunic.")]
    [InlineData("She wears a poncho.")]
    [InlineData("She wears a parka.")]
    [InlineData("She wears a raincoat.")]
    [InlineData("She wears an overcoat.")]
    [InlineData("She wears a windbreaker.")]
    [InlineData("She wears overalls.")]
    [InlineData("She wears a jumpsuit.")]
    [InlineData("She wears a romper.")]
    [InlineData("She wears a tracksuit.")]
    [InlineData("She wears a sarong.")]
    [InlineData("She wears an obi.")]
    [InlineData("She wears a wetsuit.")]
    [InlineData("She wears a plugsuit.")]
    [InlineData("She wears mittens.")]
    [InlineData("She wears a cap.")]
    [InlineData("She wears a pencil skirt.")]
    [InlineData("She wears an a-line skirt.")]
    [InlineData("She wears a maxi dress.")]
    [InlineData("She wears a midi skirt.")]
    [InlineData("She wears a wrap dress.")]
    [InlineData("She wears cargo shorts.")]
    [InlineData("She wears yoga pants.")]
    [InlineData("She wears a sports jacket.")]
    [InlineData("She wears a trench coat.")]
    [InlineData("She wears a bomber jacket.")]
    [InlineData("She wears a puffer jacket.")]
    [InlineData("She wears a baseball cap.")]
    [InlineData("She wears a crew-neck sweater.")]
    [InlineData("She wears a scoop-neck shirt.")]
    [InlineData("She wears a dress with a sweetheart neckline.")]
    [InlineData("She wears a bodycon dress.")]
    [InlineData("She wears a tiered skirt.")]
    [InlineData("She wears a layered skirt.")]
    [InlineData("She wears a see-through blouse.")]
    [InlineData("She wears a transparent raincoat.")]
    [InlineData("She wears a chunky sweater.")]
    [InlineData("She wears fuzzy socks.")]
    public void Strip_CaptionerClothingNames(string en) => Assert.Equal("", ClothingWords.Strip(en));

    // 옷이 주어인 문장 · 몸이 옷에 싸인 문장은 통째로 옷 이야기다 — 뒤에 그녀의 다른 절이 붙으면 그 절만 남긴다(2026-12-28 AA).
    [Theory]
    [InlineData("Her outfit consists of a black corset and a red pleated skirt.", "")]
    [InlineData("She kneels on the bed. Her outfit consists of a black corset and a red pleated skirt.", "She kneels on the bed.")]
    [InlineData("Her attire includes a white blouse and a navy blue skirt.", "")]
    [InlineData("Her clothes are simple: a white t-shirt and blue jeans.", "")]
    [InlineData("The outfit is accentuated by a red ribbon at her neck.", "")]
    [InlineData("Her school uniform consists of a white shirt and a pleated skirt.", "")]
    [InlineData("A black choker adorns her neck.", "")]
    [InlineData("White stockings cover her legs up to her thighs.", "")]
    [InlineData("On her feet are black high heels.", "")]
    [InlineData("Her legs are clad in black stockings.", "")]
    [InlineData("The red dress she wears is short and tight.", "")]
    [InlineData("Her red dress flows around her as she spins.", "She spins.")]
    [InlineData("Her dress is short, and her legs are spread wide.", "Her legs are spread wide.")]
    [InlineData("Her shirt is white, her skirt is black, and she smiles.", "She smiles.")]
    public void Strip_ClothingSentences(string en, string expected) => Assert.Equal(expected, ClothingWords.Strip(en));

    // 더 많은 입는 말 · 몸 자리 · 옷을 꾸미는 that 절 · 색만 적힌 옷(2026-12-28 AA).
    [Theory]
    [InlineData("She has on a red dress and black high heels.", "")]
    [InlineData("She sports a black leather jacket.", "")]
    [InlineData("She dons a white lab coat.", "")]
    [InlineData("She also wears black thigh-high stockings.", "")]
    [InlineData("She is also wearing a red scarf.", "")]
    [InlineData("Additionally, she wears a choker around her neck.", "")]
    [InlineData("She wears black high heels on her feet.", "")]
    [InlineData("She wears gloves on her hands and holds a cup.", "She holds a cup.")]
    [InlineData("She is wearing a black dress that clings to her body.", "")]
    [InlineData("She is wearing a black dress that clings to her body, kneeling on the bed.", "She is kneeling on the bed.")]
    [InlineData("She is clad in a black leather bodysuit that hugs her curves.", "")]
    [InlineData("A woman wearing black high heels on her feet stands by the door.", "A woman stands by the door.")]
    [InlineData("A woman wearing a choker around her neck smiles at the viewer.", "A woman smiles at the viewer.")]
    [InlineData("The woman, wearing a hat on her head, waves.", "The woman waves.")]
    [InlineData("She stands in black stockings on her legs.", "She stands.")]
    [InlineData("A woman clad in black leather leans on the wall.", "A woman leans on the wall.")]
    [InlineData("A woman dressed in white kneels.", "A woman kneels.")]
    [InlineData("She is dressed in white.", "")]
    [InlineData("She is dressed in all black, sitting on a stool.", "She is sitting on a stool.")]
    [InlineData("A woman sporting a leather jacket leans on a motorcycle.", "A woman leans on a motorcycle.")]
    [InlineData("A woman donning a white veil walks down the aisle.", "A woman walks down the aisle.")]
    public void Strip_MoreWearForms(string en, string expected) => Assert.Equal(expected, ClothingWords.Strip(en));

    [Theory]
    [InlineData("Her clothing is torn in places.")]
    [InlineData("Her dress is hiked up around her waist.")]
    [InlineData("Her bra lies on the floor.")]
    [InlineData("Her shirt rides up as she stretches.")]
    [InlineData("She is wearing a red bikini that barely covers her breasts.")]
    [InlineData("The girl is wearing a dress that is unbuttoned at the front.")]
    [InlineData("Her panties are visible under her skirt.")]
    [InlineData("She wears a skirt around her waist.")]
    [InlineData("She is clad in nothing but a towel.")]
    [InlineData("Her black bra is visible through her sheer blouse.")]
    [InlineData("Her shoes are off.")]
    [InlineData("Her white shirt clings to her body, exposing her nipples.")]
    public void Strip_KeepsClothingStates(string en)
    {
        Assert.Equal(en, ClothingWords.Strip(en));
        Assert.Empty(ClothingWords.Found(en));
    }

    [Theory]
    [InlineData("Her pants grow louder as he thrusts.")]
    [InlineData("Pants of pleasure escape her lips.")]
    [InlineData("His suit is dark and his tie is loose.")]
    [InlineData("The man's suit is dark.")]
    [InlineData("She is dressed in a hurry.")]
    [InlineData("Her dress and her hair flow in the wind.")]
    [InlineData("The cheerleader smiles.")]
    [InlineData("She wears a ribbon in her hair.")]
    [InlineData("She wears her hair in a bun on her head.")]
    [InlineData("A man stands by the window. The black suit is crisp.")]
    public void Strip_LeavesClothingLookalikes(string en) => Assert.Equal(en, ClothingWords.Strip(en));

    [Fact]
    public void Found_CapSheWears()
    {
        Assert.Equal(["cap"], ClothingWords.Found("She adjusts her cap."));
        Assert.Equal(["baseball cap"], ClothingWords.Found("She tips the baseball cap back."));
    }

    // 옷 절 뒤의 "her hands rest …"는 새 절이다 — 옷 절만 덜고 그 절을 남긴다(2026-12-28 AC).
    [Theory]
    [InlineData("She is wearing a red dress, and her hands rest on her thighs.", "Her hands rest on her thighs.")]
    [InlineData("She is wearing a white shirt, and her legs dangle off the bed.", "Her legs dangle off the bed.")]
    public void Strip_HerPartClauseAfter(string en, string expected) => Assert.Equal(expected, ClothingWords.Strip(en));

    // 가면 · 헤드폰도 걸친 것이다 — 옷이 빼기면 참고 캐릭터의 것이 그려지지 않게 덜어 낸다(사용자 요청 2026-12-29 AF).
    [Theory]
    [InlineData("A woman wearing a black gas mask kneels.", "A woman kneels.")]
    [InlineData("She wears headphones around her neck and smiles.", "She smiles.")]
    [InlineData("A woman wearing a masquerade mask sits on the sofa.", "A woman sits on the sofa.")]
    [InlineData("She kneels on the bed, wearing a surgical mask.", "She kneels on the bed.")]
    [InlineData("A woman in white earmuffs stands in the snow.", "A woman stands in the snow.")]
    [InlineData("She is wearing a headset, sitting at a desk.", "She is sitting at a desk.")]
    [InlineData("She lies on the bed. A black mask covers her face. The man kneels.", "She lies on the bed. The man kneels.")]
    public void Strip_TakesMaskAndHeadphones(string en, string expected) => Assert.Equal(expected, ClothingWords.Strip(en));

    [Fact]
    public void Strip_KeepsMaskWhenTheConceptHasIt()
    {
        const string masked = "A woman wearing a black gas mask kneels.";
        Assert.Equal(masked, ClothingWords.Strip(masked, WornKeep.Mask));
        Assert.Equal("She smiles.", ClothingWords.Strip("She wears headphones around her neck and smiles.", WornKeep.Mask));
        Assert.Equal("She wears headphones around her neck and smiles.", ClothingWords.Strip("She wears headphones around her neck and smiles.", WornKeep.Headphones));
    }

    // 지킬 가면이 옷 목록 안에 있으면 목록째 남긴다 — 목록을 갈라 가면만 남기는 덜기는 문장을 깨기 쉽다(나머지 옷은 옷 문제로 짚는다).
    [Fact]
    public void Strip_KeptMaskInAListKeepsTheList()
    {
        const string en = "She wears a red dress and a black mask.";
        Assert.Equal(en, ClothingWords.Strip(en, WornKeep.Mask));
        Assert.Equal(["red dress"], ClothingWords.Found(en, WornKeep.Mask));
    }

    [Fact]
    public void Found_ListsMaskUnlessKept()
    {
        Assert.Equal(["mask", "headphones"], ClothingWords.Found("Her mask slips as she kneels. Big headphones sit on her ears."));
        Assert.Equal(["headphones"], ClothingWords.Found("Her mask slips as she kneels. Big headphones sit on her ears.", WornKeep.Mask));
        Assert.Empty(ClothingWords.Found("Her mask slips as she kneels. Big headphones sit on her ears.", WornKeep.Mask | WornKeep.Headphones));
    }

    // 벗은 정도가 붙은 가면은 컨셉의 상태다. "a mask of pleasure"는 얼굴 표정이다.
    [Theory]
    [InlineData("She kneels, her mask pulled down to her chin.")]
    [InlineData("She pulls her mask down and smiles.")]
    [InlineData("Her face is a mask of pleasure.")]
    public void Strip_LeavesUndressedMaskAndFigures(string en)
    {
        Assert.Equal(en, ClothingWords.Strip(en));
        Assert.Empty(ClothingWords.Found(en));
    }

    [Theory]
    [InlineData(new[] { "gas_mask", "1girl" }, WornKeep.Mask)]
    [InlineData(new[] { "(Mouth Mask:1.2)" }, WornKeep.Mask)]
    [InlineData(new[] { "cat_ear_headphones" }, WornKeep.Headphones)]
    [InlineData(new[] { "headset", "fox_mask" }, WornKeep.Mask | WornKeep.Headphones)]
    [InlineData(new[] { "no_mask", "earrings" }, WornKeep.None)]
    public void KeepOf_ReadsConceptTags(string[] tags, WornKeep expected) => Assert.Equal(expected, ClothingWords.KeepOf(tags));
}
