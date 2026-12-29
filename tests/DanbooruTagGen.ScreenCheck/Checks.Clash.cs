using DanbooruTagGen.App.ViewModels.Workbench;
using DanbooruTagGen.App.Views.Workbench;
using DanbooruTagGen.Core.Generation;
using DanbooruTagGen.Core.Models;
using DanbooruTagGen.Core.Workbench;
using DanbooruTagGen.Core.Workbench.Writing;
using static DanbooruTagGen.ScreenCheck.Probe;

namespace DanbooruTagGen.ScreenCheck;

/// <summary>후보 옆에 바로 짚기(설계 2026-12-29 AH B). 모델은 켜지 않는다 — 창은 가짜 호스트, 작업대는 가짜 읽은 결과로 본다.</summary>
internal static partial class Checks
{
    private const string LyingText = "She lies on her back on the sand";
    private const string SweatText = "Her whole body glistens with sweat";
    private const string KneelText = "She kneels in the surf";
    private const string LyingNote = "장면 3개 중 2개와 자세가 다름(후보: 등을 대고 누움 · 예: 장면 › 침대 — 무릎 꿇음)";
    private const string KneelNote = CandidateClash.PoseOwnedNote;

    /// <summary>후보 둘을 주고, 견주기는 첫 번은 <see cref="Gate"/>가 열릴 때까지 기다렸다가 정해 둔 표시를 돌려주는 호스트.</summary>
    private sealed class ClashWriterHost : ISentenceWriterHost
    {
        public TaskCompletionSource Gate { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public List<IReadOnlyList<string>> Asked { get; } = new();
        public IReadOnlyList<WriterTargetOption> Targets() => [new("새 변주 축", new WriteToNewAxis())];
        public bool IsModelOn => true;

        public Task<WriterBulkResult> CandidatesAsync(string request, WriterTarget target, bool showConcept, bool spread, IReadOnlyList<string> shown, int count,
            IReadOnlyList<string> banned, Action<WriterBatch> onBatch, CancellationToken ct)
        {
            var batch = new WriterBatch([new WriterCandidate(LyingText, "모래 위에 등을 대고 눕는다"), new WriterCandidate(SweatText, "온몸이 땀으로 번들거린다")],
                new Dictionary<DropReason, int>(), WriterFailure.None);
            onBatch(batch);
            return Task.FromResult(new WriterBulkResult(batch, WriterBulkStop.Done, null));
        }

        public Task<WriterCall<RefineResult>> RefineAsync(WriterCandidate original, string instruction, string request, WriterTarget target, bool showConcept, CancellationToken ct) =>
            Task.FromResult(new WriterCall<RefineResult>(new RefineResult(new WriterCandidate(KneelText, "파도 속에 무릎 꿇는다"), RefineOutcome.Changed), null));

        public async Task<WriterCall<ClashNotes>> ClashNotesAsync(WriterTarget target, IReadOnlyList<string> candidates, IProgress<string>? status, CancellationToken ct)
        {
            Asked.Add(candidates);
            if (Asked.Count == 1)
            {
                status?.Report("장면 자세 읽는 중 1/2");
                await Gate.Task.WaitAsync(ct);
            }
            var notes = candidates.Select(c => c == LyingText ? LyingNote : c == KneelText ? KneelNote : null).ToList();
            return new(new ClashNotes(notes, CandidateClash.Summary(candidates.Count, notes.Count(n => n is not null), 0, 0)), null);
        }

        public Task<WriterCall<IReadOnlyList<string>>> SynonymsAsync(IReadOnlyList<string> words, IReadOnlyList<string> sentences, CancellationToken ct) =>
            Task.FromResult(new WriterCall<IReadOnlyList<string>>([], null));

        public WriterInserted Insert(WriterTarget target, IReadOnlyList<Written> sentences, double weight) => new("", target);
        public WriterTarget? ChoosePool() => null;
        public string PoolNote(WriteToPool pool) => "";
        public Task<WriterCall<IdeasResult>> IdeasAsync(IReadOnlyCollection<string> shown, CancellationToken ct) =>
            Task.FromResult(new WriterCall<IdeasResult>(null, "제안 없음"));
    }

