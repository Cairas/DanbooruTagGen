using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using DanbooruTagGen.Core.Generation;
using DanbooruTagGen.Core.Models;
using DanbooruTagGen.Core.Persistence;
using DanbooruTagGen.Core.Tags;
using DanbooruTagGen.Core.Tokenization;

namespace DanbooruTagGen.Mcp.Services;

/// <summary>레시피의 출처. 번들은 data/presets의 파일, AppOnly는 앱 안에서 만들어 사용자 데이터에만 있는 것(읽기 전용).</summary>
public enum RecipeOrigin { Bundled, AppOnly }

/// <summary>레시피 하나. <see cref="Hash"/>는 <see cref="Recipe"/>를 읽어 낸 바로 그 글의 해시다 —
/// 따로 읽으면 그 사이에 바뀐 내용의 해시를 옛 내용에 붙여 덮어쓰기 보호가 뚫린다.</summary>
public sealed record RecipeEntry(Recipe Recipe, RecipeOrigin Origin, string? Path, string Hash);

public sealed record LibrarySnapshot(
    IReadOnlyList<RecipeEntry> Recipes,
    IReadOnlyDictionary<string, Pool> Pools,
    IReadOnlySet<string> BundledPoolIds,
    ConflictRules Conflicts,
    RequiresRules Requires,
    IReadOnlyList<GenerationHook> Hooks,
    IReadOnlyList<GenerationHook> AllHooks,
    AppSettings Settings,
    string? Warning,
    string PoolsText)
{
    /// <summary>pools.json에 적힌 풀 하나(모르는 필드까지 그대로). 없으면 null.</summary>
    public JsonObject? PoolNode(string id) => PoolsText.Length == 0 ? null : PoolsDoc.Load(PoolsText).Pool(id);
}

/// <summary>레시피·풀·규칙·설정을 읽어 메모리에 둔다. 파일이 바뀌면 다음 호출에서 다시 읽는다.
/// <para>프리셋이 깨져 있으면(쓰는 중 등) "없어짐"으로 보지 않고 마지막 정상본을 경고와 함께 준다.
/// 앱 파일은 관대한 로더(JsonStore.LoadOrDefault)를 쓰지 않는다 — 손상 시 .bak을 앱 폴더에 쓰기 때문이다.</para></summary>
public sealed class Library(McpPaths paths)
{
    private readonly Lock _gate = new();
    private LibrarySnapshot? _snapshot;
    private string _stamp = "";
    private ConflictRules? _conflicts;
    private string _conflictsStamp = "";
    private TagDatabase? _tags;
    private string _tagsStamp = "";

    public LibrarySnapshot Get()
    {
        lock (_gate)
        {
            var stamp = Stamp(Files());
            if (_snapshot != null && stamp == _stamp) return _snapshot;
            _snapshot = Load(_snapshot);
            _stamp = stamp;
            return _snapshot;
        }
    }

    /// <summary>태그 사전. 읽는 데 1초 안팎이라 처음 필요할 때만 읽는다.</summary>
    public TagDatabase Tags
    {
        get
        {
            lock (_gate)
            {
                var stamp = Stamp(paths.CsvFiles);
                if (_tags == null || stamp != _tagsStamp)
                {
                    _tags = TagDatabase.LoadFromFiles(paths.CsvFiles);
                    _tagsStamp = stamp;
                }
                return _tags;
            }
        }
    }

    public ITokenCounter Counter(ModelKind model) => TokenCounters.For(model, paths.TokenizersDir);

    /// <summary>id, 짧은 id(n560), 파일명, 이름, 이름 일부 순으로 찾는다. 여러 개가 맞으면 고르지 않고 후보를 알린다.</summary>
    public RecipeEntry Find(string query)
    {
        var all = Get().Recipes;
        var key = query.Trim();
        if (key.EndsWith(".json", StringComparison.OrdinalIgnoreCase)) key = key[..^5];
        var matches = FirstNonEmpty(
            () => all.Where(r => Same(r.Recipe.Id, key) || Same(r.Recipe.Id, "preset-r-" + key)),
            () => all.Where(r => Same(r.Recipe.Name, key)),
            () => key.Length == 0 ? [] : all.Where(r => r.Recipe.Name.Contains(key, StringComparison.OrdinalIgnoreCase)));
        return matches.Count switch
        {
            1 => matches[0],
            0 => throw new ToolError($"'{query}'에 맞는 레시피가 없습니다. recipe_search로 찾아 보세요."),
            _ => throw new ToolError($"'{query}'에 맞는 레시피가 {matches.Count}개입니다. id로 지정하세요:\n"
                                     + string.Join("\n", matches.Take(20).Select(m => $"  {m.Recipe.Id}  {m.Recipe.Name}"))),
        };
    }

