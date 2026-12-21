using System.Text.Json;
using DanbooruTagGen.Core.Models;
using DanbooruTagGen.Core.Tokenization;

namespace DanbooruTagGen.Mcp.Services;

/// <summary>앱 설정(settings.json) 중 생성·점검에 필요한 값. 앱에서 뽑는 것과 같은 조건으로 점검하고 뽑기 위해 읽는다(쓰지 않는다).
/// Settings 클래스는 App 프로젝트(WPF)에 있어 JSON을 직접 읽는다. 시드는 호출마다 정하므로 여기 없다.</summary>
public sealed record AppSettings(
    GenerationOptions Options,
    int LineCount,
    string? LastOutputDir,
    bool DevMode,
    IReadOnlySet<string> SeededIds,
    bool QualityTagsEnabled,
    string QualityTagsText,
    bool InsertBlankLine)
{
    public const int DefaultLineCount = 100;

    public static AppSettings Default { get; } =
        new(new GenerationOptions { LocalConflictFiltering = true }, DefaultLineCount, null, false, new HashSet<string>(), false, "", false);

    public static AppSettings Parse(string json)
    {
        using var doc = JsonDocument.Parse(json);
        var root = doc.RootElement;
        if (root.ValueKind != JsonValueKind.Object) throw new JsonException("설정이 객체가 아닙니다.");

        bool Bool(string name, bool fallback) =>
            root.TryGetProperty(name, out var v) && v.ValueKind is JsonValueKind.True or JsonValueKind.False ? v.GetBoolean() : fallback;
        string Text(string name) =>
            root.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() ?? "" : "";

        bool forAnima = root.TryGetProperty("outputModel", out var model) && model.ValueKind == JsonValueKind.Number
            && model.TryGetInt32(out var kind) && kind == (int)ModelKind.Anima;
        var d = new GenerationOptions();
        var options = new GenerationOptions
        {
            DedupeWithinLine = Bool("dedupeWithinLine", d.DedupeWithinLine),
            AvoidDuplicateLines = Bool("avoidDuplicateLines", d.AvoidDuplicateLines),
            AvoidConflicts = Bool("avoidConflicts", d.AvoidConflicts),
            LocalConflictFiltering = Bool("localConflictFiltering", true), // 앱 기본값(Settings)과 같이 켬
            UnderscoreToSpace = Bool("underscoreToSpace", d.UnderscoreToSpace),
            MarkArtists = forAnima && Bool("markArtists", true), // 앱 기본값(Settings)과 같이 켬
            AutoOrderTags = Bool("autoOrderTags", d.AutoOrderTags),
            StopWhenExhausted = Bool("stopWhenExhausted", d.StopWhenExhausted),
            Sampling = Bool("weightedSampling", false) ? SamplingMode.Weighted : SamplingMode.Uniform,
        };
        int lines = root.TryGetProperty("defaultLineCount", out var lc) && lc.ValueKind == JsonValueKind.Number && lc.TryGetInt32(out var n) && n > 0
            ? n : DefaultLineCount;
        options.LineCount = lines;
        var seeded = root.TryGetProperty("seededPresetIds", out var ids) && ids.ValueKind == JsonValueKind.Array
            ? ids.EnumerateArray().Where(e => e.ValueKind == JsonValueKind.String).Select(e => e.GetString()!).ToHashSet(StringComparer.Ordinal)
            : new HashSet<string>();
        var dir = Text("lastOutputDir");
        return new AppSettings(options, lines, dir.Length == 0 ? null : dir, Bool("devModeReadRepoData", false), seeded,
            Bool("qualityTagsEnabled", false), Text("qualityTagsText"), Bool("insertBlankLine", false));
    }
}
