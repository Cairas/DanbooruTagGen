namespace DanbooruTagGen.Mcp.Tests;

/// <summary>앱에서 사용자가 만든 것(앱 전용 레시피·풀, 훅, 품질 태그 문구, 묶음)의 이름과 내용이
/// 어떤 도구 결과에도 나오지 않는지. 서버는 그것을 계산(지우기 안전장치·번호 매기기)에만 쓴다.</summary>
public class PrivacyTests
{
    private static readonly string[] Secrets =
    [
        "비밀레시피", "app-secret-1", "secret_recipe_tag", "비밀풀", "pool-app-secret",
        "secret_pool_tag", "비밀훅", "secret_hook_tag", "secret_quality_tag", "비밀묶음",
    ];

    /// <summary>앱 쪽 개인 데이터를 심는다. usePlace면 앱 레시피와 훅이 공개 풀 pool-place도 쓴다.</summary>
    internal static void Seed(TestRepo t, string appRecipeId = "app-secret-1", bool usePlace = false)
    {
        var recipe = TestRepo.RecipeJson(appRecipeId, "비밀레시피")
            .Replace("\"smile\"", "\"secret_recipe_tag\"")
            .Replace("\"pool-place\"", usePlace ? "\"pool-place\"" : "\"pool-app-secret\"");
        TestRepo.Write(Path.Combine(t.AppData, "recipes.json"), "[" + recipe + "]");
        TestRepo.Write(Path.Combine(t.AppData, "pools.json"),
            """[{"id":"pool-app-secret","name":"비밀풀","candidates":["secret_pool_tag"]}]""");
        TestRepo.Write(Path.Combine(t.AppData, "hooks.json"),
            $$"""[{"id":"h","name":"비밀훅","isEnabled":true,"kind":0,"placement":0,"tags":["secret_hook_tag"]{{(usePlace ? ",\"poolId\":\"pool-place\"" : "")}}}]""");
        TestRepo.Write(Path.Combine(t.AppData, "batch-presets.json"),
            """[{"id":"b","name":"비밀묶음","entries":[{"recipeId":"preset-r-n1","recipeName":"공원 산책"}]}]""");
        File.WriteAllText(t.SettingsPath, File.ReadAllText(t.SettingsPath)
            .Replace("\"qualityTagsEnabled\": false", "\"qualityTagsEnabled\": true")
            .Replace("\"qualityTagsText\": \"masterpiece\"", "\"qualityTagsText\": \"secret_quality_tag\""));
    }

    private static void NoSecrets(string tool, string text, params string[] allowed)
    {
        foreach (var s in Secrets.Except(allowed))
            Assert.False(text.Contains(s, StringComparison.OrdinalIgnoreCase), $"{tool} 결과에 '{s}'가 나옴:\n{text}");
    }

    [Fact]
    public void ReadTools_NeverShowAppSide()
    {
        using var t = new TestRepo();
        Seed(t);
        using var c = new StdioClient(t);
        var calls = new (string Tool, object Args)[]
        {
            ("status", new { }),
            ("recipe_search", new { query = "비밀" }),
            ("recipe_search", new { query = "secret" }),
            ("recipe_get", new { ids = new[] { "preset-r-n1" } }),
            ("pool_search", new { query = "비밀" }),
            ("pool_search", new { query = "secret" }),
            ("recipe_similar", new { id = "preset-r-n1" }),
            ("recipe_compare", new { a = "preset-r-n1", b = "preset-r-n2" }),
            ("check", new { ids = new[] { "preset-r-n1" } }),
            ("check", new { all = true }),
            ("sample", new { id = "preset-r-n1", lines = 50 }),
            ("stats", new { id = "preset-r-n1", lines = 200 }),
            ("variety", new { ids = new[] { "preset-r-n1", "preset-r-n2" } }),
            ("length", new { ids = new[] { "preset-r-n1" } }),
            ("impact", new { poolId = "pool-place", addTags = new[] { "lake" } }),
        };
        foreach (var (tool, args) in calls) NoSecrets(tool, c.Call(tool, args).Text);

        // usage는 물어본 태그를 되풀이하므로 그 둘은 허용하고, 앱 쪽에서 쓰는 곳이 세어지지 않는지 본다.
        var usage = c.Call("usage", new { tags = new[] { "secret_pool_tag", "secret_recipe_tag" } }).Text;
        NoSecrets("usage", usage, "secret_pool_tag", "secret_recipe_tag");
        Assert.Contains("secret_pool_tag: 레시피 0개 · 풀 0개", usage);
        Assert.Contains("secret_recipe_tag: 레시피 0개 · 풀 0개", usage);
    }

