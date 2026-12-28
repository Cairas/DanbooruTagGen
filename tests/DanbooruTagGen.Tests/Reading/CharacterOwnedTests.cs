using DanbooruTagGen.Core.Workbench;
using DanbooruTagGen.Core.Workbench.Reading;

namespace DanbooruTagGen.Tests.Reading;

/// <summary>캐릭터 몫으로 덜 것(설계 2026-12-28 R): 옷(컨셉의 옷이 빼기)과 가슴 크기(가슴 컨셉이 아님). 기본값이면 지금과 같다.</summary>
public class CharacterOwnedTests
{
    private static readonly CharacterOwned Both = new(Clothing: true, BreastSize: true);
    private const string Said = "She lies on the bed in a white bikini, her large breasts bouncing.";

    // 컨셉 태그에 가면이 있으면(Keep) 옷을 덜어도 가면은 남는다 — 받은 줄 다듬기도 같은 판단.
    [Fact]
    public void Finish_KeepsTheConceptMask()
    {
        const string en = "She kneels on the bed, wearing a fox mask.";
        Assert.Equal("She kneels on the bed", LineFinish.En(en, Both));
        Assert.Equal("She kneels on the bed, wearing a fox mask", LineFinish.En(en, Both with { Keep = WornKeep.Mask }));
    }

    [Fact]
    public void Finish_AllLooks_IsEmpty() => Assert.Equal("", LineFinish.En("She has long blonde hair and striking blue eyes."));

    [Fact]
    public void Finish_Default_KeepsClothesAndSize() =>
        Assert.Equal("She lies on the bed in a white bikini, her large breasts bouncing", LineFinish.En(Said));

    [Fact]
    public void Finish_Owned_TakesOutClothesAndSize() =>
        Assert.Equal("She lies on the bed, her breasts bouncing", LineFinish.En(Said, Both));

    // 영어에서 옷 · 크기를 지웠으면 뜻은 비운다 — 옷이 든 뜻을 보이지 않고 다시 받는다.
    [Fact]
    public void Finish_ClothingStripped_DropsKorean()
    {
        var clothing = new CharacterOwned(Clothing: true, BreastSize: false);
        Assert.Equal(("She smiles", ""), LineFinish.Line("She smiles in a white bikini.", "흰 비키니 차림으로 웃는다", clothing));
        Assert.Equal(("She smiles", "웃는다"), LineFinish.Line("She smiles.", "웃는다", clothing));
        Assert.Equal(("Her breasts bounce", ""), LineFinish.Line("Her large breasts bounce.", "큰 가슴이 흔들린다", Both));
        Assert.Equal(("She smiles in a white bikini", "흰 비키니 차림으로 웃는다"), LineFinish.Line("She smiles in a white bikini.", "흰 비키니 차림으로 웃는다", default));
    }

    // 못 쓰는 낱말이 덜어 낼 옷 이름 안에만 있으면 문장을 버리지 않는다 — 옷을 덜면 그 낱말도 빠진다(2026-12-28 T).
    // 옷을 남기는 컨셉이거나 벗은 정도가 붙어 옷이 남으면 전처럼 버린다.
    [Fact]
    public void Finish_BannedWordOnlyInHerClothes_StripsInsteadOfDropping()
    {
        var clothing = new CharacterOwned(Clothing: true, BreastSize: false);
        Assert.Equal("A woman sits at a desk", LineFinish.En("A woman in a school uniform sits at a desk.", clothing));
        Assert.Equal(("A woman sits at a desk", ""), LineFinish.Line("A woman in a school uniform sits at a desk.", "제복 차림의 여자가 책상에 앉아 있다", clothing));
        Assert.Equal("A woman sits at a desk", LineFinish.En("A girl in a school uniform sits at a desk.", clothing));
        Assert.Null(LineFinish.En("A woman in a school uniform sits at a desk."));
        Assert.Null(LineFinish.En("She lifts the skirt of her school uniform.", clothing));
        Assert.Null(LineFinish.En("A young woman in a red dress sits at a desk.", clothing));
    }

    // 문장 받기도 그 줄을 버리고 다시 묻지 않는다 — 수백 장이면 묻는 수만큼 느려진다.
    [Fact]
    public async Task Reader_BannedWordOnlyInHerClothes_DoesNotAskAgain()
    {
        var chat = new ScriptedChat(new ChatReply("A woman in a school uniform sits at a desk.", "stop"), new ChatReply("A woman sits at a desk.", "stop"));
        var line = await new SentenceReading(chat) { StripClothing = true }.CaptionLineAsync([1], again: false, CancellationToken.None);
        Assert.Equal("A woman sits at a desk", line?.En);
        Assert.Single(chat.Asks);

        var picture = new ScriptedChat(ScriptedChat.Ok("""{"line":"A woman in a school uniform reads","line_ko":"교복 차림의 여자가 읽는다"}"""));
        var read = Assert.Single(await new SentenceReading(picture) { StripClothing = true }.PictureLinesAsync([new PageNote("id-1", "1", new ImageReading { Scene = "s" })], null, CancellationToken.None));
        Assert.Equal(new SceneLine(true, "A woman reads", ""), read);
        Assert.Single(picture.Asks);
    }

