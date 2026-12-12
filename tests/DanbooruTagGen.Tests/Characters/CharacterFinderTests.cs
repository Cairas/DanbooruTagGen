using DanbooruTagGen.Core.Characters;

namespace DanbooruTagGen.Tests.Characters;

internal static class FakeCharacters
{
    private static readonly Dictionary<string, string> Files = new()
    {
        [CharacterData.CharactersFile] = """
            character,post_count,solo_1girl,solo_1boy,all_1girl,all_1boy,trait_count
            makima_(chainsaw_man),9000,0.99,0,0.8,0,5
            bulma,3000,0.99,0,0.8,0,5
            bra_(dragon_ball),500,0.99,0,0.8,0,1
            brand_new_kid,300,0.99,0,0.8,0,1
            somebody,300,0.5,0.4,0.8,0,1
            """,
        [CharacterData.TraitsFile] = """
            character,tag,slot,share
            makima_(chainsaw_man),red_hair,appearance:hair,0.723
            makima_(chainsaw_man),ringed_eyes,appearance:eyes,0.656
            makima_(chainsaw_man),braid,appearance:hair,0.617
            makima_(chainsaw_man),yellow_eyes,appearance:eyes,0.55
            makima_(chainsaw_man),long_hair,appearance:hair,0.511
            makima_(chainsaw_man),sidelocks,appearance:hair,0.489
            makima_(chainsaw_man),braided_ponytail,appearance:hair,0.459
            makima_(chainsaw_man),nipples,appearance:anatomy,0.4
            makima_(chainsaw_man),penis,appearance:anatomy,0.4
            makima_(chainsaw_man),medium_hair,appearance:hair,0.177
            makima_(chainsaw_man),orange_eyes,appearance:eyes,0.133
            makima_(chainsaw_man),white_shirt,clothing:top,0.5
            makima_(chainsaw_man),school_uniform,clothing:outfit,0.5
            bulma,blue_eyes,appearance:eyes,0.507
            bulma,blue_hair,appearance:hair,0.415
            bulma,short_hair,appearance:hair,0.378
            bulma,long_hair,appearance:hair,0.286
            """,
        [CharacterData.MapFile] = "rule34_tag,danbooru_tag,rule34_post_count\nbulma_(dragon_ball),bra_(dragon_ball),9\nbulma_briefs,bulma,5\nold_name,makima_(chainsaw_man),5",
        [CharacterData.PhrasesFile] = "tag,source,kind,text,slot\nmole_under_eye,danbooru,has,a mole under {pos} eye,appearance:hair\nbraid,rule34,has,wrong,appearance:hair\nwhite_shirt,danbooru,wears,a white shirt,clothing:top\nsmile,danbooru,is,smiling,pose:expression",
        [CharacterData.WikiFile] = """
            character,copyright,trigger,core_tags,count,solo_count,url
            makima_(chainsaw_man),chainsaw_man,"makima (chainsaw man), chainsaw man","1girl, yellow eyes, red hair",7069,415,u
            bulma,dragon_ball,"bulma, dragon ball","1girl, blue eyes",1979,657,u
            bra_(dragon_ball),dragon_ball,"bra","1girl, blue eyes",100,57,u
            kazama_jun,tekken,"kazama jun, tekken","1girl, black hair, short hair",128,56,u
            gwen_(league_of_legends),league_of_legends,"gwen","1girl, green eyes, blue eyes, blue hair, long hair",300,9,u
            gwen_(total_drama),total_drama,"gwen","1girl, black hair",60,9,u
            chi-chi_(dragon_ball),dragon_ball,"chi-chi","1girl, loli, black hair",500,9,u
            small_one,x,"small one","1girl, child, black hair",500,9,u
            kid_(brand_new),x,"k","1girl, black hair",500,9,u
            miko_(a),a,"m","1girl, black hair",500,9,u
            miko_(b),b,"m","1girl, black hair",400,9,u
            idol_(summer),s,"i","1girl, black hair",500,9,u
            idol,s,"i","1girl, black hair",400,9,u
            guy,x,"guy","1boy, black hair",500,9,u
            empty_one,x,"empty",,500,9,u
            """,
    };

    public static CharacterData Data { get; } = CharacterData.Load(f => new StringReader(Files[f]), ["chi-chi_(dragon_ball)"]);
}

