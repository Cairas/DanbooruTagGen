using DanbooruTagGen.App.ViewModels.Fixing;
using DanbooruTagGen.Core.Fixing;
using DanbooruTagGen.Core.Workbench.Reading;
using DanbooruTagGen.Llm;
using static DanbooruTagGen.ScreenCheck.Probe;

namespace DanbooruTagGen.ScreenCheck;

/// <summary>읽은 내용 창: 다시 읽기 · 메모 붙여 다시 읽기가 칸을 모두 채우고, ↶가 그 칸들까지 되돌리고, 저장하면 그림 기록이 바뀌고 되돌리기 한 번에 돌아온다.</summary>
internal static partial class Checks
{
    /// <summary>가짜 읽기: 다시 읽기는 늘 같은 새 내용, 메모를 붙이면 장면 설명 앞에 메모를 붙인 내용.</summary>
    private sealed class FakeReadingHost : IFixHost
    {
        public const string Again = "A baker kneads dough at a wooden table.";
        public bool CanRetry(FixRowViewModel row) => true;
        public bool CanRefine(FixRowViewModel row) => true;

        public async Task<FixReply> RetryAsync(FixRowViewModel row, CancellationToken ct)
        {
            await Task.Delay(30, ct);
            return Reply(new ImageReading { Scene = Again, SceneKo = "제빵사가 반죽한다.", StoryKo = "새 이야기", Text = ["HELLO", "BYE"], PageType = "illustration" });
        }

        public async Task<FixReply> RefineAsync(FixRowViewModel row, string instruction, CancellationToken ct)
        {
            await Task.Delay(30, ct);
            return Reply(new ImageReading { Scene = $"{instruction}: three bakers at a table.", SceneKo = "제빵사 셋", StoryKo = "메모 반영", Text = [], PageType = "illustration" });
        }

        public Task<FixReply> KoreanAsync(FixRowViewModel row, CancellationToken ct) => Task.FromResult(new FixReply(null, "뜻", null));

        private static FixReply Reply(ImageReading r) => new(r.Scene, r.SceneKo, null, r);
    }

    private static async Task ReadingWindowAsync(WorkbenchViewModel workbench)
    {
        Section("읽은 내용 창");
        var image = workbench.Document.Meta.Images.First(i => i.Reading is not null);
        var before = image.Reading!;
        var setup = new ReadingSetup(image.DisplayName, image.SourcePath, before, new FakeReadingHost(), _main.FixInstructions);
        var window = new ReadingWindow(setup);
        await Do("창 열기", OffScreen(window, 1120, 760).Show, window);
        var scene = window.Scene;
        Expect("읽은 내용이 칸에 채워짐", scene.En == before.Scene && window.StoryText == before.StoryKo && scene.RetryText == "다시 읽기", scene.En);

        await Do("다시 읽기", () => scene.RetryCommand.ExecuteAsync(null), window);
        Expect("장면 설명 · 이야기 · 그림 속 글이 모두 새로", scene.En == FakeReadingHost.Again && window.StoryText == "새 이야기" && window.PictureText == "HELLO\nBYE",
            $"{window.StoryText} / {window.PictureText}");
        scene.Instruction = "세 사람";
        await Do("메모 붙여 다시 읽기", () => scene.RefineCommand.ExecuteAsync(null), window);
        Expect("메모가 반영됨 · 최근 말에 남지 않음", scene.En.StartsWith("세 사람") && window.StoryText == "메모 반영" && window.PictureText == ""
            && !_main.FixInstructions.Recent.Contains("세 사람"), scene.En);
        await Do("이야기 손으로 고치고 장면 설명 손으로 고치기", () => { window.StoryText = "손으로 쓴 이야기"; scene.En += " By hand."; }, window);
        Expect("장면 설명을 칠 때 다른 칸은 그대로", window.StoryText == "손으로 쓴 이야기");
        await Do("↶ 두 번", () => { scene.UndoCommand.Execute(null); scene.UndoCommand.Execute(null); }, window);
        Expect("↶가 다른 칸도 그 판으로", scene.En == FakeReadingHost.Again && window.StoryText == "새 이야기" && window.PictureText == "HELLO\nBYE", window.StoryText);
        await Do("↶ 한 번 더", () => scene.UndoCommand.Execute(null), window);
        Expect("처음 읽은 내용으로", scene.En == before.Scene && window.StoryText == before.StoryKo && !window.IsDirty);

        await Do("메모 붙여 다시 읽고 저장", async () => { await scene.RefineCommand.ExecuteAsync(null); window.Save(remake: false); }, window);
        var saved = window.Result?.Reading;
        Expect("저장하면 창이 닫히고 고친 내용을 돌려줌", saved is { StoryKo: "메모 반영" } && saved.Scene.StartsWith("세 사람") && !window.IsVisible, saved?.Scene ?? "(없음)");

        int steps = workbench.Document.ChangeCount;
        await Do("그림 기록에 저장", () => workbench.SaveReading(image.Id, saved!), _window);
        ImageReading Now() => workbench.Document.Meta.Images.First(i => i.Id == image.Id).Reading!;
        Expect("그림 기록이 바뀜 · 되돌리기 한 단계", Now().Scene == saved!.Scene && workbench.Document.ChangeCount == steps + 1, Now().Scene);
        await Do("되돌리기", () => workbench.UndoCommand.Execute(null), _window);
        Expect("되돌리기 한 번에 원래대로", Now().Scene == before.Scene && Now().StoryKo == before.StoryKo, Now().Scene);

        var unread = new ReadingWindow(setup with { Reading = null });
        await Do("안 읽은 그림 창", OffScreen(unread, 1120, 760).Show, unread);
        Expect("[이 그림 읽기]가 보임", unread.Scene.RetryText == "이 그림 읽기" && Find<Button>(unread).Any(b => b.Content as string == "이 그림 읽기" && b.IsVisible));
        unread.Save(remake: false);
        Expect("빈 내용은 저장하지 않음", unread.Result is null && unread.IsVisible);
        await Do("이 그림 읽기", () => unread.Scene.RetryCommand.ExecuteAsync(null), unread);
        unread.Save(remake: true);
        Expect("읽은 뒤 저장하고 문장 다시 만들기", unread.Result is { Remake: true } r && r.Reading.Scene == FakeReadingHost.Again);
    }

