using DanbooruTagGen.Core.Workbench.Reading;

namespace DanbooruTagGen.Tests.Reading;

/// <summary>사용자 결정(2026-12-22): 여자의 생김새(머리 · 눈 · 몸 특징)는 캐릭터 쪽에서 정하니 문장에서 뺀다. 남자 쪽과 상태(젖은 머리, 감은 눈)는 그대로.</summary>
public class LookWordsTests
{
    [Theory]
    [InlineData("A woman with long blonde hair and blue eyes sits on a bench", "A woman sits on a bench")]
    [InlineData("A woman with long blonde hair, wearing a red dress, reads a book", "A woman, wearing a red dress, reads a book")]
    [InlineData("A woman, with short silver hair, reads a book", "A woman reads a book")]
    [InlineData("A blonde woman reads a book in a library", "A woman reads a book in a library")]
    [InlineData("An elf woman with cat ears and a fluffy tail kneels on a rug", "A woman kneels on a rug")]
    [InlineData("A tanned woman with freckles and a curvy figure stretches on a towel", "A woman stretches on a towel")]
    [InlineData("With twin tails and green eyes, a woman waves at the viewer", "A woman waves at the viewer")]
    [InlineData("A woman, her hair tied in a ponytail, jogs in a park", "A woman jogs in a park")]
    [InlineData("A woman with her hair in a bun pours tea", "A woman pours tea")]
    [InlineData("A woman lies on the bed, her long black hair spread across the pillow", "A woman lies on the bed, her hair spread across the pillow")]
    [InlineData("A woman with long hair flowing down her back walks along the beach", "A woman with her hair flowing down her back walks along the beach")]
    [InlineData("A woman with blue eyes and her hands on her hips poses by a car", "A woman with her hands on her hips poses by a car")]
    [InlineData("The blonde sits on a sofa", "The woman sits on a sofa")]
    [InlineData("A busty blonde office lady files papers", "An office lady files papers")]
    [InlineData("A dark-skinned woman dances, her pale skin glowing", "A woman dances, her skin glowing")]
    [InlineData("A woman in a black maid uniform with horns and bat wings bows", "A woman in a black maid uniform bows")]
    [InlineData("She rides a dragon, with green eyes and a curvy figure", "She rides a dragon")]
    [InlineData("She is a pet with cat ears on a leash", "She is a pet on a leash")]
    [InlineData("She poses as a living doll with blonde hair", "She poses as a living doll")]
    [InlineData("She dresses as a bunny with bunny ears", "She dresses as a bunny")]
    [InlineData("She acts like a cat with cat ears and a cat tail", "She acts like a cat")]
    [InlineData("She turns into a fox with fluffy ears", "She turns into a fox")]
    public void Strip_RemovesHerLooks(string en, string expected) => Assert.Equal(expected, LookWords.Strip(en));

    [Theory]
    [InlineData("A woman sits on the lap of a man with short black hair")]
    [InlineData("A woman kisses a dark-skinned man in a kitchen")]
    [InlineData("A woman with wet hair and teary eyes kneels in the rain")]
    [InlineData("A woman with her eyes closed rests her hands on two men")]
    [InlineData("A nude woman with two men in a bath")]
    [InlineData("A woman in a white dress with a black hair ribbon")]
    [InlineData("A woman with messy hair sleeps in a black bunny costume")]
    [InlineData("A woman holds a black maid uniform up to the light")]
    [InlineData("She rides a dragon with large wings over the city")]
    [InlineData("She hugs a fox with fluffy ears and a bushy tail")]
    [InlineData("She pets a wolf with golden eyes in the snow")]
    [InlineData("")]
    public void Strip_LeavesTheRest(string en) => Assert.Equal(en, LookWords.Strip(en));

    // 짐승 묘사 뒤에 her가 이어지면 그 뒤는 여자의 것이다 — 짐승 규칙으로 함께 남기지 않는다.
    [Fact]
    public void Strip_CreatureThenHerLooks_StillTakesHers() =>
        Assert.DoesNotContain("blonde", LookWords.Strip("She rides a dragon with large wings and her long blonde hair, gripping its neck"));