    /// <summary>창: 후보는 바로 보이고 표시는 뒤에 채워진다 · 그 줄 아래 갈색 한 줄 · 손으로 고치면 접히고 되돌리면 다시 · 다듬은 줄만 다시 견줌.</summary>
    private static async Task WriterClashAsync()
    {
        Section("문장 만들기: 후보 옆 자세 · 장소 표시");
        var host = new ClashWriterHost();
        var window = OffScreen(new SentenceWriterWindow(host, new WriteToNewAxis()), 800, 680);
        await Do("창 열기", window.Show, window);
        Find<TextBox>(window).First(t => t.MaxLength == WriterPrompts.MaxRequest).Text = "해변에서";
        await Do("만들기(견주기는 기다리는 중)", () => Click(Find<Button>(window).First(b => Equals(b.Content, "만들기"))), window, () => host.Asked.Count == 1);
        TextBlock? Note(string text) => Find<TextBlock>(window).FirstOrDefault(t => t.IsVisible && t.Text == text);
        var lying = Find<TextBox>(window).First(t => t.Text == LyingText);
        Expect("후보는 바로 보이고 표시는 아직", Find<TextBox>(window).Any(t => t.Text == SweatText) && Note(LyingNote) is null);
        Expect("견주는 동안 상태 줄 둘째 줄에 진행", Find<TextBlock>(window).Any(t => t.Text.Contains("후보 2개", StringComparison.Ordinal)
            && t.Text.EndsWith(Environment.NewLine + "장면 자세 읽는 중 1/2", StringComparison.Ordinal)));
        Expect("견줄 글은 두 후보", host.Asked[0].SequenceEqual([LyingText, SweatText]), string.Join(" | ", host.Asked[0]));
        await Do("견주기 끝", () => { host.Gate.SetResult(); return Task.CompletedTask; }, window, () => window.Pending.IsCompleted);
        Expect("부딪히는 후보 아래에만 갈색 한 줄", Note(LyingNote) is { } shown && shown.Foreground == Brushes.SaddleBrown
            && Find<TextBlock>(window).Count(t => t.IsVisible && t.Foreground == Brushes.SaddleBrown && t.Text.StartsWith("장면 ", StringComparison.Ordinal)) == 1);
        Expect("상태 줄: 받은 수는 두고 다음 줄에 결과", Find<TextBlock>(window).Any(t => t.Text.Contains("후보 2개", StringComparison.Ordinal)
            && t.Text.EndsWith(Environment.NewLine + CandidateClash.Summary(2, 1, 0, 0), StringComparison.Ordinal)));
        await Do("손으로 고치기", () => lying.Text = LyingText + " at dusk", window);
        Expect("고친 글에는 표시를 보이지 않음", Note(LyingNote) is null);
        await Do("손으로 되돌리기", () => lying.Text = LyingText, window);
        Expect("그 글로 돌아오면 다시 보임", Note(LyingNote) is not null);

        var sweatRow = Find<TextBox>(window).First(t => t.Text == SweatText);
        var refine = Find<Button>(window).Where(b => Equals(b.Content, "다듬기")).ElementAt(1);
        await Do("둘째 후보 다듬기 열기", () => Click(refine), window);
        Find<TextBox>(window).Where(t => t.ToolTip is string tip && tip.StartsWith("예: 카메라", StringComparison.Ordinal)).ElementAt(1).Text = "파도 속에서 무릎 꿇게";
        await Do("고치기", () => Click(Find<Button>(window).First(b => Equals(b.Content, "고치기") && b.IsVisible)), window, () => window.Pending.IsCompleted);
        Expect("다듬은 그 줄만 다시 견줌", host.Asked.Count == 2 && host.Asked[1].SequenceEqual([KneelText]), string.Join(" / ", host.Asked.Select(a => string.Join(" | ", a))));
        Expect("다듬은 줄에 새 표시 · 앞 줄 표시는 그대로", sweatRow.Text == KneelText && Note(KneelNote) is not null && Note(LyingNote) is not null);
        Expect("상태 줄: 다듬기 결과 다음 줄에 견준 결과", Find<TextBlock>(window).Any(t => t.Text.EndsWith(Environment.NewLine + CandidateClash.Summary(1, 1, 0, 0), StringComparison.Ordinal)));
        window.Close();

        var plain = OffScreen(new SentenceWriterWindow(new NoteWriterHost(new WriterCandidate(SweatText, "온몸이 땀으로 번들거린다")), new WriteToNewAxis()), 800, 680);
        await Do("견주지 않는 호스트", plain.Show, plain);
        Find<TextBox>(plain).First(t => t.MaxLength == WriterPrompts.MaxRequest).Text = "땀";
        await Do("만들기", () => Click(Find<Button>(plain).First(b => Equals(b.Content, "만들기"))), plain, () => plain.Pending.IsCompleted);
        Expect("견줄 것이 없으면 상태 줄에 아무 말도 더하지 않음", !Find<TextBlock>(plain).Any(t => t.Text.Contains("견주", StringComparison.Ordinal)));
        plain.Close();
    }

