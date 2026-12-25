using System.Windows.Controls.Primitives;
using DanbooruTagGen.App.ViewModels.Characters;
using DanbooruTagGen.App.Views.Characters;
using DanbooruTagGen.Core.Characters;
using DanbooruTagGen.Core.Workbench.Writing;
using static DanbooruTagGen.ScreenCheck.Probe;

namespace DanbooruTagGen.ScreenCheck;

internal static partial class Checks
{
    /// <summary>가짜 캐릭터 호스트: 모델 없이 문장 "머리, write N", 뜻 "뜻 문장", 말로 고치기는 지시를 붙인 글. 파일에 쓰지 않는다.</summary>
    private sealed class FakeCharacterHost(FixInstructionsStore instructions) : ICharacterHost
    {
        private int _writes;
        /// <summary>말로 고치기가 답하기까지(멈춰도 답을 돌려준다 — 늦게 온 답을 버리는지 보려고).</summary>
        public int Delay { get; set; } = 20;
        public FixInstructionsStore Instructions => instructions;

        public Task<CharacterData?> DataAsync() => Task.FromResult<CharacterData?>(null);
        public bool EnsureModel() => true;

        public Task<WriterCall<IReadOnlyList<string?>>> ToEnglishAsync(IReadOnlyList<string> texts, CancellationToken ct) =>
            Task.FromResult(new WriterCall<IReadOnlyList<string?>>(texts.Select(t => (string?)t).ToList(), null));

        public async Task<WriterCall<IReadOnlyList<PersonText>>> WriteAsync(IReadOnlyList<PersonSpec> people, bool longer, Action<int, IReadOnlyList<PersonText>> got, CancellationToken ct)
        {
            var texts = people.Select(p => new PersonText($"{p.Head}, write {++_writes}", "", false, [])).ToList();
            got(0, texts);
            await Task.Delay(30, ct);   // 화면 스레드로 보낸 것이 먼저 들어가게
            return new(texts, null);
        }

        public async Task<WriterCall<IReadOnlyList<string>>> ToKoreanAsync(IReadOnlyList<PersonToKorean> sentences, Action<int, IReadOnlyList<string>> got, CancellationToken ct)
        {
            var texts = sentences.Select(s => "뜻 " + s.En).ToList();
            got(0, texts);
            await Task.Delay(30, ct);
            return new(texts, null);
        }

        public async Task<WriterCall<PersonText>> RefineAsync(PersonSpec person, string en, string instruction, CancellationToken ct)
        {
            await Task.Delay(Delay, CancellationToken.None);
            return instruction == "실패" ? new(null, "고치지 못했습니다.") : new(new PersonText($"{en} ({instruction})", "", false, []), null);
        }

        public MixChoices LoadChoices() => new();
        public void SaveChoices(MixChoices choices) { }
        public string KoreanOf(string tag) => "";
        public Pool? PickPool(string title, string okText) => null;
        public CharacterSaved? SaveNewPool(IReadOnlyList<string> lines, string suggestedName) => null;
        public CharacterSaved? AddTo(Pool pool, IReadOnlyList<string> lines) => null;
        public CharacterSaved? Replace(Pool pool, IReadOnlyList<(string Old, string New)> lines) => null;
        public CharacterSaved? AddToWorkbench(IReadOnlyList<string> lines, string? preferred, string newAxisLabel) => null;
        public void Rest() { }
        public void Copy(string text) { }
        public int Ask(string title, string message, int cancelIndex, params string[] buttons) => cancelIndex;
    }

