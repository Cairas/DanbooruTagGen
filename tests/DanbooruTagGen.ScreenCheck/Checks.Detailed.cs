using DanbooruTagGen.Core.Workbench.Reading;
using DanbooruTagGen.Llm;
using static DanbooruTagGen.ScreenCheck.Probe;

namespace DanbooruTagGen.ScreenCheck;

/// <summary>그림을 자세히 읽기(설계 2026-12-22): 고른 모델과 JoyCaption을 하나씩 차례로 켜고, 모자란 단계만 돌고, 장면 문장은 카드 태그에 맞춰 묻는다.
/// 모델은 켜지 않는다 — 단계마다 가짜 모델을 끼운다(<see cref="WorkbenchViewModel.RunOverride"/>).</summary>
internal static partial class Checks
{
    private const string CaptionText = "The woman kneels on the bakery floor beside the counter, her hands on a tray of bread.";

    private static async Task DetailedReadingAsync(WorkbenchViewModel workbench)
    {
        Section("자세히 읽기: 모델 둘을 차례로");
        var mode = new ReadMode(LlmModels.Qwen35_9B.Id, Caption: true);
        var images = workbench.Document.Meta.Images.Where(i => i.SourcePath is { } p && File.Exists(p)).Take(9).ToList();
        using var job = _main.Progress.Begin(WorkKind.SentenceReading, "자세히 읽기");
        var phases = new List<LlmPhase>();
        var pages = new RecordingChat(_ => """{"text":["HI"],"page_type":"sex scene","story_ko":"이야기"}""");
        var caption = new RecordingChat(_ => CaptionText);
        workbench.RunOverride = async (phase, work) =>
        {
            phases.Add(phase);
            await work(phase == LlmPhase.Caption ? caption : pages);
            return null;
        };
        try
        {
            var three = images.Take(3).ToList();
            var readings = new Dictionary<string, ImageReading>(StringComparer.Ordinal);
            var failures = new List<string>();
            string? stopped = null;
            await Do("이어지는 작품 3장 · Qwen3.5 + JoyCaption", async () =>
                stopped = await workbench.ReadImagesAsync(three, mode, ImagesKind.Story, again: true, readings, failures, job, new Progress<string>(), default), _window);
            Expect("대사 읽기 다음에 그림 묘사", phases.SequenceEqual([LlmPhase.Pages, LlmPhase.Caption]) && stopped is null && failures.Count == 0,
                string.Join(", ", phases) + " " + string.Join(" / ", failures));
            Expect("대사 읽기는 장면을 묻지 않음", pages.Asks.Count == 3 && pages.Asks.All(a => !a.User.Contains("\"scene\"", StringComparison.Ordinal)));
            Expect("그림 묘사는 장마다 한 번 · 글 그대로", caption.Asks.Count == 3 && caption.Asks.All(a => a.Plain && a.Jpeg is { Length: > 0 }));
            Expect("누가 읽고 누가 묘사했는지 남음", three.All(i => readings.TryGetValue(i.Id, out var r)
                && r is { ReadBy: "qwen3.5-9b", DescribedBy: ReadMode.CaptionId, Scene: CaptionText, SceneKo: "" } && r.Text.SequenceEqual(["HI"])));
            Expect("그림 기록에도 남음", three.All(i => Now(workbench, i.Id)?.DescribedBy == ReadMode.CaptionId));

            phases.Clear();
            Expect("다 읽은 그림은 다시 돌지 않음", await workbench.ReadImagesAsync(three.Select(i => Image(workbench, i.Id)).ToList(), mode, ImagesKind.Story, again: false,
                new(), new(), job, new Progress<string>(), default) is null && phases.Count == 0, string.Join(", ", phases));

            // 대사는 다 읽었는데 그림 묘사 도중에 멈춤: 대사 부분은 남고, 다음에는 그림 묘사만 돈다
            var next = images.Skip(3).Take(3).ToList();
            using var stop = new CancellationTokenSource();
            var halting = new RecordingChat(_ => CaptionText) { StopAfter = 1, Stop = stop };
            workbench.RunOverride = async (phase, work) =>
            {
                phases.Add(phase);
                await work(phase == LlmPhase.Caption ? halting : pages);
                return null;
            };
            phases.Clear();
            var partial = new Dictionary<string, ImageReading>(StringComparer.Ordinal);
            await Do("그림 묘사 도중에 멈춤", async () =>
            {
                try { await workbench.ReadImagesAsync(next, mode, ImagesKind.Story, again: true, partial, new(), job, new Progress<string>(), stop.Token); }
                catch (OperationCanceledException) { }
            }, _window);
            var left = next.Skip(1).Select(i => Now(workbench, i.Id)).ToList();
            Expect("대사 부분은 남음", left.All(r => r?.ReadBy == "qwen3.5-9b"), string.Join(", ", left.Select(r => r?.ReadBy)));
            Expect("다음에는 그림 묘사만", left.All(r => ReadablePages.Needs(r, mode, ImagesKind.Story) == new ReadNeeds(Qwen: false, Caption: true)));
            var resume = ReadablePages.Plan(workbench.Document.Meta, File.Exists, rereadAll: false, mode, ImagesKind.Story).ToRead.Select(i => i.Id).ToHashSet();
            Expect("다음 [시작]에서 읽다 만 것만 이어 읽음", next.Skip(1).All(i => resume.Contains(i.Id)) && !resume.Contains(next[0].Id));

            phases.Clear();
            workbench.RunOverride = async (phase, work) =>
            {
                phases.Add(phase);
                await work(phase == LlmPhase.Caption ? caption : pages);
                return null;
            };
            await Do("서로 다른 그림 3장 · JoyCaption", () => workbench.ReadImagesAsync(images.Skip(6).Take(3).ToList(), mode, ImagesKind.Separate, again: true,
                new(), new(), job, new Progress<string>(), default), _window);
            Expect("서로 다른 그림이면 대사 읽기를 켜지 않음", phases.SequenceEqual([LlmPhase.Caption]), string.Join(", ", phases));
        }
        finally { workbench.RunOverride = null; }

        CardTagsCheck(workbench, job);
        await FirstDialogAsync();
        await SeePictureAsync(workbench, job);
        await DirectAsync(workbench, job);
        await JoyMeaningAsync(workbench, job);
        await RewriteWayAsync(workbench, job);
        await FaithfulAsync(workbench, job);
        await MendKindsAsync(workbench);
        await CaptionTagsAsync(workbench, job);
        await PictureCheckAsync(workbench, job);
        await ConceptRequestAsync(workbench);
        await IdeasAsync(workbench);
        await FasterRequestAsync(workbench);
        await ClearReadingsAsync(workbench);
        await PictureStrengthAsync(workbench);
    }

