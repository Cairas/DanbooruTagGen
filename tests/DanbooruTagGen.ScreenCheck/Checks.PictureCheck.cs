using System.IO;
using System.Windows;
using System.Windows.Controls;
using DanbooruTagGen.App.Services;
using DanbooruTagGen.App.ViewModels;
using DanbooruTagGen.App.ViewModels.Workbench;
using DanbooruTagGen.App.Views.Workbench;
using DanbooruTagGen.Core.Fixing;
using DanbooruTagGen.Core.Workbench;
using DanbooruTagGen.Core.Workbench.Reading;
using DanbooruTagGen.Llm;
using static DanbooruTagGen.ScreenCheck.Probe;

namespace DanbooruTagGen.ScreenCheck;

/// <summary>그림과 맞대보기(설계 2026-12-26 E): 첫 창의 칸과 고칠 것 "그림에 없는 것", 단계(그림을 안 보면 글 단계 뒤 그림 단계 · 보면 같은 단계 끝 ·
/// JoyCaption만은 맞대보기만), 맞대보기 요청에 그림이 붙고 문장에 없는 말은 버림, 고르면 그림과 함께 고침, 확인 창의 ⚠(지금 글에 남은 것만), 다시 열기.
/// 모델은 켜지 않는다 — 단계마다 가짜 모델을 끼운다(<see cref="WorkbenchViewModel.RunOverride"/>).</summary>
internal static partial class Checks
{
    private const string LampLine = "A woman kneels on the bakery floor beside the counter and holds a tray of bread, a red lamp behind her.";
    private const string NoLampLine = "A woman kneels on the bakery floor beside the counter and holds a tray of warm bread in both hands.";
    private const string LampPhrase = "a red lamp behind her";

    /// <summary>맞대보기는 램프(문장에 있음)와 고양이(문장에 없음)를 짚고, 고치기는 램프를 뺀 문장, 뜻은 한국어, 그 밖(장면 문장)은 램프가 든 문장.</summary>
    private static RecordingChat LampChat() => new(a =>
        a.User.Contains("not_in_picture", StringComparison.Ordinal) ? $$"""{"not_in_picture":["{{LampPhrase}}","a cat on the counter"]}"""
        : a.User.Contains(KoreanMark, StringComparison.Ordinal) ? """{"korean":"빵집 바닥에 무릎 꿇은 여자"}"""
        : a.User.Contains("Problems:", StringComparison.Ordinal) ? $$"""{"line":"{{NoLampLine}}"}"""
        : $$"""{"nude_or_sex":true,"line":"{{LampLine}}","line_ko":"빵"}""");

    private static bool IsCheck(ChatAsk a) => a.User.Contains("not_in_picture", StringComparison.Ordinal);

    private static bool IsFix(ChatAsk a) => a.User.Contains("Problems:", StringComparison.Ordinal);

    private const string GripPhrase = "her left hand pressed to her chest";
    private const string GripLine = "A woman kneels on the bakery floor beside the counter and holds a tray of bread, her left hand pressed to her chest, a red lamp behind her.";

    private static bool IsAdd(ChatAsk a) => a.User.Contains("Left out of the text", StringComparison.Ordinal);

