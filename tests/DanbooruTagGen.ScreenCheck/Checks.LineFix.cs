using DanbooruTagGen.App.ViewModels.Fixing;
using DanbooruTagGen.Core.Fixing;
using DanbooruTagGen.Core.Workbench.Reading;
using static DanbooruTagGen.ScreenCheck.Probe;

namespace DanbooruTagGen.ScreenCheck;

/// <summary>자동 다듬기(설계 2026-12-24): 분석 끝에 생김새 · 없는 것을 말하는 말 · 추측 말이 남은 줄만 같은 모델이 고친다. 확인 창에서는 고친 문장으로 보이고
/// ↶로 처음 문장 — 앱이 고친 것은 사람이 고친 것이 아니다. 남자 줄은 자동이 아니라 [남자 빼고 고치기]. 모델은 켜지 않는다 — 가짜 모델 · 가짜 호스트로.</summary>
internal static partial class Checks
{
    // 앱이 덜 수 없는(동작에 붙은) 생김새 — 머리색처럼 덜 수 있는 것은 받을 때 이미 빠진다(설계 2026-12-28 R)
    private const string LooksLine = "She spreads her huge wings over the pillow as she kneels on the bed and smiles at the camera";
    private const string LooksMended = "Her hair spills over the pillow as she kneels on the bed and smiles at the camera";
    private const string LooksKo = "베개 위로 머리가 흩어진 채 침대에 무릎을 꿇고 웃는다";
    private const string ManLine = "A woman kneels on the bed while a man holds her waist from behind";
    private const string CleanLine = "A woman kneels on the bed by the window and smiles at the camera";
    private const string NoManLine = "A woman kneels on the bed by the window and grips the sheets";
    private const string FixMark = "The text has a few problems";
    private const string KoreanMark = "Translate the text below into natural Korean";
    private const string LooksMendedKo = "베개 위로 머리를 흩뜨린 채 침대에 무릎을 꿇고 카메라를 보며 웃는다";

