using DanbooruTagGen.Core.Workbench.Reading;
using DanbooruTagGen.Core.Workbench.Writing;
using DanbooruTagGen.Core.Workbench;
using DanbooruTagGen.Llm;
using static DanbooruTagGen.ScreenCheck.Probe;

namespace DanbooruTagGen.ScreenCheck;

/// <summary>컨셉 표현 개선(설계 2026-12-25)의 창 쪽. 모델은 켜지 않는다 — 가짜 호스트 · 가짜 채팅의 답만 본다.</summary>
internal static partial class Checks
{
    /// <summary>문장 만들기 후보 하나를 정해 둔 답으로 돌려주는 호스트(덜어 낸 생김새 · 살펴볼 말 표시 보기).</summary>
    private sealed class NoteWriterHost(WriterCandidate answer) : ISentenceWriterHost
    {
        public IReadOnlyList<WriterTargetOption> Targets() => [new("새 변주 축", new WriteToNewAxis())];
        public bool IsModelOn => true;

        public Task<WriterBulkResult> CandidatesAsync(string request, WriterTarget target, bool showConcept, bool spread, IReadOnlyList<string> shown, int count,
            IReadOnlyList<string> banned, Action<WriterBatch> onBatch, CancellationToken ct)
        {
            var batch = new WriterBatch([answer], new Dictionary<DropReason, int>(), WriterFailure.None);
            onBatch(batch);
            return Task.FromResult(new WriterBulkResult(batch, WriterBulkStop.Done, null));
        }

        public Task<WriterCall<RefineResult>> RefineAsync(WriterCandidate original, string instruction, string request, WriterTarget target, bool showConcept, CancellationToken ct) =>
            Task.FromResult(new WriterCall<RefineResult>(null, "고치지 못했습니다."));

        public Task<WriterCall<IReadOnlyList<string>>> SynonymsAsync(IReadOnlyList<string> words, IReadOnlyList<string> sentences, CancellationToken ct) =>
            Task.FromResult(new WriterCall<IReadOnlyList<string>>([], null));

        public WriterInserted Insert(WriterTarget target, IReadOnlyList<Written> sentences, double weight) => new("", target);
        public WriterTarget? ChoosePool() => null;
        public string PoolNote(WriteToPool pool) => "";
        public Task<WriterCall<IdeasResult>> IdeasAsync(IReadOnlyCollection<string> shown, CancellationToken ct) =>
            Task.FromResult(new WriterCall<IdeasResult>(null, "제안 없음"));
    }

    /// <summary>컨셉 바탕 때문에 뺀 방향을 돌려주는 호스트(설계 2026-12-29 AG) — 나머지는 <see cref="NoteWriterHost"/>와 같다.</summary>
    private sealed class DirectionWriterHost(WriterDirectionPlan plan) : ISentenceWriterHost
    {
        private readonly NoteWriterHost _inner = new(new WriterCandidate("Her whole body glistens with sweat", "온몸이 땀으로 번들거린다", "몸의 반응"));
        public IReadOnlyList<WriterTargetOption> Targets() => _inner.Targets();
        public bool IsModelOn => true;
        public WriterDirectionPlan DirectionsFor(WriterTarget target) => plan;

        public Task<WriterBulkResult> CandidatesAsync(string request, WriterTarget target, bool showConcept, bool spread, IReadOnlyList<string> shown, int count,
            IReadOnlyList<string> banned, Action<WriterBatch> onBatch, CancellationToken ct) =>
            _inner.CandidatesAsync(request, target, showConcept, spread, shown, count, banned, onBatch, ct);

        public Task<WriterCall<RefineResult>> RefineAsync(WriterCandidate original, string instruction, string request, WriterTarget target, bool showConcept, CancellationToken ct) =>
            _inner.RefineAsync(original, instruction, request, target, showConcept, ct);

        public Task<WriterCall<IReadOnlyList<string>>> SynonymsAsync(IReadOnlyList<string> words, IReadOnlyList<string> sentences, CancellationToken ct) =>
            _inner.SynonymsAsync(words, sentences, ct);

        public WriterInserted Insert(WriterTarget target, IReadOnlyList<Written> sentences, double weight) => _inner.Insert(target, sentences, weight);
        public WriterTarget? ChoosePool() => null;
        public string PoolNote(WriteToPool pool) => "";
        public Task<WriterCall<IdeasResult>> IdeasAsync(IReadOnlyCollection<string> shown, CancellationToken ct) => _inner.IdeasAsync(shown, ct);
    }

