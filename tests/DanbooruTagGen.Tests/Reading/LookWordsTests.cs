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

    [Theory]
    [InlineData("긴 금발의 여자가 벤치에 앉아 있다", "여자가 벤치에 앉아 있다")]
    [InlineData("푸른 눈과 갈색 피부를 가진 여자가 책을 읽는다", "여자가 책을 읽는다")]
    [InlineData("고양이 귀를 단 여자가 손을 흔든다", "여자가 손을 흔든다")]
    [InlineData("주근깨가 있는 여자가 웃는다", "여자가 웃는다")]
    [InlineData("금발 여자가 춤춘다", "여자가 춤춘다")]
    [InlineData("침대 위의 긴 검은 머리의 여성이 누워 있다", "침대 위의 여성이 누워 있다")]
    public void StripKo_RemovesClearForms(string ko, string expected) => Assert.Equal(expected, LookWords.StripKo(ko));

    [Theory]
    [InlineData("하얀 눈이 내리는 거리에서 여자가 걷는다")]
    [InlineData("짧은 머리의 남자와 여자가 키스한다")]
    [InlineData("젖은 머리의 여자가 욕실에 서 있다")]
    public void StripKo_LeavesTheRest(string ko) => Assert.Equal(ko, LookWords.StripKo(ko));
}
