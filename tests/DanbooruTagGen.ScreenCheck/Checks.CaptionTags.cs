using System.IO;
using System.Windows;
using System.Windows.Controls;
using DanbooruTagGen.App.Services;
using DanbooruTagGen.App.ViewModels;
using DanbooruTagGen.App.ViewModels.Workbench;
using DanbooruTagGen.App.Views.Workbench;
using DanbooruTagGen.Core.Workbench;
using DanbooruTagGen.Core.Workbench.Reading;
using DanbooruTagGen.Llm;
using static DanbooruTagGen.ScreenCheck.Probe;

namespace DanbooruTagGen.ScreenCheck;

/// <summary>JoyCaption에 태그도 주기(설계 2026-12-26 E): 첫 창의 칸(JoyCaption을 쓸 때만 누를 수 있다), 설정의 처음 값, 끄면 요청에 태그 줄이 없다.</summary>
internal static partial class Checks
{
    private static async Task CaptionTagsAsync(WorkbenchViewModel workbench, WorkJobViewModel job)
    {
        Section("JoyCaption에 태그: 첫 창");
        var dialog = OffScreen(new ReadKindDialog(ImagesKind.Story, (_, _, _) => new ReadCounts(3, 0, 0), new ReadMode(LlmModels.Qwen3Vl8B.Id, Caption: true), null), 560, 760);
        await Do("창 열기", dialog.Show, dialog);
        CheckBox Box(string text) => Find<CheckBox>(dialog).Single(c => c.Content is TextBlock t && t.Text.StartsWith(text, StringComparison.Ordinal));
        var tags = Box(ReadKindDialog.CaptionTagsText);
        var joy = Box("그림 묘사에 JoyCaption 쓰기");
        Expect("JoyCaption을 쓰면 켜져 있고 누를 수 있음", tags is { IsChecked: true, IsEnabled: true });
        await Do("JoyCaption 끄기", () => joy.IsChecked = false, dialog);
        Expect("JoyCaption을 안 쓰면 회색(고른 것은 남음)", tags is { IsChecked: true, IsEnabled: false });
        await Do("JoyCaption만 고르기", () => ModelBox(dialog).SelectedIndex = LlmModels.Writers.Count, dialog);
        Expect("JoyCaption만이면 누를 수 있음", tags.IsEnabled);
        await Do("글 모델 + JoyCaption · 태그 끄기", () => { ModelBox(dialog).SelectedIndex = 0; joy.IsChecked = true; tags.IsChecked = false; }, dialog);
        await Do("[시작]", () => Find<Button>(dialog).Single(b => b.Content as string == "시작").RaiseEvent(new RoutedEventArgs(Button.ClickEvent)), _window);
        Expect("[시작]에 실림", dialog.Result is { CaptionTags: false }, $"{dialog.Result?.CaptionTags}");
        var off = OffScreen(new ReadKindDialog(ImagesKind.Story, (_, _, _) => new ReadCounts(3, 0, 0), new ReadMode(LlmModels.Qwen3Vl8B.Id, Caption: true), null, captionTags: false), 560, 760);
        await Do("지난번에 끈 창", off.Show, off);
        Expect("끈 것이 남음", Find<CheckBox>(off).Single(c => c.Content is TextBlock t && t.Text == ReadKindDialog.CaptionTagsText).IsChecked == false);
        off.Close();

        Section("JoyCaption에 태그: 설정 · 요청");
        Expect("처음 값은 켜짐", new Settings().CaptionTags);
        var file = Path.Combine(AppPaths.AppDataDir, "caption-tags-" + Guid.NewGuid().ToString("N") + ".json");
        try
        {
            File.WriteAllText(file, "{}");
            Expect("예전 설정 파일(값 없음)도 켜짐", JsonStore.LoadOrDefault(file, new Settings()).CaptionTags);
        }
        finally { File.Delete(file); }

        var llm = workbench.Llm;
        bool was = llm.CaptionTags;
        var images = workbench.Document.Meta.Images.Where(i => i.SourcePath is { } p && File.Exists(p)).Take(2).ToList();
        var caption = new RecordingChat(_ => CaptionText);
        workbench.RunOverride = async (phase, work) =>
        {
            await work(phase == LlmPhase.Caption ? caption : new RecordingChat(_ => """{"text":[],"page_type":"sex scene","story_ko":""}"""));
            return null;
        };
        try
        {
            llm.CaptionTags = true;
            await Do("태그 켜고 묘사 2장", () => workbench.ReadImagesAsync(images, new ReadMode(LlmModels.Qwen3Vl8B.Id, Caption: true), ImagesKind.Separate, again: true,
                new(), new(), job, new Progress<string>(), default), _window);
            Expect("요청마다 그 그림의 태그 · 풀이 줄", caption.Asks.Count == 2 && images.Select((i, n) => (workbench.CaptionTagsOf(i.Id), caption.Asks[n].User))
                .All(p => p.Item1.Length > 0 && p.User.Contains("Booru tags from an automatic tagger for this image", StringComparison.Ordinal)
                    && p.User.Contains(p.Item1 + ".", StringComparison.Ordinal)), caption.Asks.FirstOrDefault()?.User ?? "");
            var line = caption.Asks.Count > 0 ? caption.Asks[0].User : "";
            int people = line.IndexOf("Refer to", StringComparison.Ordinal) is var at && at >= 0 ? at : line.IndexOf("you must refer", StringComparison.Ordinal);
            Expect("태그 줄은 사람 줄 다음", people >= 0 && line.IndexOf("Booru tags", StringComparison.Ordinal) > people);
            caption.Asks.Clear();
            llm.CaptionTags = false;
            await Do("태그 끄고 묘사 2장", () => workbench.ReadImagesAsync(images, new ReadMode(LlmModels.Qwen3Vl8B.Id, Caption: true), ImagesKind.Separate, again: true,
                new(), new(), job, new Progress<string>(), default), _window);
            // 컨셉 핵심(설계 2026-12-30 AN)은 태그와 따로 — 가짜 레시피의 고정 태그에서 고른 것이 그대로 실린다
            var core = workbench.NewReader(new RecordingChat(_ => "{}")).Concept.Core;
            Expect("끄면 태그 줄이 없음(예전 요청 그대로)", caption.Asks.Count == 2 && caption.Asks.All(a => !a.User.Contains("Booru tags", StringComparison.Ordinal)
                && a.User == ReadingPrompts.Caption(llm.FaithfulReading, PictureCast.Of(images[caption.Asks.IndexOf(a)]), size: llm.SceneLength, core: core)));
            Expect("컨셉 핵심 줄(있으면)", caption.Asks.All(a => core.Length == 0 ? !a.User.Contains("This set of pictures is about", StringComparison.Ordinal)
                : a.User.Contains($"This set of pictures is about: {core}.", StringComparison.Ordinal)), core);
        }
        finally
        {
            workbench.RunOverride = null;
            llm.CaptionTags = was;
        }
    }
}