    /// <summary>[여러 방향으로]: 축이 맡은 칸 · 그림 장면이 정한 칸을 바꾸는 방향은 빼고, 창이 그 수와 까닭을 보인다(설계 2026-12-29 AG).</summary>
    private static async Task WriterDirectionsAsync()
    {
        Section("문장 만들기: 컨셉 바탕 때문에 뺀 방향");
        var basis = new ConceptBase(Elsewhere.Position, PictureCards: 3, WrittenCards: 0);
        var axis = new WriteToNewAxis();
        var plan = new WriterDirectionPlan(WriterDirections.For(axis, basis), WriterDirections.Skipped(axis, basis));
        var window = OffScreen(new SentenceWriterWindow(new DirectionWriterHost(plan), axis), 800, 680);
        await Do("창 열기", window.Show, window);
        var spread = Find<CheckBox>(window).First(c => Equals(c.Content, "여러 방향으로"));
        await Do("여러 방향으로 켜기", () => spread.IsChecked = true, window);
        var count = Find<TextBlock>(window).FirstOrDefault(t => t.IsVisible && t.Text.StartsWith("방향 ", StringComparison.Ordinal));
        Expect("방향 수에 뺀 수", count?.Text == "방향 3개(뺀 것 2개)", count?.Text ?? "(없음)");
        Expect("마우스를 올리면 무엇을 왜 뺐는지", count?.ToolTip is string tip && tip.Contains("자세 디테일(켜진 체위 축이 정함)", StringComparison.Ordinal)
            && tip.Contains("구도·카메라(그림에서 온 장면이 정함)", StringComparison.Ordinal), count?.ToolTip as string ?? "(없음)");
        Find<TextBox>(window).First(t => t.MaxLength == WriterPrompts.MaxRequest).Text = "몸의 반응";
        await Do("만들기", () => Click(Find<Button>(window).First(b => Equals(b.Content, "만들기"))), window, () => window.Pending.IsCompleted);
        Expect("상태 줄에 뺀 방향", Find<TextBlock>(window).Any(t => t.Text.Contains("뺀 방향: 자세 디테일(켜진 체위 축이 정함)", StringComparison.Ordinal)));
        await Do("여러 방향으로 끄기", () => spread.IsChecked = false, window);
        Expect("끄면 개수 칸으로", count is null || !count.IsVisible);
        window.Close();
    }

    /// <summary>자율 정책 C: 첫 창의 [앱이 바로 고칠 것] — 처음에는 모두, 끈 것이 [시작]에 실리고 다음에도 남음, JoyCaption만이면 회색,
    /// 설정의 처음 값(예전 파일에 없어도 모두), 앱이 만드는 문장 분석이 그 값을 싣는다.</summary>
    private static async Task MendKindsAsync(WorkbenchViewModel workbench)
    {
        Section("앱이 바로 고칠 것: 첫 창");
        var dialog = OffScreen(new ReadKindDialog(ImagesKind.Story, (_, _, _) => new ReadCounts(3, 0, 0), new ReadMode(LlmModels.Qwen3Vl8B.Id, Caption: true), null), 560, 760);
        await Do("창 열기", dialog.Show, dialog);
        var boxes = ReadKindDialog.MendKinds.Select(k => Find<CheckBox>(dialog).Single(c => Equals(c.Content, k.Name))).ToList();
        Expect("네 칸 모두 켜짐", boxes.All(b => b is { IsChecked: true, IsEnabled: true }));
        Expect("안내(끈 것은 확인할 것으로만)", Find<WrapPanel>(dialog).Any(w => w.ToolTip is string tip && tip.Contains("'확인할 것'으로만", StringComparison.Ordinal)));
        await Do("JoyCaption만 고르기", () => ModelBox(dialog).SelectedIndex = LlmModels.Writers.Count, dialog);
        Expect("JoyCaption만이면 회색(고른 것은 남음)", boxes.All(b => b is { IsEnabled: false, IsChecked: true }));
        await Do("글 모델 다시 고르기", () => ModelBox(dialog).SelectedIndex = 0, dialog);
        await Do("몸속 보기 · 없는 것 끄기", () => { boxes[3].IsChecked = false; boxes[1].IsChecked = false; }, dialog);
        await Do("[시작]", () => Find<Button>(dialog).Single(b => b.Content as string == "시작").RaiseEvent(new RoutedEventArgs(Button.ClickEvent)), _window);
        Expect("[시작]에 실림", dialog.Result is { Mend: IssueKinds.Looks | IssueKinds.Vague | IssueKinds.Unseen }, $"{dialog.Result?.Mend}");

        var none = OffScreen(new ReadKindDialog(ImagesKind.Separate, (_, _, _) => new ReadCounts(3, 0, 0), new ReadMode(LlmModels.Qwen3Vl8B.Id, Caption: false), null,
            mend: IssueKinds.None), 560, 760);
        await Do("지난번에 모두 끈 창", none.Show, none);
        Expect("끈 것이 남음", ReadKindDialog.MendKinds.All(k => Find<CheckBox>(none).Single(c => Equals(c.Content, k.Name)).IsChecked == false));
        none.Close();

        Section("앱이 바로 고칠 것: 설정 · 문장 분석");
        Expect("처음 값은 모두(그림에 없는 것도)", new Settings().AutoMendKinds == (IssueKinds.All | IssueKinds.Unseen));
        var file = Path.Combine(AppPaths.AppDataDir, "mend-" + Guid.NewGuid().ToString("N") + ".json");
        try
        {
            File.WriteAllText(file, "{}");
            Expect("예전 설정 파일(값 없음)도 모두", JsonStore.LoadOrDefault(file, new Settings()).AutoMendKinds == (IssueKinds.All | IssueKinds.Unseen));
        }
        finally { File.Delete(file); }
        var llm = workbench.Llm;
        var was = llm.AutoMend;
        try
        {
            llm.AutoMend = IssueKinds.Vague;
            Expect("문장 분석이 고른 종류를 실음", workbench.NewReader(new RecordingChat(_ => "{}")).Mend == IssueKinds.Vague);
        }
        finally { llm.AutoMend = was; }
    }

