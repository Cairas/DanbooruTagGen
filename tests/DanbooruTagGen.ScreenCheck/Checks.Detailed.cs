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

            // 장면 문장 길이(설계 2026-12-27 N): 묘사를 물은 길이가 남고, 다른 길이를 고르면 그 그림은 묘사만 다시 — 그 길이로 묻는다
            var llm = workbench.Llm;
            var size = llm.SceneLength;
            Expect("묘사를 물은 길이도 남음(처음 값 자세히)", size == SceneLength.Detailed && three.All(i => Now(workbench, i.Id)?.DescribedAs == SceneLength.Detailed));
            Expect("자세히: JoyCaption에 구도 · 사람마다 자리 · 부위별 자세를 물음", caption.Asks.All(a => a.User.Contains("Say where each person is in the picture", StringComparison.Ordinal)
                && a.User.Contains("describe the pose part by part", StringComparison.Ordinal)) && caption.Asks.All(a => a.MaxTokens == 900));
            try
            {
                llm.SceneLength = SceneLength.Short;
                Expect("앱이 만드는 문장 분석에 고른 길이", workbench.NewReader(pages).Size == SceneLength.Short);
                var stored = three.Select(i => Image(workbench, i.Id)).ToList();
                Expect("다른 길이를 고르면 다르게 읽은 그림", ReadablePages.Plan(workbench.Document.Meta, File.Exists, rereadAll: false, mode, ImagesKind.Story, size: SceneLength.Short)
                    .Different.Count(i => stored.Any(t => t.Id == i.Id)) == 3);
                phases.Clear();
                int describedBefore = caption.Asks.Count, readBefore = pages.Asks.Count;
                await Do("짧게로 다시 — 다른 길이로 묘사한 그림", async () =>
                    stopped = await workbench.ReadImagesAsync(stored, mode, ImagesKind.Story, again: false, new(), new(), job, new Progress<string>(), default, SceneLength.Short), _window);
                var shortAsks = caption.Asks.Skip(describedBefore).ToList();
                Expect("묘사만 다시(대사는 그대로) · 짧게로 물음", phases.SequenceEqual([LlmPhase.Caption]) && pages.Asks.Count == readBefore && shortAsks.Count == 3
                    && shortAsks.All(a => !a.User.Contains("Say where each person is in the picture", StringComparison.Ordinal) && a.MaxTokens == 700), string.Join(", ", phases));
                Expect("짧게로 남음", three.All(i => Now(workbench, i.Id)?.DescribedAs == SceneLength.Short));
            }
            finally { llm.SceneLength = size; }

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
        await ClashPrepAsync(workbench);
        await FasterRequestAsync(workbench);
        await ClearReadingsAsync(workbench);
        await PictureStrengthAsync(workbench);
        await PartsAsync(workbench);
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
        var sizes = new List<SceneLength>();
        ReadCounts Counts(ImagesKind kind, ReadMode mode, SceneLength size)
        {
            asked.Add(mode);
            sizes.Add(size);
            return mode.Caption ? new ReadCounts(0, 5, 5) : new ReadCounts(0, 5, 2);
        }
        var dialog = OffScreen(new ReadKindDialog(ImagesKind.Story, Counts, new ReadMode(LlmModels.Qwen3Vl8B.Id, Caption: false), null), 560, 640);
        await Do("창 열기", dialog.Show, dialog);
        string Texts() => string.Join(" | ", Find<TextBlock>(dialog).Select(t => t.Text));
        bool HasButton(string text) => Find<Button>(dialog).Any(b => b.Content as string == text && b.IsVisible);
        Expect("다르게 읽은 그림 수", Texts().Contains("다르게(다른 모델 · 예전 방식 · 다른 묘사 길이로) 읽은 그림 2장", StringComparison.Ordinal), Texts());
        Expect("그것만 다시 읽는 버튼 · 정리만 · 모두 다시", HasButton("다르게 읽은 것도 다시 읽기") && HasButton("읽은 것으로 정리만") && HasButton("모두 다시 읽기") && !HasButton("시작"));
        var models = ModelBox(dialog);
        var length = Find<ComboBox>(dialog).Single(c => c != models && c.Items.Count == ReadKindDialog.Lengths.Count);
        Expect("장면 문장 길이 세 가지 · 처음은 자세히로 셈", length.Items.Count == 3 && length.SelectedIndex == 1 && sizes.All(z => z == SceneLength.Detailed)
            && Texts().Contains(ReadKindDialog.LengthLabel, StringComparison.Ordinal)
            && length.Items.OfType<string>().SequenceEqual(ReadKindDialog.Lengths.Select(ReadKindDialog.LengthText)), string.Join(" | ", length.Items.OfType<string>()));
        Expect("길이 글은 실제로 묻는 수", Equals(length.Items[0], "짧게 — 2~3문장 · 60낱말까지(예전 방식)") && Equals(length.Items[1], "자세히 — 4~6문장 · 120낱말까지, 구도부터 · 자세는 부위마다(권장)")
            && Equals(length.Items[2], "아주 자세히 — 5~8문장 · 170낱말까지(프롬프트가 더 길어짐)"));
        await Do("짧게 고르기", () => length.SelectedIndex = 0, dialog);
        Expect("고른 길이로 다시 셈", sizes.LastOrDefault() == SceneLength.Short);
        var joy = JoyBox(dialog);
        Expect("모델 고르기(글 모델 다섯 + JoyCaption만) · 그림 묘사 칸", models.Items.Count == LlmModels.Writers.Count + 1 && LlmModels.Writers.Count == 5
            && Texts().Contains(ReadKindDialog.CaptionText, StringComparison.Ordinal));
        var describer = DescriberBox(dialog);
        Expect("묘사 모델 고르기: JoyCaption · ToriiGate, 처음은 JoyCaption · 묘사를 끄면 회색", describer.Items.Count == 2 && describer.SelectedIndex == 0 && !describer.IsEnabled
            && Equals(describer.Items[0], "JoyCaption Beta One — 그림 묘사만: 길고 자세히 묘사, 대사는 잘 못 읽음 (약 5.8 GB)")
            && Equals(describer.Items[1], "ToriiGate 0.5 — 그림 묘사만: 애니 · 성인 그림을 거절 없이, 가볍고 빠름 (약 3.7 GB)"), string.Join(" | ", describer.Items.OfType<string>()));
        Expect("묘사 모델 글이 칸 안에 다 보임", describer.Items.OfType<string>().All(item => TextWidth(item, describer) <= describer.ActualWidth - 24)
            && describer.TranslatePoint(new Point(describer.ActualWidth, 0), dialog).X <= dialog.ActualWidth, $"{describer.ActualWidth:0}");
        var labels = models.Items.OfType<string>().ToList();
        Expect("모델마다 무엇이 다른지(쓰던 순서로 말하지 않음)", labels.Count == 6 && labels[0] == "Qwen3-VL 8B — 기본: 자세함과 속도의 균형 (약 6.2 GB)"
            && labels[4] == "Qwen3-VL 8B 무검열 — 기본 8B의 거절 없앤 개인 판(공식 아님) (약 6.2 GB)"
            && labels[1].StartsWith("Qwen3.5 9B — 8B의 다음 세대", StringComparison.Ordinal) && labels[2].StartsWith("Qwen3-VL 4B — 가볍고 빠름", StringComparison.Ordinal)
            && labels[2].Contains("덜 자세함", StringComparison.Ordinal) && labels[3].StartsWith("Qwen3.5 9B 무검열 — 거절 없앤 개인 판(공식 아님)", StringComparison.Ordinal)
            && !labels.Any(l => l.Contains("쓰던", StringComparison.Ordinal)), string.Join(" | ", labels));
        await Do("JoyCaption 켜기", () => joy.IsChecked = true, dialog);
        Expect("켜면 다시 셈", asked.LastOrDefault() is { Caption: true } && Texts().Contains("읽은 그림 5장 —", StringComparison.Ordinal), Texts());
        Expect("켜면 묘사 모델을 고를 수 있음", describer.IsEnabled);
        await Do("ToriiGate 고르기", () => describer.SelectedIndex = 1, dialog);
        Expect("고른 묘사 모델로 다시 셈", asked.LastOrDefault() is { Caption: true, CaptionModel: ReadMode.ToriiId });
        await Do("JoyCaption만 고르기", () => models.SelectedIndex = LlmModels.Writers.Count, dialog);
        Expect("JoyCaption만이면 묘사 모델은 회색(늘 JoyCaption)", !describer.IsEnabled && asked.LastOrDefault() == ReadMode.JoyCaptionOnly);
        await Do("Qwen3.5 고르기", () => models.SelectedIndex = 1, dialog);
        Expect("고른 모델로 다시 셈", asked.LastOrDefault() is { Model: "qwen3.5-9b", Caption: true } && sizes.LastOrDefault() == SceneLength.Short);
        var again = Find<Button>(dialog).First(b => b.Content as string == "다르게 읽은 것도 다시 읽기");
        await Do("[다르게 읽은 것도 다시 읽기]", () => again.RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Primitives.ButtonBase.ClickEvent)), dialog);
        Expect("고른 길이 · 묘사 모델이 결과에", dialog.Result is { RereadDifferent: true, Length: SceneLength.Short, Mode.CaptionModel: ReadMode.ToriiId },
            $"{dialog.Result?.Length} {dialog.Result?.Mode.CaptionModel}");
        var remembered = OffScreen(new ReadKindDialog(ImagesKind.Story, Counts, new ReadMode(LlmModels.Qwen3Vl8B.Id, Caption: false), null, length: SceneLength.Full), 560, 640);
        await Do("지난번 길이로 연 창", remembered.Show, remembered);
        Expect("지난번에 고른 길이를 골라 둠", Find<ComboBox>(remembered).Any(c => c.Items.Count == 3 && c.SelectedIndex == 2) && sizes.LastOrDefault() == SceneLength.Full);
        remembered.Close();
        var toriiNext = OffScreen(new ReadKindDialog(ImagesKind.Story, Counts, ReadMode.JoyCaptionOnly with { CaptionModel = ReadMode.ToriiId }, null), 560, 640);
        await Do("지난번 묘사 모델로 연 창(JoyCaption만)", toriiNext.Show, toriiNext);
        Expect("JoyCaption만으로 열어도 고른 묘사 모델을 골라 둠", DescriberBox(toriiNext).SelectedIndex == 1 && asked.LastOrDefault() == ReadMode.JoyCaptionOnly);
        toriiNext.Close();
        if (dialog.IsVisible) dialog.Close();
    }

    /// <summary>첫 창의 언어 모델 칸(장면 문장 길이 칸과 가른다).</summary>
    private static ComboBox DescriberBox(Window dialog) =>
        Find<ComboBox>(dialog).Single(c => c.Items.OfType<string>().Any(i => i.StartsWith(LlmModels.ToriiGate.Name, StringComparison.Ordinal)));

    /// <summary>그 칸의 글꼴로 잰 글 너비(잘리는지 보려고).</summary>
    private static double TextWidth(string text, Control box)
    {
        var block = new TextBlock { Text = text, FontFamily = box.FontFamily, FontSize = box.FontSize };
        block.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
        return block.DesiredSize.Width;
    }

    private static ComboBox ModelBox(Window dialog) =>
        Find<ComboBox>(dialog).Single(c => c.Items.OfType<string>().Any(i => i.StartsWith(LlmModels.Qwen3Vl8B.Name, StringComparison.Ordinal)));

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