public class CharacterFinderTests
{
    private static CharacterMatch Find(string name) => CharacterFinder.Find(FakeCharacters.Data, name);

    [Theory]
    [InlineData("makima \\(chainsaw man\\)", "makima_(chainsaw_man)", true)]
    [InlineData("3::Makima (Chainsaw Man)", "makima_(chainsaw_man)", true)]
    [InlineData("jun kazama", "kazama_jun", false)]
    [InlineData("jun kazama \\(tekken\\)", "kazama_jun", false)]
    [InlineData("bulma \\(dragon ball\\)", "bulma", false)]   // 대응표는 bra로 잇는다 — 낱말이 먼저
    [InlineData("gwen \\(league of legends\\)", "gwen_(league_of_legends)", true)]
    [InlineData("old name", "makima_(chainsaw_man)", false)]
    [InlineData("idol", "idol", true)]
    public void Finds(string name, string tag, bool exact)
    {
        var match = Find(name);
        Assert.Equal(CharacterState.Found, match.State);
        Assert.Equal((tag, exact), (match.Entry!.Tag, match.Exact));
    }

    [Fact]
    public void SeveralWorks_AreLeftToTheUser()
    {
        Assert.Equal(CharacterState.Several, Find("miko").State);
        Assert.Equal(2, Find("miko").Choices.Count);
        Assert.Equal(CharacterState.Several, Find("gwen \\(ben 10\\)").State);   // 작품이 다르면 멋대로 잇지 않는다
        Assert.Equal(CharacterState.None, Find("nobody here").State);
        Assert.Equal("brand_new_kid", Assert.Single(Find("brand kid").Choices).Tag);   // 일부만 쓴 이름은 짐작만 보인다
    }

    [Theory]
    [InlineData("small one", CharacterState.Young)]
    [InlineData("makima \\(child\\)", CharacterState.Young)]
    [InlineData("chi-chi \\(dragon ball\\)", CharacterState.AdultOnly)]
    public void YoungMarks_StopTheCharacter(string name, CharacterState state) => Assert.Equal(state, Find(name).State);

    [Fact]
    public void MarkUnknown_WhenNotInTheSecondSource()
    {
        Assert.True(Find("brand new kid").MarkUnknown);
        Assert.False(Find("makima \\(chainsaw man\\)").MarkUnknown);
    }

    [Fact]
    public void Sex_ComesFromEitherSource()
    {
        Assert.Equal(PersonSex.Female, Find("bulma").Entry!.Sex);
        Assert.Equal(PersonSex.Male, Find("guy").Entry!.Sex);
        Assert.Equal(PersonSex.Unknown, Find("somebody").Entry!.Sex);
    }

    [Fact]
    public void Lines_KeepTheNameAsTyped_AndSplitHints()
    {
        var lines = CharacterInput.Parse("makima \\(chainsaw man\\)\r\n\n3::chi-chi \\(dragon ball\\), asian, long black hair,\nmakima \\(chainsaw man\\)\nxayah, a woman with long red hair tied back and bright yellow eyes");
        Assert.Equal(3, lines.Count);
        Assert.Equal("makima \\(chainsaw man\\)", lines[0].Name);
        Assert.Equal("3::chi-chi \\(dragon ball\\)", lines[1].Name);
        Assert.Equal(["asian", "long black hair"], lines[1].Hints);
        Assert.False(lines[1].Written);
        Assert.True(lines[2].Written);   // 이미 늘려 둔 줄
    }

    [Fact]
    public void Blank_and_commented_lines_are_skipped() =>
        Assert.Equal(["makima", "bulma"], CharacterInput.Parse("# 내 목록\r\nmakima\r\n\r\n   \r\n  #gwen\r\nbulma").Select(i => i.Raw));

    /// <summary>앱이 만든 문장은 쉼표 사이가 짧을 수 있다 — 다시 가져왔을 때 특징으로 읽으면 안 된다.</summary>
    [Theory]
    [InlineData("makima, an Asian woman with long hair, yellow eyes and large breasts", true)]
    [InlineData("goku, A man with spiky black hair, black eyes", true)]
    [InlineData("chun-li, asian, a scar on her cheek", false)]
    [InlineData("chun-li, a mature woman, brown hair", false)]
    public void A_short_sentence_after_the_name_is_recognised(string line, bool written) => Assert.Equal(written, CharacterInput.Parse(line)[0].Written);
}
