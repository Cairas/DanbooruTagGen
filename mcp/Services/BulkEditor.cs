using System.ComponentModel;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using DanbooruTagGen.Core.Generation;
using DanbooruTagGen.Core.Models;

namespace DanbooruTagGen.Mcp.Services;

/// <summary>여러 레시피에 한 번에 하는 변경.</summary>
public sealed record BulkOp
{
    [Description("replace_tag, remove_tag, replace_pool, set_category, rename")] public string Op { get; init; } = "";
    [Description("replace_tag·remove_tag: 태그, rename: 이름에서 바꿀 글")] public string? From { get; init; }
    public string? To { get; init; }
    [Description("replace_pool: 바꿀 풀")] public string? PoolId { get; init; }
    [Description("replace_pool: 새 풀")] public string? ToPoolId { get; init; }
    public string? Category { get; init; }
}

public sealed record BulkPlan(IReadOnlyList<FileChange> Changes, string Payload, string State, string Description);

/// <summary>일괄 변경의 계획. 하나라도 새 문제가 생기면 전체를 막는다.</summary>
public sealed partial class BulkEditor(McpPaths paths, Library library, CheckRunner checks, DraftGate gate)
{
    public BulkPlan Plan(BulkOp op, IReadOnlyList<string>? recipeQueries, bool includePools)
    {
        var lib = library.Get();
        var entries = Targets(op, recipeQueries, lib);
        var context = new Context(op, lib, library.FindPool);

        var changes = new List<FileChange>();
        var edited = new List<(RecipeEntry Entry, Recipe After)>();
        foreach (var e in entries)
        {
            var text = File.ReadAllText(e.Path!);
            if (RecipeDoc.HashOf(text) != e.Hash) throw new ToolError($"{e.Recipe.Id}가 방금 바뀌었습니다. 다시 시도해 주세요.");
            var doc = RecipeDoc.Load(text);
            if (!context.EditRecipe(doc)) continue;
            changes.Add(new FileChange(FileChange.Recipe, e.Recipe.Id, Path.GetRelativePath(paths.DataDir, e.Path!).Replace('\\', '/'), text, doc.ToText()));
            edited.Add((e, doc.ToRecipe()));
        }

        var pools = new Dictionary<string, Pool>(lib.Pools, StringComparer.Ordinal);
        var changedPools = new List<string>();
        if (includePools && op.Op is ("replace_tag" or "remove_tag"))
        {
            var text = File.ReadAllText(paths.PoolsFile);
            var doc = PoolsDoc.Load(text);
            foreach (var id in lib.BundledPoolIds.Order(StringComparer.Ordinal))
            {
                if (doc.Pool(id) is not { } node || !context.EditPool(node)) continue;
                changedPools.Add(id);
                pools[id] = node.Deserialize<Pool>(Core.Persistence.JsonStore.Options)!;
            }
            if (changedPools.Count > 0) changes.Add(new FileChange(FileChange.Pools, "pools.json", FileChange.PoolsPath, text, doc.ToText()));
        }

        if (context.Blocked.Count > 0) throw new ToolError($"막는 문제 {context.Blocked.Count}건(아무것도 바꾸지 않음):\n" + string.Join("\n", context.Blocked.Take(20).Select(b => "  " + b)));
        if (changes.Count == 0) throw new ToolError("바뀔 것이 없습니다.");
        RequireNoNewProblems(edited, changedPools, pools, lib);

        var payload = RecipeDoc.HashOf(JsonSerializer.Serialize(op) + includePools + string.Join(",", changes.Select(c => c.Id)));
        return new BulkPlan(changes, payload, RecipeDoc.HashOf(string.Join("\n", changes.Select(c => c.Before))), Describe(edited, changedPools, pools, lib, context));
    }

    private List<RecipeEntry> Targets(BulkOp op, IReadOnlyList<string>? queries, LibrarySnapshot lib)
    {
        if (queries is not { Count: > 0 })
        {
            if (op.Op == "set_category") throw new ToolError("set_category는 recipeIds를 지정해야 합니다.");
            return lib.Recipes.Where(r => r.Path != null).ToList();
        }
        var found = queries.Select(library.Find).DistinctBy(e => e.Recipe.Id).ToList();
        if (found.FirstOrDefault(e => e.Path is null) is { } app) throw new ToolError($"{app.Recipe.Id}는 앱 안에서만 만든 레시피라 고치지 않습니다.");
        return found;
    }