    private static async Task LineFixAsync(WorkbenchViewModel workbench)
    {
        Section("자동 다듬기: 분석 끝에 고치고 ↶로 처음 문장");
        var images = workbench.Document.Meta.Images;
        var man = images.FirstOrDefault(i => PictureLineCheck.Find([(i, ManLine)]).GetValueOrDefault(i.Id)?.Contains(PictureLineCheck.ManNotTagged) == true);
        if (man is null) { Expect("태거가 남자를 보지 않은 그림이 있음", false); return; }
        var looks = images.First(i => i.Id != man.Id);
        var clean = images.First(i => i.Id != man.Id && i.Id != looks.Id);
        var pages = new[] { (looks, "scene-0"), (man, "scene-1"), (clean, "scene-2") }
            .Select(x => new PageNote(x.Item1.Id, x.Item1.DisplayName, new ImageReading { Scene = $"{x.Item2}: a woman on a bed" })).ToList();
        var chat = new RecordingChat(ask =>
            ask.User.Contains(KoreanMark, StringComparison.Ordinal) ? $$"""{"korean":"{{LooksMendedKo}}"}"""
            : ask.User.Contains(FixMark, StringComparison.Ordinal) ? $$"""{"line":"{{LooksMended}}"}"""
            : ask.User.Contains("scene-0", StringComparison.Ordinal) ? $$"""{"line":"{{LooksLine}}","line_ko":"{{LooksKo}}"}"""
            : ask.User.Contains("scene-1", StringComparison.Ordinal) ? $$"""{"line":"{{ManLine}}","line_ko":"남자가 뒤에서 허리를 잡는다"}"""
            : $$"""{"line":"{{CleanLine}}","line_ko":"창가 침대에 무릎을 꿇고 웃는다"}""");
        using var job = _main.Progress.Begin(WorkKind.SentenceReading, "자동 다듬기");
        var composing = new WorkbenchViewModel.Composing(pages, pages);
        // 남자 없는 그림 하나는 태거가 "여자 혼자"라고 본 것으로(점검 동안만) — 사람 문장이 실리는지 보려고
        var savedGeneral = new Dictionary<string, float>(man.General, StringComparer.Ordinal);
        man.General["1girl"] = .95f;
        man.General["solo"] = .9f;
        man.General.Remove("pov_hands");
        List<PictureCast> casts;
        try
        {
            casts = pages.Select(p => PictureCast.Of(images.First(i => i.Id == p.ImageId))).ToList();
            await Do("서로 다른 그림 3장 분석(가짜 모델)", () => workbench.ComposePicturesAsync(chat, composing, job, default), _window);
        }
        finally
        {
            man.General.Clear();
            foreach (var kv in savedGeneral) man.General[kv.Key] = kv.Value;
        }
        var text = composing.Result();
        bool CastCarried(int i) => chat.Asks.First(a => a.User.Contains($"scene-{i}:", StringComparison.Ordinal) && !a.User.Contains(FixMark, StringComparison.Ordinal)).User is var user
            && (ReadingPrompts.CastLine(casts[i]) is { Length: > 0 } line ? user.Contains(line, StringComparison.Ordinal)
                : !user.Contains("in this picture: ", StringComparison.Ordinal) && !user.Contains("women only", StringComparison.Ordinal));
        Expect("장면 문장 질문에 그림 속 사람(태거)이 실림", casts[1].Kind == CastKind.WomanAlone && Enumerable.Range(0, pages.Count).All(CastCarried),
            string.Join(" · ", casts.Select(c => c.Kind)));
        int fixes = chat.Asks.Count(a => a.User.Contains(FixMark, StringComparison.Ordinal));
        var meanings = chat.Asks.Where(a => a.User.Contains(KoreanMark, StringComparison.Ordinal)).ToList();
        Expect("고친 줄만 고친 영어의 뜻을 새로 받음", meanings.Count == 1 && meanings[0].User.Contains(LooksMended, StringComparison.Ordinal), $"{meanings.Count}번");
        Expect("생김새가 남은 줄만 고침 · 고친 줄은 새 뜻 · 처음 줄은 따로", fixes == 1 && text.Lines[looks.Id] is { En: LooksMended, Ko: LooksMendedKo }
            && text.Before.Count == 1 && text.Before[looks.Id].En == LooksLine && text.Lines[man.Id].En == ManLine && text.Lines[clean.Id].En == CleanLine,
            $"다듬기 {fixes}번 · {text.Lines[looks.Id].En}");

        var lastBefore = workbench.Document.Meta.LastAnalysis;
        await using var session = workbench.ChipSession();
        try
        {
            var setup = workbench.PicturesReviewOf(text, pages, session);
            var window = OffScreen(new SentenceReviewWindow(setup), 920, 760);
            await Do("확인 창", window.Show, window);
            var fixedRow = setup.Rows.First(r => r.ImageId == looks.Id);
            var manRow = setup.Rows.First(r => r.ImageId == man.Id);
            Expect("고친 문장으로 보임 · 사람이 고친 것은 아님 · ↶ 할 수 있음", fixedRow.Fix is { En: LooksMended, IsChanged: false } && fixedRow.Fix.Current.Source == FixSource.Auto
                && fixedRow.Fix.UndoCommand.CanExecute(null) && !fixedRow.IsChanged, fixedRow.Fix.En);
            Expect("알림 · 새 뜻이 보임([뜻 받기] 없음)", fixedRow.Fix.Message.Contains("앱이 고쳤습니다", StringComparison.Ordinal) && fixedRow.Fix.Message.Contains('↶')
                && !fixedRow.Fix.Message.Contains("뜻 받기", StringComparison.Ordinal) && fixedRow.Fix.Ko == LooksMendedKo && !fixedRow.Fix.KoStale, fixedRow.Fix.Message);
            Expect("확인할 것에 '앱이 고친 문장'", fixedRow.Doubts.Contains(WorkbenchViewModel.AutoFixedDoubt), string.Join(" · ", fixedRow.Doubts));
            Expect("고친 것이 없어 닫을 때 묻지 않음", !setup.Rows.Any(r => r.IsChanged));
            bool DropManShown(ReviewRow r) => Find<Button>(window).Any(b => Equals(b.Content, DropManText) && b.IsVisible && ReferenceEquals(b.DataContext, r));
            Expect("남자 줄에만 [남자 빼고 고치기] · 남자는 자동으로 빼지 않음", manRow.ManFlagged && DropManShown(manRow) && !DropManShown(fixedRow) && manRow.Fix.En == ManLine);
            const string NoManKo = "창가 침대에 무릎을 꿇고 시트를 쥔다";
            var dropChat = new RecordingChat(ask => ask.User.Contains(KoreanMark, StringComparison.Ordinal) ? $$"""{"korean":"{{NoManKo}}"}""" : $$"""{"line":"{{NoManLine}}"}""");
            session.ChatOverride = _ => dropChat;
            await Do("[남자 빼고 고치기](가짜 모델)", () => { manRow.DropManCommand.Execute(null); return Task.CompletedTask; }, window,
                until: () => !manRow.Fix.IsBusy && manRow.Fix.En == NoManLine);
            Expect("그 그림의 설명으로 남자만 뺌 · 뜻도 받음 · ↶", dropChat.Asks.Any(a => a.User.Contains("There is no man in this picture", StringComparison.Ordinal)
                    && a.User.Contains("scene-1", StringComparison.Ordinal) && a.User.Contains(ManLine, StringComparison.Ordinal))
                && manRow.Fix.Ko == NoManKo && manRow.Fix.UndoCommand.CanExecute(null), $"{dropChat.Asks.Count}번 · {manRow.Fix.Message}");
            await Do("그대로 넣기", () => window.Finish(), window);
            Expect("앱이 고친 문장은 사람이 고친 것으로 넣지 않음", window.Choice is { } kept && kept.Lines[looks.Id].En == LooksMended && !kept.Edited.Contains(looks.Id),
                string.Join(", ", window.Choice?.Edited ?? new HashSet<string>()));

            var again = workbench.PicturesReviewOf(text, pages, session);
            var second = OffScreen(new SentenceReviewWindow(again), 920, 760);
            await Do("다시 열기", second.Show, second);
            var row = again.Rows.First(r => r.ImageId == looks.Id);
            await Do("↶", () => row.Fix.UndoCommand.Execute(null), second);
            Expect("↶로 처음 문장과 뜻 · 사람이 고른 것", row.Fix.En == LooksLine && row.Fix.Ko == LooksKo && row.Fix.IsChanged && !row.Fix.UndoCommand.CanExecute(null), row.Fix.En);
            await Do("넣기", () => second.Finish(), second);
            Expect("↶로 고른 줄은 사람이 고른 것으로 넣음", second.Choice is { } picked && picked.Lines[looks.Id].En == LooksLine && picked.Edited.Contains(looks.Id));
        }
        finally
        {
            workbench.WaitForAnalysisWrite();   // 창을 닫으며 남긴 지난 결과를 되돌린다
            if (lastBefore is not null) workbench.KeepAnalysis(lastBefore);
            else
            {
                workbench.Document.Meta.LastAnalysis = null;
                WorkbenchStore.DeleteAnalysis(AppPaths.WorkbenchDir, workbench.Document.Recipe.Id);
            }
        }

        await NoMeaningAsync(workbench, pages, looks.Id);
        await DropManAsync();
        await ProblemFixAsync(workbench);
        await VagueJoyAsync(workbench);
        await CharacterLeakAsync(workbench);
        await CharacterRequestAsync(workbench);
        await FixAllAsync(workbench);
        await ManyRowJobsAsync(workbench);
    }