    // 수백 장을 한 번에 거르므로 되풀이가 많은 글에서도 금방 끝나야 한다(정규식이 되돌아가며 헤매지 않게).
    [Fact]
    public void Strip_LongRepetitiveText_IsQuick()
    {
        var texts = new[]
        {
            "A woman with " + string.Join(", ", Enumerable.Repeat("long", 300)) + " x",
            string.Join(" ", Enumerable.Repeat("a black busty curvy", 300)) + " office",
            "with " + string.Join(" and ", Enumerable.Repeat("small horns", 300)) + " sitting",
            string.Join(" ", Enumerable.Repeat("긴 검은 하얀", 300)) + " 머리의 남자",
            "여자가 " + string.Join(" ", Enumerable.Repeat("긴 검은 하얀", 300)) + " 머리의 남자",
            "여자가 " + string.Join("과 ", Enumerable.Repeat("푸른 눈", 300)) + "의 남자",
        };
        var watch = System.Diagnostics.Stopwatch.StartNew();
        foreach (var t in texts) { LookWords.Strip(t); LookWords.Has(t); LookWords.StripKo(t); }
        Assert.True(watch.ElapsedMilliseconds < 2000, $"{watch.ElapsedMilliseconds} ms");
    }

    [Theory]
    [InlineData("A woman with long blonde hair reads", true)]
    [InlineData("A green-eyed woman reads", true)]
    [InlineData("A woman reads, her ponytail over one shoulder", true)]
    [InlineData("A woman with cat ears reads", true)]
    [InlineData("A curvy woman reads", true)]
    [InlineData("A man and a blonde woman dance", true)]
    [InlineData("A woman kisses a man with short black hair", false)]
    [InlineData("A woman strokes his short black hair", false)]
    [InlineData("A woman with wet hair and teary eyes kneels, eyes closed", false)]
    [InlineData("A woman ties her hair in front of a mirror", false)]
    [InlineData("A full body view of a woman on a bed", false)]
    [InlineData("The dragon wraps her in its huge leathery wings", false)]
    [InlineData("A woman spreads her huge wings", true)]
    [InlineData("She rides a dragon with large wings over the city", false)]
    [InlineData("She hugs a fox with fluffy ears", false)]
    [InlineData("She is a kitten with cat ears", true)]
    [InlineData("She is a cow with cow horns", true)]
    [InlineData("She plays a fox with fluffy ears", true)]
    [InlineData("She rides a dragon with large wings and her long blonde hair streams behind her", true)]
    [InlineData("The dragon spreads its wings and her long blonde hair whips in the wind", true)]
    [InlineData("Make the dragon's huge wings spread wide over her", false)]
    [InlineData("The wolf’s bushy tail curls around her waist", false)]
    [InlineData("The dragon's wings and her long blonde hair fill the frame", true)]
    [InlineData("She rides a dragon with a pair of large wings, her long blonde hair streaming", true)]
    public void Has_FindsWhatIsLeft(string en, bool has) => Assert.Equal(has, LookWords.Has(en));

    // JoyCaption은 "She has …", "who has …", "Her hair is …" 꼴로 생김새를 따로 적는다(2026-12-28 측정) — 그 꼴도 지운다.
    [Theory]
    [InlineData("She has long, wavy blonde hair that falls past her shoulders and striking blue eyes.", "")]
    [InlineData("The woman has fair skin and a slender figure. She kneels on the bed.", "She kneels on the bed.")]
    [InlineData("The woman, who has short pink hair and cat ears, sits on the floor.", "The woman sits on the floor.")]
    [InlineData("She kneels on the bed and has long black hair.", "She kneels on the bed.")]
    [InlineData("She kneels on the bed, and she has long black hair.", "She kneels on the bed.")]
    [InlineData("She has long blonde hair and wears a red dress.", "She wears a red dress.")]
    [InlineData("She has long blonde hair and is wearing a red dress.", "She is wearing a red dress.")]
    [InlineData("She has blonde hair and a tattoo on her thigh.", "She has a tattoo on her thigh.")]
    [InlineData("She has long hair, and her eyes are a vivid green. She smiles.", "She smiles.")]
    [InlineData("The woman, who has pink hair and a tattoo, sits.", "The woman, who has a tattoo, sits.")]
    [InlineData("She has a tall, slender figure, kneeling on the bed.", "She is kneeling on the bed.")]
    [InlineData("Her hair is long and silver, and her eyes are a vivid green.", "")]
    [InlineData("Her hair is long, silky and black.", "")]
    [InlineData("Her eyes are red and half-closed.", "Her eyes are half-closed.")]
    [InlineData("Her hair is long and messy.", "Her hair is messy.")]
    [InlineData("She smiles, and her hair is tied in a ponytail.", "She smiles.")]
    [InlineData("Her hair is blonde, and her eyes are closed.", "Her eyes are closed.")]
    [InlineData("Her long black hair is tied in a high ponytail with a red ribbon.", "")]
    [InlineData("Her shoulder-length hair is dyed pink.", "")]
    [InlineData("Her skin is tanned with visible tan lines. She stretches.", "She stretches.")]
    [InlineData("Her purple hair is styled in two buns, and she has fox ears and a fluffy tail.", "")]
    [InlineData("She wears her long hair in a messy bun. She kneels.", "She kneels.")]
    [InlineData("The woman's long brown hair spills across the pillow.", "The woman's hair spills across the pillow.")]
    [InlineData("The young woman's pale skin glistens with sweat.", "The young woman's skin glistens with sweat.")]
    [InlineData("The woman, a blonde, is kneeling.", "The woman is kneeling.")]
    [InlineData("Strands of her red hair stick to her forehead.", "Strands of her hair stick to her forehead.")]
    [InlineData("Her wet black hair sticks to her cheeks.", "Her wet hair sticks to her cheeks.")]
    [InlineData("She is a pale-skinned woman with a curvy body.", "")]
    [InlineData("She lies on the bed. Her hair is blonde. The man kneels.", "She lies on the bed. The man kneels.")]
    public void Strip_RemovesLooksTheCaptionerWritesApart(string en, string expected) => Assert.Equal(expected, LookWords.Strip(en));