    public Pool FindPool(string query)
    {
        var all = Get().Pools.Values;
        var key = query.Trim();
        var matches = FirstNonEmpty(
            () => all.Where(p => Same(p.Id, key)),
            () => all.Where(p => Same(p.Name, key)),
            () => key.Length == 0 ? [] : all.Where(p => p.Name.Contains(key, StringComparison.OrdinalIgnoreCase)));
        return matches.Count switch
        {
            1 => matches[0],
            0 => throw new ToolError($"'{query}'에 맞는 풀이 없습니다. pool_search로 찾아 보세요."),
            _ => throw new ToolError($"'{query}'에 맞는 풀이 {matches.Count}개입니다. id로 지정하세요:\n"
                                     + string.Join("\n", matches.Take(20).Select(p => $"  {p.Id}  {p.Name}"))),
        };
    }

    private static bool Same(string a, string b) => string.Equals(a, b, StringComparison.OrdinalIgnoreCase);

    private static List<T> FirstNonEmpty<T>(params Func<IEnumerable<T>>[] tries) =>
        tries.Select(t => t().ToList()).FirstOrDefault(l => l.Count > 0) ?? [];

    private IEnumerable<string> RecipeFiles() =>
        Directory.EnumerateFiles(paths.RecipesDir, "*.json", SearchOption.AllDirectories).OrderBy(p => p, StringComparer.OrdinalIgnoreCase);

    private IEnumerable<string> Files() => RecipeFiles().Concat(
    [
        paths.PoolsFile, paths.ConflictsFile, paths.RequiresFile,
        paths.AppFile("recipes.json"), paths.AppFile("pools.json"), paths.AppFile("hooks.json"), paths.AppFile("settings.json"),
    ]);

    private static string Stamp(IEnumerable<string> files)
    {
        var sb = new StringBuilder();
        foreach (var f in files)
        {
            var info = new FileInfo(f);
            sb.Append(f).Append('|');
            if (info.Exists) sb.Append(info.LastWriteTimeUtc.Ticks).Append('|').Append(info.Length);
            sb.Append('\n');
        }
        return sb.ToString();
    }

