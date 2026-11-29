using System.Text.Json;
using DanbooruTagGen.Core.Generation;
using DanbooruTagGen.Core.Models;
using DanbooruTagGen.Core.Persistence;

namespace DanbooruTagGen.Mcp.Services;

/// <summary>지울 것과 그 영향. Payload·State는 확인 번호가 같은 대상·같은 내용에만 통하게 하는 값이다.</summary>
public sealed record RemovalPlan(IReadOnlyList<FileChange> Changes, string Payload, string State, string Description);

public sealed class Remover(McpPaths paths, Library library, Publisher publisher, Trash trash, WorkLog work)
{
    /// <summary>앱이 자동으로 지우는 최대 개수(MainViewModel.MaxAutoRemovals). 넘으면 앱이 보류하고 사용자 확인을 받는다.</summary>
    private const int AppAutoRemovalLimit = 3;

    public RemovalPlan Plan(IReadOnlyList<string> recipeQueries, IReadOnlyList<string> poolQueries)
    {
        if (recipeQueries.Count + poolQueries.Count == 0) throw new ToolError("지울 레시피나 풀을 주세요.");
        var lib = library.Get();
        var recipes = recipeQueries.Select(library.Find).DistinctBy(e => e.Recipe.Id).OrderBy(e => e.Recipe.Id, StringComparer.Ordinal).ToList();
        if (recipes.FirstOrDefault(r => r.Path is null) is { } app) throw new ToolError($"{app.Recipe.Id}는 앱 안에서만 만든 레시피입니다. 앱에서 지워 주세요.");
        var pools = poolQueries.Select(library.FindPool).DistinctBy(p => p.Id).OrderBy(p => p.Id, StringComparer.Ordinal).ToList();
        if (pools.FirstOrDefault(p => !lib.BundledPoolIds.Contains(p.Id)) is { } appPool) throw new ToolError($"{appPool.Name}은 앱 안에서만 만든 풀입니다. 앱에서 지워 주세요.");
        var going = recipes.Select(r => r.Recipe.Id).ToHashSet();
        foreach (var pool in pools) RequireUnused(pool, lib, going);

        var changes = recipes.Select(r => new FileChange(FileChange.Recipe, r.Recipe.Id, Rel(r.Path!), File.ReadAllText(r.Path!), null)).ToList();
        if (pools.Count > 0)
        {
            var text = File.ReadAllText(paths.PoolsFile);
            var doc = PoolsDoc.Load(text);
            foreach (var p in pools) doc.Remove(p.Id);
            changes.Add(new FileChange(FileChange.Pools, "pools.json", FileChange.PoolsPath, text, doc.ToText()));
        }
        var payload = string.Join(",", recipes.Select(r => r.Recipe.Id).Concat(pools.Select(p => p.Id)));
        return new RemovalPlan(changes, payload, RecipeDoc.HashOf(string.Join("\n", changes.Select(c => c.Before))), Describe(recipes, pools, lib, going));
    }

    /// <summary>반환: 배치 id.</summary>
    public string Apply(RemovalPlan plan)
    {
        var batch = publisher.Apply("delete", plan.Changes, work.Current?.Id);
        foreach (var id in plan.Payload.Split(',')) work.Touch(id);
        return batch;
    }

    public IReadOnlyList<TrashItem> Trashed() => trash.List();

    public TrashItem Restore(string query)
    {
        var item = trash.List().FirstOrDefault(t => Same(t.RecipeId, query) || Same(t.RecipeId, "preset-r-" + query))
            ?? throw new ToolError($"휴지통에 '{query}'가 없습니다. restore를 인자 없이 불러 목록을 보세요.");
        var lib = library.Get();
        if (lib.Recipes.Any(r => r.Path != null && r.Recipe.Id == item.RecipeId) || File.Exists(Path.Combine(paths.DataDir, item.RelPath)))
            throw new ToolError($"{item.RecipeId}가 이미 있습니다.");
        var text = File.ReadAllText(item.File);
        foreach (var slot in RecipeDoc.Load(text).ToRecipe().Slots)
            foreach (var id in RecipeText.PoolIds(slot)) SlotRules.PoolExists(id, slot.Label, lib.Pools, lib.BundledPoolIds);
        publisher.Apply("restore", [new FileChange(FileChange.Recipe, item.RecipeId, item.RelPath, null, text)], work.Current?.Id);
        trash.Remove(item.Batch, item.RelPath);
        work.Touch(item.RecipeId);
        return item;
    }