    /// <summary>작업대: 카드 300장 컨셉에서 준비 · 마무리(화면 스레드 몫)가 0.3초 이하, 기억 없는 카드만 읽고 읽은 것은 카드에 기억, 표시가 맞게 붙는다.
    /// 점검 묶음은 되돌리고 기억한 자세 · 장소도 점검 전으로 돌린다.</summary>
    private static async Task ClashPrepAsync(WorkbenchViewModel workbench)
    {
        Section($"문장 만들기: 후보 옆 표시 준비(카드 {FakeData.Cards}장)");
        var recipe = workbench.Document.Recipe;
        var keptBefore = new Dictionary<string, SceneLabel>(workbench.Document.Meta.SceneLabels, StringComparer.Ordinal);
        const string Bundle = "점검 장면 300";
        var bundle = new AlternativeSlot { Label = Bundle };
        for (int i = 0; i < FakeData.Cards; i++)
        {
            var card = new AlternativeGroup { Label = $"카드 {i:000}", Weight = 1 };
            card.Tags.Add($"(The woman {(i % 2 == 0 ? "kneels" : "sits")} beside lantern number {i}:1.7)");
            bundle.Groups.Add(card);
        }
        recipe.Slots.Add(bundle);
        workbench.Commit(Bundle);
        try
        {
            // 짝수 카드는 전에 [어긋난 조합 찾기]가 읽어 둔 것처럼
            foreach (var card in bundle.Groups.Where((_, i) => i % 2 == 0)) workbench.Document.Meta.SceneLabels[PairText.Card(card)] = new SceneLabel("kneeling", CoherenceCheck.NoPosture);
            string[] candidates = [LyingText, SweatText];
            WorkbenchViewModel.ClashPrep? prep = null;
            var watch = Stopwatch.StartNew();
            await Do("준비(켜진 카드 · 기억 · 자세 축)", () => prep = workbench.PrepareClash(new WriteToNewAxis(), candidates), _window);
            var prepTime = watch.Elapsed;
            Expect("준비가 화면을 멈추지 않음(0.3초 이하)", prepTime.TotalMilliseconds <= 300 * Slowness, $"{prepTime.TotalMilliseconds:0} ms");
            if (prep is not { } p) { Expect("새 축 자리는 카드와 견줌", false); return; }
            bool Mine(LinePart s) => s.Where.StartsWith(Bundle, StringComparison.Ordinal);
            Expect("켜진 카드 모두 · 기억 없는 반만 읽을 것 · 후보 둘", p.ForAxis && p.Cards.Count(c => Mine(c.Scene)) == FakeData.Cards
                && p.Unread.Count(Mine) == FakeData.Cards / 2 && p.ToRead.Count == p.Unread.Count + 2,
                $"카드 {p.Cards.Count(c => Mine(c.Scene))} · 읽을 것 {p.Unread.Count(Mine)} · 모두 {p.ToRead.Count}");

            var labels = p.Unread.ToDictionary(s => s, s => s.Text.Contains(" sits ", StringComparison.Ordinal)
                ? new SceneLabel("sitting", CoherenceCheck.NoPosture) : new SceneLabel(CoherenceCheck.NoPosture, CoherenceCheck.NoPosture));
            labels[p.Candidates[0]] = new SceneLabel("lying on back", "beach");
            labels[p.Candidates[1]] = new SceneLabel(CoherenceCheck.NoPosture, CoherenceCheck.NoPosture);
            var missed = p.Unread.First(Mine);   // 모델 답을 읽지 못한 카드 한 장 — 세지 않고 기억하지도 않는다
            labels.Remove(missed);
            ClashNotes? notes = null;
            watch.Restart();
            await Do("읽은 것으로 표시 · 카드에 기억", () => notes = workbench.FinishClash(p, new SceneReading(labels, new Dictionary<LinePart, string>(), 0)), _window);
            var finishTime = watch.Elapsed;
            Expect("마무리가 화면을 멈추지 않음(0.3초 이하, 다시 그리기 포함)", finishTime.TotalMilliseconds <= 300 * Slowness, $"{finishTime.TotalMilliseconds:0} ms");
            // 원래 컨셉의 카드도 함께 견준다 — 기대 표시는 같은 자료(기억 + 읽은 것, 레시피 순서)로 만든다
            var byText = labels.GroupBy(kv => kv.Key.Text).ToDictionary(g => g.Key, g => g.First().Value, StringComparer.Ordinal);
            var known = p.Cards.Select(c => (c.Scene.Where, Label: c.Kept ?? byText.GetValueOrDefault(c.Scene.Text)))
                .Where(c => c.Label is not null).Select(c => (c.Where, c.Label!)).ToList();
            var expected = CandidateClash.Note(labels[p.Candidates[0]], known, forAxis: true, p.PoseOwned);
            var differ = System.Text.RegularExpressions.Regex.Match(notes?.Notes[0] ?? "", @"중 (\d+)개와 자세가 다름");
            Expect("누운 후보만 표시 · 읽은 무릎 · 앉은 카드 모두와 다름(못 읽은 한 장은 빼고)", notes is { } n && n.Notes.Count == 2 && n.Notes[1] is null
                && n.Notes[0] == expected && differ.Success && int.Parse(differ.Groups[1].Value) >= FakeData.Cards - 1, notes?.Notes[0] ?? "(없음)");
            Expect("상태 줄: 못 읽은 카드 수", notes?.Summary.EndsWith("카드 1장은 읽지 못해 견주지 않았습니다.", StringComparison.Ordinal) == true, notes?.Summary ?? "(없음)");
            Expect("처음 읽은 카드는 카드 표시와 같은 곳에 기억 · 못 읽은 카드는 기억하지 않음",
                bundle.Groups.All(c => workbench.Document.Meta.SceneLabels.ContainsKey(PairText.Card(c)) == (PairText.Card(c) != missed.Text)));
            Expect("후보 글은 기억하지 않음", !workbench.Document.Meta.SceneLabels.ContainsKey(LyingText));
            Expect("다시 준비하면 못 읽은 그 카드만 읽음", workbench.PrepareClash(new WriteToNewAxis(), candidates) is { } again
                && again.Unread.Where(Mine).Select(s => s.Text).SequenceEqual([missed.Text]));
            Expect("카드 자리에서 자세 축이 없으면 모델을 부르지 않음",
                !WorkbenchWarnings.VisualElsewhere(recipe, workbench.Context).HasFlag(Core.Workbench.Reading.Elsewhere.Pose)
                && !WorkbenchWarnings.VisualElsewhere(recipe, workbench.Context).HasFlag(Core.Workbench.Reading.Elsewhere.Position)
                    ? workbench.PrepareClash(new WriteToNewCard(bundle), candidates) is null
                    : workbench.PrepareClash(new WriteToNewCard(bundle), candidates) is { ForAxis: false, Cards.Count: 0 });
            Expect("전제 자리는 보지 않음", workbench.PrepareClash(new WriteToPremise(), candidates) is null);
        }
        finally
        {
            workbench.Document.Meta.SceneLabels = keptBefore;   // 읽은 자세 · 장소는 되돌리기에 찍지 않는다 — 먼저 돌려 두고 되돌린다
            await Do("점검 묶음 지우기", () => workbench.UndoCommand.Execute(null), _window);
        }
    }
}
