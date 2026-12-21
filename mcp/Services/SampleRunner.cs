using System.Text.Json;
using DanbooruTagGen.Core.Generation;
using DanbooruTagGen.Core.Models;
using DanbooruTagGen.Core.Persistence;

namespace DanbooruTagGen.Mcp.Services;

public static class RecipeCopy
{
    /// <summary>훅 적용처럼 슬롯을 고치는 일에 쓸 사본.</summary>
    public static Recipe Of(Recipe recipe) => JsonSerializer.Deserialize<Recipe>(JsonSerializer.Serialize(recipe, JsonStore.Options), JsonStore.Options)!;
}

/// <summary>앱의 생성 탭과 같은 조건(옵션·켜진 훅·품질 태그)으로 줄을 뽑는다.</summary>
public sealed class SampleRunner(Library library)
{
    public const int MaxLines = 5000;

    public (GenerationResult Result, int Seed) Run(
        Recipe recipe, IReadOnlyDictionary<string, Pool> pools, LibrarySnapshot lib, int lines, int? seed, bool origins = false)
    {
        if (lines is < 1 or > MaxLines) throw new ToolError($"줄 수는 1~{MaxLines}입니다.");
        int used = seed ?? Random.Shared.Next(1, int.MaxValue);
        var options = lib.Settings.Options with { LineCount = lines, Seed = used, CaptureOrigins = origins };
        var tagInfo = options.Sampling == SamplingMode.Weighted || options.AutoOrderTags || options.MarkArtists ? library.Tags : null;
        GenerationResult result;
        try { result = new WildcardGenerator().Generate(recipe, pools, options, lib.Conflicts, tagInfo); }
        catch (GenerationValidationException ex) { throw new ToolError("생성할 수 없는 레시피입니다: " + ex.Message); }

        // 앱 설정의 품질 태그 문구는 개인 영역이라 붙이지 않는다.
        return (result, used);
    }
}
