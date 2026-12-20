using System.Windows;
using DanbooruTagGen.Core.Models;
using DanbooruTagGen.Core.Persistence;

namespace DanbooruTagGen.App.Services;

/// <summary>앱이 사용자 데이터를 읽기 전에: 손상된 파일이 있으면 알리고, 백업에서 되살릴지 묻는다(<see cref="DataRepair"/>).
/// 예전엔 손상된 파일을 말없이 빈 목록으로 읽고 켜져서, 다음 저장이 그 위를 덮었다.</summary>
internal static class StartupDataCheck
{
    private static readonly (string Name, string What, Type Type)[] Files =
    {
        ("recipes.json", "레시피", typeof(List<Recipe>)),
        ("pools.json", "풀", typeof(List<Pool>)),
        ("hooks.json", "생성 훅", typeof(List<GenerationHook>)),
        ("batch-presets.json", "일괄 생성 프리셋", typeof(List<BatchSelectionPreset>)),
        ("settings.json", "설정", typeof(Settings)),
    };

    /// <summary>시작해도 되면 true, 사용자가 앱을 닫기로 했으면 false(파일은 건드리지 않는다). 아직 창이 없어서 MessageBox로 묻는다 —
    /// 첫 창이 닫히면 앱이 끝나는 설정이라 다른 창을 먼저 띄울 수 없다.</summary>
    public static bool Run()
    {
        var broken = DataRepair.Find(AppPaths.AppDataDir, AppPaths.BackupsDir, Files.ToDictionary(f => f.Name, f => f.Type));
        if (broken.Count == 0) return true;

        bool canRestore = broken.Any(b => b.Good is not null);
        var lines = broken.Select(b => $"· {WhatOf(b.Name)}({b.Name}) — "
            + (b.Good is { } good ? $"{good.Time:MM-dd HH:mm} 백업에서 되살릴 수 있음" : "되살릴 백업 없음"));
        var answer = MessageBox.Show(
            $"데이터 파일 {broken.Count}개가 손상돼 읽을 수 없습니다.\n\n{string.Join("\n", lines)}\n\n"
            + (canRestore
                ? "[예] 백업에서 되살리고 시작합니다(그 백업 뒤에 고친 내용은 빠집니다).\n[아니요] 되살리지 않고 빈 상태로 시작합니다.\n[취소] 아무것도 바꾸지 않고 앱을 닫습니다."
                : "[확인] 빈 상태로 시작합니다.\n[취소] 아무것도 바꾸지 않고 앱을 닫습니다.")
            + "\n\n손상된 파일은 지우지 않고 이름 뒤에 '.broken-날짜'를 붙여 남겨 둡니다.",
            "DanbooruTagGen — 손상된 데이터", canRestore ? MessageBoxButton.YesNoCancel : MessageBoxButton.OKCancel, MessageBoxImage.Warning);
        if (answer == MessageBoxResult.Cancel) return false;

        var now = DateTime.Now;
        foreach (var file in broken)
        {
            bool restore = answer == MessageBoxResult.Yes && file.Good is not null;
            if (restore) DataRepair.RestoreFromBackup(file, AppPaths.AppDataDir, now);
            else DataRepair.SetAside(AppPaths.AppDataDir, file.Name, now);
            AppLog.Program($"손상된 데이터 파일 — {file.Name}",
                (restore ? $"{file.Good!.Time:yyyy-MM-dd HH:mm} 백업에서 되살림" : "빈 상태로 시작") + $"\n이유: {file.Reason}");
        }
        return true;
    }

    private static string WhatOf(string name) => Files.First(f => f.Name == name).What;
}