    // 상태(젖은 · 헝클어진 머리, 감은 눈)와 동작, 남자 · 짐승의 몸, 머리끈 같은 소품은 그대로.
    [Theory]
    [InlineData("The man has short black hair.")]
    [InlineData("The man, who has a beard and dark skin, stands.")]
    [InlineData("The man kneels and has short black hair.")]
    [InlineData("The dragon has large wings.")]
    [InlineData("She has her hands on her hips.")]
    [InlineData("She has her eyes closed.")]
    [InlineData("She has a tattoo on her thigh.")]
    [InlineData("Her hair is wet and messy.")]
    [InlineData("Her eyes are closed.")]
    [InlineData("Her hair spills across the pillow.")]
    [InlineData("Her hair is pulled by the man.")]
    [InlineData("She ties her hair into a ponytail.")]
    [InlineData("She is a woman in her room.")]
    [InlineData("She holds a hair stick in her hand.")]
    [InlineData("Her large breasts bounce.")]
    public void Strip_LeavesStatesTheManAndOthers(string en) => Assert.Equal(en, LookWords.Strip(en));

    // 가슴 크기: 가슴 컨셉이 아닐 때만(부르는 쪽이 breastSize로 알린다) 지운다.
    [Theory]
    [InlineData("Her large breasts bounce.", "Her breasts bounce.")]
    [InlineData("She has a slim build, small breasts and pale skin.", "")]
    [InlineData("A woman with huge breasts sits on the sofa.", "A woman sits on the sofa.")]
    [InlineData("A woman with long hair and huge breasts sits on the sofa.", "A woman sits on the sofa.")]
    [InlineData("A woman with huge breasts bouncing rides him.", "A woman with her breasts bouncing rides him.")]
    [InlineData("She covers her flat chest with her hands.", "She covers her chest with her hands.")]
    [InlineData("The woman's very large, perky breasts press against the glass.", "The woman's breasts press against the glass.")]
    [InlineData("She has large, perky breasts.", "")]
    [InlineData("He squeezes her big tits.", "He squeezes her tits.")]
    public void Strip_BreastSize_WhenAsked(string en, string expected) => Assert.Equal(expected, LookWords.Strip(en, breastSize: true));

    [Theory]
    [InlineData("The man flexes his large chest.")]
    [InlineData("She presses her breasts against the glass.")]
    public void Strip_BreastSize_LeavesTheMan(string en) => Assert.Equal(en, LookWords.Strip(en, breastSize: true));

