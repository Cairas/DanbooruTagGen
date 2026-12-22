using DanbooruTagGen.App.ViewModels.Fixing;
using DanbooruTagGen.App.Views.Fixing;
using DanbooruTagGen.Core.Fixing;
using static DanbooruTagGen.ScreenCheck.Probe;

namespace DanbooruTagGen.ScreenCheck;

/// <summary>다시 받을 모델 고르기(설계 2026-12-23): 글 모델 · JoyCaption · 둘 다(나란히 받아 [이걸로]). 모델은 켜지 않는다 — 가짜 호스트로.</summary>
internal static partial class Checks
{
    /// <summary>가짜: 글 모델은 "Qwen line for 키 n", JoyCaption은 "JoyCaption line for 키 n". 부른 차례를 남긴다.
    /// <see cref="NoReading"/>의 줄은 글 모델로 받을 수 없다. <see cref="Hold"/>가 있으면 JoyCaption 답을 그때까지 붙든다.</summary>
    private sealed class FakeModelHost : IRetryModelHost
    {
        private int _count;
        public RetryModel Model { get; set; } = RetryModel.Both;
        public List<(object? Key, RetryModel Model)> Calls { get; } = new();
        public HashSet<object> NoReading { get; } = new();
        public TaskCompletionSource? Hold { get; set; }
        public int Delay { get; init; } = 5;

        public string NameOf(RetryModel model) => model == RetryModel.Writer ? "Qwen" : "JoyCaption";

        public bool CanRetryWith(FixRowViewModel row, RetryModel model) => model switch
        {
            RetryModel.Writer => row.Key is null || !NoReading.Contains(row.Key),
            RetryModel.Caption => true,
            _ => CanRetryWith(row, RetryModel.Writer) || CanRetryWith(row, RetryModel.Caption),
        };

        public bool CanRetry(FixRowViewModel row) => CanRetryWith(row, Model);
        public bool CanRefine(FixRowViewModel row) => true;

        public async Task<FixReply> RetryWithAsync(FixRowViewModel row, RetryModel model, CancellationToken ct)
        {
            Calls.Add((row.Key, model));
            await Task.Delay(Delay, CancellationToken.None);
            if (model == RetryModel.Caption && Hold is { } hold) await hold.Task;
            if (!CanRetryWith(row, model)) return FixReply.Failed("읽은 내용이 없습니다.");
            return new FixReply($"{NameOf(model)} line for {row.Key} {++_count}", $"{NameOf(model)} 뜻", null);
        }

        public Task<FixReply> RetryAsync(FixRowViewModel row, CancellationToken ct) =>
            RetryWithAsync(row, Model == RetryModel.Caption ? RetryModel.Caption : RetryModel.Writer, ct);

        public Task<FixReply> RefineAsync(FixRowViewModel row, string instruction, CancellationToken ct) => Task.FromResult(new FixReply($"{row.En} ({instruction})", "고침", null));
        public Task<FixReply> KoreanAsync(FixRowViewModel row, CancellationToken ct) => Task.FromResult(new FixReply(null, "뜻", null));
    }

    private const string RetryStart = "A woman reads a book by the window";

    private static FixRowViewModel ModelRow(IFixHost host, string key) => new(new FixVersion(RetryStart, "창가에서 책을 읽는다", FixSource.First), host, _main.FixInstructions, key);

