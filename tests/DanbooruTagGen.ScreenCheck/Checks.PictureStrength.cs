using System.Windows.Controls.Primitives;
using DanbooruTagGen.Core.Workbench.Reading;
using static DanbooruTagGen.ScreenCheck.Probe;

namespace DanbooruTagGen.ScreenCheck;

/// <summary>그림 문장 세기 한 번에(설계 2026-12-23): 문장 분석으로 넣은 장면 문장만 모든 묶음에서 한 값으로. 태그 · 직접 쓴 문장은 그대로,
/// 사람이 고친 것도 바뀌고, 되돌리기 한 번으로 카드 글과 기록이 함께 돌아온다.</summary>
internal static partial class Checks
{
    private const string Leans = "The woman leans on the bakery counter and smiles", Kneels = "The woman kneels beside the open oven door",
        Light = "Warm evening light fills the little shop";

    private static async Task PictureStrengthAsync(WorkbenchViewModel workbench)
    {
        Section("그림 문장 세기 한 번에");
        var toolbar = ItemOf("SentenceMenuButton", "그림 문장 세기…");
        Expect("도구줄 [문장 ▾]에 [그림 문장 세기…]", toolbar is { IsEnabled: true } && toolbar.Command == workbench.ChangePictureStrengthCommand, Headers("SentenceMenuButton"));

        var links = workbench.Document.Meta.SceneLinks.Where(l => SceneLinks.Resolve(workbench.Document.Recipe, l) is not null)
            .GroupBy(l => SceneLinks.Resolve(workbench.Document.Recipe, l)).Select(g => g.First()).Take(2).ToList();
        Expect("그림이 이어진 카드 둘(앞 점검)", links.Count == 2);
        Core.Models.AlternativeGroup Card(int i) => SceneLinks.Resolve(workbench.Document.Recipe, links[i])!;
        var tagsBefore = links.Select((_, i) => Card(i).Tags.ToList()).ToList();
        var recordsBefore = workbench.Document.Meta.AutoSentences.ToList();
        var weightBefore = _main.SceneSentenceWeight;
        try
        {
            var meta = workbench.Document.Meta;
            meta.AutoSentences.RemoveAll(a => a.ImageId == links[0].ImageId || a.ImageId == links[1].ImageId);
            Card(0).Tags.Insert(0, $"({Leans}:1.7)");
            Card(1).Tags.Insert(0, $"({Kneels}:1.6)");
            Card(1).Tags.Add($"({Light}:1.7)");   // 직접 쓴 문장 — 기록 없음
            meta.AutoSentences.Add(new AutoSentence(links[0].ImageId, $"({Leans}:1.7)", "기댐"));
            meta.AutoSentences.Add(new AutoSentence(links[1].ImageId, $"({Kneels}:1.6)", "무릎", ByUser: true));
            workbench.Commit("점검 준비");

            var weights = SentenceAssembler.PictureWeights(workbench.Document.Recipe, meta);
            Expect("넣은 그림 문장의 세기", weights.Contains(1.6) && weights.Contains(1.7), string.Join(", ", weights));
            var dialog = OffScreen(new PictureStrengthDialog(weights), 480, 300);
            await Do("창 열기", dialog.Show, dialog);
            string Texts() => string.Join(" | ", Find<TextBlock>(dialog).Select(t => t.Text));
            Expect("수 · 지금 세기 · 바꾸지 않는 것", Texts().Contains($"그림에서 나온 장면 문장 {weights.Count}개", StringComparison.Ordinal)
                && Texts().Contains("1.6 1개", StringComparison.Ordinal) && Texts().Contains("직접 쓴 문장은 그대로", StringComparison.Ordinal), Texts());
            var combo = Find<ComboBox>(dialog).Single();
            var most = weights.GroupBy(w => w).OrderByDescending(g => g.Count()).ThenByDescending(g => g.Key).First().Key;
            Expect("처음 값은 가장 많은 세기 · 0.5~2.0", combo.SelectedItem is double first && first == most && combo.Items[0] is 0.5 && combo.Items[^1] is 2.0,
                $"{combo.SelectedItem} / {most}");
            await Do("1.2 고르고 바꾸기", () =>
            {
                combo.SelectedItem = 1.2;
                Find<Button>(dialog).Single(b => b.Content as string == "바꾸기").RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
            }, _window);
            Expect("고른 값으로 닫힘", dialog.Result == 1.2 && !dialog.IsVisible);

            int n = workbench.SetPictureStrength(1.2);
            Expect("그림 문장만 1.2로", Card(0).Tags[0] == $"({Leans}:1.2)" && Card(1).Tags[0] == $"({Kneels}:1.2)" && Card(1).Tags.Contains($"({Light}:1.7)")
                && n == weights.Count(w => w != 1.2), $"{n} · {Card(0).Tags[0]} · {Card(1).Tags[0]}");
            Expect("기록도 따라감(고친 것 표시는 그대로)", meta.AutoSentences.Any(a => a is { Text: $"({Leans}:1.2)", ByUser: false })
                && meta.AutoSentences.Any(a => a is { Text: $"({Kneels}:1.2)", ByUser: true }));
            Expect("상태 줄 · 다음 세기 기억", workbench.StatusText.Contains("1.2로 바꿨습니다", StringComparison.Ordinal) && _main.SceneSentenceWeight == 1.2, workbench.StatusText);
            Expect("같은 값이면 바꾸지 않음", workbench.SetPictureStrength(1.2) == 0 && workbench.StatusText.Contains("이미 모두 세기 1.2", StringComparison.Ordinal));

            workbench.UndoCommand.Execute(null);
            var undone = workbench.Document.Meta;
            Expect("되돌리면 카드 글과 기록이 함께", Card(0).Tags[0] == $"({Leans}:1.7)" && Card(1).Tags[0] == $"({Kneels}:1.6)"
                && undone.AutoSentences.Any(a => a.Text == $"({Leans}:1.7)") && undone.AutoSentences.Any(a => a.Text == $"({Kneels}:1.6)"));
        }
        finally
        {
            for (int i = 0; i < links.Count; i++)
            {
                Card(i).Tags.Clear();
                foreach (var t in tagsBefore[i]) Card(i).Tags.Add(t);
            }
            workbench.Document.Meta.AutoSentences.Clear();
            workbench.Document.Meta.AutoSentences.AddRange(recordsBefore);
            _main.SceneSentenceWeight = weightBefore;
            workbench.Commit("점검 정리");
        }
    }
}