    // 생김새 뒤에 동작이 이어지면 생김새만 덜고 동작은 그 머리 · 눈의 것으로 남긴다.
    [Theory]
    [InlineData("Her hair is long and flows down her back", "Her hair flows down her back")]
    [InlineData("Her hair is long and blonde and spills over the pillow as she kneels on the bed", "Her hair spills over the pillow as she kneels on the bed")]
    [InlineData("Her eyes are green and sparkle with tears.", "Her eyes sparkle with tears.")]
    [InlineData("She kneels, and her hair is long and falls over her shoulders.", "She kneels, and her hair falls over her shoulders.")]
    [InlineData("Her hair is wet and clings to her face.", "Her hair is wet and clings to her face.")]
    [InlineData("Her hair is long and the man pulls it.", "Her hair is long and the man pulls it.")]
    [InlineData("Her hair is silver, and she smiles at the viewer.", "She smiles at the viewer.")]
    [InlineData("She lies on the bed. Her hair is silver, and she smiles.", "She lies on the bed. She smiles.")]
    [InlineData("She smiles, and her hair is silver, and she waves.", "She smiles, and she waves.")]
    [InlineData("Her hair is silver and her eyes are green.", "")]
    [InlineData("Her eyes are green and twinkle.", "Her eyes are green and twinkle.")]
    [InlineData("Her hair is long and wet.", "Her hair is wet.")]
    [InlineData("Her eyes are blue and half-closed.", "Her eyes are half-closed.")]
    [InlineData("Her hair is blonde and slightly messy.", "Her hair is slightly messy.")]
    public void Strip_LookThenAction_KeepsTheAction(string en, string expected) => Assert.Equal(expected, LookWords.Strip(en));

    // 가짜 문장 50개로 잰 것(2026-12-28 U): 묶은 머리 · 앞머리 모양 · 몸 술어 · 피부의 상태 말 · 생김새 뒤의 -ing 구.
    [Theory]
    [InlineData("A woman with long silver hair tied in a ponytail kneels on the bed.", "A woman kneels on the bed.")]
    [InlineData("The man grabs her long hair pinned up in a bun.", "The man grabs her hair pinned up in a bun.")]
    [InlineData("Her bangs cover one eye.", "Her hair covers one eye.")]
    [InlineData("Her braids bounce as she rides him.", "Her hair bounces as she rides him.")]
    [InlineData("Her pigtails are messy.", "Her hair is messy.")]
    [InlineData("Her ponytail swings as she moves.", "Her hair swings as she moves.")]
    [InlineData("The man watches her ponytail bounce.", "The man watches her hair bounce.")]
    [InlineData("She has blunt bangs and a hime cut.", "")]
    [InlineData("Her hair is long and silver, falling over her shoulders.", "Her hair is falling over her shoulders.")]
    [InlineData("Her eyes are red, glistening with tears.", "Her eyes are glistening with tears.")]
    [InlineData("Her skin is pale and smooth.", "Her skin is smooth.")]
    [InlineData("Her body is slim and toned.", "")]
    [InlineData("Her body is slim and covered in sweat.", "Her body is covered in sweat.")]
    [InlineData("She kneels, and her figure is petite and curvy.", "She kneels.")]
    public void Strip_MoreCaptionerForms(string en, string expected) => Assert.Equal(expected, LookWords.Strip(en));

    [Theory]
    [InlineData("She has her long hair tied back with a ribbon", true)]
    [InlineData("Her body is slim and toned", true)]
    [InlineData("Her body is covered in sweat", false)]
    [InlineData("His body is muscular", false)]
    [InlineData("She holds a hair tie in her teeth", false)]
    [InlineData("She wears a red hair ribbon", false)]
    [InlineData("She brushes her hair", false)]
    public void Found_TiedHairAndBodyPredicates(string en, bool has) => Assert.Equal(has, LookWords.Has(en));

    [Theory]
    [InlineData("Her body is trembling.")]
    [InlineData("His body is lean and muscular.")]
    [InlineData("Her hair is long and the man pulls it.")]
    [InlineData("Her hair looks long and silver, falling over her shoulders.")]
    public void Strip_LeavesBodyStatesAndWhatItCannotRebuild(string en) => Assert.Equal(en, LookWords.Strip(en));