    /// <summary>카드 안 문장 고치기: 세기는 그대로, 되돌리기 한 번, 사람이 고친 것으로 표시돼 다시 분석해도 덮이지 않는다.</summary>
    private static async Task ChipFixAsync(WorkbenchViewModel workbench, SceneBundleViewModel bundle)
    {
        Section("카드 안 문장 고치기");
        const string old = "(A woman reads by the window:1.2)";
        var card = ((AlternativeSlot)workbench.Document.Recipe.Slots[bundle.SlotIndex]).Groups[10];
        var link = workbench.Document.Meta.SceneLinks.First(l => SceneLinks.Resolve(workbench.Document.Recipe, l) == card);
        card.Tags.Insert(0, old);
        workbench.Document.Meta.AutoSentences.Add(new AutoSentence(link.ImageId, old, "창가에서 읽는다"));
        workbench.Commit("점검 문장");
        var chip = bundle.Cards[10].Chips.First(c => c.Raw == old);
        Expect("문장 칩은 고칠 수 있음", chip.CanFix && !bundle.Cards[10].Chips.First(c => c.Raw != old).CanFix);

        await using var session = workbench.ChipSession();
        var row = workbench.ChipFixRow(chip, session)!;
        Expect("세기를 뺀 문장 · 뜻에서 시작, 읽은 그림이 없으면 다시 받기 없음", row.Current.En == "A woman reads by the window" && row.Ko == "창가에서 읽는다" && !row.CanRetry && row.CanRefine,
            row.Current.En);
        await ChipRewriteWayAsync(workbench, chip, link.ImageId, session);
        await CardJoyAsync(workbench, bundle, chip, link.ImageId, session);

        int steps = workbench.Document.ChangeCount;
        await Do("고친 문장 넣기", () => workbench.ApplyChipFix(chip, new FixVersion("A woman reads on the sofa", "", FixSource.Hand)), _window);
        const string edited = "(A woman reads on the sofa:1.2)";
        var record = workbench.Document.Meta.AutoSentences.First(a => a.ImageId == link.ImageId);
        Expect("세기 그대로 그 자리에 · 되돌리기 한 단계", card.Tags[0] == edited && !card.Tags.Contains(old) && workbench.Document.ChangeCount == steps + 1, card.Tags[0]);
        Expect("사람이 고친 것으로 표시", record is { Text: edited, ByUser: true }, record.Text);

        var plan = new SentencePlan([], new Dictionary<string, SceneLine> { [link.ImageId] = new(true, "A brand new line from the model", "") }, new HashSet<string>());
        var probe = WorkbenchDocument.Clone(workbench.Document.Recipe);
        var probeMeta = System.Text.Json.JsonSerializer.Deserialize<WorkbenchMeta>(System.Text.Json.JsonSerializer.Serialize(workbench.Document.Meta, JsonStore.Options), JsonStore.Options)!;
        var result = SentenceAssembler.Apply(probe, probeMeta, plan);
        var probeCard = ((AlternativeSlot)probe.Slots[bundle.SlotIndex]).Groups[10];
        Expect("다시 분석해도 글은 덮지 않고 세기만 넣는 값으로", probeCard.Tags.Contains("(A woman reads on the sofa:1.7)") && !probeCard.Tags.Contains(edited)
            && result is { LinesKeptByUser: 1, LinesReweighted: 1 }, string.Join(" | ", probeCard.Tags.Take(2)));

        await Do("되돌리기", () => workbench.UndoCommand.Execute(null), _window);
        var back = ((AlternativeSlot)workbench.Document.Recipe.Slots[bundle.SlotIndex]).Groups[10];
        Expect("되돌리기 한 번에 원래 문장", back.Tags[0] == old && workbench.Document.Meta.AutoSentences.First(a => a.ImageId == link.ImageId) is { ByUser: false }, back.Tags[0]);
        workbench.UndoCommand.Execute(null);   // 점검 문장도 뺀다
    }