    /// <summary>[모두에 요청…]: 컨셉의 문장이 자리와 함께 줄로 나오고, 범위 고르기가 줄을 거르고, 체크한 줄에만 차례로 보내고,
    /// [넣기]는 바뀌고 체크한 줄만 그 자리에(세기 그대로) 되돌리기 한 번. 모델은 가짜 — 받은 문장 뒤에 말을 붙여 돌려준다.</summary>
    private static async Task ConceptRequestAsync(WorkbenchViewModel workbench)
    {
        Section("모두에 요청");
        const string axisText = "she looks over her shoulder at the viewer with a soft blush";
        const string axisTwo = "she bites her lower lip and looks straight into the camera";
        var recipe = workbench.Document.Recipe;
        recipe.Slots.Add(new RandomPoolSlot { Label = "점검 표정", Tags = { $"({axisText}:1.2)", $"({axisTwo}:1.1)", "smile" } });
        workbench.Commit("점검 문장");
        int axisSlot = recipe.Slots.Count - 1;

        var chat = new RecordingChat(ask =>
        {
            var original = ask.User.Split('\n').FirstOrDefault(l => l.StartsWith("Original sentence: ", StringComparison.Ordinal))?["Original sentence: ".Length..].Trim() ?? "";
            return System.Text.Json.JsonSerializer.Serialize(new { change = "wet with sweat", en = original + ", her skin wet with sweat", ko = "땀에 젖은" });
        });
        await using var session = new FixSession(workbench.Llm, () => _window, "점검") { ChatOverride = _ => chat };
        var rows = workbench.RequestRowsOf(session);
        var axisRows = rows.Where(r => r.Sentence.At.SlotIndex == axisSlot).ToList();
        Expect("축의 문장 둘이 자리 이름과 함께(태그는 뺌)", axisRows.Count == 2 && axisRows.All(r => r.Where == "변주 축 '점검 표정'") && axisRows[0].Fix.En == axisText,
            string.Join(" / ", axisRows.Select(r => r.Where + ": " + r.Fix.En)));

        var window = OffScreen(new ConceptRequestWindow(rows, session), 940, 760);
        await Do("창 열기", window.Show, window);
        var scope = Find<ComboBox>(window).First(c => ReferenceEquals(c.ItemsSource, ConceptRequestWindow.Scopes));
        await Do("범위: 변주 축", () => scope.SelectedIndex = 2, window);
        var send = Find<Button>(window).First(b => Equals(b.Content, ConceptRequestWindow.SendText));
        Expect("말이 없으면 보내기 꺼짐", !send.IsEnabled);
        Find<TextBox>(window).First(t => t.ToolTip is string tip && tip.StartsWith("예: 더 노골적으로", StringComparison.Ordinal)).Text = "온몸이 땀에 젖게";
        await Do("두 번째 줄 끄기", () => axisRows[1].Use = false, window);
        int asksBefore = chat.Asks.Count;
        await Do("체크한 줄에 보내기", () => Click(send), window, () => window.Pending.IsCompleted);
        Expect("보이고 체크한 줄에만 보냄", chat.Asks.Count - asksBefore == rows.Count(r => r.Sentence.Place == ConceptPlace.Axis && r.Use),
            $"{chat.Asks.Count - asksBefore}번");
        Expect("보낸 줄이 바뀜 · 끈 줄은 그대로", axisRows[0].Changed && axisRows[0].Fix.En.EndsWith("wet with sweat", StringComparison.Ordinal) && !axisRows[1].Changed, axisRows[0].Fix.En);
        Expect("요청에 말이 실림", chat.Asks.Count > 0 && chat.Asks[^1].User.Contains("온몸이 땀에 젖게", StringComparison.Ordinal));
        await Do("두 번째 줄 다시 켜기", () => axisRows[1].Use = true, window);
        int steps = workbench.Document.ChangeCount;
        await Do("[넣기]", () => window.Finish(), _window);
        Expect("넣을 줄은 바뀐 것만", window.Chosen is { Count: var n } && n == rows.Count(r => r.Use && r.Changed) && window.Chosen.Contains(axisRows[0]) && !window.Chosen.Contains(axisRows[1]),
            $"{window.Chosen?.Count}");
        int placed = 0;
        await Do("그 자리에 넣기", () => placed = workbench.ApplyRequested(window.Chosen!), _window);
        var axis = (RandomPoolSlot)workbench.Document.Recipe.Slots[axisSlot];
        Expect("세기 그대로 그 자리에 · 되돌리기 한 단계", placed >= 1 && axis.Tags[0] == $"({axisText}, her skin wet with sweat:1.2)" && axis.Tags[1] == $"({axisTwo}:1.1)"
            && workbench.Document.ChangeCount == steps + 1, string.Join(" | ", axis.Tags));
        await Do("되돌리기", () => workbench.UndoCommand.Execute(null), _window);
        var back = (RandomPoolSlot)workbench.Document.Recipe.Slots[axisSlot];
        Expect("되돌리기 한 번에 원래 문장", back.Tags[0] == $"({axisText}:1.2)", back.Tags[0]);
        await Do("점검 축 지우기", () => workbench.UndoCommand.Execute(null), _window);
    }