    // 두 낱말 색("jet black", "dirty blonde")의 앞 낱말이 상태 말로 남아 뜻이 바뀌던 것, 머리를 가리키는 다른 낱말, 드문 생김새(2026-12-28 X).
    [Theory]
    [InlineData("She brushes her jet black hair aside.", "She brushes her hair aside.")]
    [InlineData("Her dirty blonde hair is messy.", "Her hair is messy.")]
    [InlineData("Her snow white hair fans out on the pillow.", "Her hair fans out on the pillow.")]
    [InlineData("She smiles, her strawberry blonde hair tied in a ponytail.", "She smiles.")]
    [InlineData("She looks up with ice blue eyes.", "She looks up.")]
    [InlineData("She gazes at the viewer with sapphire-blue eyes.", "She gazes at the viewer.")]
    [InlineData("Her hazel eyes look up at him.", "Her eyes look up at him.")]
    [InlineData("A raven-haired woman kneels on the bed.", "A woman kneels on the bed.")]
    [InlineData("A lavender-haired woman sits on the couch.", "A woman sits on the couch.")]
    [InlineData("Her blonde locks spill over the pillow as she lies on her back.", "Her locks spill over the pillow as she lies on her back.")]
    [InlineData("Her golden tresses fall across her shoulders.", "Her tresses fall across her shoulders.")]
    [InlineData("The woman's crimson mane is splayed on the sheets.", "The woman's mane is splayed on the sheets.")]
    [InlineData("She lies on the bed, with long golden locks spilling over the pillow.", "She lies on the bed, with her hair spilling over the pillow.")]
    [InlineData("She has a pale complexion and lies on the bed.", "She lies on the bed.")]
    [InlineData("A woman with a fair complexion stands in the shower.", "A woman stands in the shower.")]
    [InlineData("Her porcelain complexion glows in the light.", "Her skin glows in the light.")]
    [InlineData("She has heterochromia, with one red eye and one blue eye.", "")]
    [InlineData("She has an ahoge and long sidelocks.", "")]
    [InlineData("Her sidelocks frame her face.", "Her hair frames her face.")]
    [InlineData("She has a beauty mark under her left eye.", "")]
    [InlineData("A woman with a mole under her eye smiles at the viewer.", "A woman smiles at the viewer.")]
    [InlineData("She has a small mole on her shoulder and smiles.", "She smiles.")]
    [InlineData("Her hair, a deep shade of purple, falls down her back.", "Her hair falls down her back.")]
    [InlineData("Her hair, long and black, falls down her back.", "Her hair falls down her back.")]
    public void Strip_RarerCaptionerWords(string en, string expected) => Assert.Equal(expected, LookWords.Strip(en));

    [Theory]
    [InlineData("She locks eyes with him.")]
    [InlineData("She holds her baby close.")]
    [InlineData("Her buns jiggle as he thrusts.")]
    [InlineData("His hair, short and black, falls over his eyes.")]
    [InlineData("A raven perches on her shoulder.")]
    [InlineData("The lion's golden mane glows in the sun.")]
    [InlineData("She wipes the dirty floor.")]
    [InlineData("The mole on the wall map marks the town.")]
    public void Strip_LeavesLookalikes(string en) => Assert.Equal(en, LookWords.Strip(en));

    [Theory]
    [InlineData("She has heterochromia.", true)]
    [InlineData("A pale complexion glows under the lamp.", true)]
    [InlineData("Her ahoge bounces.", true)]
    [InlineData("A beauty mark sits under her eye.", true)]
    [InlineData("The man has a beauty mark under his eye.", false)]
    [InlineData("The mole on the wall map marks the town.", false)]
    [InlineData("A small mole on her neck is visible.", true)]
    public void Found_RarerLooks(string en, bool has) => Assert.Equal(has, LookWords.Has(en));

    [Fact]
    public void Strip_WithoutBreastSize_KeepsTheSize() =>
        Assert.Equal("She has small breasts.", LookWords.Strip("She has a slim build, small breasts and pale skin."));

    [Theory]
    [InlineData("Her hair is silver", false, true)]
    [InlineData("She smiles; her eyes are green", false, true)]
    [InlineData("Her hair is long and flows down her back", false, true)]
    [InlineData("Her hair spills across the pillow", false, false)]
    [InlineData("Her eyes are closed", false, false)]
    [InlineData("His hair is black", false, false)]
    [InlineData("She has large breasts", false, false)]
    [InlineData("She has large breasts", true, true)]
    [InlineData("A huge-breasted woman", true, true)]
    [InlineData("He flexes his large chest", true, false)]
    public void Found_PredicatesAndBreastSize(string en, bool breastSize, bool has) => Assert.Equal(has, LookWords.Has(en, breastSize));

    [Fact]
    public void Found_BreastSize_InOrder() =>
        Assert.Equal(["large breasts", "blonde hair"], LookWords.Found("She has large breasts and blonde hair", breastSize: true));