    /// <summary>고친 줄의 뜻을 못 받으면(한글이 아님) 고친 영어는 그대로 두고 뜻만 비운다 — 확인 창은 전처럼 [뜻 받기].</summary>
    private static async Task NoMeaningAsync(WorkbenchViewModel workbench, IReadOnlyList<PageNote> pages, string looksId)
    {
        Section("자동 다듬기: 뜻을 못 받은 줄");
        var chat = new RecordingChat(ask =>
            ask.User.Contains(KoreanMark, StringComparison.Ordinal) ? """{"korean":"her hair spills"}"""
            : ask.User.Contains(FixMark, StringComparison.Ordinal) ? $$"""{"line":"{{LooksMended}}"}"""
            : ask.User.Contains("scene-0", StringComparison.Ordinal) ? $$"""{"line":"{{LooksLine}}","line_ko":"{{LooksKo}}"}"""
            : $$"""{"line":"{{CleanLine}}","line_ko":"창가 침대에 무릎을 꿇고 웃는다"}""");
        using var job = _main.Progress.Begin(WorkKind.SentenceReading, "자동 다듬기");
        var composing = new WorkbenchViewModel.Composing(pages, pages);
        await Do("분석(가짜 모델 · 뜻은 영어로 답함)", () => workbench.ComposePicturesAsync(chat, composing, job, default), _window);
        var text = composing.Result();
        Expect("고친 영어는 받고 뜻만 비움", text.Lines[looksId] is { En: LooksMended, Ko: "" } && text.Before[looksId].Ko == LooksKo, text.Lines[looksId].Ko);
        await using var session = workbench.ChipSession();
        var row = workbench.PicturesReviewOf(text, pages, session).Rows.First(r => r.ImageId == looksId).Fix;
        Expect("확인 창은 [뜻 받기]", row.KoStale && row.Message.Contains("뜻 받기", StringComparison.Ordinal), row.Message);
    }

