using System.ComponentModel;
using System.Text;
using System.Text.RegularExpressions;
using DanbooruTagGen.Core.Generation;
using DanbooruTagGen.Core.Models;
using DanbooruTagGen.Core.Tags;
using DanbooruTagGen.Mcp.Services;
using ModelContextProtocol.Server;

namespace DanbooruTagGen.Mcp.Tools;

[McpServerToolType]
public sealed partial class FindTools(Library library, Reply reply)
{
    [McpServerTool(Name = "recipe_search", ReadOnly = true), Description("레시피(컨셉) 찾기. 이름·카테고리·라벨·슬롯 라벨·태그(풀 포함)·한국어 별칭을 낱말로. 여러 낱말은 모두 맞는 것만, 띄어쓴 태그는 따옴표로 묶는다.")]
    public string RecipeSearch(string query, [Description("최대 개수")] int limit = 20)
    {
        var lib = library.Get();
        var words = Words(query);
        if (words.Count == 0) throw new ToolError("찾을 낱말을 주세요.");
        // 태그 사전은 한국어 낱말이 있을 때만, 호출당 한 번만 꺼낸다(꺼낼 때마다 파일 상태를 확인한다).
        var tags = words.Any(w => w.Any(c => c > 0x7F)) ? library.Tags : null;
        var found = lib.Recipes.Where(r =>
        {
            var keys = new Lazy<HashSet<string>>(() => RecipeText.Keys(r.Recipe, lib.Pools));
            return words.All(w => Matches(r.Recipe, keys, w, tags));
        }).ToList();
        var lines = found.Take(limit).Select(r => $"{r.Recipe.Id}  {r.Recipe.Name} · {r.Recipe.Category}{(r.Origin == RecipeOrigin.AppOnly ? " · 앱 전용" : "")}");
        return reply.Build("recipe_search", With(lib.Warning, $"{found.Count}개{(found.Count > limit ? $" (앞 {limit}개)" : "")}\n" + string.Join("\n", lines)));
    }

    [McpServerTool(Name = "recipe_get", ReadOnly = true), Description("레시피 내용: 해시, 슬롯 번호·종류·라벨·태그·풀. 여러 개를 한 번에. 고치기 전에 부른다.")]
    public string RecipeGet([Description("id, 짧은 id(n560), 이름 일부")] string[] ids, bool detail = false)
    {
        var lib = library.Get();
        var sb = new StringBuilder();
        foreach (var e in ids.Select(library.Find).DistinctBy(e => e.Recipe.Id))
        {
            var r = e.Recipe;
            sb.AppendLine($"{r.Id}  {r.Name}");
            sb.AppendLine($"카테고리 {r.Category} · 라벨 {string.Join(", ", r.Labels)} · 기본 {r.DefaultLineCount}줄 · 해시 {e.Hash}{(e.Origin == RecipeOrigin.AppOnly ? " · 앱 전용(읽기만)" : "")}");
            for (int i = 0; i < r.Slots.Count; i++) sb.AppendLine(RecipeText.SlotLine(i, r.Slots[i], lib.Pools));
            sb.AppendLine();
        }
        return reply.Build("recipe_get", With(lib.Warning, sb.ToString()), detail);
    }

    [McpServerTool(Name = "recipe_compare", ReadOnly = true), Description("두 레시피의 슬롯 차이(추가·삭제·바뀐 태그).")]
    public string RecipeCompare(string a, string b)
    {
        var lib = library.Get();
        Recipe x = library.Find(a).Recipe, y = library.Find(b).Recipe;
        var diff = RecipeDiff.Slots(x, y, lib.Pools);
        return reply.Build("recipe_compare", $"{x.Id} {x.Name} → {y.Id} {y.Name}\n" + (diff.Count == 0 ? "슬롯 차이 없음" : string.Join("\n", diff)));
    }

    [McpServerTool(Name = "recipe_similar", ReadOnly = true), Description("태그가 겹치는 레시피. 드문 태그를 공유할수록 위. 새 컨셉이 기존 팩과 겹치는지 볼 때.")]
    public string RecipeSimilar(string id, int limit = 5)
    {
        var lib = library.Get();
        var self = library.Find(id).Recipe;
        var keys = lib.Recipes.ToDictionary(r => r.Recipe.Id, r => RecipeText.Keys(r.Recipe, lib.Pools));
        var documents = keys.Values.SelectMany(k => k).GroupBy(k => k).ToDictionary(g => g.Key, g => g.Count());
        double Idf(string k) => Math.Log((1.0 + keys.Count) / documents[k]);
        var mine = keys[self.Id];
        var ranked = lib.Recipes.Where(r => r.Recipe.Id != self.Id).Select(r =>
            {
                var theirs = keys[r.Recipe.Id];
                var shared = mine.Where(theirs.Contains).ToList();
                double union = mine.Union(theirs).Sum(Idf);
                return (Entry: r, Score: union == 0 ? 0 : shared.Sum(Idf) / union, Shared: shared.OrderByDescending(Idf).Take(6).ToList());
            })
            .Where(x => x.Score > 0).OrderByDescending(x => x.Score).Take(limit)
            .Select(x => $"{x.Score:P0}  {x.Entry.Recipe.Id}  {x.Entry.Recipe.Name} — {string.Join(", ", x.Shared)}");
        return reply.Build("recipe_similar", $"{self.Name}와 겹치는 레시피(드문 태그부터)\n" + string.Join("\n", ranked));
    }