    [Theory]
    [InlineData("긴 금발의 여자가 벤치에 앉아 있다", "여자가 벤치에 앉아 있다")]
    [InlineData("푸른 눈과 갈색 피부를 가진 여자가 책을 읽는다", "여자가 책을 읽는다")]
    [InlineData("고양이 귀를 단 여자가 손을 흔든다", "여자가 손을 흔든다")]
    [InlineData("주근깨가 있는 여자가 웃는다", "여자가 웃는다")]
    [InlineData("금발 여자가 춤춘다", "여자가 춤춘다")]
    [InlineData("침대 위의 긴 검은 머리의 여성이 누워 있다", "침대 위의 여성이 누워 있다")]
    // 여자의 것이라고 써 있는 머리 · 눈 · 피부는 꾸밈말만 뺀다 — 영어에서는 빠지는데 뜻에 남으면 확인 창에서 헷갈린다(2026-12-28 W)
    [InlineData("그녀의 긴 검은 머리카락이 어깨 위로 흘러내린다.", "그녀의 머리카락이 어깨 위로 흘러내린다.")]
    [InlineData("그녀의 하얀 피부가 땀으로 빛난다.", "그녀의 피부가 땀으로 빛난다.")]
    [InlineData("여자의 푸른 눈이 반쯤 감겨 있다", "여자의 눈이 반쯤 감겨 있다")]
    [InlineData("그녀의 은발이 바람에 흩날린다", "그녀의 머리가 바람에 흩날린다")]
    [InlineData("남자가 그녀의 긴 금발을 움켜쥔다", "남자가 그녀의 머리를 움켜쥔다")]
    [InlineData("그녀의 금발머리가 바람에 날린다", "그녀의 머리가 바람에 날린다")]
    [InlineData("그녀의 긴 은발 머리카락이 흩날린다", "그녀의 머리카락이 흩날린다")]
    [InlineData("그녀의 금발도 젖어 있다", "그녀의 머리도 젖어 있다")]
    [InlineData("그녀의 흑발의 끝이 어깨에 닿는다", "그녀의 머리의 끝이 어깨에 닿는다")]
    [InlineData("그녀의 헝클어진 금발이 얼굴을 덮는다", "그녀의 헝클어진 머리가 얼굴을 덮는다")]
    [InlineData("그녀의 땀에 젖은 긴 검은 머리카락이 흘러내린다", "그녀의 땀에 젖은 머리카락이 흘러내린다")]
    [InlineData("그녀의 파란색 눈동자가 그를 본다", "그녀의 눈동자가 그를 본다")]
    [InlineData("그녀의 금발과 푸른 눈이 빛난다", "그녀의 머리와 눈이 빛난다")]
    [InlineData("그녀의 푸른 눈과 긴 금발이 빛난다", "그녀의 눈과 머리가 빛난다")]
    [InlineData("그녀의 긴 금발, 푸른 눈, 하얀 피부가 드러난다", "그녀의 머리, 눈, 피부가 드러난다")]
    public void StripKo_RemovesClearForms(string ko, string expected) => Assert.Equal(expected, LookWords.StripKo(ko));

    [Theory]
    [InlineData("하얀 눈이 내리는 거리에서 여자가 걷는다")]
    [InlineData("짧은 머리의 남자와 여자가 키스한다")]
    [InlineData("젖은 머리의 여자가 욕실에 서 있다")]
    [InlineData("그녀의 젖은 머리가 이마에 붙어 있다")]
    [InlineData("그녀의 붉은 얼굴이 베개에 묻혀 있다")]
    [InlineData("남자의 검은 머리를 그녀가 쓰다듬는다")]
    [InlineData("그녀의 백발백중 솜씨가 빛난다")]
    [InlineData("그녀의 헝클어진 머리가 얼굴을 덮는다")]
    [InlineData("그녀의 붉은 눈가에 눈물이 맺힌다")]
    [InlineData("그녀의 검은 머리띠가 흘러내린다")]
    [InlineData("그녀의 손이 남자의 금발을 쓰다듬는다")]
    public void StripKo_LeavesTheRest(string ko) => Assert.Equal(ko, LookWords.StripKo(ko));

    // 동물 귀는 "her ears"로 줄이고(사람 귀는 남아도 된다), 꼬리 · 날개 · 뿔이 주어인 문장은 통째로 뺀다 — 뒤의 그녀 절은 남긴다(2026-12-28 AB).
    [Theory]
    [InlineData("Her fox ears twitch as she listens.", "Her ears twitch as she listens.")]
    [InlineData("Her cat ears perk up.", "Her ears perk up.")]
    [InlineData("The woman's fluffy cat ears flatten against her head.", "The woman's ears flatten against her head.")]
    [InlineData("Her fluffy tail sways behind her.", "")]
    [InlineData("Her demon tail swishes as she walks.", "She walks.")]
    [InlineData("Her black wings spread wide.", "")]
    [InlineData("Her horns curl back over her head.", "")]
    [InlineData("She kneels on the bed. Her wings are folded behind her back, and she smiles.", "She kneels on the bed. She smiles.")]
    [InlineData("Her large bat wings and long demon tail twitch as she moans.", "She moans.")]
    [InlineData("She has heterochromic eyes.", "")]
    [InlineData("She has heterochromatic eyes, one blue and one red.", "")]
    [InlineData("A woman with heterochromatic eyes sits on a bench.", "A woman sits on a bench.")]
    [InlineData("Her heterochromatic eyes gaze at the viewer.", "Her eyes gaze at the viewer.")]
    [InlineData("Her eyes are heterochromatic.", "")]
    public void Strip_FeatureSentences(string en, string expected) => Assert.Equal(expected, LookWords.Strip(en));

