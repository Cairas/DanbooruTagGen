using DanbooruTagGen.Tagging;

namespace DanbooruTagGen.Tests;

public class TagLabelsTests
{
    private const string Csv =
        "tag_id,name,category,count\n" +
        "9999999,general,9,807\n" +
        "470575,1girl,0,4225150\n" +
        "1,\"weird,name\",0,10\n" +
        "2,hatsune_miku,4,10000\n" +
        "3,artist_x,1,5\n";

    private static IReadOnlyList<TagLabel> Labels() => TagLabels.Parse(new StringReader(Csv));

    [Fact]
    public void Parse_ReadsNameAndCategory_SkipsHeader()
    {
        var labels = Labels();
        Assert.Equal(5, labels.Count);
        Assert.Equal(new TagLabel("general", 9), labels[0]);
        Assert.Equal(new TagLabel("1girl", 0), labels[1]);
    }

    [Fact]
    public void Parse_QuotedNameWithComma()
    {
        Assert.Equal(new TagLabel("weird,name", 0), Labels()[2]);
    }

    [Fact]
    public void FromProbabilities_SplitsByCategory()
    {
        var s = ImageTagScores.FromProbabilities(Labels(), new[] { 0.9f, 0.8f, 0.7f, 0.95f, 0.99f }, 0.10f);
        Assert.Equal(0.9f, s.Rating["general"]);
        Assert.Equal(new[] { "1girl", "weird,name" }, s.General.Keys.OrderBy(k => k));
        Assert.Equal(0.95f, s.Character["hatsune_miku"]);
        Assert.DoesNotContain("artist_x", s.General.Keys);
        Assert.DoesNotContain("artist_x", s.Character.Keys);
    }

    [Fact]
    public void FromProbabilities_KeepAboveIsStrict()
    {
        var s = ImageTagScores.FromProbabilities(Labels(), new[] { 0.05f, 0.10f, 0.11f, 0.10f, 0f }, 0.10f);
        Assert.Equal(new[] { "weird,name" }, s.General.Keys);
        Assert.Empty(s.Character);
        Assert.Equal(0.05f, s.Rating["general"]); // 등급은 문턱 없이 전부
    }

    [Fact]
    public void FromProbabilities_LengthMismatchThrows()
    {
        Assert.Throws<InvalidDataException>(() => ImageTagScores.FromProbabilities(Labels(), new[] { 0.1f }, 0.10f));
    }
}
