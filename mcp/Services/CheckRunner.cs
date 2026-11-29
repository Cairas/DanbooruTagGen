using DanbooruTagGen.Core.Generation;
using DanbooruTagGen.Core.Models;
using DanbooruTagGen.Core.Output;
using DanbooruTagGen.Core.Tokenization;

namespace DanbooruTagGen.Mcp.Services;

/// <summary>점검에서 나온 문제 하나. (Kind, Subject)가 신원이다 — 고치기 전과 후의 차이로 "새로 생긴 문제"를 가린다.</summary>
public sealed record CheckIssue(string Kind, string Subject, string Message, bool Blocking);

public sealed record CheckReport(RecipeCheckSummary? Summary, string Text, string? Error);

/// <summary>레시피 점검. 판정은 전부 Core가 하고 여기서는 부르기와 분류만 한다.</summary>
public sealed class CheckRunner(Library library)
{
    /// <summary>점검은 같은 레시피면 같은 결과가 나와야 하므로 시드를 고정한다.</summary>
    public const int Seed = 12345;
    private const int QuickSampleLines = 500;

    /// <param name="deep">조합 빠듯함·안 나오는 항목까지(표본을 뽑아 재므로 느리다). 둘 다 막지 않는 경고다.</param>
    public IReadOnlyList<CheckIssue> Issues(Recipe recipe, IReadOnlyDictionary<string, Pool> pools, LibrarySnapshot lib, bool deep = false)
    {
        var issues = new List<CheckIssue>();
        bool generatable = true;
        try { WildcardGenerator.Validate(recipe, pools); }
        catch (GenerationValidationException ex)
        {
            generatable = false;
            issues.Add(new CheckIssue("생성 불가", ex.Message, ex.Message, true));
        }

        // 훅은 넣지 않는다: 훅의 문제는 레시피를 고쳐서 생긴 문제가 아니다.
        foreach (var v in RecipeValidator.Validate(recipe, pools, library.Tags, Suggest, hooks: null, lib.Requires, lib.Conflicts))
            issues.Add(new CheckIssue(v.Rule.ToString(), v.Subject, v.Message, v.Rule is not (ValidationRule.AnchorlessPhrase or ValidationRule.UnusedMarker)));

        foreach (var c in lib.Conflicts.AnalyzeRecipe(SlotSpec.FromSlots(recipe.Slots, pools)).Where(c => c.Severity == ConflictSeverity.Definite))
            issues.Add(new CheckIssue("항상 모순", $"{c.Label}|{string.Join(",", c.Tags.Order(StringComparer.Ordinal))}", $"항상 모순 '{c.Label}': {string.Join(" + ", c.Tags)}", true));

        if (deep && generatable)
        {
            var profile = RecipeProfiler.Measure(recipe, pools, Options(lib), lib.Conflicts, TagInfo(lib));
            if (profile.IsTight)
                issues.Add(new CheckIssue("조합 빠듯", "", $"{profile.RequestedLines}줄을 서로 다른 줄로 채우기 빠듯합니다(중복 {profile.DuplicateLines}줄, 줄당 재추첨 {profile.AverageRetries:0.0}회).", false));
            var rate = PickRateReport.Run(recipe, pools, Options(lib) with { LineCount = RecipeProfiler.DefaultSampleLines, AvoidDuplicateLines = false, StopWhenExhausted = false },
                lib.Conflicts, TagInfo(lib), nominalDraws: 20_000);
            foreach (var r in rate.Rows.Where(r => r.NominalPercent >= 1 && r.ObservedPercent == 0))
                issues.Add(new CheckIssue("안 나옴", $"{r.SlotLabel}/{r.Item}", $"한 번도 안 나옴: {r.SlotLabel} / {r.Item} (명목 {r.NominalPercent:0.0}%)", false));
        }
        return issues;
    }

    public CheckReport Report(Recipe recipe, IReadOnlyDictionary<string, Pool> pools, LibrarySnapshot lib, bool deep)
    {
        try
        {
            var (summary, text) = deep
                ? RecipeCheckReport.Build(recipe, pools, Options(lib), lib.Conflicts, library.Tags, lib.Requires, lib.Hooks, Suggest, true,
                    il: library.Counter(ModelKind.IL), anima: library.Counter(ModelKind.Anima))
                : RecipeCheckReport.Build(recipe, pools, Options(lib), lib.Conflicts, library.Tags, lib.Requires, lib.Hooks, Suggest, false, QuickSampleLines,
                    library.Counter(ModelKind.IL), library.Counter(ModelKind.Anima));
            return new CheckReport(summary, text, null);
        }
        catch (GenerationValidationException ex)
        {
            return new CheckReport(null, "생성 불가: " + ex.Message, ex.Message);
        }
    }

    public PickRateSummary PickRates(Recipe recipe, IReadOnlyDictionary<string, Pool> pools, LibrarySnapshot lib, int lines)
    {
        try { return PickRateReport.Run(WithHooks(recipe, pools, lib), pools, Options(lib) with { LineCount = lines, StopWhenExhausted = false }, lib.Conflicts, TagInfo(lib)); }
        catch (GenerationValidationException ex) { throw new ToolError("생성할 수 없는 레시피입니다: " + ex.Message); }
    }

    public RecipeProfile Profile(Recipe recipe, IReadOnlyDictionary<string, Pool> pools, LibrarySnapshot lib)
    {
        try
        {
            return RecipeProfiler.Measure(recipe, pools, Options(lib), lib.Conflicts, TagInfo(lib),
                alsoMeasure: [library.Counter(ModelKind.IL), library.Counter(ModelKind.Anima)]);
        }
        catch (GenerationValidationException ex) { throw new ToolError("생성할 수 없는 레시피입니다: " + ex.Message); }
    }

    /// <summary>켜진 훅을 끼운 복사본. 원본 레시피는 바꾸지 않는다.</summary>
    public static Recipe WithHooks(Recipe recipe, IReadOnlyDictionary<string, Pool> pools, LibrarySnapshot lib)
    {
        var copy = RecipeCopy.Of(recipe);
        HookApplier.Apply(copy, lib.Hooks, pools);
        return copy;
    }

    /// <summary>빈도 가중이나 자동 정렬을 쓸 때만 태그 사전을 읽는다(나머지는 결과에 영향이 없다).</summary>
    public ITagLookup? TagInfo(LibrarySnapshot lib) =>
        lib.Settings.Options.Sampling == SamplingMode.Weighted || lib.Settings.Options.AutoOrderTags ? library.Tags : null;

    private static GenerationOptions Options(LibrarySnapshot lib) => lib.Settings.Options with { LineCount = lib.Settings.LineCount, Seed = Seed };

    private IReadOnlyList<string> Suggest(string tag) => new TagAdvisor(library.Tags).Suggest(tag, 3);
}
