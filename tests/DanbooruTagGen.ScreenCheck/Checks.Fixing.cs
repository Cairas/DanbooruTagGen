using DanbooruTagGen.App.ViewModels.Fixing;
using DanbooruTagGen.App.Views.Fixing;
using DanbooruTagGen.Core.Fixing;
using static DanbooruTagGen.ScreenCheck.Probe;

namespace DanbooruTagGen.ScreenCheck;

internal static partial class Checks
{
    /// <summary>가짜 모델: 다시 받기는 "retried N", 말로 고치기는 지시를 붙인 글. 200 ms 늦게 — 멈춰도 답을 돌려준다(늦게 온 답을 버리는지 보려고).</summary>
    private sealed class FakeFixHost : IFixHost
    {
        private int _count;
        public bool CanRetry(FixRowViewModel row) => true;
        public bool CanRefine(FixRowViewModel row) => true;

        public async Task<FixReply> RetryAsync(FixRowViewModel row, CancellationToken ct)
        {
            await Task.Delay(200, CancellationToken.None);
            return new FixReply($"retried {++_count}", "다시 받음", null);
        }

        public async Task<FixReply> RefineAsync(FixRowViewModel row, string instruction, CancellationToken ct)
        {
            await Task.Delay(200, ct);
            return new FixReply($"{row.En} ({instruction})", "고침", null);
        }

        public async Task<FixReply> KoreanAsync(FixRowViewModel row, CancellationToken ct)
        {
            await Task.Delay(50, ct);
            return new FixReply(null, "뜻", null);
        }
    }

    private static async Task FixRowsAsync()
    {
        Section("고치기 줄 100개");
        var host = new FakeFixHost();
        var rows = Enumerable.Range(0, 100)
            .Select(i => new FixRowViewModel(new FixVersion($"A woman reads a book by the window, line {i}", "창가에서 책을 읽는다", FixSource.First), host, _main.FixInstructions, i))
            .ToList();
        var list = new FixRowList { ItemsSource = rows };
        var window = Host(list, 900, 760);
        await Do("창 열기", window.Show, window);
        var first = rows[0];
        string start = first.En;

        await Do("다시 받기", () => first.RetryCommand.ExecuteAsync(null), window);
        Expect("받은 문장으로 바뀜", first.En == "retried 1" && first.History.Versions.Count == 2, first.En);
        await Do("손으로 고치기", () => first.En = "retried 1, by hand", window);
        Expect("뜻 자리가 '(고친 문장)' · [뜻 받기]", first.Ko == FixRowViewModel.EditedKo && first.KoStale);
        await Do("손으로 더 고치기", () => first.En = "retried 1, by hand again", window);
        Expect("손 고침은 한 판", first.History.Versions.Count == 3, $"{first.History.Versions.Count}판");
        await Do("뜻 받기", () => first.KoreanCommand.ExecuteAsync(null), window);
        Expect("뜻이 채워짐", first.Ko == "뜻" && !first.KoStale, first.Ko);
        await Do("↶ 두 번", () => { first.UndoCommand.Execute(null); first.UndoCommand.Execute(null); }, window);
        Expect("처음 문장으로", first.En == start && !first.IsChanged, first.En);

        var second = rows[1];
        string before = second.En;
        _ = second.RetryCommand.ExecuteAsync(null);
        second.Stop();
        await Do("멈춘 요청의 답 기다리기", () => Task.Delay(350), window);
        Expect("멈춘 요청의 답이 줄을 바꾸지 않음", second.En == before && !second.IsBusy && second.History.Versions.Count == 1, second.En);

        second.Instruction = "  더 짧게  ";
        await Do("말로 고치기", () => second.RefineCommand.ExecuteAsync(null), window);
        Expect("지시를 붙여 고침 · 최근 말에 남음", second.En == before + " (더 짧게)" && _main.FixInstructions.Recent.FirstOrDefault() == "더 짧게", second.En);
        Expect("설정에 남음", _main.Settings.FixRecent.FirstOrDefault() == "더 짧게");

        var view = Find<FixRowView>(window).First(v => ReferenceEquals(v.DataContext, second));
        await Do("자주 쓰는 말 ▾", view.OpenInstructions, window);
        Expect("▾ 목록이 열림", view.Instructions is { IsOpen: true });
        if (view.Instructions is { } popup) popup.IsOpen = false;
        _main.FixInstructions.Save("더 짧게");
        Expect("☆로 저장하면 최근에서 빠짐", _main.FixInstructions.Saved.Contains("더 짧게") && !_main.FixInstructions.Recent.Contains("더 짧게"));
        _main.FixInstructions.Remove("더 짧게");

        var scroll = Find<ScrollViewer>(window).First();
        await Do("끝까지 내리기", scroll.ScrollToEnd, window);
        await Do("10줄 차례로 다시 받기", async () => { foreach (var row in rows.Skip(90)) await row.RetryCommand.ExecuteAsync(null); }, window);
        Expect("10줄 다 바뀜", rows.Skip(90).All(r => r.En.StartsWith("retried ", StringComparison.Ordinal)));
        await Do("처음으로", scroll.ScrollToHome, window);
        window.Close();

        var row1 = new FixRowViewModel(new FixVersion("A woman sits on a bench in the park", "공원 벤치에 앉아 있다", FixSource.First), host, _main.FixInstructions);
        var dialog = OffScreen(new FixDialog("문장 고치기", row1, "넣기", null, "이 카드의 문장을 고칩니다."), 760, 300);
        await Do("고치기 창", dialog.Show, dialog);
        _ = row1.RetryCommand.ExecuteAsync(null);
        await Do("받는 중에 넣기", dialog.Accept, dialog);
        Expect("넣기는 하던 요청을 멈추고 보이던 문장을 넣음", dialog.Result?.En == "A woman sits on a bench in the park" && !row1.IsBusy, dialog.Result?.En ?? "(없음)");
    }
}
