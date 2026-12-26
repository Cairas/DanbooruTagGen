using System.Windows.Controls.Primitives;
using DanbooruTagGen.Core.Persistence;
using DanbooruTagGen.Core.Workbench.Reading;
using DanbooruTagGen.Llm;
using static DanbooruTagGen.ScreenCheck.Probe;

namespace DanbooruTagGen.ScreenCheck;

/// <summary>읽은 내용 지우기(설계 2026-12-22): 원본이 있는 그림의 읽은 내용과 지난 결과(문서 · 파일)를 지운다. 원본이 없는 그림은 남긴다.
/// 되돌리기로 읽은 내용은 돌아오고 지난 결과는 돌아오지 않는다.</summary>
internal static partial class Checks
{
    private static async Task ClearReadingsAsync(WorkbenchViewModel workbench)
    {
        Section("읽은 내용 지우기");
        var readable = workbench.Document.Meta.Images.Where(i => i.Reading is not null && i.SourcePath is { } p && File.Exists(p)).ToList();
        Expect("읽은 그림이 있음(앞 점검)", readable.Count >= 3, $"{readable.Count}장");
        var lost = readable[0];
        var lostPath = lost.SourcePath;
        var recipeId = workbench.Document.Recipe.Id;
        var before = workbench.Document.Meta.LastAnalysis;
        try
        {
            workbench.KeepAnalysis(new SavedAnalysis(ImagesKind.Separate, DateTime.Now, null, [],
                new Dictionary<string, SceneLine> { [readable[1].Id] = new(true, "The woman sits", "") }, ""));
            workbench.WaitForAnalysisWrite();
            lost.SourcePath = Path.Combine(Path.GetTempPath(), "없는-" + Guid.NewGuid().ToString("N") + ".png");
            var others = readable.Skip(1).Select(i => i.Id).ToList();

            var (cleared, kept, last) = workbench.ClearCounts();
            Expect("지울 수 · 남길 수 · 지난 결과", cleared == others.Count && kept >= 1 && last, $"{cleared} · {kept} · {last}");
            int n = workbench.ClearReadings();
            workbench.WaitForAnalysisWrite();
            Expect("원본 있는 그림은 지우고 없는 그림은 남김", n == cleared && others.All(id => Image(workbench, id).Reading is null) && Image(workbench, lost.Id).Reading is not null);
            Expect("지난 결과는 문서와 파일 모두", workbench.Document.Meta.LastAnalysis is null && WorkbenchStore.LoadAnalysis(AppPaths.WorkbenchDir, recipeId) is null);
            Expect("다시 세면 지울 것 없음", workbench.ClearCounts() is { Cleared: 0, Last: false });

            workbench.UndoCommand.Execute(null);
            Expect("되돌리면 읽은 내용은 돌아오고 지난 결과는 없음", others.All(id => Image(workbench, id).Reading is not null) && workbench.Document.Meta.LastAnalysis is null);
        }
        finally
        {
            Image(workbench, lost.Id).SourcePath = lostPath;
            lost.SourcePath = lostPath;
            if (before is not null) workbench.KeepAnalysis(before);
            workbench.WaitForAnalysisWrite();
        }

        int asked = 0;
        var dialog = OffScreen(new ReadKindDialog(ImagesKind.Story, (_, _, _) => new ReadCounts(0, 5, 0), new ReadMode(LlmModels.Qwen3Vl8B.Id, Caption: false),
            new LastRun(ImagesKind.Story, 3, DateTime.Now), _ => { asked++; return true; }), 560, 640);
        await Do("지우기가 있는 첫 창", dialog.Show, dialog);
        string Texts() => string.Join(" | ", Find<TextBlock>(dialog).Select(t => t.Text));
        var clear = Find<Button>(dialog).SingleOrDefault(b => b.Content as string == "읽은 내용 지우기…");
        Expect("[읽은 내용 지우기…] 보임", clear is { IsVisible: true } && Texts().Contains("지난 결과가 있습니다", StringComparison.Ordinal));
        await Do("지우기 누름", () => clear!.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent)), dialog);
        Expect("지운 뒤 버튼과 지난 결과 칸이 사라짐", asked == 1 && !Find<Button>(dialog).Any(b => b.Content as string == "읽은 내용 지우기…")
            && !Texts().Contains("지난 결과가 있습니다", StringComparison.Ordinal), Texts());
        dialog.Close();

        var plain = OffScreen(new ReadKindDialog(ImagesKind.Story, (_, _, _) => new ReadCounts(0, 5, 0), new ReadMode(LlmModels.Qwen3Vl8B.Id, Caption: false), null), 560, 640);
        await Do("지우기 없는 첫 창", plain.Show, plain);
        Expect("넘기지 않으면 지우기 없음", !Find<Button>(plain).Any(b => b.Content as string == "읽은 내용 지우기…"));
        plain.Close();
    }
}
