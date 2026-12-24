using DanbooruTagGen.Core.Workbench.Reading;
using DanbooruTagGen.Core.Workbench.Writing;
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
    }

    /// <summary>자율 정책 C: 첫 창의 [앱이 바로 고칠 것] — 처음에는 모두, 끈 것이 [시작]에 실리고 다음에도 남음, JoyCaption만이면 회색,
    /// 설정의 처음 값(예전 파일에 없어도 모두), 앱이 만드는 문장 분석이 그 값을 싣는다.</summary>
    private static async Task MendKindsAsync(WorkbenchViewModel workbench)
    {
        Section("앱이 바로 고칠 것: 첫 창");
        var dialog = OffScreen(new ReadKindDialog(ImagesKind.Story, (_, _) => new ReadCounts(3, 0, 0), new ReadMode(LlmModels.Qwen3Vl8B.Id, Caption: true), null), 560, 760);
        await Do("창 열기", dialog.Show, dialog);
        var boxes = ReadKindDialog.MendKinds.Select(k => Find<CheckBox>(dialog).Single(c => Equals(c.Content, k.Name))).ToList();
        Expect("네 칸 모두 켜짐", boxes.All(b => b is { IsChecked: true, IsEnabled: true }));
        Expect("안내(끈 것은 확인할 것으로만)", Find<WrapPanel>(dialog).Any(w => w.ToolTip is string tip && tip.Contains("'확인할 것'으로만", StringComparison.Ordinal)));
        await Do("JoyCaption만 고르기", () => Find<ComboBox>(dialog).Single().SelectedIndex = LlmModels.Writers.Count, dialog);
        Expect("JoyCaption만이면 회색(고른 것은 남음)", boxes.All(b => b is { IsEnabled: false, IsChecked: true }));
        await Do("글 모델 다시 고르기", () => Find<ComboBox>(dialog).Single().SelectedIndex = 0, dialog);
        await Do("몸속 보기 · 없는 것 끄기", () => { boxes[3].IsChecked = false; boxes[1].IsChecked = false; }, dialog);
        await Do("[시작]", () => Find<Button>(dialog).Single(b => b.Content as string == "시작").RaiseEvent(new RoutedEventArgs(Button.ClickEvent)), _window);
        Expect("[시작]에 실림", dialog.Result is { Mend: IssueKinds.Looks | IssueKinds.Vague }, $"{dialog.Result?.Mend}");

        var none = OffScreen(new ReadKindDialog(ImagesKind.Separate, (_, _) => new ReadCounts(3, 0, 0), new ReadMode(LlmModels.Qwen3Vl8B.Id, Caption: false), null,
            mend: IssueKinds.None), 560, 760);
        await Do("지난번에 모두 끈 창", none.Show, none);
        Expect("끈 것이 남음", ReadKindDialog.MendKinds.All(k => Find<CheckBox>(none).Single(c => Equals(c.Content, k.Name)).IsChecked == false));
        none.Close();

        Section("앱이 바로 고칠 것: 설정 · 문장 분석");
        Expect("처음 값은 모두", new Settings().AutoMendKinds == IssueKinds.All);
        var file = Path.Combine(AppPaths.AppDataDir, "mend-" + Guid.NewGuid().ToString("N") + ".json");
        try
        {
            File.WriteAllText(file, "{}");
            Expect("예전 설정 파일(값 없음)도 모두", JsonStore.LoadOrDefault(file, new Settings()).AutoMendKinds == IssueKinds.All);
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