    [McpServerTool(Name = "pool_search", ReadOnly = true), Description("공용 풀 찾기. 이름이나 후보 태그로.")]
    public string PoolSearch(string query)
    {
        var lib = library.Get();
        var words = Words(query);
        var found = lib.Pools.Values.Where(p => words.All(w => Has(p.Name, w) || Same(p.Id, w) || p.Candidates.Any(c => TagKey.Keys(c).Contains(TagKey.Normalize(w)))));
        var lines = found.Select(p => $"{p.Id}  {p.Name} · 후보 {p.Candidates.Count}개 · 레시피 {UsersOf(p.Id, lib).Count}개{(lib.BundledPoolIds.Contains(p.Id) ? "" : " · 앱 전용")}").ToList();
        return reply.Build("pool_search", With(lib.Warning, $"{lines.Count}개\n" + string.Join("\n", lines)));
    }

    [McpServerTool(Name = "pool_get", ReadOnly = true), Description("풀의 후보 전체. 여러 개를 한 번에.")]
    public string PoolGet(string[] ids, bool detail = false)
    {
        var lib = library.Get();
        var body = string.Join("\n\n", ids.Select(library.FindPool).DistinctBy(p => p.Id).Select(p =>
            $"{p.Id}  {p.Name} · 후보 {p.Candidates.Count}개 · 레시피 {UsersOf(p.Id, lib).Count}개{(lib.BundledPoolIds.Contains(p.Id) ? "" : " · 앱 전용(읽기만)")}\n{string.Join(", ", p.Candidates)}"));
        return reply.Build("pool_get", With(lib.Warning, body), detail);
    }

    [McpServerTool(Name = "usage", ReadOnly = true), Description("태그나 풀이 어디에 쓰이는지(레시피·슬롯·풀). implies 표식도 찾는다. 고치거나 지우기 전에 부른다.")]
    public string Usage(string[]? tags = null, string[]? poolIds = null)
    {
        if (tags is not { Length: > 0 } && poolIds is not { Length: > 0 }) throw new ToolError("tags나 poolIds를 주세요.");
        var lib = library.Get();
        var sb = new StringBuilder();
        foreach (var tag in tags ?? [])
        {
            var key = TagKey.KeyOf(tag);
            var pools = lib.Pools.Values.Where(p => p.Candidates.Any(c => TagKey.Keys(c).Contains(key))).ToList();
            var poolSet = pools.Select(p => p.Id).ToHashSet();
            var hits = new List<string>();
            foreach (var r in lib.Recipes.Select(e => e.Recipe))
            {
                var places = r.Slots.Select((s, i) => (Slot: s, Index: i, Where: Where(s, key, poolSet))).Where(x => x.Where != null)
                    .Select(x => $"[{x.Index}] {x.Slot.Label}{x.Where}").ToList();
                if (places.Count > 0) hits.Add($"  {r.Id}  {r.Name} — {string.Join(" · ", places)}");
            }
            sb.AppendLine($"{key}: 레시피 {hits.Count}개 · 풀 {pools.Count}개");
            foreach (var p in pools) sb.AppendLine($"  풀 {p.Name}({p.Id})");
            foreach (var h in hits) sb.AppendLine(h);
        }
        foreach (var query in poolIds ?? [])
        {
            var pool = library.FindPool(query);
            var users = UsersOf(pool.Id, lib);
            sb.AppendLine($"{pool.Name}({pool.Id}): 레시피 {users.Count}개");
            foreach (var u in users) sb.AppendLine($"  {u.Id}  {u.Name}");
        }
        return reply.Build("usage", With(lib.Warning, sb.ToString()));
    }

    internal static List<Recipe> UsersOf(string poolId, LibrarySnapshot lib) =>
        lib.Recipes.Select(r => r.Recipe).Where(r => r.Slots.Any(s => RecipeText.PoolIds(s).Contains(poolId))).ToList();

    private static string? Where(Slot slot, string key, HashSet<string> pools)
    {
        var fragments = RecipeText.Inline(slot).SelectMany(TagKey.Split).Where(f => f.Key == key).ToList();
        if (fragments.Count > 0) return fragments.All(f => f.IsImplied) ? "(표식)" : "";
        return RecipeText.PoolIds(slot).Any(pools.Contains) ? "(풀)" : null;
    }

    private static bool Matches(Recipe r, Lazy<HashSet<string>> keys, string word, TagDatabase? tags)
    {
        if (Has(r.Id, word) || Has(r.Name, word) || Has(r.Category, word) || r.Labels.Any(l => Has(l, word)) || r.Slots.Any(s => Has(s.Label, word))
            || r.Slots.OfType<AlternativeSlot>().Any(a => a.Groups.Any(g => Has(g.Label, word)))) return true;
        if (keys.Value.Contains(TagKey.Normalize(word))) return true;
        // 한국어 낱말이면 그 별칭을 가진 태그를 쓰는지 본다.
        return tags != null && word.Any(c => c > 0x7F) && keys.Value.Any(k => tags.Lookup(k)?.Aliases.Contains(word, StringComparer.OrdinalIgnoreCase) == true);
    }

    /// <summary>낱말로 나눈다. 따옴표로 묶은 것은 한 낱말.</summary>
    private static List<string> Words(string query) =>
        WordPattern().Matches(query).Select(m => m.Groups[1].Success ? m.Groups[1].Value : m.Value).Where(w => w.Trim().Length > 0).ToList();

    private static bool Has(string text, string word) => text.Contains(word, StringComparison.OrdinalIgnoreCase);
    private static bool Same(string a, string b) => string.Equals(a, b, StringComparison.OrdinalIgnoreCase);
    private static string With(string? warning, string body) => warning is null ? body : warning + "\n" + body;

    [GeneratedRegex("\"([^\"]*)\"|\\S+")] private static partial Regex WordPattern();
}
