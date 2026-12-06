using DanbooruTagGen.Core.Models;
using DanbooruTagGen.Core.Workbench;

namespace DanbooruTagGen.Core.Persistence;

/// <summary>저장하지 않은 작업대 내용(앱이 죽었을 때 복원용). <paramref name="OriginalJson"/> = 연 저장본(덮어쓰기 감지를 이어 가려고).</summary>
public sealed record WorkbenchDraft(Recipe Recipe, WorkbenchMeta Meta, string? OriginalJson);

/// <summary>작업대 부가 파일: <c>{root}/{recipeId}/meta.json</c>, <c>{root}/{recipeId}/thumbs/{imageId}.jpg</c>, <c>{root}/draft.json</c>.
/// 레시피 형식을 바꾸지 않으려고 레시피 밖에 둔다.</summary>
public static class WorkbenchStore
{
    private const string MetaFileName = "meta.json";
    private const string ThumbsFolder = "thumbs";
    private const string ThumbExtension = ".jpg";
    private const string DraftFileName = "draft.json";

    /// <summary>레시피 Id로 폴더를 만든다. Id가 경로처럼 생겼으면(구분자·"..") 거부한다 — 부가 파일이 엉뚱한 곳에 써지지 않게.</summary>
    public static string DirFor(string root, string recipeId)
    {
        if (string.IsNullOrWhiteSpace(recipeId) || recipeId.Contains("..", StringComparison.Ordinal)
            || recipeId.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0)
            throw new ArgumentException($"레시피 Id를 폴더 이름으로 쓸 수 없습니다: '{recipeId}'", nameof(recipeId));
        return Path.Combine(root, recipeId);
    }

    public static WorkbenchMeta? LoadMeta(string root, string recipeId) =>
        JsonStore.LoadOrDefault<WorkbenchMeta?>(Path.Combine(DirFor(root, recipeId), MetaFileName), null);

    public static void SaveMeta(string root, string recipeId, WorkbenchMeta meta)
    {
        var dir = DirFor(root, recipeId);
        Directory.CreateDirectory(dir);
        JsonStore.SaveAtomic(meta, Path.Combine(dir, MetaFileName));
    }

    public static string ThumbPath(string root, string recipeId, string imageId) =>
        Path.Combine(DirFor(root, recipeId), ThumbsFolder, imageId + ThumbExtension);

    /// <summary>다른 이름으로 저장할 때 meta와 썸네일을 새 Id 폴더로 복사한다. 원본 폴더가 없으면 아무것도 하지 않는다.</summary>
    public static void CopyAll(string root, string fromId, string toId)
    {
        var from = DirFor(root, fromId);
        if (!Directory.Exists(from)) return;
        var to = DirFor(root, toId);
        foreach (var file in Directory.EnumerateFiles(from, "*", SearchOption.AllDirectories))
        {
            var dest = Path.Combine(to, Path.GetRelativePath(from, file));
            Directory.CreateDirectory(Path.GetDirectoryName(dest)!);
            File.Copy(file, dest, overwrite: true);
        }
    }

    public static void SaveDraft(string root, WorkbenchDraft draft)
    {
        Directory.CreateDirectory(root);
        JsonStore.SaveAtomic(draft, Path.Combine(root, DraftFileName));
    }

    public static WorkbenchDraft? LoadDraft(string root) =>
        JsonStore.LoadOrDefault<WorkbenchDraft?>(Path.Combine(root, DraftFileName), null);

    public static void DeleteDraft(string root)
    {
        var path = Path.Combine(root, DraftFileName);
        if (File.Exists(path)) File.Delete(path);
    }
}
