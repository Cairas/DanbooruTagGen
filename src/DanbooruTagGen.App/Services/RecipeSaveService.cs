using System.IO;
using DanbooruTagGen.App.ViewModels;
using DanbooruTagGen.Core.Models;
using DanbooruTagGen.Core.Persistence;

namespace DanbooruTagGen.App.Services;

/// <summary>레시피를 고친 뒤 공통으로 하는 기록: 편집 버전을 남기고, 번들(제공) 팩이면 번들 소스 파일에도 되쓴다.
/// 레시피 라이브러리와 컨셉 작업대가 같이 쓴다(예전엔 라이브러리의 WarnIfBundled 안에 있었다).
/// <para>번들에 되쓰는 이유: 앱에서 고친 번들 팩이 다음 프리셋 갱신 때 원복되지 않게. 저장소 원본(같은 체크아웃 안에 있으면)에도 쓰고,
/// 되돌릴 수 있게 덮어쓰기 전 파일을 .bak로 남긴다.</para></summary>
public sealed class RecipeSaveService(MainViewModel main)
{
    /// <summary>버전 기록 + 번들이면 번들 소스 되쓰기. 번들일 때만 상태 문구를 돌려준다(아니면 null).</summary>
    public string? WriteThrough(Recipe recipe)
    {
        main.RecordRecipeVersion(recipe, RecipeHistoryStore.EditReason);
        if (!main.IsBundled(recipe.Id)) return null;

        var fileName = recipe.Id + ".json";
        var targets = new List<string> { Path.Combine(AppPaths.PresetRecipesDir, fileName) };
        if (AppPaths.RepoSourceRecipesDir is { } repoDir)
            targets.Add(Path.Combine(repoDir, fileName));
        // 개발 모드면 두 경로가 같은 파일이다 — 두 번 쓰지 않는다.
        targets = targets.Select(Path.GetFullPath).Distinct(StringComparer.OrdinalIgnoreCase).ToList();

        var failures = new List<string>();
        foreach (var path in targets)
        {
            try
            {
                if (File.Exists(path)) File.Copy(path, path + ".bak", overwrite: true);
                JsonStore.SaveAtomic(recipe, path);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { failures.Add($"{path} ({ex.Message})"); }
        }
        return failures.Count == 0
            ? $"📦 '{recipe.Name}' 수정을 번들 소스에도 저장했습니다({targets.Count}곳, .bak 백업 남김)."
            : $"⚠ '{recipe.Name}' 일부 저장 실패 — {string.Join("; ", failures)}";
    }
}