    [Theory]
    [InlineData("His horns curl back over his head.")]
    [InlineData("The demon's wings spread wide behind her.")]
    [InlineData("Her ears turn red.")]
    [InlineData("She grabs his horns.")]
    [InlineData("The dragon spreads its wings over her.")]
    [InlineData("Her hands rest on the dragon's horns.")]
    [InlineData("Her tail of hair swings.")]
    // 문장 가운데의 her wings · 날개 뒤에 이어진 다른 주어는 덜면 깨진다 — 남겨 짚는다
    [InlineData("She spreads her wings wide.")]
    [InlineData("Her wings and her hair flutter in the wind.")]
    public void Strip_LeavesOtherFeatures(string en) => Assert.Equal(en, LookWords.Strip(en));

    [Fact]
    public void Found_Heterochromatic()
    {
        Assert.True(LookWords.Has("She has heterochromatic eyes, one blue and one red."));
        Assert.True(LookWords.Has("Her heterochromatic gaze meets the viewer."));
        Assert.True(LookWords.Has("She spreads her wings wide."));
    }

    // "has [체형 · 살갗] with [목록]": 체형 · 살갗만 덜고 목록은 그녀의 것으로 has 뒤에 남긴다. 목록 뒤의 다른 절 · 동사는 그대로(2026-12-28 AC).
    [Theory]
    [InlineData("She has a slender figure with large breasts.", "She has large breasts.")]
    [InlineData("She has a curvy figure with large breasts and wide hips.", "She has large breasts and wide hips.")]
    [InlineData("She has a petite frame with small breasts and a narrow waist.", "She has small breasts and a narrow waist.")]
    [InlineData("She has an hourglass figure with ample breasts, and she smiles at the viewer.", "She has ample breasts, and she smiles at the viewer.")]
    [InlineData("She has a slim body with large breasts and is kneeling on the bed.", "She has large breasts and is kneeling on the bed.")]
    [InlineData("She has a slender figure, with large breasts and wide hips.", "She has large breasts and wide hips.")]
    [InlineData("The woman has a curvy body with big breasts and thick thighs.", "The woman has big breasts and thick thighs.")]
    [InlineData("She has a slender figure with a tattoo on her thigh.", "She has a tattoo on her thigh.")]
    [InlineData("She has fair skin with a rosy blush on her cheeks.", "She has a rosy blush on her cheeks.")]
    [InlineData("The woman, who has a slender figure with large breasts, kneels on the bed.", "The woman, who has large breasts, kneels on the bed.")]
    [InlineData("She kneels on the bed and has a curvy figure with wide hips.", "She kneels on the bed and has wide hips.")]
    [InlineData("She has a toned, athletic build with defined abs.", "She has defined abs.")]
    [InlineData("She has a slender figure with large breasts, and her hands rest on her thighs.", "She has large breasts, and her hands rest on her thighs.")]
    [InlineData("She has smooth, fair skin with a slight blush.", "She has a slight blush.")]
    [InlineData("She has a slender body with her legs spread wide.", "She has her legs spread wide.")]
    [InlineData("Her body is slender, with large breasts and a narrow waist.", "She has large breasts and a narrow waist.")]
    [InlineData("Her figure is curvy, with wide hips and a narrow waist.", "She has wide hips and a narrow waist.")]
    [InlineData("She kneels. The woman's body is petite, with small breasts.", "She kneels. The woman has small breasts.")]
    [InlineData("She has pale skin with freckles on her cheeks.", "")]
    [InlineData("She has freckles on her cheeks and nose.", "")]
    [InlineData("She has pale skin, with a light dusting of freckles across her nose.", "")]
    [InlineData("She has tanned skin with tan lines from a bikini.", "")]
    [InlineData("She sits on the bed with long blonde hair and holds a cup.", "She sits on the bed and holds a cup.")]
    [InlineData("A woman with blue eyes and sparkling earrings smiles.", "A woman with sparkling earrings smiles.")]
    // 목록 뒤의 "her hands rest …", "her eyes are closed"는 새 절이다 — 목록의 한 조각으로 읽어 "She has her hands rest …"가 되던 것
    [InlineData("She has long blonde hair, and her hands rest on her knees.", "Her hands rest on her knees.")]
    [InlineData("She has blue eyes, and her cheeks remain flushed.", "Her cheeks remain flushed.")]
    [InlineData("She sits with long blonde hair and her eyes are closed.", "She sits and her eyes are closed.")]
    [InlineData("She has a slender figure with her arms raised above her head.", "She has her arms raised above her head.")]
    public void Strip_BodyWithList(string en, string expected) => Assert.Equal(expected, LookWords.Strip(en));

