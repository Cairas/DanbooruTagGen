using System.Globalization;
using DanbooruTagGen.Core.Models;

namespace DanbooruTagGen.Core.Persistence;

/// <summary>지운 레시피나 풀 하나(둘 중 하나만 채운다).</summary>
public sealed class TrashItem
{
    public DateTime At { get; set; }
    public Recipe? Recipe { get; set; }
    public Pool? Pool { get; set; }
}

/// <summary>보관함의 항목. <see cref="HasWorkbenchFiles"/>: 작업대 기록(이미지 연결 · 썸네일)도 같이 들어 있는가.</summary>
public sealed record TrashEntry(string Folder, TrashItem Item, bool HasWorkbenchFiles)
{
    public string Name => Item.Recipe?.Name ?? Item.Pool?.Name ?? "";
    public string Id => Item.Recipe?.Id ?? Item.Pool?.Id ?? "";
    public bool IsRecipe => Item.Recipe is not null;
}

/// <summary>지운 레시피 · 풀 보관함: <c>{root}/{시각}_{번호}/item.json</c> + 레시피면 <c>workbench/</c>(meta · 썸네일).
/// <para>왜: 직접 만든 레시피와 풀은 지우면 끝이라, 되살리려면 그날 백업으로 전부를 되돌려야 했다.</para></summary>
public static class TrashStore
{
    /// <summary>이보다 오래된 것은 앱을 켤 때 지운다.</summary>
    public const int KeepDays = 30;

    private const string ItemFileName = "item.json";
    private const string WorkbenchFolder = "workbench";

    /// <summary>레시피를 보관한다. <paramref name="workbenchRoot"/>에 그 레시피의 부가 파일이 있으면 같이 복사한다(원본은 그대로 둔다).</summary>
    public static void Put(string root, Recipe recipe, string workbenchRoot, DateTime now)
    {
        var folder = NewFolder(root, now);
        WorkbenchStore.CopyFolder(WorkbenchStore.DirFor(workbenchRoot, recipe.Id), Path.Combine(folder, WorkbenchFolder));
        JsonStore.SaveAtomic(new TrashItem { At = now, Recipe = recipe }, Path.Combine(folder, ItemFileName));   // 마지막에 — 이 파일이 있어야 목록에 뜬다
    }

    public static void Put(string root, Pool pool, DateTime now) =>
        JsonStore.SaveAtomic(new TrashItem { At = now, Pool = pool }, Path.Combine(NewFolder(root, now), ItemFileName));

    /// <summary>보관함 목록, 최근에 지운 것부터. 읽을 수 없는 항목은 건너뛴다.</summary>
    public static IReadOnlyList<TrashEntry> List(string root)
    {
        if (!Directory.Exists(root)) return Array.Empty<TrashEntry>();
        var list = new List<TrashEntry>();
        foreach (var folder in Directory.EnumerateDirectories(root))
        {
            TrashItem? item;
            try { item = JsonStore.LoadStrict<TrashItem?>(Path.Combine(folder, ItemFileName), null); }
            catch (InvalidDataException) { continue; }
            if (item is { Recipe: not null } or { Pool: not null })
                list.Add(new TrashEntry(folder, item, Directory.Exists(Path.Combine(folder, WorkbenchFolder))));
        }
        return list.OrderByDescending(e => e.Item.At).ToList();
    }

    /// <summary>레시피의 작업대 부가 파일을 제자리에 되돌린다. 이미 있는 파일은 그대로 두고 빠진 것만 채운다.</summary>
    public static void RestoreWorkbenchFiles(TrashEntry entry, string workbenchRoot)
    {
        if (entry is { HasWorkbenchFiles: true, Item.Recipe: { } recipe })
            WorkbenchStore.CopyFolder(Path.Combine(entry.Folder, WorkbenchFolder), WorkbenchStore.DirFor(workbenchRoot, recipe.Id), keepExisting: true);
    }

    /// <summary>보관함에서 뺀다(되살린 뒤).</summary>
    public static void Remove(TrashEntry entry) => Directory.Delete(entry.Folder, recursive: true);

    /// <summary><see cref="KeepDays"/>일이 지난 것을 지운다. 폴더 이름의 시각으로 보므로 파일을 읽지 않는다. 반환: 지운 수.</summary>
    public static int Prune(string root, DateTime now)
    {
        if (!Directory.Exists(root)) return 0;
        int removed = 0;
        foreach (var folder in Directory.EnumerateDirectories(root).ToList())
        {
            var name = Path.GetFileName(folder);
            if (name.Length < StampFormat.Length || !DateTime.TryParseExact(name[..StampFormat.Length], StampFormat, CultureInfo.InvariantCulture, DateTimeStyles.None, out var at)
                || now - at < TimeSpan.FromDays(KeepDays)) continue;
            Directory.Delete(folder, recursive: true);
            removed++;
        }
        return removed;
    }

    private const string StampFormat = "yyyyMMdd-HHmmss";

    private static string NewFolder(string root, DateTime now)
    {
        var stamp = now.ToString(StampFormat, CultureInfo.InvariantCulture);
        for (int n = 1; ; n++)   // 한 번에 여러 개를 지우면 같은 초에 겹친다
        {
            var folder = Path.Combine(root, $"{stamp}_{n}");
            if (Directory.Exists(folder)) continue;
            Directory.CreateDirectory(folder);
            return folder;
        }
    }
}