    // 끝까지 못 쓰는 낱말이 남아 문장마다 고칠 때도 옷부터 던다 — 옷 이름 안의 낱말로 그 문장까지 빼지 않는다.
    [Fact]
    public async Task Reader_RepairsSentenceBySentence_AfterTakingHerClothes()
    {
        var chat = new ScriptedChat(new ChatReply("A woman in a school uniform kneels on the bed. She looks young.", "stop"));
        var owned = await new SentenceReading(chat) { StripClothing = true }.CaptionLineAsync([1], again: false, CancellationToken.None);
        Assert.Equal("A woman kneels on the bed", owned?.En);
        var plain = await new SentenceReading(new ScriptedChat(new ChatReply("A woman in a school uniform kneels on the bed. She looks young.", "stop")))
            .CaptionLineAsync([1], again: false, CancellationToken.None);
        Assert.Equal("", plain?.En);
    }

    [Fact]
    public async Task Reader_UsesOwned()
    {
        var chat = new ScriptedChat(new ChatReply(Said, "stop"));
        Assert.Equal("She lies on the bed in a white bikini, her large breasts bouncing",
            (await new SentenceReading(chat).CaptionLineAsync([1], again: false, CancellationToken.None))?.En);
        var owned = new SentenceReading(chat) { Elsewhere = Elsewhere.Clothing | Elsewhere.Pose, StripBreastSize = true };
        Assert.Equal(Both, owned.Owned);
        Assert.Equal("She lies on the bed, her breasts bouncing", (await owned.CaptionLineAsync([1], again: false, CancellationToken.None))?.En);
        Assert.Equal(default, new SentenceReading(chat) { Elsewhere = Elsewhere.Props }.Owned);
    }

    // 묻지 않는 쪽(맞대보기 · 점검 뒤 고치기 · 남자 덜기)은 켜진 칸 없이 만든다 — 옷을 덜지는 따로 싣는다.
    [Fact]
    public void Reader_StripClothing_WithoutElsewhere()
    {
        var chat = new ScriptedChat(new ChatReply(Said, "stop"));
        Assert.Equal(new CharacterOwned(Clothing: true, BreastSize: false), new SentenceReading(chat) { StripClothing = true }.Owned);
        Assert.Equal(Elsewhere.None, new SentenceReading(chat) { StripClothing = true }.Elsewhere);
    }

    // 읽어 둔 설명의 옷도 묻기 전에 덜어 낸다 — 설명에 남으면 Qwen이 따라 쓴다.
    [Fact]
    public async Task Reader_Owned_TakesClothesOutOfTheSceneItAsksWith()
    {
        static ScriptedChat Chat() => new(ScriptedChat.Ok("""{"line":"A woman kneels on the bed by the window","line_ko":"창가 침대에 무릎 꿇는다"}"""));
        var page = new PageNote("id-1", "1", new ImageReading { Scene = "A woman wearing a red dress kneels on the bed." });
        var owned = Chat();
        await new SentenceReading(owned) { Elsewhere = Elsewhere.Clothing }.RetryPictureLineAsync(page, "", CancellationToken.None);
        Assert.DoesNotContain("red dress", owned.Asks[0].User);
        var plain = Chat();
        await new SentenceReading(plain).RetryPictureLineAsync(page, "", CancellationToken.None);
        Assert.Contains("red dress", plain.Asks[0].User);
    }

    // 전제 후보도 받은 줄처럼 덜고, 덜었으면 뜻은 비운다(지운 옷이 든 뜻을 보이지 않게).
    [Fact]
    public async Task Premises_Owned_TakesOutClothes_AndTheMeaning()
    {
        static ScriptedChat Chat() => new(ScriptedChat.Ok("""{"premise_en":"A woman in a red dress films herself","premise_ko":"빨간 원피스를 입은 여자가 찍는다"}"""));
        var facts = new StoryFacts(new Dictionary<string, string>(), "", "{}");
        var owned = Assert.Single(await new SentenceReading(Chat()) { StripClothing = true }.PremisesAsync(facts, CancellationToken.None));
        Assert.Equal(new PremiseCandidate("A woman films herself", ""), owned);
        var plain = Assert.Single(await new SentenceReading(Chat()).PremisesAsync(facts, CancellationToken.None));
        Assert.Equal(new PremiseCandidate("A woman in a red dress films herself", "빨간 원피스를 입은 여자가 찍는다"), plain);
    }