    /// <summary>장면 문장 질문에 줄 카드 태그: 카드의 장면 문장은 넣지 않고(넣으면 베낀다) 태그는 낱말로.</summary>
    private static void CardTagsCheck(WorkbenchViewModel workbench, WorkJobViewModel job)
    {
        Section("자세히 읽기: 카드 태그");
        var link = workbench.Document.Meta.SceneLinks.First(l => SceneLinks.Resolve(workbench.Document.Recipe, l) is not null);
        var card = SceneLinks.Resolve(workbench.Document.Recipe, link)!;
        var before = card.Tags.ToList();
        try
        {
            card.Tags.Add("(she kneels on the bakery floor beside the counter:1.7)");
            card.Tags.Add("wooden_counter");
            card.Tags.Add("(bread_basket:1.2)");
            var words = workbench.CardTagsOf(link.ImageId);
            Expect("카드 태그가 낱말로 · 장면 문장은 빠짐", words.Contains("wooden counter") && words.Contains("bread basket") && !words.Contains("kneels"), words);

            var chat = new RecordingChat(_ => """{"line":"A woman sets bread on the counter","line_ko":"빵을 놓는다"}""");
            var page = new PageNote(link.ImageId, "그림", new ImageReading { Scene = CaptionText });
            var composing = new WorkbenchViewModel.Composing([page], [page]);
            workbench.ComposePicturesAsync(chat, composing, job, default).GetAwaiter().GetResult();
            var ask = chat.Asks.Single().User;
            Expect("장면 문장 질문에 그 낱말이 들어감", ask.Contains("Already in the prompt as tags:", StringComparison.Ordinal) && ask.Contains("wooden counter", StringComparison.Ordinal)
                && !ask.Contains("kneels on the bakery floor beside the counter:1.7", StringComparison.Ordinal));
        }
        finally
        {
            card.Tags.Clear();
            foreach (var tag in before) card.Tags.Add(tag);
        }
    }

