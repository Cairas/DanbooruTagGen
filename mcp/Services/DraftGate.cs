using System.Collections.Concurrent;
using DanbooruTagGen.Core.Generation;
using DanbooruTagGen.Core.Models;

namespace DanbooruTagGen.Mcp.Services;

/// <summary>초안을 반영해도 되는지. 원래 있던 문제는 막지 않고 이번에 새로 생긴 문제만 막는다 —
/// 옛 팩의 오래된 문제 때문에 작은 수정도 못 하면 서버를 우회하게 된다.</summary>
public sealed class DraftGate(Library library, CheckRunner checks)
{
    /// <summary>초안 때문에 새로 생긴 문제. 풀을 고쳤으면 그 풀을 쓰는 다른 레시피에 새로 생긴 것도 담는다.</summary>
    public IReadOnlyList<CheckIssue> Evaluate(Draft draft, bool deep = false)
    {
        var lib = library.Get();
        var pools = draft.EffectivePools(lib.Pools);
        var recipe = draft.Doc.ToRecipe();
        var original = lib.Recipes.FirstOrDefault(r => r.Recipe.Id == draft.TargetId)?.Recipe;
        var declared = draft.NaturalPhrases.ToHashSet(StringComparer.Ordinal);

        var result = NewIssues(original is null ? [] : checks.Issues(original, lib.Pools, lib), checks.Issues(recipe, pools, lib, deep), declared).ToList();
        result.AddRange(Phrases(draft, recipe, original, lib, declared));
        result.AddRange(OtherRecipes(draft, lib, pools, declared));
        if (original?.Name != recipe.Name && NameClash(recipe.Id, recipe.Name, lib) is { } clash) result.Add(clash);
        return result;
    }

    public void RequireReady(Draft draft)
    {
        if (!draft.IsChecked) throw new ToolError("지금 내용으로 점검하지 않았습니다. draft_check를 돌려 주세요.");
        if (!draft.IsSampled) throw new ToolError("지금 내용으로 샘플을 뽑지 않았습니다. draft_sample을 돌려 읽어 주세요.");
        if (Evaluate(draft).Where(i => i.Blocking).ToList() is { Count: > 0 } blocking)
            throw new ToolError($"막는 문제 {blocking.Count}건:\n" + string.Join("\n", blocking.Select(b => "  " + b.Message)));
    }

    /// <summary>풀을 바꿨을 때 다른 레시피에 새로 생기는 막는 문제.</summary>
    public IReadOnlyList<CheckIssue> PoolImpact(IReadOnlyCollection<string> poolIds, IReadOnlyDictionary<string, Pool> after, LibrarySnapshot lib, string? exceptId, IReadOnlySet<string> declared)
    {
        if (poolIds.Count == 0) return [];
        _ = library.Tags;   // 병렬로 들어가기 전에 한 번만 읽는다
        var found = new ConcurrentBag<CheckIssue>();
        Parallel.ForEach(lib.Recipes.Where(r => r.Recipe.Id != exceptId && r.Recipe.Slots.Any(s => RecipeText.PoolIds(s).Any(poolIds.Contains))), entry =>
        {
            foreach (var i in NewIssues(checks.Issues(entry.Recipe, lib.Pools, lib), checks.Issues(entry.Recipe, after, lib), declared).Where(i => i.Blocking))
                found.Add(i with { Message = $"{entry.Recipe.Id} {entry.Recipe.Name}: {i.Message}" });
        });
        return found.OrderBy(i => i.Message, StringComparer.Ordinal).ToList();
    }

    /// <summary>같은 이름의 다른 레시피. 앱은 id로 못 찾으면 이름으로 찾아 갈아 끼우므로, 앱에서 만든 레시피와 이름이 같으면 그것이 덮인다.</summary>
    public static CheckIssue? NameClash(string id, string name, LibrarySnapshot lib)
    {
        // 앱 쪽 레시피는 개인 영역이라 id를 보이지 않는다.
        if (lib.App.Recipes.Any(r => r.Id != id && r.Name == name))
            return new CheckIssue("이름 겹침", name, $"앱에서 만든 레시피와 이름이 같습니다: {name} — 반영하면 앱이 그것을 덮어씁니다. 다른 이름으로 하세요.", true);
        var same = lib.Recipes.Where(r => r.Recipe.Id != id && r.Recipe.Name == name).ToList();
        return same.Count > 0 ? new CheckIssue("이름 겹침", name, $"{same[0].Recipe.Id}와 이름이 같습니다: {name}", false) : null;
    }

    public static IEnumerable<CheckIssue> NewIssues(IEnumerable<CheckIssue> before, IEnumerable<CheckIssue> after, IReadOnlySet<string> declared)
    {
        var had = before.Select(i => (i.Kind, i.Subject)).ToHashSet();
        return after.Where(i => !had.Contains((i.Kind, i.Subject)))
            .Where(i => !(i.Kind == nameof(ValidationRule.UnknownTag) && declared.Contains(TagKey.KeyOf(i.Subject))));
    }

    /// <summary>새로 들어온 자연어 구절 중 선언하지 않은 것. 띄어쓴 실존 태그(long hair)는 밑줄로 고치라고 한다 —
    /// 공백이 있으면 검증이 태그로 보지 않아 오탈자도 그냥 지나간다.</summary>
    private IEnumerable<CheckIssue> Phrases(Draft draft, Recipe recipe, Recipe? original, LibrarySnapshot lib, HashSet<string> declared)
    {
        var old = PhraseKeys(original?.Slots.SelectMany(RecipeText.Inline) ?? []);
        var now = recipe.Slots.SelectMany(RecipeText.Inline).ToList();
        foreach (var change in draft.PoolChanges)
        {
            if (lib.Pools.TryGetValue(change.Id, out var pool)) old.UnionWith(PhraseKeys(pool.Candidates));
            now.AddRange(change.Pool.Candidates);
        }
        foreach (var f in now.SelectMany(TagKey.Split).Where(f => f.IsPhrase && !f.IsImplied).DistinctBy(f => f.Key))
        {
            if (old.Contains(f.Key) || declared.Contains(f.Key)) continue;
            yield return library.Tags.Lookup(f.Key) is { } tag
                ? new CheckIssue("띄어쓴 태그", f.Key, $"'{f.Text}'는 태그입니다. {tag.Name}로 쓰세요(정말 문장이면 nl에 적으세요).", true)
                : new CheckIssue("자연어 미선언", f.Key, $"자연어 '{TextCut.Cut(f.Text, 80)}'가 선언되지 않았습니다. 알맞은 태그가 없을 때만 draft_edit의 nl에 적으세요.", true);
        }
    }

    private static HashSet<string> PhraseKeys(IEnumerable<string> raws) =>
        raws.SelectMany(TagKey.Split).Where(f => f.IsPhrase && !f.IsImplied).Select(f => f.Key).ToHashSet(StringComparer.Ordinal);

    private IReadOnlyList<CheckIssue> OtherRecipes(Draft draft, LibrarySnapshot lib, IReadOnlyDictionary<string, Pool> pools, HashSet<string> declared) =>
        PoolImpact(draft.PoolChanges.Where(p => p.BaseHash != null).Select(p => p.Id).ToHashSet(), pools, lib, draft.TargetId, declared);
}