    private void RequireNoNewProblems(List<(RecipeEntry Entry, Recipe After)> edited, List<string> changedPools, Dictionary<string, Pool> pools, LibrarySnapshot lib)
    {
        _ = library.Tags;   // 병렬로 들어가기 전에 한 번만 읽는다
        var none = new HashSet<string>();
        var problems = edited.AsParallel().SelectMany(x =>
                DraftGate.NewIssues(checks.Issues(x.Entry.Recipe, lib.Pools, lib), checks.Issues(x.After, pools, lib), none)
                    .Where(i => i.Blocking).Select(i => $"{x.Entry.Recipe.Id} {x.Entry.Recipe.Name}: {i.Message}"))
            .Concat(gate.PoolImpact(changedPools.ToHashSet(), pools, lib, null, none).Select(i => i.Message).AsParallel())
            .Concat(edited.Where(x => x.Entry.Recipe.Name != x.After.Name).Select(x => DraftGate.NameClash(x.After.Id, x.After.Name, lib))
                .OfType<CheckIssue>().Where(i => i.Blocking).Select(i => i.Message).ToList().AsParallel())
            .Distinct().Order(StringComparer.Ordinal).ToList();
        if (problems.Count > 0) throw new ToolError($"새 문제가 {problems.Count}건 생겨 막았습니다(아무것도 바꾸지 않음):\n" + string.Join("\n", problems.Take(20).Select(p => "  " + p)));
    }

    private static string Describe(List<(RecipeEntry Entry, Recipe After)> edited, List<string> changedPools, Dictionary<string, Pool> pools, LibrarySnapshot lib, Context context)
    {
        var sb = new StringBuilder($"레시피 {edited.Count}개 · 풀 {changedPools.Count}개가 바뀝니다\n");
        foreach (var (e, after) in edited.Take(12))
        {
            var lines = new List<string>();
            if (e.Recipe.Name != after.Name) lines.Add($"이름 {e.Recipe.Name} → {after.Name}");
            if (e.Recipe.Category != after.Category) lines.Add($"카테고리 {e.Recipe.Category} → {after.Category}");
            lines.AddRange(RecipeDiff.Slots(e.Recipe, after, pools));
            sb.AppendLine($"  {e.Recipe.Id}  {e.Recipe.Name}: {TextCut.Cut(string.Join(" · ", lines), 160)}");
        }
        if (edited.Count > 12) sb.AppendLine($"  … 외 {edited.Count - 12}개");
        foreach (var id in changedPools.Take(8))
            sb.AppendLine($"  풀 {lib.Pools[id].Name}: {string.Join(" ", lib.Pools[id].Candidates.Except(pools[id].Candidates).Select(t => "-" + t).Concat(pools[id].Candidates.Except(lib.Pools[id].Candidates).Select(t => "+" + t)))}");
        if (context.Markers > 0) sb.AppendLine($"implies 표식 {context.Markers}곳은 그대로 둡니다(모순 규칙과 묶여 있음).");
        return sb.ToString().TrimEnd();
    }

    /// <summary>조작 하나를 여러 문서에 적용하면서 막힌 이유와 남긴 표식 수를 모은다.</summary>
    private sealed class Context
    {
        private readonly BulkOp _op;
        private readonly string _fromKey = "";
        private readonly string _fromPool = "", _toPool = "";

        public Context(BulkOp op, LibrarySnapshot lib, Func<string, Pool> findPool)
        {
            _op = op;
            switch (op.Op)
            {
                case "replace_tag":
                    _fromKey = SingleTag(op.From, "from");
                    var to = SingleTag(op.To, "to");
                    if (to == _fromKey) throw new ToolError("from과 to가 같습니다.");
                    break;
                case "remove_tag":
                    _fromKey = SingleTag(op.From, "from");
                    break;
                case "replace_pool":
                    _fromPool = findPool(op.PoolId ?? "").Id;
                    _toPool = findPool(op.ToPoolId ?? "").Id;
                    SlotRules.PoolExists(_toPool, "replace_pool", lib.Pools, lib.BundledPoolIds);
                    break;
                case "set_category":
                    if (op.Category is null) throw new ToolError("category가 필요합니다.");
                    break;
                case "rename":
                    if (string.IsNullOrEmpty(op.From) || op.To is null) throw new ToolError("from과 to가 필요합니다.");
                    break;
                default:
                    throw new ToolError($"모르는 조작입니다: '{op.Op}' (replace_tag, remove_tag, replace_pool, set_category, rename)");
            }
        }

        public List<string> Blocked { get; } = [];
        public int Markers { get; private set; }

        public bool EditRecipe(RecipeDoc doc)
        {
            var id = doc.Root["id"]!.GetValue<string>();
            switch (_op.Op)
            {
                case "set_category":
                    if (doc.Root["category"]?.ToString() == _op.Category!.Trim()) return false;
                    doc.Root["category"] = _op.Category.Trim();
                    return true;
                case "rename":
                    var name = doc.Root["name"]!.GetValue<string>();
                    var renamed = name.Replace(_op.From!, _op.To!).Trim();
                    if (renamed == name) return false;
                    if (renamed.Length == 0) Blocked.Add($"{id}: 이름이 비게 됩니다.");
                    doc.Root["name"] = renamed;
                    return true;
            }
            bool changed = false;
            foreach (var slot in (doc.Root["slots"] as JsonArray ?? []).OfType<JsonObject>())
            {
                var label = $"{id} '{slot["label"]}'";
                if (_op.Op == "replace_pool") changed |= EditPools(slot);
                else if (slot["groups"] is JsonArray groups)
                    foreach (var g in groups.OfType<JsonObject>()) changed |= EditTags(g, "tags", $"{label} 그룹 '{g["label"]}'", mayBeEmpty: false);
                else changed |= EditTags(slot, "tags", label, mayBeEmpty: HasPool(slot));
            }
            return changed;
        }