    private static async Task RetryChoicesAsync()
    {
        Section("다시 받을 모델: 둘 다 나란히");
        var host = new FakeModelHost();
        var a = ModelRow(host, "a");
        var b = ModelRow(host, "b");
        var c = ModelRow(host, "c");
        var panel = new StackPanel();
        foreach (var row in new[] { a, b, c }) panel.Children.Add(new FixRowView { DataContext = row, Margin = new Thickness(0, 0, 0, 12) });
        var window = Host(panel, 900, 700);
        await Do("창 열기", window.Show, window);

        await Do("둘 다 받기", () => a.RetryCommand.ExecuteAsync(null), window);
        Expect("두 모델 문장이 고를 것으로 · 지금 문장은 그대로", a.Choices.Count == 2 && a.Choices[0] is { Label: "Qwen", CanPick: true } && a.Choices[1] is { Label: "JoyCaption", CanPick: true }
            && a.En == RetryStart && !a.IsChanged && host.Calls.Select(x => x.Model).SequenceEqual([RetryModel.Writer, RetryModel.Caption]),
            $"{a.Choices.Count}개 · {a.En} · {string.Join(",", host.Calls.Select(x => x.Model))}");
        var view = Find<FixRowView>(window).First(v => ReferenceEquals(v.DataContext, a));
        var picks = Find<Button>(view).Where(x => x.Content as string == "이걸로" && x.IsVisible).ToList();
        Expect("[이걸로] 둘이 나란히(같은 높이, 왼쪽이 글 모델)", picks.Count == 2
            && Math.Abs(picks[0].TranslatePoint(new Point(), view).Y - picks[1].TranslatePoint(new Point(), view).Y) < 1
            && picks[0].TranslatePoint(new Point(), view).X < picks[1].TranslatePoint(new Point(), view).X, $"{picks.Count}개");
        Expect("두 문장과 뜻이 보임", Find<TextBlock>(view).Count(t => t.IsVisible && t.Text.StartsWith("Qwen line for a", StringComparison.Ordinal)) == 1
            && Find<TextBlock>(view).Any(t => t.IsVisible && t.Text == "JoyCaption 뜻"));
        await Do("JoyCaption 것 고르기", () => picks[1].Command.Execute(picks[1].CommandParameter), window);
        Expect("고른 문장이 새 판 · 고를 것은 사라짐", a.En.StartsWith("JoyCaption line for a", StringComparison.Ordinal) && a.Ko == "JoyCaption 뜻" && a.Choices.Count == 0
            && a.Current.Source == FixSource.Retry && a.History.Versions.Count == 2 && !Find<Button>(view).Any(x => x.Content as string == "이걸로" && x.IsVisible), a.En);
        await Do("↶", () => a.UndoCommand.Execute(null), window);
        Expect("↶로 처음 문장", a.En == RetryStart && !a.IsChanged, a.En);

        host.NoReading.Add("b");
        await Do("읽은 내용 없는 줄 둘 다 받기", () => b.RetryCommand.ExecuteAsync(null), window);
        Expect("글 모델 쪽은 까닭 · JoyCaption 쪽은 고를 수 있음", b.Choices.Count == 2 && b.Choices[0] is { CanPick: false, Failure: "읽은 내용이 없습니다." } && b.Choices[1].CanPick,
            string.Join(" / ", b.Choices.Select(x => x.Failure ?? x.En)));
        var bView = Find<FixRowView>(window).First(v => ReferenceEquals(v.DataContext, b));
        Expect("까닭이 보이고 그쪽 [이걸로]는 누를 수 없음", Find<TextBlock>(bView).Any(t => t.IsVisible && t.Text == "읽은 내용이 없습니다.")
            && Find<Button>(bView).Count(x => x.Content as string == "이걸로" && x.IsVisible && x.IsEnabled) == 1);
        await Do("닫기", () => b.DropChoicesCommand.Execute(null), window);
        Expect("닫으면 고를 것만 사라지고 문장은 그대로", b.Choices.Count == 0 && b.En == RetryStart && !b.IsChanged);

        host.Hold = new TaskCompletionSource();
        Task running = Task.CompletedTask;
        await Do("JoyCaption 답을 붙든 채 둘 다 받기", () => { running = c.RetryCommand.ExecuteAsync(null); return Task.CompletedTask; }, window, until: () => c.Choices.Count == 1 && c.IsBusy);
        await Do("받는 중에 글 모델 것 고르기", () => c.PickCommand.Execute(c.Choices[0]), window);
        host.Hold.SetResult();
        await Do("늦은 답 기다리기", () => running, window);
        Expect("늦게 온 JoyCaption 답은 붙지 않음", c.Choices.Count == 0 && c.En.StartsWith("Qwen line for c", StringComparison.Ordinal) && !c.IsBusy, $"{c.Choices.Count} · {c.En}");
        host.Hold = null;

        host.Model = RetryModel.Writer;
        await Do("글 모델 하나로 받기", () => c.RetryCommand.ExecuteAsync(null), window);
        Expect("모델 하나면 예전처럼 바로 바꿈", c.Choices.Count == 0 && c.En.StartsWith("Qwen line for c", StringComparison.Ordinal) && c.History.Versions.Count == 3, c.En);
        host.Model = RetryModel.Caption;
        await Do("JoyCaption 하나로 받기", () => c.RetryCommand.ExecuteAsync(null), window);
        Expect("JoyCaption으로 바로 바꿈", c.Choices.Count == 0 && c.En.StartsWith("JoyCaption line for c", StringComparison.Ordinal), c.En);
        window.Close();
    }
}
