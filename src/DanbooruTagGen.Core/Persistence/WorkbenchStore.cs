using System.Globalization;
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
    private const string AnalysisFileName = "last-analysis.json";
    private const string ClearedFileName = "last-analysis.cleared";

    /// <summary>레시피 Id로 폴더를 만든다. Id가 경로처럼 생겼으면(구분자·"..") 거부한다 — 부가 파일이 엉뚱한 곳에 써지지 않게.</summary>
    public static string DirFor(string root, string recipeId)
    {
        if (string.IsNullOrWhiteSpace(recipeId) || recipeId.Contains("..", StringComparison.Ordinal)
            || recipeId.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0)
            throw new ArgumentException($"레시피 Id를 폴더 이름으로 쓸 수 없습니다: '{recipeId}'", nameof(recipeId));
        return Path.Combine(root, recipeId);
    }

    /// <summary>지난 문장 분석(<c>{root}/{recipeId}/last-analysis.json</c>) — 레시피를 저장하지 않아도 남는다. 없거나 읽을 수 없으면 null.</summary>
    public static Workbench.Reading.SavedAnalysis? LoadAnalysis(string root, string recipeId) =>
        JsonStore.LoadOrDefault<Workbench.Reading.SavedAnalysis?>(Path.Combine(DirFor(root, recipeId), AnalysisFileName), null);

    public static void SaveAnalysis(string root, string recipeId, Workbench.Reading.SavedAnalysis analysis)
    {
        var dir = DirFor(root, recipeId);
        Directory.CreateDirectory(dir);
        JsonStore.SaveAtomic(analysis, Path.Combine(dir, AnalysisFileName));
    }

    /// <summary>지난 문장 분석 파일을 지우고(읽은 내용 지우기) 지운 때를 적는다 — 저장해 둔 기록(meta.json)에 남은 옛 결과가
    /// 다시 열 때 돌아오지 않게(<see cref="PickAnalysis"/>). 파일이 없어도 오류가 아니다.</summary>
    public static void DeleteAnalysis(string root, string recipeId)
    {
        var dir = DirFor(root, recipeId);
        var path = Path.Combine(dir, AnalysisFileName);
        if (File.Exists(path)) File.Delete(path);
        if (!Directory.Exists(dir)) return;   // 아무것도 남긴 적 없는 레시피 — 돌아올 것도 없다
        File.WriteAllText(Path.Combine(dir, ClearedFileName), DateTime.Now.ToString("O", CultureInfo.InvariantCulture));
    }

    /// <summary>레시피를 열 때 쓸 지난 결과: 폴더의 파일이 기록 것(<paramref name="kept"/>)보다 새로우면 파일, 아니면 기록 것.
    /// 고른 것이 마지막으로 지운 때보다 오래됐으면 null(지운 뒤 새로 돌린 결과는 남는다).</summary>
    public static Workbench.Reading.SavedAnalysis? PickAnalysis(string root, string recipeId, Workbench.Reading.SavedAnalysis? kept)
    {
        var file = LoadAnalysis(root, recipeId);
        var best = file is not null && !(kept?.At >= file.At) ? file : kept;
        return best is not null && ClearedAt(root, recipeId) is { } cleared && cleared >= best.At ? null : best;
    }

    private static DateTime? ClearedAt(string root, string recipeId)
    {
        var path = Path.Combine(DirFor(root, recipeId), ClearedFileName);
        return File.Exists(path) && DateTime.TryParse(File.ReadAllText(path), CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind, out var at) ? at : null;
    }

    public static WorkbenchMeta? LoadMeta(string root, string recipeId) =>
        JsonStore.LoadOrDefault<WorkbenchMeta?>(Path.Combine(DirFor(root, recipeId), MetaFileName), null);

    private sealed record ImageHead(string? Id);
    private sealed record MetaHead(List<ImageHead>? Images);
    private sealed record RecipeHead(string? Id);
    private sealed record DraftHead(RecipeHead? Recipe);

    /// <summary>기록에 든 이미지의 Id만 읽는다(이미지마다 점수 수백 개는 건너뛴다 — 문서를 내려놓을 때마다 읽으므로). 없거나 읽을 수 없으면 null.</summary>
    public static IReadOnlyList<string>? LoadImageIds(string root, string recipeId) =>
        JsonStore.LoadOrDefault<MetaHead?>(Path.Combine(DirFor(root, recipeId), MetaFileName), null)?.Images?.Select(i => i.Id).OfType<string>().ToList();

    /// <summary>임시 저장본이 어느 레시피의 것인지만 읽는다. 없거나 읽을 수 없으면 null.</summary>
    public static string? LoadDraftRecipeId(string root) =>
        JsonStore.LoadOrDefault<DraftHead?>(Path.Combine(root, DraftFileName), null)?.Recipe?.Id;

    /// <summary>meta 파일이 있는가(읽을 수 있는지와 별개 — 손상돼서 <see cref="LoadMeta"/>가 null이어도 true).</summary>
    public static bool MetaExists(string root, string recipeId) =>
        File.Exists(Path.Combine(DirFor(root, recipeId), MetaFileName));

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
        CopyFolder(DirFor(root, fromId), DirFor(root, toId));
    }

    /// <summary>폴더를 하위 폴더까지 복사한다. 원본이 없으면 아무것도 하지 않는다. <paramref name="keepExisting"/>이면 이미 있는 파일은 그대로 둔다.</summary>
    internal static void CopyFolder(string from, string to, bool keepExisting = false)
    {
        if (!Directory.Exists(from)) return;
        foreach (var file in Directory.EnumerateFiles(from, "*", SearchOption.AllDirectories))
        {
            var dest = Path.Combine(to, Path.GetRelativePath(from, file));
            if (keepExisting && File.Exists(dest)) continue;
            Directory.CreateDirectory(Path.GetDirectoryName(dest)!);
            File.Copy(file, dest, overwrite: true);
        }
    }

    /// <summary>컨셉을 지울 때 그 레시피의 부가 파일(meta·썸네일)을 폴더째 지운다. 폴더가 없으면 아무것도 하지 않는다.</summary>
    public static void DeleteAll(string root, string recipeId)
    {
        var dir = DirFor(root, recipeId);
        if (Directory.Exists(dir)) Directory.Delete(dir, recursive: true);
    }

    /// <summary>작업대가 문서를 내려놓을 때(다른 레시피 열기 · 창 닫기): <paramref name="keepImageIds"/>의 썸네일만 남기고
    /// 나머지(버린 분석 · 지운 이미지 · 쓰다 만 임시 파일)를 지운다. meta도 썸네일도 남지 않으면 레시피 폴더도 지운다.
    /// 폴더가 없으면 아무것도 하지 않는다. 지운 파일 수를 돌려준다.</summary>
    public static int PruneThumbnails(string root, string recipeId, IReadOnlyCollection<string> keepImageIds)
    {
        var dir = DirFor(root, recipeId);
        var thumbs = Path.Combine(dir, ThumbsFolder);
        int removed = 0;
        if (Directory.Exists(thumbs))
        {
            var keep = new HashSet<string>(keepImageIds.Select(id => id + ThumbExtension), StringComparer.OrdinalIgnoreCase);
            foreach (var file in Directory.EnumerateFiles(thumbs).ToList())
            {
                if (keep.Contains(Path.GetFileName(file))) continue;
                File.Delete(file);
                removed++;
            }
            if (!Directory.EnumerateFileSystemEntries(thumbs).Any()) Directory.Delete(thumbs);
        }
        if (Directory.Exists(dir) && !Directory.EnumerateFileSystemEntries(dir).Any()) Directory.Delete(dir);
        return removed;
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
