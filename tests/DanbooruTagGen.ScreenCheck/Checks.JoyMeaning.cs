using DanbooruTagGen.Core.Workbench.Reading;
using DanbooruTagGen.Llm;
using static DanbooruTagGen.ScreenCheck.Probe;

namespace DanbooruTagGen.ScreenCheck;

/// <summary>JoyCaption 글의 뜻(설계 2026-12-24): 분석의 글 단계가 JoyCaption이 쓴 장면 설명의 뜻을 옮기고(그림도 보기면 그 앞 글 단계에서),
/// JoyCaption만이면 끝에 글 모델이 문장의 뜻을 옮긴다. 영어는 그대로. 모델은 켜지 않는다 — 단계마다 가짜 모델을 끼운다.</summary>
internal static partial class Checks
{
    private const string SceneMeaning = "여자가 빵집 바닥에서 쟁반에 손을 얹고 무릎을 꿇는다";

    private static async Task JoyMeaningAsync(WorkbenchViewModel workbench, WorkJobViewModel job)
    {
        Section("JoyCaption 글의 뜻: 분석");
        var source = workbench.DirectPages().Take(2).ToList();
        Expect("카드에 이어지고 원본이 있는 그림 2장", source.Count == 2, $"{source.Count}장");
        List<PageNote> Fresh(string ko = "") => source.Select(p => p with { Reading = new ImageReading { Scene = CaptionText, SceneKo = ko, DescribedBy = ReadMode.CaptionId } }).ToList();
        static WorkbenchViewModel.Composing Into(List<PageNote> pages) => new(pages, pages) { Scenes = SentenceReading.UnmeantScenes(pages) };
        static bool Meaning(ChatAsk a) => a.User.Contains(KoreanMark, StringComparison.Ordinal);
        static string Answer(ChatAsk a) => Meaning(a) ? $$"""{"korean":"{{SceneMeaning}}"}"""
            : a.User.Contains("nude_or_sex", StringComparison.Ordinal) ? $$"""{"nude_or_sex":true,"line":"{{SeenLine}}","line_ko":"빵"}"""
            : $$"""{"line":"{{SeenLine}}","line_ko":"빵"}""";
        var phases = new List<LlmPhase>();
        RecordingChat text = new(Answer), picture = new(Answer);
        string? textFails = null;
        workbench.RunOverride = async (phase, work) =>
        {
            phases.Add(phase);
            if (phase == LlmPhase.Text && textFails is { } why) return why;
            await work(phase == LlmPhase.Text ? text : picture);
            return null;
        };
        async Task<(List<PageNote> Pages, WorkbenchViewModel.Composing Into, List<string> Failures)> RunAsync(string what, bool separate, bool see, string ko = "")
        {
            phases.Clear();
            (text, picture) = (new(Answer), new(Answer));
            var pages = Fresh(ko);
            var into = Into(pages);
            var failures = new List<string>();
            await Do(what, () => workbench.ComposeRunAsync(into, separate, see, failures, job, new Progress<string>(), default), _window);
            return (pages, into, failures);
        }
        static bool Meant(List<PageNote> pages) => pages.All(p => p.Reading.SceneKo == SceneMeaning && p.Reading.Scene == CaptionText);
        try
        {
            var plain = await RunAsync("서로 다른 그림 · 그림 안 봄", separate: true, see: false);
            var asks = text.Asks.Where(Meaning).ToList();
            Expect("글 단계 하나에서 · 장면 설명마다 뜻 · 영어는 그대로", phases.SequenceEqual([LlmPhase.Text]) && asks.Count == 2
                && asks.All(a => a.Jpeg is null && a.User.Contains(CaptionText, StringComparison.Ordinal)) && Meant(plain.Pages), $"{string.Join(", ", phases)} · {asks.Count}번");
            Expect("뜻은 문장을 다 쓴 뒤", text.Asks.FindIndex(Meaning) > text.Asks.FindLastIndex(a => !Meaning(a)) && plain.Into.Answers.Lines.All(l => l?.En.Length > 0));
            Expect("뜻이 긴 글에 맞는 답 길이", asks.All(a => a.MaxTokens >= SentenceReading.KoreanTokensMin), string.Join(",", asks.Select(a => a.MaxTokens)));

            var story = await RunAsync("이어지는 작품 · 그림도 보기", separate: false, see: true);
            Expect("줄거리와 함께 글 단계에서(그림 단계에는 없음)", phases.SequenceEqual([LlmPhase.Text, LlmPhase.Pages]) && text.Asks.Count(Meaning) == 2
                && !picture.Asks.Any(Meaning) && Meant(story.Pages), $"{string.Join(", ", phases)} · 글 {text.Asks.Count(Meaning)} · 그림 {picture.Asks.Count(Meaning)}");

            var seen = await RunAsync("서로 다른 그림 · 그림도 보기", separate: true, see: true);
            Expect("옮길 것이 있으면 그 앞에 글 단계를 하나 더", phases.SequenceEqual([LlmPhase.Text, LlmPhase.Pages]) && text.Asks.Count == 2 && text.Asks.All(Meaning)
                && !picture.Asks.Any(Meaning) && Meant(seen.Pages) && seen.Into.Answers.Lines.All(l => l?.En.Length > 0), string.Join(", ", phases));

            var done = await RunAsync("서로 다른 그림 · 그림도 보기 · 뜻이 이미 있음", separate: true, see: true, ko: "있는 뜻");
            Expect("옮길 것이 없으면 그림 단계만", phases.SequenceEqual([LlmPhase.Pages]) && text.Asks.Count == 0 && done.Pages.All(p => p.Reading.SceneKo == "있는 뜻"),
                string.Join(", ", phases));

            textFails = "Qwen 서버를 켜지 못했습니다";
            var failed = await RunAsync("서로 다른 그림 · 그림도 보기 · 글 서버를 못 켬", separate: true, see: true);
            Expect("뜻 없이 넘어가 문장은 받음 · 알림 한 줄", phases.SequenceEqual([LlmPhase.Text, LlmPhase.Pages]) && failed.Into.Answers.Lines.All(l => l?.En.Length > 0)
                && failed.Pages.All(p => p.Reading.SceneKo.Length == 0) && failed.Failures.SequenceEqual(["장면 설명 뜻 — Qwen 서버를 켜지 못했습니다. 뜻 없이 둡니다(읽은 내용 창의 [뜻 받기]로 받습니다)"]),
                string.Join(", ", failed.Failures));
        }
        finally { workbench.RunOverride = null; }

        Section("JoyCaption 글의 뜻: JoyCaption만");
        var lines = new WorkbenchViewModel.Composing(source, source);
        await Do("JoyCaption으로 2장", () => workbench.DirectLinesAsync(new RecordingChat(_ => CaptionText), lines, [], job, default), _window);
        Expect("JoyCaption 줄은 뜻이 빔", SentenceReading.Unmeant(lines.Answers.Lines) == 2);
        var writer = new RecordingChat(a => Meaning(a) ? $$"""{"korean":"{{SceneMeaning}}"}""" : "{}");
        var english = lines.Answers.Lines.Select(l => l?.En).ToList();
        await Do("글 모델로 뜻", () => workbench.DirectMeaningsAsync(writer, lines, job, default), _window);
        Expect("줄마다 뜻 · 영어는 그대로 · 그림 없이", lines.Answers.Lines.All(l => l?.Ko == SceneMeaning) && lines.Answers.Lines.Select(l => l?.En).SequenceEqual(english)
            && writer.Asks.Count == 2 && writer.Asks.All(a => Meaning(a) && a.Jpeg is null), $"{writer.Asks.Count}번");
        Expect("넣을 결과에도 뜻", lines.Result().Lines.Values.All(l => l.Ko == SceneMeaning));
    }
}
