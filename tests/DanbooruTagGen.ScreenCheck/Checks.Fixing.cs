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
        public int Delay { get; init; } = 200;
        /// <summary>말로 고치기가 늘 실패한다.</summary>
        public bool FailRefine { get; init; }
        public bool CanRetry(FixRowViewModel row) => true;
        public bool CanRefine(FixRowViewModel row) => true;

        public async Task<FixReply> RetryAsync(FixRowViewModel row, CancellationToken ct)
        {
            await Task.Delay(Delay, CancellationToken.None);
            return new FixReply($"retried {++_count}", "다시 받음", null);
        }

        public async Task<FixReply> RefineAsync(FixRowViewModel row, string instruction, CancellationToken ct)
        {
            await Task.Delay(Delay, ct);
            return FailRefine ? FixReply.Failed("고치지 못했습니다.") : new FixReply($"{row.En} ({instruction})", "고침", null);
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
        var failing = new FixRowViewModel(new FixVersion("A woman sits on a bench in the park", "공원 벤치에 앉아 있다", FixSource.First),
            new FakeFixHost { Delay = 1, FailRefine = true }, _main.FixInstructions) { Instruction = "실패할 지시" };
        await Do("고치지 못하는 말로 고치기", () => failing.RefineCommand.ExecuteAsync(null), window);
        Expect("고치지 못한 말은 최근 말에 없음 · 지시 칸은 그대로", !_main.FixInstructions.Recent.Contains("실패할 지시") && failing.Instruction == "실패할 지시"
            && failing.Message == "고치지 못했습니다.", failing.Message);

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

    private static FixRowViewModel Fix(IFixHost host, string en) =>
        new(new FixVersion(en, en.Length > 0 ? "창가에서 책을 읽는다" : "", FixSource.First), host, _main.FixInstructions);

    /// <summary>문장이 빈 줄만 "확인할 것"(진짜는 <see cref="Core.Workbench.Reading.PictureLineCheck"/>).</summary>
    private static IReadOnlyDictionary<string, IReadOnlyList<string>> EmptyDoubts(IReadOnlyList<ReviewRow> rows) =>
        rows.Where(r => r.Fix.En.Trim().Length == 0).ToDictionary(r => r.ImageId, _ => (IReadOnlyList<string>)["문장을 만들지 못함"]);

    private static async Task ReviewAsync()
    {
        Section("문장 확인 창: 서로 다른 그림 300장");
        var host = new FakeFixHost { Delay = 60 };
        var rows = Enumerable.Range(0, 300)
            .Select(i => new ReviewRow($"i{i}", $"{i:000}.png", Fix(host, i % 25 == 0 ? "" : $"A woman reads a book by the window in scene {i}"), _ => null))
            .ToList();
        ReviewState? kept = null;
        var setup = new ReviewSetup(rows, _ => (null, false), EmptyDoubts) { StoryCardsOff = 3, OldPremises = 2, LineWeight = 1.3, Keep = s => kept = s };
        var window = OffScreen(new SentenceReviewWindow(setup), 920, 860);
        await Do("창 열기", window.Show, window);
        var bulkBox = Find<TextBox>(window).First(t => Equals(t.ToolTip, "고른 줄마다 같은 말로 고칩니다(여러 줄씩 함께)."));
        var (boxWidth, listHeight) = (bulkBox.ActualWidth, Find<ListBox>(window).First().ActualHeight);
        await Do("같은 말 칸에 긴 글", () => bulkBox.Text = string.Concat(Enumerable.Repeat("창가 쪽을 보며 조금 웃게 하고 손은 무릎 위에 두게 ", 12)), window);
        Expect("칸이 글자 수로 넓어지지 않고 아래 줄도 커지지 않음", Math.Abs(bulkBox.ActualWidth - boxWidth) < 1 && Math.Abs(Find<ListBox>(window).First().ActualHeight - listHeight) < 1,
            $"칸 {boxWidth:0}→{bulkBox.ActualWidth:0} · 목록 {listHeight:0}→{Find<ListBox>(window).First().ActualHeight:0}");
        await Do("같은 말 칸 비우기", () => bulkBox.Text = "", window);
        Expect("문장 세기는 받은 값에서 시작", window.LineWeightShown && window.LineWeight == 1.3, $"{window.LineWeight}");
        Expect("모델 고르기가 없으면 숨김", !window.RetryModelShown && !Find<ComboBox>(window).Any(x => x.IsVisible && x.Items.Count > 0 && x.Items[0] is App.ViewModels.Fixing.RetryOption));
        Expect("확인할 것만 먼저", window.Shown.Count == 12, $"{window.Shown.Count}줄");
        Expect("[넣기] 수", window.InsertText == "288장 넣기", window.InsertText);
        await Do("전체 보기", () => window.ShowRows(ReviewFilter.All), window);
        Expect("전체 300줄", window.Shown.Count == 300, $"{window.Shown.Count}줄");
        await Do("빈 줄 하나 손으로 채우기", () => rows[0].Fix.En = "A woman waters the plants on a balcony at noon", window);
        await Do("확인할 것 다시 세기", () => Task.Delay(500), window);
        Expect("고친 줄은 확인할 것에서 빠지고 넣기 수가 늚", rows[0].Doubts.Count == 0 && window.InsertText == "289장 넣기", window.InsertText);

        var picked = rows.Skip(1).Take(5).ToList();
        var progress = new List<string>();
        window.BulkProgress += progress.Add;
        await Do("고른 줄 5개 다시 받기", () => window.RetryRows(picked), window);
        Expect("진행 n/m", progress.Contains("다시 받는 중 1/5") && progress.Contains("다시 받는 중 5/5"), string.Join(" · ", progress));
        Expect("5줄 다 바뀜", picked.All(r => r.Fix.En.StartsWith("retried ", StringComparison.Ordinal)));
        await Do("고른 줄에 같은 말로 고치기", () => window.RefineRows(picked.Take(2).ToList(), "카메라를 보게"), window);
        Expect("지시를 붙여 고침", picked.Take(2).All(r => r.Fix.En.EndsWith("(카메라를 보게)", StringComparison.Ordinal)));
        await Do("끝까지 내리기", () => Find<ScrollViewer>(window).First(s => s.ScrollableHeight > 1000).ScrollToEnd(), window);

        await Do("문장 세기 1.5로", () => window.LineWeight = 1.5, window);
        var running = window.RetryRows(rows.Skip(100).Take(20).ToList());
        List<string> atInsert = [];
        await Do("받는 중에 넣기", () => { window.Finish(); atInsert = rows.Select(r => r.Fix.En).ToList(); }, window);
        await running;
        Expect("넣기는 도는 요청을 멈추고 늦은 답은 버림", rows.All(r => !r.Fix.IsBusy) && rows.Select(r => r.Fix.En).SequenceEqual(atInsert)
            && rows.Skip(100).Take(20).Any(r => !r.Fix.En.StartsWith("retried ", StringComparison.Ordinal)));
        Expect("넣을 문장 289장 · 고른 세기 1.5", window.Choice is { Lines.Count: 289, LineWeight: 1.5 }, $"{window.Choice?.Lines.Count} · {window.Choice?.LineWeight}");
        Expect("닫을 때 지금 글을 돌려줌(고친 줄 · 다시 받은 줄 표시)", kept is { Lines.Count: 300 } k && k.Lines["i0"].En == "A woman waters the plants on a balcony at noon"
            && k.Edited.Contains("i0") && picked.All(r => k.Edited.Contains(r.ImageId)) && k.Lines["i25"].En.Length == 0, $"{kept?.Lines.Count} · 고친 {kept?.Edited.Count}");

        Section("문장 확인 창: 이어지는 작품 300장 · 전제 3 · 이야기 쪽 40");
        var fast = new FakeFixHost { Delay = 1 };
        var story = Enumerable.Range(0, 300)
            .Select(i => new ReviewRow($"s{i}", $"{i:000}.png", Fix(fast, i < 40 ? "" : $"A woman kneels on the bed in scene {i}"), _ => null, story: i < 40))
            .ToList();
        var premises = new[] { "A wife films herself for her husband", "A woman meets a stranger at a bar", "A couple spends a night in a hotel" }
            .Select(p => new PremiseRow(Fix(fast, p))).ToList();
        var storySetup = new ReviewSetup(story, _ => (null, false), EmptyDoubts)
        {
            Premises = premises, StoryKo = "아내가 남편을 위해 자신을 찍는다.", StoryCardNames = ["표지", "대화"], LinesPremise = premises[0].Fix.En,
        };
        var storyWindow = OffScreen(new SentenceReviewWindow(storySetup), 920, 900);
        await Do("창 열기", storyWindow.Show, storyWindow);
        Expect("이야기 쪽은 처음 목록에 없음", storyWindow.Shown.Count == 260 && storyWindow.InsertText == "260장 넣기", $"{storyWindow.Shown.Count}줄 · {storyWindow.InsertText}");
        await Do("이야기 쪽 보기", () => storyWindow.ShowRows(ReviewFilter.Story), storyWindow);
        Expect("이야기 쪽 40줄", storyWindow.Shown.Count == 40, $"{storyWindow.Shown.Count}줄");
        Expect("처음엔 전제가 그대로", !storyWindow.PremiseChanged);
        await Do("첫 전제 빼기", () => premises[0].Use = false, storyWindow);
        Expect("'전제가 바뀌었습니다' 줄이 보임", storyWindow.PremiseChanged);
        await Do("전체 보기", () => storyWindow.ShowRows(ReviewFilter.All), storyWindow);
        await Do("보이는 줄 다시 받기(260줄)", storyWindow.RetryShown, storyWindow);
        Expect("다시 받은 뒤 줄이 사라짐", !storyWindow.PremiseChanged);
        await Do("이야기 쪽 하나에 문장 쓰기", () => story[0].Fix.En = "A woman undresses in front of the mirror", storyWindow);
        Expect("문장이 생긴 이야기 쪽은 넣을 줄이 됨", !story[0].IsStory && story[0].Use && storyWindow.InsertText == "261장 넣기", storyWindow.InsertText);
        await Do("넣기", () => storyWindow.Finish(), storyWindow);
        var choice = storyWindow.Choice;
        Expect("고른 전제 2개 · 이야기 카드 39장 끄기", choice is { Premises.Count: 2, DisableStoryCards: true } && choice.TurnOff.Count == 39 && choice.Lines.Count == 261,
            $"{choice?.Premises.Count} · {choice?.TurnOff.Count} · {choice?.Lines.Count}");
    }
}