    private const string DropManText = "남자 빼고 고치기";

    private static async Task DropManAsync()
    {
        Section("자동 다듬기: [남자 빼고 고치기]");
        var host = new DropManHost();
        var row = new ReviewRow("m", "남자.png", new FixRowViewModel(new FixVersion(ManLine, "남자가 뒤에서 허리를 잡는다", FixSource.First), host, _main.FixInstructions, "m"), _ => null);
        var other = new ReviewRow("w", "여자.png", new FixRowViewModel(new FixVersion(CleanLine, "창가 침대에 무릎을 꿇고 웃는다", FixSource.First), host, _main.FixInstructions, "w"), _ => null);
        static IReadOnlyDictionary<string, IReadOnlyList<string>> ManDoubts(IReadOnlyList<ReviewRow> rows) =>
            rows.Where(r => r.Fix.En.Contains(" a man ", StringComparison.Ordinal)).ToDictionary(r => r.ImageId, _ => (IReadOnlyList<string>)[PictureLineCheck.ManNotTagged]);
        var window = OffScreen(new SentenceReviewWindow(new ReviewSetup([row, other], _ => (null, false), ManDoubts)), 920, 760);
        await Do("창 열기", window.Show, window);
        await Do("전체 보기", () => window.ShowRows(ReviewFilter.All), window);
        var buttons = Find<Button>(window).Where(b => Equals(b.Content, DropManText) && b.IsVisible).ToList();
        Expect("남자 줄에만 버튼 · 그 줄의 명령", buttons.Count == 1 && ReferenceEquals(buttons[0].DataContext, row) && ReferenceEquals(buttons[0].Command, row.DropManCommand)
            && buttons[0].Command.CanExecute(null), $"{buttons.Count}개");
        if (buttons.Count != 1 || buttons[0].Command is null) { window.Finish(); return; }
        await Do("누르기", () => { buttons[0].Command.Execute(buttons[0].CommandParameter); return Task.CompletedTask; }, window,
            until: () => !row.Fix.IsBusy && row.Fix.En == NoManLine);
        Expect("정해진 지시로 고침 · 앞 문장은 ↶ · 지시 칸과 최근 말은 그대로", host.Instructions.SequenceEqual([ReviewRow.DropManInstruction]) && row.Fix.En == NoManLine
            && row.Fix.UndoCommand.CanExecute(null) && row.Fix.Instruction.Length == 0 && !_main.FixInstructions.Recent.Contains(ReviewRow.DropManInstruction),
            string.Join(" / ", host.Instructions));
        await Do("까닭 다시 보기", () => Task.CompletedTask, window, until: () => !row.ManFlagged);
        Expect("남자가 빠지면 버튼이 사라짐", !Find<Button>(window).Any(b => Equals(b.Content, DropManText) && b.IsVisible));
        window.Finish();
        await DropManWithPictureAsync();
    }