    /// <summary>첫 창: 모델 고르기 · JoyCaption 켜기 · 다르게 읽은 그림 수와 그것만 다시 읽는 버튼.</summary>
    private static async Task FirstDialogAsync()
    {
        Section("자세히 읽기: 첫 창");
        var asked = new List<ReadMode>();
        ReadCounts Counts(ImagesKind kind, ReadMode mode)
        {
            asked.Add(mode);
            return mode.Caption ? new ReadCounts(0, 5, 5) : new ReadCounts(0, 5, 2);
        }
        var dialog = OffScreen(new ReadKindDialog(ImagesKind.Story, Counts, new ReadMode(LlmModels.Qwen3Vl8B.Id, Caption: false), null), 560, 640);
        await Do("창 열기", dialog.Show, dialog);
        string Texts() => string.Join(" | ", Find<TextBlock>(dialog).Select(t => t.Text));
        bool HasButton(string text) => Find<Button>(dialog).Any(b => b.Content as string == text && b.IsVisible);
        Expect("다르게 읽은 그림 수", Texts().Contains("다르게(다른 모델이나 예전 방식으로) 읽은 그림 2장", StringComparison.Ordinal), Texts());
        Expect("그것만 다시 읽는 버튼 · 정리만 · 모두 다시", HasButton("다르게 읽은 것도 다시 읽기") && HasButton("읽은 것으로 정리만") && HasButton("모두 다시 읽기") && !HasButton("시작"));
        var models = Find<ComboBox>(dialog).Single();
        var joy = JoyBox(dialog);
        Expect("모델 고르기 네 가지 · JoyCaption 칸", models.Items.Count == 4 && Texts().Contains("그림 묘사에 JoyCaption 쓰기", StringComparison.Ordinal));
        var labels = models.Items.OfType<string>().ToList();
        Expect("모델마다 무엇이 다른지(쓰던 순서로 말하지 않음)", labels.Count == 4 && labels[0] == "Qwen3-VL 8B — 기본: 자세함과 속도의 균형 (약 6.2 GB)"
            && labels[1].StartsWith("Qwen3.5 9B — 8B의 다음 세대", StringComparison.Ordinal) && labels[2].StartsWith("Qwen3-VL 4B — 가볍고 빠름", StringComparison.Ordinal)
            && labels[2].Contains("덜 자세함", StringComparison.Ordinal) && !labels.Any(l => l.Contains("쓰던", StringComparison.Ordinal)), string.Join(" | ", labels));
        await Do("JoyCaption 켜기", () => joy.IsChecked = true, dialog);
        Expect("켜면 다시 셈", asked.LastOrDefault() is { Caption: true } && Texts().Contains("읽은 그림 5장 —", StringComparison.Ordinal), Texts());
        await Do("Qwen3.5 고르기", () => models.SelectedIndex = 1, dialog);
        Expect("고른 모델로 다시 셈", asked.LastOrDefault() is { Model: "qwen3.5-9b", Caption: true });
        dialog.Close();
    }

    private static ImageReading? Now(WorkbenchViewModel workbench, string id) => workbench.Document.Meta.Images.First(i => i.Id == id).Reading;

    private static AnalyzedImage Image(WorkbenchViewModel workbench, string id) => workbench.Document.Meta.Images.First(i => i.Id == id);

    /// <summary>받은 질문을 남기고 정해 둔 답을 준다. <see cref="StopAfter"/>번 답한 뒤에는 사용자가 멈춘 것처럼 끊는다.</summary>
    private sealed class RecordingChat(Func<ChatAsk, string> answer) : ILlmChat
    {
        private readonly object _gate = new();
        public List<ChatAsk> Asks { get; } = new();
        public int StopAfter { get; init; } = int.MaxValue;
        public CancellationTokenSource? Stop { get; init; }

        public Task<ChatReply> AskAsync(ChatAsk ask, CancellationToken ct)
        {
            lock (_gate)
            {
                Asks.Add(ask);
                if (Asks.Count > StopAfter && Stop is { } stop)
                {
                    stop.Cancel();
                    throw new OperationCanceledException(stop.Token);
                }
            }
            return Task.FromResult(new ChatReply(answer(ask), "stop"));
        }
    }
}