    private static async Task PictureCheckAsync(WorkbenchViewModel workbench, WorkJobViewModel job)
    {
        Section("그림과 맞대보기: 첫 창");
        var dialog = OffScreen(new ReadKindDialog(ImagesKind.Separate, (_, m, _) => m.Direct ? new ReadCounts(2, 0, 0) : new ReadCounts(3, 0, 0),
            new ReadMode(LlmModels.Qwen3Vl8B.Id, Caption: false), null), 560, 820);
        await Do("창 열기", dialog.Show, dialog);
        var check = Find<CheckBox>(dialog).Single(c => c.Content is TextBlock t && t.Text == ReadKindDialog.CheckText);
        var unseen = Find<CheckBox>(dialog).Single(c => Equals(c.Content, "그림에 없는 것"));
        var left = Find<CheckBox>(dialog).Single(c => Equals(c.Content, "글에 빠진 것(더하기)"));
        var models = ModelBox(dialog);
        Expect("처음에는 맞대보기 · 고칠 것 '그림에 없는 것' · '글에 빠진 것' 모두 켜짐", check is { IsChecked: true, IsEnabled: true }
            && unseen is { IsChecked: true, IsEnabled: true } && left is { IsChecked: true, IsEnabled: true });
        await Do("맞대보기 끄기", () => check.IsChecked = false, dialog);
        Expect("맞대보지 않으면 '그림에 없는 것' · '글에 빠진 것'은 회색(고른 것은 남음)", unseen is { IsEnabled: false, IsChecked: true } && left is { IsEnabled: false, IsChecked: true });
        await Do("JoyCaption만 고르기 · 맞대보기 켜기", () => { models.SelectedIndex = LlmModels.Writers.Count; check.IsChecked = true; }, dialog);
        Expect("JoyCaption만이면 맞대보기는 되고 고치기는 회색", check.IsEnabled && !unseen.IsEnabled && !left.IsEnabled);
        await Do("글 모델 다시 고르기", () => models.SelectedIndex = 0, dialog);
        var inside = (FrameworkElement)dialog.Content;
        double right = left.TranslatePoint(new Point(left.ActualWidth, 0), inside).X;
        Expect("고칠 것 칸이 창 폭 안에 다 보임", left.ActualWidth > 0 && right <= inside.ActualWidth + 0.5, $"{right:0} / {inside.ActualWidth:0}");
        await Do("[시작]", () => Find<Button>(dialog).Single(b => b.Content as string == "시작").RaiseEvent(new RoutedEventArgs(Button.ClickEvent)), _window);
        Expect("[시작]에 실림", dialog.Result is { Check: true } r && r.Mend.HasFlag(IssueKinds.Unseen) && r.Mend.HasFlag(IssueKinds.LeftOut),
            $"{dialog.Result?.Check} · {dialog.Result?.Mend}");
        var off = OffScreen(new ReadKindDialog(ImagesKind.Separate, (_, _, _) => new ReadCounts(3, 0, 0), new ReadMode(LlmModels.Qwen3Vl8B.Id, Caption: false), null,
            mend: IssueKinds.All, check: false), 560, 820);
        await Do("지난번에 끈 창", off.Show, off);
        Expect("끈 것이 남음", Find<CheckBox>(off).Single(c => c.Content is TextBlock t && t.Text == ReadKindDialog.CheckText).IsChecked == false
            && Find<CheckBox>(off).Single(c => Equals(c.Content, "그림에 없는 것")).IsChecked == false);
        off.Close();

        Section("그림과 맞대보기: 설정");
        Expect("처음 값: 맞대보기 켜짐 · 고칠 것은 모두와 그림에 없는 것 · 글에 빠진 것 더하기", new Settings() is { CheckWithPicture: true, AutoMendKinds: IssueKinds.All | IssueKinds.Unseen,
            AddLeftOut: true });
        var file = Path.Combine(AppPaths.AppDataDir, "picture-check-" + Guid.NewGuid().ToString("N") + ".json");
        try
        {
            JsonStore.SaveAtomic(new Settings { AutoMendKinds = IssueKinds.All }, file);   // 그림에 없는 것이 생기기 전에 저장한 '모두'
            File.WriteAllText(file, File.ReadAllText(file).Replace("\"checkWithPicture\": true,", ""));   // 그때는 없던 칸
            var old = JsonStore.LoadOrDefault(file, new Settings());
            Expect("예전에 '모두'로 저장한 설정은 '그림에 없는 것'이 꺼진 채 · 맞대보기는 켜짐", old is { AutoMendKinds: IssueKinds.All, CheckWithPicture: true }
                && !File.ReadAllText(file).Contains("checkWithPicture", StringComparison.Ordinal), $"{old.AutoMendKinds}");
            File.WriteAllText(file, File.ReadAllText(file).Replace("\"addLeftOut\": true,", ""));   // 글에 빠진 것이 생기기 전의 파일
            Expect("예전 파일에서도 글에 빠진 것 더하기는 켜짐", !File.ReadAllText(file).Contains("addLeftOut", StringComparison.Ordinal)
                && JsonStore.LoadOrDefault(file, new Settings()).AddLeftOut);
        }
        finally { File.Delete(file); }

        var llm = workbench.Llm;
        var (mendWas, checkWas) = (llm.AutoMend, llm.CheckWithPicture);
        var pages = workbench.DirectPages().Take(2).Select(p => p with { Reading = new ImageReading { Scene = CaptionText } }).ToList();
        var phases = new List<LlmPhase>();
        var text = LampChat();
        var picture = LampChat();
        workbench.RunOverride = async (phase, work) =>
        {
            phases.Add(phase);
            await work(phase == LlmPhase.Text ? text : picture);
            return null;
        };
        try
        {
            llm.AutoMend = IssueKinds.All | IssueKinds.Unseen;
            llm.CheckWithPicture = true;
            Section("그림과 맞대보기: 단계");
            var fixedRun = new WorkbenchViewModel.Composing(pages, pages);
            var failures = new List<string>();
            await Do("서로 다른 그림 · 그림 안 봄 · 맞대보기", () => workbench.ComposeRunAsync(fixedRun, separate: true, seePicture: false, failures, job, new Progress<string>(), default,
                check: true), _window);
            Expect("글 단계 다음 그림 단계", phases.SequenceEqual([LlmPhase.Text, LlmPhase.Pages]) && pages.Count == 2, string.Join(", ", phases));
            Expect("글 단계에서는 맞대보거나 고치지 않음", text.Asks.Count > 0 && !text.Asks.Any(IsCheck) && !text.Asks.Any(IsFix));
            var checks = picture.Asks.Where(IsCheck).ToList();
            var fixes = picture.Asks.Where(IsFix).ToList();
            Expect("줄마다 그 그림과 맞대봄", checks.Count == 2 && checks.All(a => a.Jpeg is { Length: > 0 } && a.User.Contains("text: " + LineFinish.En(LampLine), StringComparison.Ordinal)),
                $"{checks.Count}번");
            Expect("짚은 곳을 그림과 함께 고침(문장에 없는 말은 버림)", fixes.Count == 2 && fixes.All(a => a.Jpeg is { Length: > 0 }
                && a.User.Contains("The picture itself is attached", StringComparison.Ordinal) && a.User.Contains($"\"{LampPhrase}\"", StringComparison.Ordinal)
                && !a.User.Contains("a cat", StringComparison.Ordinal)), $"{fixes.Count}번");
            var result = fixedRun.Result();
            Expect("고친 문장 · 처음 문장은 ↶ 몫 · 짚은 곳은 남김", pages.All(p => result.Lines[p.ImageId].En == LineFinish.En(NoLampLine)
                && result.Lines[p.ImageId].Ko == "빵집 바닥에 무릎 꿇은 여자" && result.Before[p.ImageId].En == LineFinish.En(LampLine)
                && result.Unseen[p.ImageId].SequenceEqual([LampPhrase]) && result.UnseenFixed.Contains(p.ImageId)),
                string.Join(" / ", result.Lines.Values.Select(l => l.En)));
            Expect("모자란 것 없음", failures.Count == 0, string.Join(", ", failures));

            phases.Clear();
            int pictureBefore = picture.Asks.Count;
            await Do("맞대보기 끄면 전처럼", () => workbench.ComposeRunAsync(new WorkbenchViewModel.Composing(pages, pages), separate: true, seePicture: false, new(), job,
                new Progress<string>(), default, check: false), _window);
            Expect("글 단계 하나 · 맞대보지 않음", phases.SequenceEqual([LlmPhase.Text]) && picture.Asks.Count == pictureBefore && !text.Asks.Any(IsCheck), string.Join(", ", phases));

            var overrideWas = workbench.RunOverride;
            workbench.RunOverride = async (phase, work) =>
            {
                phases.Add(phase);
                if (phase == LlmPhase.Pages) return "그림 모델을 켜지 못함";
                await work(text);
                return null;
            };
            phases.Clear();
            var kept = new WorkbenchViewModel.Composing(pages, pages);
            var why = new List<string>();
            string? stopped = "아직";
            await Do("맞대보기 단계가 멈춤", async () => stopped = await workbench.ComposeRunAsync(kept, separate: true, seePicture: false, why, job, new Progress<string>(), default,
                check: true), _window);
            Expect("쓴 문장은 그대로 넣을 수 있고 알림 한 줄", stopped is null && phases.SequenceEqual([LlmPhase.Text, LlmPhase.Pages])
                && kept.Result().Lines.Values.All(l => l.En == LineFinish.En(LampLine)) && why.SequenceEqual(["그림과 맞대보기 — 그림 모델을 켜지 못함. 맞대보지 않고 둡니다"]),
                $"{stopped} · {string.Join(" / ", why)}");
            workbench.RunOverride = overrideWas;

            phases.Clear();
            pictureBefore = picture.Asks.Count;
            await Do("그림도 보기 · 맞대보기", () => workbench.ComposeRunAsync(new WorkbenchViewModel.Composing(pages, pages), separate: true, seePicture: true, new(), job,
                new Progress<string>(), default, check: true), _window);
            var seen = picture.Asks.Skip(pictureBefore).ToList();
            int lastLine = seen.FindLastIndex(a => !IsCheck(a) && !IsFix(a) && !a.User.Contains(KoreanMark, StringComparison.Ordinal));
            Expect("그림 단계 하나에서 문장 다음 맞대보기", phases.SequenceEqual([LlmPhase.Pages]) && seen.Count(IsCheck) == 2 && seen.FindIndex(IsCheck) > lastLine,
                string.Join(", ", phases));

            llm.AutoMend = IssueKinds.All;
            pictureBefore = picture.Asks.Count;
            var shown = new WorkbenchViewModel.Composing(pages, pages);
            await Do("고칠 것으로 안 고르면 맞대보기만", () => workbench.ComposeRunAsync(shown, separate: true, seePicture: false, new(), job, new Progress<string>(), default,
                check: true), _window);
            var only = shown.Result();
            Expect("고치지 않고 짚은 곳만 남김", !picture.Asks.Skip(pictureBefore).Any(IsFix) && picture.Asks.Skip(pictureBefore).Count(IsCheck) == 2
                && pages.All(p => only.Lines[p.ImageId].En == LineFinish.En(LampLine) && only.Unseen[p.ImageId].SequenceEqual([LampPhrase])) && only.UnseenFixed.Count == 0);

            Section("그림과 맞대보기: 확인 창");
            await using (var session = workbench.ChipSession())
            {
                var setup = workbench.PicturesReviewOf(only, pages, session);
                var row = setup.Rows.First(r => r.ImageId == pages[0].ImageId);
                string Reason() => string.Join(" / ", setup.Doubts(setup.Rows.ToList()).GetValueOrDefault(row.ImageId, []));
                Expect("⚠ 그림과 다른 곳", Reason().Contains($"그림과 다른 곳: '{LampPhrase}'", StringComparison.Ordinal), Reason());
                await Do("손으로 램프를 뺌", () => row.Fix.En = NoLampLine, _window);
                Expect("지금 글에 없으면 ⚠도 없음", !Reason().Contains("그림과 다른 곳", StringComparison.Ordinal), Reason());

                var fixedSetup = workbench.PicturesReviewOf(result, pages, session);
                var fixedRow = fixedSetup.Rows.First(r => r.ImageId == pages[0].ImageId).Fix;
                Expect("앱이 고친 줄 알림에 '그림에 없는 것'", fixedRow.Current.Source == FixSource.Auto && fixedRow.Message.Contains("그림에 없는 것", StringComparison.Ordinal),
                    fixedRow.Message);
                Expect("고친 줄에는 그림과 다른 곳 ⚠ 없음", !string.Join(" / ", fixedSetup.Doubts(fixedSetup.Rows.ToList()).GetValueOrDefault(pages[0].ImageId, []))
                    .Contains("그림과 다른 곳", StringComparison.Ordinal));
                await Do("↶", () => fixedRow.UndoCommand.Execute(null), _window);
                Expect("↶면 처음 문장 · ⚠ 다시 보임", fixedRow.En == LineFinish.En(LampLine)
                    && string.Join(" / ", fixedSetup.Doubts(fixedSetup.Rows.ToList()).GetValueOrDefault(pages[0].ImageId, [])).Contains("그림과 다른 곳", StringComparison.Ordinal));

                Section("그림과 맞대보기: 다시 열기");
                var lastWas = workbench.Document.Meta.LastAnalysis;
                try
                {
                    setup.Keep!(new ReviewState(only.Lines, [], new HashSet<string>(StringComparer.Ordinal), ""));
                    workbench.WaitForAnalysisWrite();
                    var reopened = workbench.LastAnalysisOf();
                    Expect("짚은 곳이 지난 결과에 남음", reopened is { } back && pages.All(p => back.Text.Unseen.TryGetValue(p.ImageId, out var u) && u.SequenceEqual([LampPhrase])),
                        $"{reopened?.Text.Unseen.Count}");
                }
                finally
                {
                    if (lastWas is not null) workbench.KeepAnalysis(lastWas);
                    else workbench.Document.Meta.LastAnalysis = null;
                    workbench.WaitForAnalysisWrite();
                }
            }

            Section("그림과 맞대보기: JoyCaption만");
            llm.AutoMend = IssueKinds.All | IssueKinds.Unseen;
            var direct = new WorkbenchViewModel.Composing(pages, pages);
            for (int i = 0; i < pages.Count; i++) direct.Answers.Lines[i] = new SceneLine(true, LineFinish.En(LampLine)!, "");
            phases.Clear();
            pictureBefore = picture.Asks.Count;
            await Do("글 모델이 있으면 맞대보기", () => workbench.DirectCheckAsync(direct, new(), job, new Progress<string>(), writerReady: true, default), _window);
            var joy = direct.Result();
            Expect("그림 단계 하나 · 맞대보기만(고치지 않음)", phases.SequenceEqual([LlmPhase.Pages]) && picture.Asks.Skip(pictureBefore).Count(IsCheck) == 2
                && !picture.Asks.Skip(pictureBefore).Any(IsFix) && pages.All(p => joy.Lines[p.ImageId].En == LineFinish.En(LampLine) && joy.Unseen.ContainsKey(p.ImageId)),
                string.Join(", ", phases));
            phases.Clear();
            await Do("글 모델이 없으면 하지 않음", () => workbench.DirectCheckAsync(new WorkbenchViewModel.Composing(pages, pages), new(), job, new Progress<string>(),
                writerReady: false, default), _window);
            Expect("단계를 켜지 않음", phases.Count == 0, string.Join(", ", phases));

            await LeftOutAsync(workbench, job, pages);
        }
        finally
        {
            workbench.RunOverride = null;
            llm.AutoMend = mendWas;
            llm.CheckWithPicture = checkWas;
        }
    }