    /// <summary>설계 D: 그림 설명으로 남자를 빼는 쪽(<see cref="IDropManHost"/>)이 맡으면 말로 고치기를 부르지 않는다. 맡지 못하는 줄은 전처럼 말로 고치기.</summary>
    private static async Task DropManWithPictureAsync()
    {
        Section("[남자 빼고 고치기]: 그림 설명으로");
        var host = new PictureDropManHost();
        var row = new ReviewRow("m", "남자.png", new FixRowViewModel(new FixVersion(ManLine, "남자가 뒤에서 허리를 잡는다", FixSource.First), host, _main.FixInstructions, "m"), _ => null);
        var other = new ReviewRow("n", "남자2.png", new FixRowViewModel(new FixVersion(ManLine + " again", "남자가 또 잡는다", FixSource.First), host, _main.FixInstructions, "n"), _ => null);
        static IReadOnlyDictionary<string, IReadOnlyList<string>> ManDoubts(IReadOnlyList<ReviewRow> rows) =>
            rows.Where(r => r.Fix.En.Contains(" a man ", StringComparison.Ordinal)).ToDictionary(r => r.ImageId, _ => (IReadOnlyList<string>)[PictureLineCheck.ManNotTagged]);
        var window = OffScreen(new SentenceReviewWindow(new ReviewSetup([row, other], _ => (null, false), ManDoubts)), 920, 760);
        await Do("창 열기", window.Show, window);
        await Do("누르기(설명이 있는 줄)", () => { row.DropManCommand.Execute(null); return Task.CompletedTask; }, window, until: () => !row.Fix.IsBusy && row.Fix.En == NoManLine);
        Expect("그림 설명으로 뺌 · 말로 고치기는 부르지 않음 · 알림과 ↶", host.Dropped.SequenceEqual(["m"]) && host.Instructions.Count == 0 && row.Fix.En == NoManLine
            && row.Fix.Message == PictureDropManHost.Note && row.Fix.UndoCommand.CanExecute(null), $"{string.Join(",", host.Dropped)} / {string.Join(",", host.Instructions)} / {row.Fix.Message}");
        await Do("누르기(설명이 없는 줄)", () => { other.DropManCommand.Execute(null); return Task.CompletedTask; }, window, until: () => !other.Fix.IsBusy && other.Fix.En == NoManLine);
        Expect("맡지 못하는 줄은 말로 고치기", host.Dropped.Count == 1 && host.Instructions.SequenceEqual([ReviewRow.DropManInstruction]), string.Join(",", host.Instructions));
        window.Finish();
    }

    /// <summary>"m" 줄만 그림 설명으로 남자를 뺀다(<see cref="IDropManHost"/>), 나머지는 말로 고치기.</summary>
    private sealed class PictureDropManHost : IDropManHost
    {
        public const string Note = "남자를 뺐습니다 — 앞 문장은 ↶로.";
        public List<string> Dropped { get; } = new();
        public List<string> Instructions { get; } = new();
        public bool CanRetry(FixRowViewModel row) => false;
        public bool CanRefine(FixRowViewModel row) => true;
        public bool CanDropMan(FixRowViewModel row) => Equals(row.Key, "m");
        public Task<FixReply> RetryAsync(FixRowViewModel row, CancellationToken ct) => Task.FromResult(FixReply.Failed("다시 받지 않습니다."));

        public Task<FixReply> DropManAsync(FixRowViewModel row, CancellationToken ct)
        {
            Dropped.Add((string)row.Key!);
            return Task.FromResult(new FixReply(NoManLine, "창가 침대에 무릎을 꿇고 시트를 쥔다", Note));
        }

        public Task<FixReply> RefineAsync(FixRowViewModel row, string instruction, CancellationToken ct)
        {
            Instructions.Add(instruction);
            return Task.FromResult(new FixReply(NoManLine, "창가 침대에 무릎을 꿇고 시트를 쥔다", null));
        }

        public Task<FixReply> KoreanAsync(FixRowViewModel row, CancellationToken ct) => Task.FromResult(new FixReply(null, "뜻", null));
    }

    /// <summary>[남자 빼고 고치기]가 넘긴 지시를 남기고, 남자를 뺀 문장을 준다.</summary>
    private sealed class DropManHost : IFixHost
    {
        public List<string> Instructions { get; } = new();
        public bool CanRetry(FixRowViewModel row) => false;
        public bool CanRefine(FixRowViewModel row) => true;
        public Task<FixReply> RetryAsync(FixRowViewModel row, CancellationToken ct) => Task.FromResult(FixReply.Failed("다시 받지 않습니다."));

        public Task<FixReply> RefineAsync(FixRowViewModel row, string instruction, CancellationToken ct)
        {
            Instructions.Add(instruction);
            return Task.FromResult(new FixReply(NoManLine, "창가 침대에 무릎을 꿇고 시트를 쥔다", null));
        }

        public Task<FixReply> KoreanAsync(FixRowViewModel row, CancellationToken ct) => Task.FromResult(new FixReply(null, "뜻", null));
    }
}
