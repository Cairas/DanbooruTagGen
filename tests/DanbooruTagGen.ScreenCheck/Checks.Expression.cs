using DanbooruTagGen.Core.Workbench.Writing;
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