    [Fact]
    public void AppItems_ById_AreRefused()
    {
        using var t = new TestRepo();
        Seed(t);
        using var c = new StdioClient(t);
        foreach (var (tool, args) in new (string, object)[]
                 {
                     ("recipe_get", new { ids = new[] { "app-secret-1" } }),
                     ("sample", new { id = "app-secret-1" }),
                     ("pool_get", new { ids = new[] { "pool-app-secret" } }),
                     ("draft_from", new { id = "app-secret-1" }),
                 })
        {
            var (isError, text) = c.Call(tool, args);
            Assert.True(isError, $"{tool}: {text}");
            Assert.Contains("앱 안에서만 만든 항목이라 열지 않습니다", text);
            NoSecrets(tool, text, "app-secret-1", "pool-app-secret");
        }
    }

    [Fact]
    public void Sample_NotesSkippedHooks()
    {
        using var t = new TestRepo();
        Seed(t);
        using var c = new StdioClient(t);
        Assert.Contains("켜진 훅 1개는 넣지 않았습니다", c.Call("sample", new { id = "preset-r-n1" }).Text);
        Assert.Contains("켜진 훅 1개는 넣지 않았습니다", c.Call("check", new { ids = new[] { "preset-r-n1" } }).Text);
    }

    [Fact]
    public void BundledRecipe_UsingAppPool_DoesNotLeak()
    {
        using var t = new TestRepo();
        Seed(t);
        t.AddRecipe("preset-r-n9", "앱 풀을 쓰는 것", TestRepo.RecipeJson("preset-r-n9", "앱 풀을 쓰는 것").Replace("\"pool-place\"", "\"pool-app-secret\""));
        using var c = new StdioClient(t);
        foreach (var (tool, args) in new (string, object)[] { ("check", new { ids = new[] { "preset-r-n9" } }), ("sample", new { id = "preset-r-n9", lines = 50 }) })
        {
            var text = c.Call(tool, args).Text;
            Assert.DoesNotContain("secret_pool_tag", text);
            Assert.DoesNotContain("비밀풀", text);
        }
    }

    [Fact]
    public void BrokenAppFile_WarningHasNoContent()
    {
        using var t = new TestRepo();
        TestRepo.Write(Path.Combine(t.AppData, "recipes.json"), "[{\"name\":\"비밀레시피\", 깨짐");
        using var c = new StdioClient(t);
        var text = c.Call("status", new { }).Text;
        Assert.Contains("앱의 recipes.json을 읽지 못해", text);
        Assert.DoesNotContain("비밀레시피", text);
    }

    [Fact]
    public void RemovePool_UsedByAppSide_RefusedWithCount()
    {
        using var t = new TestRepo();
        Seed(t, usePlace: true);
        using var c = new StdioClient(t);
        var (isError, text) = c.Call("delete_preview", new { recipeIds = new[] { "preset-r-n1", "preset-r-n2" }, poolIds = new[] { "pool-place" } });
        Assert.True(isError, text);
        Assert.Contains("앱 쪽 항목 2개", text);
        NoSecrets("delete_preview", text);
    }

    [Fact]
    public void DeletePreview_BatchPresetsCountOnly()
    {
        using var t = new TestRepo();
        Seed(t);
        using var c = new StdioClient(t);
        var text = c.Call("delete_preview", new { recipeIds = new[] { "preset-r-n1" } }).Text;
        Assert.Contains("앱 일괄 생성 묶음 1개에 들어 있음", text);
        NoSecrets("delete_preview", text);
    }

    [Fact]
    public void NameClash_WithAppRecipe_BlocksWithoutId()
    {
        using var t = new TestRepo();
        Seed(t);
        using var c = new StdioClient(t);
        var draft = c.Call("draft_new", new { name = "비밀레시피", category = "야외", slots = new object[] { new { type = "fixed", label = "기본", tags = new[] { "1girl" } } } })
            .Text.Split('\n')[0].Split(' ')[1];
        var text = c.Call("draft_check", new { draft, deep = false }).Text;
        Assert.Contains("앱에서 만든 레시피와 이름이 같습니다", text);
        NoSecrets("draft_check", text, "비밀레시피");
    }

    [Fact]
    public void NextRecipeId_SkipsAppRecipeIds()
    {
        using var t = new TestRepo();
        Seed(t, appRecipeId: "preset-r-n50");
        using var c = new StdioClient(t);
        var text = c.Call("draft_new", new { name = "새 것", category = "야외", slots = new object[] { new { type = "fixed", label = "기본", tags = new[] { "1girl" } } } }).Text;
        Assert.Contains("새 레시피 preset-r-n51", text);
    }
}