    private static void RequireUnused(Pool pool, LibrarySnapshot lib, HashSet<string> going)
    {
        var users = lib.Recipes.Select(r => r.Recipe).Where(r => !going.Contains(r.Id) && r.Slots.Any(s => RecipeText.PoolIds(s).Contains(pool.Id))).ToList();
        if (users.Count > 0)
            throw new ToolError($"풀 {pool.Name}({pool.Id})을 레시피 {users.Count}개가 쓰고 있어 지울 수 없습니다: {string.Join(", ", users.Take(10).Select(u => u.Id))}");
        if (lib.AllHooks.FirstOrDefault(h => h.PoolId == pool.Id) is { } hook)
            throw new ToolError($"풀 {pool.Name}({pool.Id})을 앱의 생성 훅 '{hook.Name}'이 쓰고 있어 지울 수 없습니다.");
    }

    private string Describe(List<RecipeEntry> recipes, List<Pool> pools, LibrarySnapshot lib, HashSet<string> going)
    {
        var lines = new List<string> { $"지울 것: 레시피 {recipes.Count}개 · 풀 {pools.Count}개" };
        lines.AddRange(recipes.Select(r => $"  {r.Recipe.Id}  {r.Recipe.Name}"));
        lines.AddRange(pools.Select(p => $"  풀 {p.Name}({p.Id})"));
        var (presets, warning) = BatchPresets();
        if (warning != null) lines.Add(warning);
        foreach (var p in presets.Where(p => p.Entries.Any(e => going.Contains(e.RecipeId))))
            lines.Add($"앱 일괄 생성 묶음 '{p.Name}'에 들어 있음");
        var orphans = recipes.SelectMany(r => r.Recipe.Slots).SelectMany(RecipeText.PoolIds).Distinct()
            .Where(id => lib.BundledPoolIds.Contains(id) && pools.All(p => p.Id != id))
            .Where(id => !lib.Recipes.Any(r => !going.Contains(r.Recipe.Id) && r.Recipe.Slots.Any(s => RecipeText.PoolIds(s).Contains(id)))).ToList();
        foreach (var id in orphans) lines.Add($"이 레시피만 쓰던 풀: {RecipeText.PoolName(id, lib.Pools)} — 같이 지우지 않습니다");
        var markers = recipes.SelectMany(r => r.Recipe.Slots).SelectMany(RecipeText.Inline).SelectMany(TagKey.Split).Where(f => f.IsImplied && lib.Conflicts.IsMember(f.Key)).Select(f => f.Key).Distinct().ToList();
        if (markers.Count > 0) lines.Add($"모순 규칙에 이 레시피의 표식이 남습니다: {string.Join(", ", markers.Take(8))}");
        if (recipes.Count + pools.Count > AppAutoRemovalLimit) lines.Add($"{AppAutoRemovalLimit}개를 넘어 앱이 자동 제거를 보류합니다. 앱에서 ⟳ 프리셋 갱신을 눌러야 앱 목록에서 사라집니다.");
        lines.Add("지운 레시피는 휴지통에 남고 restore나 undo로 되돌릴 수 있습니다.");
        return string.Join("\n", lines);
    }

    private (IReadOnlyList<BatchSelectionPreset> Presets, string? Warning) BatchPresets()
    {
        try { return (JsonStore.LoadStrict(paths.AppFile("batch-presets.json"), new List<BatchSelectionPreset>()), null); }
        catch (InvalidDataException ex) { return ([], $"⚠ 앱의 batch-presets.json을 읽지 못해 묶음 참조는 확인하지 못했습니다 — {ex.Message}"); }
    }

    private string Rel(string path) => Path.GetRelativePath(paths.DataDir, path).Replace('\\', '/');
    private static bool Same(string a, string b) => string.Equals(a, b, StringComparison.OrdinalIgnoreCase);
}