    private static async Task WriterNotesAsync()
    {
        Section("문장 만들기: 덜어 낸 생김새 · 살펴볼 말");
        var answer = new WriterCandidate("A woman kneels on the bed while an x-ray inset shows it", "여자가 침대에 무릎을 꿇는다") { LooksTrimmed = true };
        var window = OffScreen(new SentenceWriterWindow(new NoteWriterHost(answer), new WriteToNewAxis()), 800, 680);
        await Do("창 열기", window.Show, window);
        Find<TextBox>(window).First(t => t.MaxLength == WriterPrompts.MaxRequest).Text = "무릎 꿇은 장면";
        await Do("만들기", () => Click(Find<Button>(window).First(b => Equals(b.Content, "만들기"))), window, () => window.Pending.IsCompleted);
        var notes = Find<TextBlock>(window).Where(t => t.IsVisible && t.Text.Contains("살펴볼 말", StringComparison.Ordinal)).ToList();
        Expect("후보 줄에 덜어 냄과 살펴볼 말", notes.Count == 1 && notes[0].Text.StartsWith("여자의 생김새를 덜어 냈습니다", StringComparison.Ordinal)
            && notes[0].Text.Contains("몸속 보기 'x-ray'", StringComparison.Ordinal), string.Join(" / ", notes.Select(n => n.Text)));
        Expect("상태 줄도 덜어 냄을 알림", Find<TextBlock>(window).Any(t => t.Text.Contains("1개는 여자의 생김새를 덜어 냈습니다", StringComparison.Ordinal)));
        var en = Find<TextBox>(window).First(t => t.Text.StartsWith("A woman kneels", StringComparison.Ordinal));
        await Do("손으로 고치기", () => en.Text = "A woman kneels on the bed", window);
        Expect("고치면 표시가 접힘", !Find<TextBlock>(window).Any(t => t.IsVisible && t.Text.Contains("생김새를 덜어 냈습니다(캐릭터", StringComparison.Ordinal) && !t.Text.Contains("개는")));
        window.Close();
    }
}