    private LibrarySnapshot Load(LibrarySnapshot? last)
    {
        var warnings = new List<string>();
        IReadOnlyList<RecipeEntry> bundled;
        List<Pool> bundledPools;
        var poolsText = "";
        try
        {
            bundled = LoadBundled();
            if (File.Exists(paths.PoolsFile)) poolsText = ReadText(paths.PoolsFile);
            bundledPools = poolsText.Length > 0 ? Parse<List<Pool>>(paths.PoolsFile, poolsText) : [];
        }
        catch (InvalidDataException ex)
        {
            if (last == null) throw new ToolError("프리셋을 읽을 수 없습니다 — " + ex.Message);
            warnings.Add($"⚠ 프리셋을 읽지 못해 마지막 정상본을 보여 줍니다 — {ex.Message}");
            bundled = last.Recipes.Where(r => r.Origin == RecipeOrigin.Bundled).ToList();
            bundledPools = last.BundledPoolIds.Select(id => last.Pools[id]).ToList();
            poolsText = last.PoolsText;
        }

        // 시딩 장부에 있는데 번들에 없는 것은 앱이 아직 안 치운, 이미 지운 번들 항목이다 — 사용자가 앱에서 만든 것이 아니다.
        var settings = LoadSettings(warnings);
        var ids = bundled.Select(r => r.Recipe.Id).ToHashSet(StringComparer.Ordinal);
        var recipes = bundled.ToList();
        foreach (var r in AppList<Recipe>("recipes.json", warnings))
            if (!settings.SeededIds.Contains(r.Id) && ids.Add(r.Id))
                recipes.Add(new RecipeEntry(r, RecipeOrigin.AppOnly, null, RecipeDoc.HashOf(JsonSerializer.Serialize(r, JsonStore.Options))));

        var pools = new Dictionary<string, Pool>(StringComparer.Ordinal);
        foreach (var p in bundledPools) pools[p.Id] = p;
        foreach (var p in AppList<Pool>("pools.json", warnings))
            if (!settings.SeededIds.Contains(p.Id)) pools.TryAdd(p.Id, p);

        var conflictsStamp = Stamp([paths.ConflictsFile]);
        if (_conflicts == null || conflictsStamp != _conflictsStamp)
        {
            _conflicts = ConflictRules.LoadFromFile(paths.ConflictsFile);
            _conflictsStamp = conflictsStamp;
        }

        var hooks = AppList<GenerationHook>("hooks.json", warnings);
        return new LibrarySnapshot(recipes, pools, bundledPools.Select(p => p.Id).ToHashSet(StringComparer.Ordinal), _conflicts,
            RequiresRules.LoadFromFileOrDefault(paths.RequiresFile),
            hooks.Where(h => h.IsEnabled).OrderBy(h => h.Order).ToList(), hooks,
            settings, warnings.Count == 0 ? null : string.Join("\n", warnings), poolsText);
    }

    private List<RecipeEntry> LoadBundled()
    {
        var list = new List<RecipeEntry>();
        var seen = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var file in RecipeFiles())
        {
            var text = ReadText(file);
            var recipe = Parse<Recipe>(file, text);
            if (string.IsNullOrWhiteSpace(recipe.Id)) throw new InvalidDataException($"{Path.GetFileName(file)}: id가 없습니다.");
            if (!seen.TryAdd(recipe.Id, file))
                throw new InvalidDataException($"id '{recipe.Id}'가 {Path.GetFileName(seen[recipe.Id])}와 {Path.GetFileName(file)}에 겹칩니다.");
            list.Add(new RecipeEntry(recipe, RecipeOrigin.Bundled, file, RecipeDoc.HashOf(text)));
        }
        return list;
    }

    private List<T> AppList<T>(string name, List<string> warnings)
    {
        var path = paths.AppFile(name);
        if (!File.Exists(path)) return [];
        try { return Parse<List<T>>(path, ReadText(path)); }
        catch (InvalidDataException ex)
        {
            warnings.Add($"⚠ 앱의 {name}을 읽지 못해 빼고 보여 줍니다 — {ex.Message}");
            return [];
        }
    }

    private AppSettings LoadSettings(List<string> warnings)
    {
        var path = paths.AppFile("settings.json");
        if (!File.Exists(path)) return AppSettings.Default;
        try { return AppSettings.Parse(ReadText(path)); }
        catch (Exception ex) when (ex is JsonException or InvalidDataException)
        {
            warnings.Add($"⚠ 앱의 settings.json을 읽지 못해 기본값을 씁니다 — {ex.Message}");
            return AppSettings.Default;
        }
    }

    private static T Parse<T>(string path, string text)
    {
        try
        {
            return JsonSerializer.Deserialize<T>(text, JsonStore.Options)
                   ?? throw new InvalidDataException($"{Path.GetFileName(path)}: 내용이 비어 있습니다.");
        }
        catch (Exception ex) when (ex is JsonException or NotSupportedException)
        {
            throw new InvalidDataException($"{Path.GetFileName(path)}: {ex.Message}", ex);
        }
    }

    /// <summary>앱이 막 쓰는 순간의 짧은 잠금은 기다린다.</summary>
    private static string ReadText(string path)
    {
        for (int attempt = 1; ; attempt++)
        {
            try
            {
                using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
                using var reader = new StreamReader(stream, Encoding.UTF8);
                return reader.ReadToEnd();
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                if (attempt >= 3) throw new InvalidDataException($"{Path.GetFileName(path)}: 읽을 수 없습니다 — {ex.Message}", ex);
                Thread.Sleep(80);
            }
        }
    }
}
