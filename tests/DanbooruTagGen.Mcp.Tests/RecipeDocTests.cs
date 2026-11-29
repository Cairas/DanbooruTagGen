using System.Text.Json;
using DanbooruTagGen.Core.Models;
using DanbooruTagGen.Core.Persistence;
using DanbooruTagGen.Mcp.Services;

namespace DanbooruTagGen.Mcp.Tests;

public class RecipeDocTests
{
    private static string Rich(string newline, bool trailing) => ("""
        {
          "id": "preset-r-n9",
          "name": "🔞 이름 <b>&\"따옴표\"</b>",
          "category": "감금·강제",
          "labels": [],
          "메모": { "모르는": [1, 2.50, null, true] },
          "slots": [
            {
              "type": "fixed",
              "label": "기본",
              "unknownField": "그대로",
              "isEnabled": true,
              "tags": [
                "another's_hand",
                "(한글 문장, 쉼표:1.2)",
                "back\\slash"
              ]
            }
          ],
          "defaultLineCount": 100
        }
        """.Replace("\r\n", "\n") + (trailing ? "\n" : "")).Replace("[1, 2.50, null, true]", "[\n      1,\n      2.50,\n      null,\n      true\n    ]")
        .Replace("{ \"모르는\"", "{\n    \"모르는\"").Replace("    ] }", "    ]\n  }").Replace("\n", newline);

    [Theory]
    [InlineData("\n", true)]
    [InlineData("\n", false)]
    [InlineData("\r\n", true)]
    [InlineData("\r\n", false)]
    public void RoundTrip_Bytes(string newline, bool trailing)
    {
        var text = Rich(newline, trailing);
        var doc = RecipeDoc.Load(text);
        Assert.Equal(text, doc.ToText());
        Assert.Equal(newline, doc.NewLine);
        Assert.Equal(RecipeDoc.HashOf(text), doc.Hash);
    }

    [Fact]
    public void Clone_IsIndependent()
    {
        var doc = RecipeDoc.Load(Rich("\n", false));
        var copy = doc.Clone();
        copy.Root["name"] = "바뀜";
        Assert.NotEqual(doc.Hash, copy.Hash);
        Assert.Contains("🔞", doc.ToText());
    }

    [Fact]
    public void FromRecipe_UsesProjectStyle()
    {
        var recipe = new Recipe { Id = "preset-r-n9", Name = "🔞 새 것" };
        recipe.Slots.Add(new FixedSlot { Label = "기본", Tags = { "another's_hand" } });
        var text = RecipeDoc.FromRecipe(recipe).ToText();
        Assert.Contains("\"name\": \"🔞 새 것\"", text);
        Assert.Contains("another's_hand", text);
        Assert.Contains("\r\n", text);
        Assert.Equal(JsonSerializer.Serialize(recipe, JsonStore.Options), JsonSerializer.Serialize(RecipeDoc.Load(text).ToRecipe(), JsonStore.Options));
    }

    [Theory]
    [InlineData("{")]
    [InlineData("[]")]
    [InlineData("null")]
    [InlineData("""{"slots":[{"type":"fixed"}]}""")]
    [InlineData("""{"id":"a","slots":[{"type":"엉뚱"}]}""")]
    [InlineData("""{"id":"a","slots":[{"type":"alternative","groups":[{"label":"x","tags":["a"],"weight":0.3}]}]}""")]
    [InlineData("""{"id":"a","id":"b","slots":[]}""")]
    public void Bad_Throws(string text) => Assert.Throws<ToolError>(() => RecipeDoc.Load(text).ToRecipe());

    [Fact]
    public void ToRecipe_RejectsNonIntegerChance()
    {
        var ex = Assert.Throws<ToolError>(() => RecipeDoc.Load("""{"id":"a","slots":[{"type":"randomPool","label":"x","tags":["a"],"chancePercent":0.5}]}""").ToRecipe());
        Assert.Contains("정수", ex.Message);
    }

    [Fact]
    public void RealPresets_SameMeaning()
    {
        // 저장소에 실제 프리셋이 있을 때만(git에 없다). 읽기만 한다.
        var dir = FindRealRecipes();
        if (dir == null) return;
        foreach (var file in Directory.EnumerateFiles(dir, "*.json", SearchOption.AllDirectories))
        {
            var text = File.ReadAllText(file);
            var doc = RecipeDoc.Load(text);
            var again = RecipeDoc.Load(doc.ToText());
            Assert.Equal(JsonSerializer.Serialize(doc.ToRecipe(), JsonStore.Options), JsonSerializer.Serialize(again.ToRecipe(), JsonStore.Options));
            Assert.Equal(doc.ToText(), again.ToText());
        }
    }

    [Fact]
    public void RealPresets_MostlyByteIdentical()
    {
        var dir = FindRealRecipes();
        if (dir == null) return;
        var files = Directory.EnumerateFiles(dir, "*.json", SearchOption.AllDirectories).ToList();
        int same = files.Count(f => RecipeDoc.Load(File.ReadAllText(f)).ToText() == File.ReadAllText(f));
        Assert.True(same >= files.Count * 0.9, $"{same}/{files.Count}");
    }

    [Fact]
    public void PoolsDoc_ReplacesOnlyOne()
    {
        using var t = new TestRepo();
        var text = File.ReadAllText(t.Paths.PoolsFile);
        var doc = PoolsDoc.Load(text);
        Assert.Equal(text, doc.ToText());
        var pool = doc.Pool("pool-light")!;
        var hash = PoolsDoc.HashOf(pool);
        var edited = pool.DeepClone().AsObject();
        edited["candidates"]!.AsArray().Add("moon");
        doc.Replace("pool-light", edited);
        Assert.NotEqual(hash, PoolsDoc.HashOf(doc.Pool("pool-light")!));
        var expected = text.Replace("      \"candle\"\r\n", "      \"candle\",\r\n      \"moon\"\r\n");
        Assert.Equal(expected, doc.ToText());
    }

    [Fact]
    public void PoolsDoc_AddRemove()
    {
        using var t = new TestRepo();
        var doc = PoolsDoc.Load(File.ReadAllText(t.Paths.PoolsFile));
        var pool = doc.Pool("pool-light")!.DeepClone().AsObject();
        pool["id"] = "pool-new";
        doc.Add(pool);
        Assert.NotNull(doc.Pool("pool-new"));
        Assert.Throws<ToolError>(() => doc.Add(pool.DeepClone().AsObject()));
        doc.Remove("pool-new");
        Assert.Null(doc.Pool("pool-new"));
        Assert.Throws<ToolError>(() => doc.Remove("pool-new"));
        Assert.Throws<ToolError>(() => doc.Replace("pool-new", pool));
        Assert.Equal(File.ReadAllText(t.Paths.PoolsFile), doc.ToText());
    }

    private static string? FindRealRecipes()
    {
        for (var d = new DirectoryInfo(AppContext.BaseDirectory); d != null; d = d.Parent)
            if (Directory.Exists(Path.Combine(d.FullName, "data", "presets", "recipes"))) return Path.Combine(d.FullName, "data", "presets", "recipes");
        return null;
    }
}