    // [남자 빼고 고치기]의 답도 같은 몫을 던다.
    [Fact]
    public async Task DropMan_Owned_TakesOutClothes()
    {
        const string withMan = "A man holds her waist as she kneels on the bed by the window and grips the white sheets";
        const string reply = "She kneels on the bed by the window in a red dress, arching her back as she grips the white sheets with both hands";
        static ScriptedChat Chat() => new((ask, _) => ask.User.Contains("Translate", StringComparison.Ordinal)
            ? ScriptedChat.Ok("""{"korean":"뜻"}""") : ScriptedChat.Ok($$"""{"line":"{{reply}}"}"""));
        var page = new PageNote("1", "1", new ImageReading { Scene = "a woman on a bed" });
        var owned = await new SentenceReading(Chat()) { StripClothing = true }.DropManAsync(page, withMan, story: false, CancellationToken.None);
        Assert.Equal("She kneels on the bed by the window, arching her back as she grips the white sheets with both hands", owned?.En);
        Assert.Equal(reply, (await new SentenceReading(Chat()).DropManAsync(page, withMan, story: false, CancellationToken.None))?.En);
    }

    private const string First = "She kneels on the bed by the window, her knees apart.";
    private const string Last = "She grips the sheets with both hands and arches her back";

    private static ScriptedChat SentenceChat(string fixedSecond) => new((ask, _) => ask.User.Contains("Translate", StringComparison.Ordinal)
        ? ScriptedChat.Ok("""{"korean":"뜻"}""") : ScriptedChat.Ok("{\"sentences\": {\"2\": \"" + fixedSecond + "\"}}"));

    // [문제 고치기]가 문장마다 받은 답도 던다 — 남은 옷 이름이 문제로 남아 답을 버리지 않게.
    [Fact]
    public async Task FixProblems_Owned_TakesOutClothesFromTheFixedSentence()
    {
        var owned = new CharacterOwned(Clothing: true, BreastSize: false);
        var image = TagJudgeTests.Image("p", ("1girl", .95f), ("solo", .9f));
        string en = $"{First} Her red dress clings to her hips. {Last}";
        var page = new PageNote("p", "p", new ImageReading { Scene = "a woman kneels on a bed by a window" });
        // 답에 벗은 정도 말("raised")이 있으면 그 문장의 옷 이름은 짚지 않는다 — 덜어 내야만 받는 답으로
        var chat = SentenceChat("She lies on the bed in a red dress and smiles at the camera.");
        var got = await new SentenceReading(chat) { StripClothing = true, CastOf = _ => PictureCast.Of(image) }
            .FixProblemsAsync(page, en, LineProblems.Of(en, image, null, SceneLengths.Default, owned), image, story: false, null, CancellationToken.None);
        Assert.Equal($"{First} She lies on the bed and smiles at the camera. {Last}", got?.Line?.En);
        Assert.False(got!.Left.Any);
    }

    // 그림과 맞대보기 뒤 고치기는 고칠 문장만 바꾸고, 줄 전체를 받은 줄처럼 마무리한다(남은 옷 말은 덜어 낸다).
    [Fact]
    public async Task FixUnseen_Owned_FinishesTheWholeLine()
    {
        string en = "She kneels on the bed in a white bikini, her knees apart. She rests her cheek on the pillow";
        var page = new PageNote("p", "p", new ImageReading { Scene = "a woman kneels on a bed" });
        static ScriptedChat Chat() => new((ask, _) => ask.User.Contains("Translate", StringComparison.Ordinal)
            ? ScriptedChat.Ok("""{"korean":"뜻"}""") : ScriptedChat.Ok("{\"sentences\": {\"2\": \"She rests her cheek on her folded arms.\"}}"));
        var owned = await new SentenceReading(Chat()) { StripClothing = true }.FixUnseenAsync(page, en, ["the pillow"], story: false, [1, 2, 3], CancellationToken.None);
        Assert.Equal("She kneels on the bed, her knees apart. She rests her cheek on her folded arms", owned?.En);
        var plain = await new SentenceReading(Chat()).FixUnseenAsync(page, en, ["the pillow"], story: false, [1, 2, 3], CancellationToken.None);
        Assert.Equal("She kneels on the bed in a white bikini, her knees apart. She rests her cheek on her folded arms", plain?.En);
    }

    // 자동 다듬기가 고칠 줄을 셀 때도 같은 몫을 본다.
    [Fact]
    public void ToFix_CountsClothingOnlyWhenOwned()
    {
        SceneLine?[] lines = [new SceneLine(true, "She holds the hem of her school uniform", "")];
        Assert.Equal(0, SentenceReading.ToFix(lines, IssueKinds.Looks));
        Assert.Equal(1, SentenceReading.ToFix(lines, IssueKinds.Looks, new CharacterOwned(Clothing: true, BreastSize: false)));
    }

    // 미리 돌리기(2026-12-28 실측: 처음 부를 때 덜기마다 0.5~0.75초 — 화면 스레드에서 처음이면 그만큼 멈춘다). 예문이 덜기 길을 다 지나는가.
    [Fact]
    public void Warm_SampleGoesThroughEveryStrip()
    {
        var (en, ko) = LineFinish.Warm();
        Assert.NotNull(en);
        Assert.DoesNotContain("blonde", en);
        Assert.DoesNotContain("large", en);
        Assert.DoesNotContain("dress", en);
        Assert.Contains("kneels", en);
        Assert.Equal("", ko);
    }
}