    /// <summary>칩 [고치기…]의 [다시 받기]가 첫 창의 읽기 방식을 따른다(설계 2026-12-25): JoyCaption만이면 원본을 JoyCaption이 다시 보고(읽은 내용이 없어도),
    /// 그림도 보기면 글 모델이 그 그림과 함께. 설정 · 읽은 내용 · 원본 경로는 끝에 되돌린다.</summary>
    private static async Task ChipRewriteWayAsync(WorkbenchViewModel workbench, ChipViewModel chip, string imageId, FixSession session)
    {
        var image = Image(workbench, imageId);
        var (reading, path) = (image.Reading, image.SourcePath);
        var llm = workbench.Llm;
        var (direct, seeing) = (llm.Direct, llm.LinesSeePicture);
        var file = Path.Combine(Path.GetTempPath(), "다시쓰기-" + Guid.NewGuid().ToString("N") + ".jpg");
        File.WriteAllBytes(file, FakeData.Picture(1, 256, 340));
        var phases = new List<LlmPhase>();
        var chat = new RecordingChat(a => a.Plain ? CaptionText : $$"""{"line":"{{RetriedLine}}","line_ko":"빵 쟁반을 든다"}""");
        session.ChatOverride = phase => { lock (phases) phases.Add(phase); return chat; };
        try
        {
            (image.Reading, image.SourcePath) = (null, file);
            llm.Direct = true;
            var joy = workbench.ChipFixRow(chip, session)!;
            Expect("JoyCaption만이면 읽은 내용이 없어도 [다시 받기]", joy.CanRetry);
            await Do("[다시 받기](JoyCaption만)", () => joy.RetryCommand.ExecuteAsync(null), _window);
            Expect("원본을 JoyCaption이 다시 봄", phases.SequenceEqual([LlmPhase.Caption]) && chat.Asks.Count == 1 && chat.Asks[0] is { Plain: true, Jpeg.Length: > 0 }
                && joy.En == LineFinish.En(CaptionText), $"{string.Join(", ", phases)} · {joy.En} · {joy.Message}");
            image.SourcePath = Path.Combine(Path.GetTempPath(), "없는-" + Guid.NewGuid().ToString("N") + ".png");
            Expect("원본이 없으면 [다시 받기] 없음", !workbench.ChipFixRow(chip, session)!.CanRetry);

            (image.Reading, image.SourcePath) = (new ImageReading { Scene = CaptionText }, file);
            (llm.Direct, llm.LinesSeePicture) = (false, true);
            phases.Clear();
            int asked = chat.Asks.Count;
            var seen = workbench.ChipFixRow(chip, session)!;
            await Do("[다시 받기](그림도 보기)", () => seen.RetryCommand.ExecuteAsync(null), _window);
            var ask = chat.Asks.Skip(asked).SingleOrDefault();
            Expect("글 모델이 그 그림과 함께(그림을 싣는 차림)", phases.SequenceEqual([LlmPhase.Pages]) && ask is { Jpeg.Length: > 0 }
                && ask.User.Contains("The picture itself is attached", StringComparison.Ordinal) && seen.En == LineFinish.En(RetriedLine),
                $"{string.Join(", ", phases)} · {seen.En} · {seen.Message}");

            // 설계 2026-12-26 F: 글 모델로 받은 줄은 처음 분석처럼 고른 종류를 앱이 같은 요청 안에서 고친다
            const string absent = "A woman kneels on the bakery floor without her apron and lifts a tray of bread to the counter";
            const string mended = "A woman kneels on the bakery floor in a plain dress and lifts a tray of bread to the counter";
            var mendChat = new RecordingChat(a => a.User.Contains(KoreanMark, StringComparison.Ordinal) ? """{"korean":"빵 쟁반을 든다"}"""
                : a.User.Contains("Problems:", StringComparison.Ordinal) ? $$"""{"line":"{{mended}}"}""" : $$"""{"line":"{{absent}}","line_ko":"앞치마 없이"}""");
            session.ChatOverride = _ => mendChat;
            llm.LinesSeePicture = false;
            var text = workbench.ChipFixRow(chip, session)!;
            await Do("[다시 받기](글 모델 · 고를 종류가 든 답)", () => text.RetryCommand.ExecuteAsync(null), _window);
            Expect("받은 줄의 '없는 것을 말하는 말'을 앱이 바로 고침 · 알림", text.En == LineFinish.En(mended) && mendChat.Asks.Any(a => a.User.Contains("Problems:", StringComparison.Ordinal))
                && text.Message.StartsWith("새로 받아 앱이 고쳤습니다(없는 것을 말하는 말)", StringComparison.Ordinal), $"{text.En} · {text.Message}");
        }
        finally
        {
            (image.Reading, image.SourcePath) = (reading, path);
            (llm.Direct, llm.LinesSeePicture) = (direct, seeing);
            session.ChatOverride = null;
            File.Delete(file);
        }
    }
}