    private static async Task CharacterFixAsync()
    {
        Section("캐릭터 줄 고치기");
        var host = new FakeCharacterHost(_main.FixInstructions);
        var vm = new CharacterBuilderViewModel(host) { TabIndex = 1, CountText = "2" };
        var view = new CharacterBuilderView { DataContext = vm };
        var window = Host(view, 1200, 800);
        await Do("탭 열기", window.Show, window);
        await Do("조합 만들기", () => vm.MixCommand.Execute(null), window);
        Expect("두 명", vm.MixedRows.Count == 2, vm.Status);
        bool Settled() => vm is { IsBusy: false, KoreanStatus.Length: 0 } && vm.MixedRows.All(r => r.Ko.Length > 0);
        await Do("문장 만들기", () => vm.WriteCommand.ExecuteAsync(null), window, Settled);
        var row = vm.MixedRows[0];
        string first = row.En, firstKo = row.Ko;
        Expect("문장과 뜻", first.Contains("write") && firstKo == "뜻 " + first, $"{first} / {firstKo}");
        Expect("처음엔 ↶ 없음", !row.CanUndo);

        var other = vm.MixedRows[1];
        string otherKo = other.Ko;
        await Do("다른 줄 손으로 고치기", () => other.En += " by hand", window);
        Expect("손으로 고친 줄의 뜻에 '고치기 전 뜻' 표시", other.KoIsOld && other.Ko == otherKo, other.Ko);

        row.Instruction = "  더 짧게  ";
        await Do("말로 고치기", () => vm.RefinePersonCommand.ExecuteAsync(row), window, Settled);
        Expect("뜻을 채울 때 손으로 고친 줄도 새로", other.Ko == "뜻 " + other.En && !other.KoIsOld, other.Ko);
        Expect("지시대로 고침 · 지시 칸 비움", row.En == first + " (더 짧게)" && row.Instruction.Length == 0, row.En);
        Expect("고친 문장의 뜻을 다시 받음", row.Ko == "뜻 " + row.En, row.Ko);
        Expect("최근 말에 남음", _main.FixInstructions.Recent.FirstOrDefault() == "더 짧게");
        Expect("↶ 생김", row.CanUndo);

        await Do("손으로 고치기", () => row.En += " by hand", window);
        await Do("다시 쓰기", () => vm.RewriteCommand.ExecuteAsync(row), window, Settled);
        Expect("다시 쓴 문장", row.En != first && row.En.Contains("write"), row.En);
        await Do("↶ 세 번", () => { for (int i = 0; i < 3; i++) vm.UndoPersonCommand.Execute(row); }, window);
        Expect("처음 문장과 뜻으로", row.En == first && row.Ko == firstKo && !row.CanUndo, $"{row.En} / {row.Ko}");

        host.Delay = 300;
        row.Instruction = "더 길게";
        var pending = vm.RefinePersonCommand.ExecuteAsync(row);
        vm.StopCommand.Execute(null);
        await Do("멈춘 고치기", () => pending, window);
        Expect("멈춘 뒤 온 답은 넣지 않음", row.En == first && !row.CanUndo && !vm.IsBusy, row.En);

        pending = vm.RefinePersonCommand.ExecuteAsync(row);
        row.En = first + " typed";
        await Do("고치는 사이 손으로 바꾸기", () => pending, window);
        Expect("손으로 바꾼 글을 덮지 않음", row.En == first + " typed", row.En);
        row.Instruction = "실패";
        await Do("고치지 못하는 말로 고치기", () => vm.RefinePersonCommand.ExecuteAsync(row), window, Settled);
        Expect("고치지 못한 말은 최근 말에 없음 · 지시 칸은 그대로", !_main.FixInstructions.Recent.Contains("실패") && row.Instruction == "실패", vm.Status);
        host.Delay = 20;

        _main.FixInstructions.Save("머리를 더 길게");
        var drop = Find<Button>(view).First(b => Equals(b.Content, "▾") && ReferenceEquals(b.DataContext, row));
        await Do("자주 쓰는 말 ▾", () => drop.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent)), window);
        Expect("▾에 저장한 말", view.Instructions is { IsOpen: true } p && PopupTexts(p).Contains("머리를 더 길게"));
        if (view.Instructions is { } popup)
        {
            await Do("저장한 말 고르기", () => PickIn(popup, "머리를 더 길게"), window);
            Expect("지시 칸에 들어감 · 목록 닫힘", row.Instruction == "머리를 더 길게" && !popup.IsOpen, row.Instruction);
        }
        _main.FixInstructions.Remove("머리를 더 길게");
        _main.FixInstructions.Remove("더 짧게");
        _main.FixInstructions.Remove("더 길게");
        window.Close();
    }

    /// <summary>가짜 문장 만들기 호스트: 후보 하나, 다듬기는 지시를 붙인 글.</summary>
    private sealed class FakeWriterHost : ISentenceWriterHost
    {
        public IReadOnlyList<WriterTargetOption> Targets() => [new("새 변주 축", new WriteToNewAxis())];
        public bool IsModelOn => true;

        public Task<WriterBulkResult> CandidatesAsync(string request, WriterTarget target, bool showConcept, bool spread, IReadOnlyList<string> shown, int count,
            IReadOnlyList<string> banned, Action<WriterBatch> onBatch, CancellationToken ct)
        {
            var batch = new WriterBatch([new WriterCandidate("A woman reads by the window.", "창가에서 책을 읽는다")], new Dictionary<DropReason, int>(), WriterFailure.None);
            onBatch(batch);
            return Task.FromResult(new WriterBulkResult(batch, WriterBulkStop.Done, null));
        }

        public Task<WriterCall<RefineResult>> RefineAsync(WriterCandidate original, string instruction, string request, WriterTarget target, bool showConcept, CancellationToken ct) =>
            Task.FromResult(instruction == "실패" ? new WriterCall<RefineResult>(null, "고치지 못했습니다.")
                : new WriterCall<RefineResult>(new RefineResult(new WriterCandidate($"{original.En} ({instruction})", "고침"), RefineOutcome.Changed), null));

        public Task<WriterCall<IReadOnlyList<string>>> SynonymsAsync(IReadOnlyList<string> words, IReadOnlyList<string> sentences, CancellationToken ct) =>
            Task.FromResult(new WriterCall<IReadOnlyList<string>>([], null));

        public WriterInserted Insert(WriterTarget target, IReadOnlyList<Written> sentences, double weight) => new("", target);
        public WriterTarget? ChoosePool() => null;
        public string PoolNote(WriteToPool pool) => "";
        public Task<WriterCall<IdeasResult>> IdeasAsync(IReadOnlyCollection<string> shown, CancellationToken ct) =>
            Task.FromResult(new WriterCall<IdeasResult>(null, "제안 없음"));
    }

    private static async Task WriterInstructionsAsync()
    {
        Section("문장 만들기 창의 자주 쓰는 말");
        var window = OffScreen(new SentenceWriterWindow(new FakeWriterHost(), new WriteToNewAxis()) { InstructionStore = _main.FixInstructions }, 800, 680);
        await Do("창 열기", window.Show, window);
        Find<TextBox>(window).First(t => t.MaxLength == WriterPrompts.MaxRequest).Text = "a woman reading";
        var make = Find<Button>(window).First(b => Equals(b.Content, "만들기"));
        await Do("만들기", () => Click(make), window, () => window.Pending.IsCompleted);
        await Do("다듬기 열기", () => Find<Button>(window).First(b => Equals(b.Content, "다듬기")).RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent)), window);
        _main.FixInstructions.Save("배경을 숲으로");
        var drop = Find<Button>(window).FirstOrDefault(b => Equals(b.Content, "▾") && b.IsVisible);
        Expect("다듬기 칸에 ▾", drop is not null);
        if (drop is null) { window.Close(); return; }
        await Do("▾", () => drop.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent)), window);
        Expect("▾에 저장한 말", window.Instructions is { IsOpen: true } p && PopupTexts(p).Contains("배경을 숲으로"));
        var instruction = Find<TextBox>(window).First(t => t.ToolTip is string tip && tip.StartsWith("예: 카메라"));
        if (window.Instructions is { } popup)
        {
            await Do("저장한 말 고르기", () => PickIn(popup, "배경을 숲으로"), window);
            Expect("다듬기 칸에 들어감", instruction.Text == "배경을 숲으로", instruction.Text);
        }
        instruction.Text = "카메라를 보게";
        await Do("고치기", () => Click(Find<Button>(window).First(b => Equals(b.Content, "고치기"))), window, () => window.Pending.IsCompleted);
        Expect("고친 지시가 최근 말에 남음", _main.FixInstructions.Recent.FirstOrDefault() == "카메라를 보게");
        var candidate = Find<TextBox>(window).First(t => t.Text.StartsWith("A woman reads"));
        Expect("후보가 고쳐짐", candidate.Text.EndsWith("(카메라를 보게)"), candidate.Text);
        await Do("다듬기 다시 열기", () => Click(Find<Button>(window).First(b => Equals(b.Content, "다듬기"))), window);
        instruction.Text = "실패";
        await Do("고치지 못하는 말로 고치기", () => Click(Find<Button>(window).First(b => Equals(b.Content, "고치기"))), window, () => window.Pending.IsCompleted);
        Expect("고치지 못한 말은 최근 말에 없음", !_main.FixInstructions.Recent.Contains("실패"));
        _main.FixInstructions.Remove("배경을 숲으로");
        _main.FixInstructions.Remove("카메라를 보게");
        window.Close();
    }

    private static Task Click(Button button)
    {
        button.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
        return Task.CompletedTask;
    }

    /// <summary>▾ 목록에 보이는 글(그리지 않아도 읽히게 논리 트리로).</summary>
    private static List<string> PopupTexts(Popup popup) => Logical(popup.Child).OfType<TextBlock>().Select(t => t.Text).ToList();

    /// <summary>▾ 목록에서 그 글의 줄을 누른다.</summary>
    private static void PickIn(Popup popup, string text) =>
        Logical(popup.Child).OfType<Button>().First(b => b.Content is TextBlock { Text: var t } && t == text).RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));

    private static IEnumerable<DependencyObject> Logical(object? o)
    {
        if (o is not DependencyObject d) yield break;
        yield return d;
        foreach (var child in LogicalTreeHelper.GetChildren(d))
            foreach (var deeper in Logical(child)) yield return deeper;
    }
}