    [Theory]
    [InlineData("She has a curvy figure with large breasts and wide hips.", "She has wide hips.")]
    [InlineData("She has a slim body with large breasts and is kneeling on the bed.", "She is kneeling on the bed.")]
    [InlineData("She has a slender figure, with large breasts and wide hips.", "She has wide hips.")]
    [InlineData("She has a slender figure with large breasts, and her hands rest on her thighs.", "Her hands rest on her thighs.")]
    [InlineData("The woman has a curvy body with big breasts and thick thighs.", "The woman has thick thighs.")]
    [InlineData("Her body is slender, with large breasts and a narrow waist.", "She has a narrow waist.")]
    public void Strip_BodyWithList_BreastSize(string en, string expected) => Assert.Equal(expected, LookWords.Strip(en, breastSize: true));

    // with 앞이 생김새가 아니거나(목걸이 · 문신), 남자 것이거나, 머리 · 눈(with 뒤가 그 머리 · 눈을 꾸민다)이면 그대로.
    [Theory]
    [InlineData("She has a necklace with a heart pendant.")]
    [InlineData("She has a tattoo with a rose design on her arm.")]
    [InlineData("The man has a muscular build with broad shoulders.")]
    [InlineData("His body is lean, with broad shoulders.")]
    [InlineData("She has long blonde hair with a red ribbon tied in it.")]
    [InlineData("She has green eyes with flecks of gold.")]
    [InlineData("Her eyes are blue, with flecks of gold.")]
    public void Strip_LeavesOtherWithLists(string en) => Assert.Equal(en, LookWords.Strip(en));

    // "She is slender …": 그녀를 두고 말한 체형 — 체형만 덜고 뒤의 with 목록 · 동사 · 절은 남긴다. small · tall · thick처럼 체형 말고도 쓰는 말은 보지 않는다(2026-12-28 AC).
    [Theory]
    [InlineData("She is slender with large breasts.", "She has large breasts.")]
    [InlineData("She is petite and curvy.", "")]
    [InlineData("She is slender and kneels on the bed.", "She kneels on the bed.")]
    [InlineData("She is slim, with small breasts and long legs.", "She has small breasts and long legs.")]
    [InlineData("She is curvy and has large breasts.", "She has large breasts.")]
    [InlineData("She is athletic and toned, standing by the window.", "She is standing by the window.")]
    [InlineData("She kneels on the bed. She is very slender.", "She kneels on the bed.")]
    [InlineData("The young woman is slender, and her breasts are small.", "Her breasts are small.")]
    [InlineData("She is slender with long blonde hair.", "")]
    public void Strip_SheIsBody(string en, string expected) => Assert.Equal(expected, LookWords.Strip(en));

    [Fact]
    public void Strip_SheIsBody_BreastSize() => Assert.Equal("", LookWords.Strip("She is slender with large breasts.", breastSize: true));

    [Theory]
    [InlineData("She is small compared to the man.")]
    [InlineData("She is tall and smiles.")]
    [InlineData("He is muscular and kneels.")]
    [InlineData("The man is athletic, with broad shoulders.")]
    [InlineData("She looks slender in the dress.")]
    [InlineData("She is slender as a reed in the wind.")]
    [InlineData("He likes that she is slender.")]
    public void Strip_SheIsBody_LeavesTheRest(string en) => Assert.Equal(en, LookWords.Strip(en));

    [Theory]
    [InlineData("She looks slender in the dress.", true)]
    [InlineData("The woman is athletic.", true)]
    [InlineData("Her fingers are slender.", false)]
    [InlineData("He is muscular.", false)]
    public void Found_SheIsBody(string en, bool has) => Assert.Equal(has, LookWords.Has(en));
}