    /// <summary>글에 빠진 것(설계 2026-12-30 AL): 맞대보기가 함께 받고(글에 있는 것은 버림), 고칠 것으로 골랐으면 그림과 함께 더한다(알림 · ↶).
    /// 안 골랐으면 확인 창에 ⚠로만 — [문제 고치기]가 더한다. 설정은 따로 저장된다.</summary>
    private static async Task LeftOutAsync(WorkbenchViewModel workbench, WorkJobViewModel job, IReadOnlyList<PageNote> pages)
    {
        Section("그림과 맞대보기: 글에 빠진 것");
        var llm = workbench.Llm;
        RecordingChat Chat() => new(a =>
            IsCheck(a) ? $$"""{"not_in_picture":[],"left_out":["{{GripPhrase}}","kneels on the bakery floor"]}"""
            : a.User.Contains(KoreanMark, StringComparison.Ordinal) ? """{"korean":"가슴에 손을 얹은 여자"}"""
            : IsAdd(a) ? $$"""{"line":"{{GripLine}}"}"""
            : $$"""{"nude_or_sex":true,"line":"{{LampLine}}","line_ko":"빵"}""");
        var chat = Chat();
        workbench.RunOverride = async (_, work) => { await work(chat); return null; };
        llm.AutoMend = IssueKinds.Vague | IssueKinds.LeftOut;
        Expect("설정: 글에 빠진 것은 따로 · 문장 분석이 실음", llm.AutoMend == (IssueKinds.Vague | IssueKinds.LeftOut)
            && workbench.NewReader(new RecordingChat(_ => "{}")).Mend == (IssueKinds.Vague | IssueKinds.LeftOut), $"{llm.AutoMend}");
        llm.AutoMend = IssueKinds.All | IssueKinds.Unseen | IssueKinds.LeftOut;
        var run = new WorkbenchViewModel.Composing(pages, pages);
        await Do("빠진 것도 고칠 것으로", () => workbench.ComposeRunAsync(run, separate: true, seePicture: false, new(), job, new Progress<string>(), default, check: true), _window);
        var added = run.Result();
        var adds = chat.Asks.Where(IsAdd).ToList();
        Expect("맞대보기 뒤 그림과 함께 빠진 것만 더함(글에 있는 것은 버림)", adds.Count == 2 && adds.All(a => a.Jpeg is { Length: > 0 }
            && a.User.Contains($"- \"{GripPhrase}\"", StringComparison.Ordinal) && !a.User.Contains("floor\"", StringComparison.Ordinal)), $"{adds.Count}번");
        Expect("더한 문장 · 뜻 · 처음 문장은 ↶ 몫", pages.All(p => added.Lines[p.ImageId].En == LineFinish.En(GripLine) && added.Lines[p.ImageId].Ko == "가슴에 손을 얹은 여자"
            && added.Before[p.ImageId].En == LineFinish.En(LampLine) && added.LeftOutAdded.Contains(p.ImageId) && added.LeftOut[p.ImageId].SequenceEqual([GripPhrase]))
            && added.UnseenFixed.Count == 0, string.Join(" / ", added.Lines.Values.Select(l => l.En)));
        // 컨셉 핵심(설계 2026-12-30 AN): 가짜 레시피의 고정 태그에서 고른 것이 장면 문장 · 맞대보기 질문에 실린다(없으면 줄도 없다)
        var core = workbench.NewReader(new RecordingChat(_ => "{}")).Concept.Core;
        var lineAsks = chat.Asks.Where(a => !IsCheck(a) && !IsAdd(a) && !IsFix(a) && !a.User.Contains(KoreanMark, StringComparison.Ordinal)).ToList();
        Expect("컨셉 핵심이 장면 문장 · 맞대보기에(있으면)", lineAsks.Count > 0 && (core.Length == 0
                ? !chat.Asks.Any(a => a.User.Contains("This set of pictures is about", StringComparison.Ordinal))
                : lineAsks.All(a => a.User.Contains($"This set of pictures is about: {core}. Make that the clearest part", StringComparison.Ordinal))
                  && chat.Asks.Where(IsCheck).All(a => a.User.Contains($"({core}) shows", StringComparison.Ordinal))),
            $"{core} · {lineAsks.Count}");

        var lastWas = workbench.Document.Meta.LastAnalysis;
        await using var session = workbench.ChipSession();
        try
        {
            var setup = workbench.PicturesReviewOf(added, pages, session);
            var row = setup.Rows.First(r => r.ImageId == pages[0].ImageId);
            string Reason() => string.Join(" / ", setup.Doubts(setup.Rows.ToList()).GetValueOrDefault(row.ImageId, []));
            Expect("알림에 '글에 빠진 것 더함' · 그 ⚠는 없음", row.Fix.Message.Contains("글에 빠진 것 더함", StringComparison.Ordinal)
                && !Reason().Contains(WorkbenchViewModel.LeftOutDoubt, StringComparison.Ordinal), $"{row.Fix.Message} / {Reason()}");
            await Do("↶", () => row.Fix.UndoCommand.Execute(null), _window);
            Expect("↶면 처음 문장 · ⚠ 글에 빠진 것", row.Fix.En == LineFinish.En(LampLine)
                && Reason().Contains($"{WorkbenchViewModel.LeftOutDoubt}: '{GripPhrase}'", StringComparison.Ordinal), Reason());

            llm.AutoMend = IssueKinds.All | IssueKinds.Unseen;
            int addsBefore = chat.Asks.Count(IsAdd);
            var shownRun = new WorkbenchViewModel.Composing(pages, pages);
            await Do("빠진 것은 고칠 것으로 안 고름", () => workbench.ComposeRunAsync(shownRun, separate: true, seePicture: false, new(), job, new Progress<string>(), default,
                check: true), _window);
            var shown = shownRun.Result();
            Expect("더하지 않고 짚은 것만 남김", chat.Asks.Count(IsAdd) == addsBefore && shown.LeftOutAdded.Count == 0
                && pages.All(p => shown.Lines[p.ImageId].En == LineFinish.En(LampLine) && shown.LeftOut[p.ImageId].SequenceEqual([GripPhrase])));
            var review = workbench.PicturesReviewOf(shown, pages, session);
            var window = OffScreen(new SentenceReviewWindow(review), 920, 760);
            await Do("확인 창", window.Show, window);
            await Do("전체 보기", () => window.ShowRows(ReviewFilter.All), window);
            var first = review.Rows.First(r => r.ImageId == pages[0].ImageId);
            Expect("⚠ 글에 빠진 것 · [문제 고치기]", first.HasFixable && first.Doubts.Any(d => d.StartsWith(WorkbenchViewModel.LeftOutDoubt, StringComparison.Ordinal)),
                string.Join(" · ", first.Doubts));
            var fixer = Chat();
            session.ChatOverride = _ => fixer;
            await Do("[문제 고치기](가짜 모델)", () => { first.FixProblemsCommand.Execute(null); return Task.CompletedTask; }, window,
                until: () => !first.Fix.IsBusy && fixer.Asks.Count > 0);
            Expect("빠진 것을 더함 · 알림 · ↶", first.Fix.En == LineFinish.En(GripLine) && fixer.Asks.Count(IsAdd) == 1
                && first.Fix.Message.Contains("글에 빠진 것", StringComparison.Ordinal) && first.Fix.UndoCommand.CanExecute(null), first.Fix.Message);
            await Do("까닭 다시 보기", () => Task.CompletedTask, window,
                until: () => !first.Doubts.Any(d => d.StartsWith(WorkbenchViewModel.LeftOutDoubt, StringComparison.Ordinal)));
            Expect("그 ⚠가 사라짐", !first.Doubts.Any(d => d.StartsWith(WorkbenchViewModel.LeftOutDoubt, StringComparison.Ordinal)), string.Join(" · ", first.Doubts));
            window.Finish();
        }
        finally
        {
            session.ChatOverride = null;
            workbench.WaitForAnalysisWrite();
            if (lastWas is not null) workbench.KeepAnalysis(lastWas);
            else
            {
                workbench.Document.Meta.LastAnalysis = null;
                WorkbenchStore.DeleteAnalysis(AppPaths.WorkbenchDir, workbench.Document.Recipe.Id);
            }
            workbench.WaitForAnalysisWrite();
        }
    }
}
