using DanbooruTagGen.Core.Persistence;
using DanbooruTagGen.Core.Workbench.Reading;
using DanbooruTagGen.Llm;
using static DanbooruTagGen.ScreenCheck.Probe;

namespace DanbooruTagGen.ScreenCheck;

/// <summary>JoyCaption만(설계 2026-12-22): 읽기 단계 없이 JoyCaption이 카드에 이어진 그림을 보고 문장을 바로 쓴다. 모델은 켜지 않는다 — 가짜 모델로.</summary>
internal static partial class Checks
{
    private static async Task DirectAsync(WorkbenchViewModel workbench, WorkJobViewModel job)
    {
        Section("JoyCaption만");
        var dialog = OffScreen(new ReadKindDialog(ImagesKind.Story, (_, m, _) => m.Direct ? new ReadCounts(4, 2, 0) : new ReadCounts(0, 6, 0),
            new ReadMode(LlmModels.Qwen3Vl8B.Id, Caption: false), null), 560, 640);
        await Do("창 열기", dialog.Show, dialog);
        string Texts() => string.Join(" | ", Find<TextBlock>(dialog).Select(t => t.Text));
        bool HasButton(string text) => Find<Button>(dialog).Any(b => b.Content as string == text && b.IsVisible && b.IsEnabled);
        var models = ModelBox(dialog);
        var joy = JoyBox(dialog);
        int directAt = LlmModels.Writers.Count;   // 글 모델들 다음 맨 끝
        Expect("모델 목록에 JoyCaption만", models.Items.Count == directAt + 1 && models.Items[directAt] is string direct && direct.StartsWith("JoyCaption만", StringComparison.Ordinal));
        await Do("JoyCaption만 고르기", () => models.SelectedIndex = directAt, dialog);
        Expect("JoyCaption 칸은 회색 · [시작]만", !joy.IsEnabled && HasButton("시작") && !HasButton("모두 다시 읽기") && !HasButton("읽은 것으로 정리만")
            && Texts().Contains("JoyCaption이 그림을 보고 문장을 쓸 그림 4장", StringComparison.Ordinal), Texts());
        dialog.Close();

        var fresh = OffScreen(new ReadKindDialog(null, (_, _, _) => new ReadCounts(4, 2, 0), ReadMode.JoyCaptionOnly, null), 560, 640);
        await Do("JoyCaption만으로 연 창", fresh.Show, fresh);
        Expect("고른 것이 남고 종류를 안 골라도 [시작]", ModelBox(fresh).SelectedIndex == directAt
            && Find<Button>(fresh).Any(b => b.Content as string == "시작" && b.IsEnabled));
        fresh.Close();

        var linked = workbench.Document.Meta.SceneLinks.Where(l => SceneLinks.Resolve(workbench.Document.Recipe, l) is not null).Select(l => l.ImageId).ToHashSet();
        var pages = workbench.DirectPages();
        Expect("카드에 이어진 그림만", pages.Count >= 3 && pages.All(p => linked.Contains(p.ImageId)), $"{pages.Count}장");
        var three = pages.Take(3).ToList();
        var chat = new RecordingChat(_ => CaptionText);
        var into = new WorkbenchViewModel.Composing(three, three);
        var failures = new List<string>();
        await Do("JoyCaption으로 3장", () => workbench.DirectLinesAsync(chat, into, failures, job, default), _window);
        Expect("그림마다 한 줄", into.Answers.Lines.All(l => l is { En.Length: > 0 } line && CaptionText.StartsWith(line.En, StringComparison.Ordinal)) && failures.Count == 0,
            string.Join(" / ", into.Answers.Lines.Select(l => l?.En)) + " " + string.Join(", ", failures));
        Expect("물음은 그림을 붙인 글 요청", chat.Asks.Count == 3 && chat.Asks.All(a => a.Plain && a.Jpeg is { Length: > 0 }));
        Expect("축이 없으면 고르는 칸을 빼라는 말 없음", chat.Asks.All(a => !a.User.Contains("; it is chosen separately", StringComparison.Ordinal)));

        // 켜진 시점 축(O): JoyCaption만의 카드 문장도 Qwen 문장처럼 카메라 각도 · 샷 종류를 쓰지 않게 — 전에는 축을 몰랐다
        var axis = new RandomPoolSlot { Label = "시점 점검", IsEnabled = true, Tags = { "from_behind", "from_above", "from_side", "from_below" } };
        workbench.Document.Recipe.Slots.Add(axis);
        workbench.LookupOverride = new ViewLookup(workbench.Context.Lookup);   // 점검 사전에는 한국어 분류가 없다
        try
        {
            Expect("시점 축으로 읽힘", WorkbenchWarnings.VisualElsewhere(workbench.Document.Recipe, workbench.Context).HasFlag(Elsewhere.Viewpoint));
            var axisChat = new RecordingChat(_ => CaptionText);
            await Do("시점 축이 켜진 채로 JoyCaption", () => workbench.DirectLinesAsync(axisChat, new WorkbenchViewModel.Composing(three, three), [], job, default), _window);
            Expect("카메라 각도 · 샷 종류를 묻지 않고 쓰지 말라고 함", axisChat.Asks.Count == 3 && axisChat.Asks.All(a =>
                a.User.Contains("Do not describe the camera angle or framing; it is chosen separately.", StringComparison.Ordinal)
                && !a.User.Contains("cowboy shot", StringComparison.Ordinal) && !a.User.Contains("where they look", StringComparison.Ordinal)));

            // JoyCaption의 [다시 받기]도 같은 규칙
            var retryChat = new RecordingChat(_ => "The woman kneels on the bed by the window and rests both hands on her knees.");
            await using var session = new FixSession(workbench.Llm, () => _window, "점검") { ChatOverride = _ => retryChat };
            await Do("시점 축이 켜진 채로 JoyCaption 다시 받기", () => workbench.DirectRetryAsync(session, three[0].ImageId, "The woman sits", default), _window);
            Expect("다시 받기도 카메라 각도를 쓰지 말라고 함", retryChat.Asks.Count > 0 && retryChat.Asks.All(a =>
                a.User.Contains("Do not describe the camera angle or framing; it is chosen separately.", StringComparison.Ordinal)));
        }
        finally { workbench.Document.Recipe.Slots.Remove(axis); workbench.LookupOverride = null; }

        var gone = Image(workbench, three[1].ImageId);
        var path = gone.SourcePath;
        try
        {
            gone.SourcePath = Path.Combine(Path.GetTempPath(), "없는-" + Guid.NewGuid().ToString("N") + ".png");
            var partial = new WorkbenchViewModel.Composing(three, three);
            var missed = new List<string>();
            await Do("원본 하나가 없음", () => workbench.DirectLinesAsync(new RecordingChat(_ => CaptionText), partial, missed, job, default), _window);
            Expect("원본이 없는 그림만 실패", partial.Answers.Lines[1] is null && partial.Answers.Lines[0] is not null && partial.Answers.Lines[2] is not null
                && missed.Count == 1 && missed[0].StartsWith(three[1].Name, StringComparison.Ordinal), string.Join(", ", missed));
        }
        finally { gone.SourcePath = path; }

        var before = workbench.Document.Meta.LastAnalysis;
        var first = Image(workbench, three[0].ImageId);
        var reading = first.Reading;
        try
        {
            first.Reading = null;
            workbench.KeepAnalysis(new SavedAnalysis(ImagesKind.Separate, DateTime.Now, null, [],
                three.ToDictionary(p => p.ImageId, _ => new SceneLine(true, "The woman sits", "")), "") { Direct = true });
            var last = workbench.LastAnalysisOf();
            Expect("다시 열어도 JoyCaption 결과 · 읽은 내용 없는 그림도 줄", last is { } l && l.Text.Direct && l.Pages.Any(p => p.ImageId == first.Id));
        }
        finally
        {
            first.Reading = reading;
            workbench.WaitForAnalysisWrite();
            if (before is not null) workbench.KeepAnalysis(before);
            else
            {
                workbench.Document.Meta.LastAnalysis = null;
                File.Delete(Path.Combine(WorkbenchStore.DirFor(AppPaths.WorkbenchDir, workbench.Document.Recipe.Id), "last-analysis.json"));
            }
            workbench.WaitForAnalysisWrite();
        }

        var llm = workbench.Llm;
        var (wasDirect, writer) = (llm.Direct, llm.Writer.Id);
        try
        {
            llm.Direct = true;
            Expect("JoyCaption만은 글 모델을 바꾸지 않음", llm.Writer.Id == writer && workbench.DialogMode().Direct && !workbench.CurrentMode().Direct);
        }
        finally { llm.Direct = wasDirect; }
    }

    /// <summary>from_으로 시작하는 태그를 시점 칸으로 읽는 사전(실제 사전의 ko-categories처럼). 나머지는 원래 사전에.</summary>
    private sealed class ViewLookup(ITagLookup inner) : ITagLookup
    {
        public Tag? Lookup(string tagName) => tagName.StartsWith("from_", StringComparison.Ordinal)
            ? new Tag(tagName, TagCategory.General, 1, ["뒤에서", "시점"]) : inner.Lookup(tagName);
    }
}
