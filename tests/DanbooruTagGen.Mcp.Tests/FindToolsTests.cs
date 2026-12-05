using DanbooruTagGen.Mcp.Services;
using DanbooruTagGen.Mcp.Tools;

namespace DanbooruTagGen.Mcp.Tests;

public class FindToolsTests
{
    private sealed class NoFooter : IFooter { public string Line(string tool) => "-"; }

    private static FindTools Make(TestRepo t)
    {
        var lib = new Library(t.Paths);
        return new FindTools(lib, new Reply(t.Paths, new WriteGate(t.Paths), new NoFooter()));
    }

    [Theory]
    [InlineData("독서", "preset-r-n3")]          // 이름
    [InlineData("실내", "preset-r-n3")]          // 카테고리·이름
    [InlineData("lamp", "preset-r-n3")]          // 태그
    [InlineData("candle", "preset-r-n3")]        // 풀을 거친 태그
    [InlineData("조명", "preset-r-n3")]          // 슬롯 라벨
    [InlineData("바닷가", "preset-r-n2")]
    public void Search_ByNameTagLabel(string query, string id)
    {
        using var t = new TestRepo();
        var text = Make(t).RecipeSearch(query);
        Assert.Contains(id, text);
        Assert.Contains("1개", text.Split('\n')[0]);
    }

    [Fact]
    public void Search_ByKoreanAlias()
    {
        using var t = new TestRepo();
        var text = Make(t).RecipeSearch("웃음");
        Assert.Contains("preset-r-n1", text);
        Assert.DoesNotContain("preset-r-n3", text);
    }

    [Fact]
    public void Search_SpaceAndUnderscoreAreSame()
    {
        using var t = new TestRepo();
        t.AddRecipe("preset-r-n4", "머리", TestRepo.RecipeJson("preset-r-n4", "머리").Replace("\"smile\"", "\"long_hair\""));
        Assert.Contains("preset-r-n4", Make(t).RecipeSearch("long_hair"));
        Assert.Contains("preset-r-n4", Make(t).RecipeSearch("\"long hair\""));
    }

    [Fact]
    public void Search_AllWords()
    {
        using var t = new TestRepo();
        var text = Make(t).RecipeSearch("1girl 독서");
        Assert.Contains("preset-r-n3", text);
        Assert.DoesNotContain("preset-r-n1", text);
        Assert.Contains("0개", Make(t).RecipeSearch("독서 바닷가"));
    }

    [Fact]
    public void Get_ShowsHashSlotsAndPools()
    {
        using var t = new TestRepo();
        var lib = new Library(t.Paths);
        var text = Make(t).RecipeGet(["n1", "n3"]);
        Assert.Contains(lib.Find("n1").Hash, text);
        Assert.Contains(lib.Find("n3").Hash, text);
        Assert.Contains("[0] fixed 기본: 1girl, smile", text);
        Assert.Contains("[1] randomPool 배경 1~1개", text);
        Assert.Contains("[축] 장소(pool-place)", text);
        Assert.Contains("앉음 ×2: sitting, bench", text);
        Assert.Contains("70%", text);
    }

    [Fact]
    public void Get_MarksDisabled_RefusesAppOnly()
    {
        using var t = new TestRepo();
        t.AddRecipe("preset-r-n9", "꺼진 것", TestRepo.RecipeJson("preset-r-n9", "꺼진 것").Replace("\"isEnabled\": true", "\"isEnabled\": false"));
        TestRepo.Write(Path.Combine(t.AppData, "recipes.json"), "[" + TestRepo.RecipeJson("mine", "내 것") + "]");
        Assert.Contains("(꺼짐)", Make(t).RecipeGet(["n9"]));
        Assert.Equal(Library.AppOnlyRefusal, Assert.Throws<ToolError>(() => Make(t).RecipeGet(["mine"])).Message);
    }

    [Fact]
    public void Compare_ReportsSlotDiff()
    {
        using var t = new TestRepo();
        t.AddRecipe("preset-r-n4", "공원 밤", TestRepo.RecipeJson("preset-r-n4", "공원 밤")
            .Replace("\"smile\"", "\"smirk\"").Replace("\"label\": \"자세\"", "\"label\": \"동작\""));
        var text = Make(t).RecipeCompare("n1", "n4");
        Assert.Contains("기본", text);
        Assert.Contains("-smile", text);
        Assert.Contains("+smirk", text);
        Assert.Contains("자세", text);
        Assert.Contains("동작", text);
        Assert.DoesNotContain("배경", text);
    }

    [Fact]
    public void Compare_Same()
    {
        using var t = new TestRepo();
        Assert.Contains("슬롯 차이 없음", Make(t).RecipeCompare("n1", "n2"));
    }

    [Fact]
    public void Similar_RareTagsWeighMore()
    {
        using var t = new TestRepo();
        string Only(string id, string tags) => $$"""{"id":"{{id}}","name":"{{id}}","slots":[{"type":"fixed","label":"기본","tags":[{{tags}}]}]}""";
        t.AddRecipe("preset-r-n10", "", Only("preset-r-n10", "\"1girl\",\"umbrella\""));
        t.AddRecipe("preset-r-n11", "", Only("preset-r-n11", "\"1girl\",\"hat\""));
        t.AddRecipe("preset-r-n12", "", Only("preset-r-n12", "\"umbrella\",\"lamp2\""));
        var lines = Make(t).RecipeSimilar("n10").Split('\n').Where(l => l.Contains("preset-r-")).ToList();
        Assert.True(lines.FindIndex(l => l.Contains("n12")) < lines.FindIndex(l => l.Contains("n11")), string.Join("\n", lines));
        Assert.DoesNotContain(lines.Skip(0).Where(l => l.Contains("preset-r-n10 ")), _ => true);
        Assert.Contains("umbrella", lines.First(l => l.Contains("n12")));
    }

    [Fact]
    public void Pool_SearchAndGet()
    {
        using var t = new TestRepo();
        Assert.Contains("pool-place", Make(t).PoolSearch("장소"));
        Assert.Contains("pool-place", Make(t).PoolSearch("beach"));
        Assert.Contains("레시피 2개", Make(t).PoolSearch("장소"));
        var text = Make(t).PoolGet(["장소", "pool-light"]);
        Assert.Contains("park, beach, library, garden", text);
        Assert.Contains("candle", text);
    }

    [Fact]
    public void Usage_CountsPoolsAndImplies()
    {
        using var t = new TestRepo();
        var text = Make(t).Usage(["candle", "n3_mark", "smile", "umbrella"]);
        Assert.Contains("candle: 레시피 1개 · 풀 1개", text);
        Assert.Contains("[축] 조명", text);
        Assert.Contains("n3_mark: 레시피 1개", text);
        Assert.Contains("표식", text);
        Assert.Contains("smile: 레시피 2개", text);
        Assert.Contains("umbrella: 레시피 0개", text);
        Assert.Contains("preset-r-n3", Make(t).Usage(poolIds: ["pool-light"]));
    }

    [Fact]
    public void LongLists_StayInBudget()
    {
        using var t = new TestRepo();
        for (int i = 20; i < 90; i++) t.AddRecipe($"preset-r-n{i}", $"공원 {i}");
        var text = Make(t).RecipeSearch("공원");
        Assert.True(text.Split('\n').Length <= 30);
        Assert.Contains("71개", text);
    }
}