        public bool EditPool(JsonObject pool) => EditTags(pool, "candidates", $"풀 '{pool["name"]}'", mayBeEmpty: false);

        private bool EditPools(JsonObject slot)
        {
            bool changed = false;
            if (slot["poolId"]?.ToString() == _fromPool)
            {
                slot["poolId"] = _toPool;
                changed = true;
            }
            if (slot["extraPoolIds"] is not JsonArray extra) return changed;
            var old = extra.Select(x => x!.ToString()).ToList();
            var now = old.Select(x => x == _fromPool ? _toPool : x).Distinct().Where(x => x != slot["poolId"]?.ToString()).ToList();
            if (old.Contains(_fromPool) || changed && !old.SequenceEqual(now))
            {
                slot["extraPoolIds"] = new JsonArray(now.Select(x => (JsonNode?)JsonValue.Create(x)).ToArray());
                changed = true;
            }
            return changed;
        }

        private bool EditTags(JsonObject owner, string field, string where, bool mayBeEmpty)
        {
            if (owner[field] is not JsonArray list) return false;
            var old = list.Select(n => n!.GetValue<string>()).ToList();
            var now = new List<string>();
            bool changed = false;
            foreach (var raw in old)
            {
                Markers += TagKey.Split(raw).Count(f => f.IsImplied && f.Key == _fromKey);
                var next = Transform(raw, where);
                changed |= next != raw;
                if (next.Length > 0 && (next == raw || !old.Contains(next) && !now.Contains(next))) now.Add(next);
            }
            if (!changed) return false;
            if (now.Count == 0 && !mayBeEmpty) Blocked.Add($"{where}이(가) 비게 됩니다.");
            // 바뀐 칸만 갈아 끼운다(다른 항목의 글자는 그대로).
            owner[field] = new JsonArray(now.Select(x => (JsonNode?)JsonValue.Create(x)).ToArray());
            return true;
        }

        /// <summary>후보 문자열 하나. 추첨 배율·가중치·묶음을 지키면서 그 태그 조각만 바꾼다. 빈 문자열이면 지움.</summary>
        private string Transform(string raw, string where)
        {
            if (!TagKey.Split(raw).Any(f => !f.IsImplied && !f.IsPhrase && f.Key == _fromKey)) return raw;
            var prefix = PickWeight().Match(raw).Value;
            var pieces = TagKey.SplitList(raw[prefix.Length..]).ToList();
            var result = new List<string>();
            foreach (var piece in pieces)
            {
                if (TagKey.KeyOf(piece) != _fromKey) result.Add(piece);
                else if (_op.Op == "replace_tag") result.Add(Swap(piece));
            }
            if (result.Count > 0 && result.All(p => p.StartsWith(TagKey.ImpliesPrefix, StringComparison.OrdinalIgnoreCase)))
                Blocked.Add($"{where}: '{raw}'에 표식만 남습니다. 직접 정해 주세요.");
            return result.Count == 0 ? "" : prefix + string.Join(", ", result);
        }

        private string Swap(string piece)
        {
            var to = _op.To!.Trim();
            var m = Weighted().Match(piece);
            return m.Success && TagKey.KeyOf(m.Groups["body"].Value) == _fromKey ? $"({to}:{m.Groups["weight"].Value})" : to;
        }

        private static bool HasPool(JsonObject slot) => !string.IsNullOrEmpty(slot["poolId"]?.ToString()) || slot["extraPoolIds"] is JsonArray { Count: > 0 };

        private static string SingleTag(string? text, string what)
        {
            var t = text?.Trim() ?? "";
            if (t.Length == 0) throw new ToolError($"{what}이 비었습니다.");
            var fragments = TagKey.Split(t);
            if (fragments.Count != 1 || fragments[0].IsPhrase || fragments[0].IsImplied || fragments[0].Text != t)
                throw new ToolError($"{what}은 태그 하나여야 합니다(가중치·쉼표·자연어 없이): '{t}'");
            return fragments[0].Key;
        }
    }

    [GeneratedRegex(@"^\s*\d+::\s*")] private static partial Regex PickWeight();
    [GeneratedRegex(@"^\((?<body>.+):(?<weight>[^:()]+)\)$")] private static partial Regex Weighted();
}
