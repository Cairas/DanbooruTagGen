using System.Windows;
using System.Windows.Input;
using DanbooruTagGen.App.ViewModels.Workbench;
using DanbooruTagGen.App.Views.Workbench;
using DanbooruTagGen.Core.Models;
using DanbooruTagGen.Core.Workbench;
using DanbooruTagGen.Core.Workbench.Reading;
using DanbooruTagGen.Core.Workbench.Writing;
using static DanbooruTagGen.ScreenCheck.Probe;

namespace DanbooruTagGen.ScreenCheck;

/// <summary>[표현 제안…](설계 2026-12-25, 부가 표현 — 앱 쪽). 모델은 켜지 않는다 — 정해 둔 제안 · 후보를 돌려주는 가짜 호스트.</summary>
internal static partial class Checks
{
    /// <summary>제안은 차례로 정해 둔 답, 후보는 하나, 넣기는 받은 자리를 적어 둔다. <paramref name="withBundle"/>이 거짓이면 장면 묶음이 없다.</summary>
    private sealed class IdeasHost(bool withBundle) : ISentenceWriterHost
    {
        private readonly AlternativeSlot _bundle = new() { Label = "점검 묶음" };
        public Queue<WriterCall<IdeasResult>> Replies { get; } = new();
        public List<IdeaAsk> Asked { get; } = new();
        public List<WriterTarget> Inserted { get; } = new();

        public IReadOnlyList<WriterTargetOption> Targets() => withBundle
            ? [new("새 변주 축", new WriteToNewAxis()), new("새 장면 카드 — 점검 묶음", new WriteToNewCard(_bundle))]
            : [new("새 변주 축", new WriteToNewAxis())];

        public bool ModelOn { get; set; } = true;
        public bool IsModelOn => ModelOn;

        /// <summary>참이면 다음 만들기에서 모델을 막 켠 것처럼: 켜진 때를 지금으로 두고 1.1초 뒤에 답한다(걸린 시간을 둘로 나눠 보이는지).</summary>
        public bool SlowStart { get; set; }
        public DateTime? ReadyAt { get; private set; }
        public DateTime? ModelReadyAt => ReadyAt;

        public async Task<WriterBulkResult> CandidatesAsync(string request, WriterTarget target, bool showConcept, bool spread, IReadOnlyList<string> shown, int count,
            IReadOnlyList<string> banned, Action<WriterBatch> onBatch, CancellationToken ct)
        {
            if (SlowStart)
            {
                ReadyAt = DateTime.UtcNow;
                await Task.Delay(1100, ct);
                SlowStart = false;
            }
            var batch = new WriterBatch([new WriterCandidate($"A woman arches her back, her skin glistening with sweat ({Inserted.Count})", "땀")],
                new Dictionary<DropReason, int>(), WriterFailure.None);
            onBatch(batch);
            return new WriterBulkResult(batch, WriterBulkStop.Done, null);
        }

        public Task<WriterCall<RefineResult>> RefineAsync(WriterCandidate original, string instruction, string request, WriterTarget target, bool showConcept, CancellationToken ct) =>
            Task.FromResult(new WriterCall<RefineResult>(null, "고치지 못했습니다."));

        public Task<WriterCall<IReadOnlyList<string>>> SynonymsAsync(IReadOnlyList<string> words, IReadOnlyList<string> sentences, CancellationToken ct) =>
            Task.FromResult(new WriterCall<IReadOnlyList<string>>([], null));

        public WriterInserted Insert(WriterTarget target, IReadOnlyList<Written> sentences, double weight)
        {
            Inserted.Add(target);
            return new("넣었습니다", target);
        }

        public WriterTarget? ChoosePool() => null;
        public string PoolNote(WriteToPool pool) => "";

        public Task<WriterCall<IdeasResult>> IdeasAsync(IdeaAsk ask, CancellationToken ct)
        {
            Asked.Add(ask);
            return Task.FromResult(Replies.Count > 0 ? Replies.Dequeue() : new WriterCall<IdeasResult>(null, "제안 없음"));
        }
    }

    /// <summary>제안 창: 이름 · 자리 · 요청과 뺀 수, [다시 제안]은 보인 이름을 빼라고 알리고 못 읽으면 한국어 한 줄(보인 제안은 그대로),
    /// [이걸로]면 그 제안으로 닫힘. 문장 만들기: 고른 제안이 자리 · 요청이 되고, 넣으면 제안 이름의 새 카드 · 새 축(요청을 고치면 요청으로 지음),
    /// 묶음이 없으면 새 변주 축으로 알림. 작업대: 제안에 줄 축 이름 · 뺄 이름.</summary>
    private static string LabelsOf(IEnumerable<ExpressionIdea> ideas) => string.Join("/", ideas.Select(i => $"{i.No}.{i.Label}"));

    private static async Task IdeasAsync(WorkbenchViewModel workbench)
    {
        Section("표현 제안");
        const string why = "그림 장면이 비워 둔 몸의 반응이라 어느 장면에나 붙습니다";
        var basis = new ConceptBase(Core.Workbench.Reading.Elsewhere.Expression, 3, 1).Describe();
        var axisIdea = new ExpressionIdea("땀과 열기", "온몸이 땀에 젖어 번들거리게", IdeaPlace.Axis) { Why = why };
        var cardIdea = new ExpressionIdea("보물 더미 위", "보물 더미 위에서 하는 장면", IdeaPlace.Card);
        var host = new IdeasHost(withBundle: true);
        host.Replies.Enqueue(new(new IdeasResult([axisIdea, cardIdea], 1, WriterFailure.None) { Basis = basis }, null));
        host.Replies.Enqueue(new(new IdeasResult([], 0, WriterFailure.Unreadable), null));
        var newIdea = new ExpressionIdea("거친 숨", "숨이 거칠어지고 입김이 보이게", IdeaPlace.Axis);
        host.Replies.Enqueue(new(new IdeasResult([newIdea], 0, WriterFailure.None), null));

        var ideas = OffScreen(new IdeasWindow((ask, ct) => host.IdeasAsync(ask, ct)), 620, 520);
        await Do("제안 창 열기", ideas.Show, ideas);
        await Do("제안 받기", () => Task.CompletedTask, ideas, () => ideas.Pending.IsCompleted && host.Asked.Count > 0);
        Expect("처음엔 보인 제안 · 의견 없이 묻기", host.Asked[0].Shown.Count == 0 && host.Asked[0].Feedback.Length == 0);
        Expect("제안 둘(받은 차례 번호) · 자리 표시 · 요청", LabelsOf(ideas.Shown) == "1.땀과 열기/2.보물 더미 위"
            && Find<TextBlock>(ideas).Count(t => t.Text is "1." or "2.") == 2
            && Find<TextBlock>(ideas).Count(t => t.Text == IdeasWindow.PlaceText(IdeaPlace.Card)) == 1 && Find<TextBlock>(ideas).Any(t => t.Text == "보물 더미 위")
            && Find<TextBlock>(ideas).Any(t => t.Text == axisIdea.Request), string.Join(" / ", Find<TextBlock>(ideas).Select(t => t.Text)));
        Expect("뺀 수 · 걸린 시간을 알림", Find<TextBlock>(ideas).Any(t => t.Text.StartsWith("제안 2개", StringComparison.Ordinal) && t.Text.Contains("1개는 이미 있는 이름", StringComparison.Ordinal)
            && t.Text.Contains("걸린 시간", StringComparison.Ordinal)));
        Expect("까닭은 그 제안 아래 회색 한 줄(없는 제안은 줄 없음)", Find<TextBlock>(ideas).Count(t => t.Text == why && t.Foreground == System.Windows.Media.Brushes.Gray) == 1);
        Expect("무엇을 기준으로 제안했는지 상태 줄에", basis.StartsWith("그림에서 온 장면 3장", StringComparison.Ordinal)
            && Find<TextBlock>(ideas).Any(t => t.Text.StartsWith("제안 2개", StringComparison.Ordinal) && t.Text.EndsWith(basis, StringComparison.Ordinal)), basis);
        var again = Find<Button>(ideas).First(b => Equals(b.Content, IdeasWindow.AgainText));
        // 의견 칸(설계 2026-12-30 AI): 쓴 말과 보인 제안(번호째)을 같이 보내고, 칸의 글은 남는다
        const string feedback = "1번 같은 쪽으로 더";
        var box = Find<TextBox>(ideas).Single(t => t.MaxLength == ExpressionIdeas.MaxFeedback);
        await Do("의견 쓰기", () => box.Text = feedback, ideas);
        await Do("다시 제안", () => Click(again), ideas, () => ideas.Pending.IsCompleted && host.Asked.Count == 2);
        Expect("보인 제안(번호째)과 의견을 같이 알림", host.Asked.Count == 2 && LabelsOf(host.Asked[1].Shown) == "1.땀과 열기/2.보물 더미 위"
            && host.Asked[1].Feedback == feedback, host.Asked.Count == 2 ? LabelsOf(host.Asked[1].Shown) + " | " + host.Asked[1].Feedback : "");
        Expect("못 읽으면 한국어 한 줄 · 보인 제안은 그대로", ideas.Shown.Count == 2
            && Find<TextBlock>(ideas).Any(t => t.Text.StartsWith("모델의 답을 읽지 못했습니다", StringComparison.Ordinal)));
        await Do("의견 칸에서 Enter(새 제안)", () =>
        {
            box.RaiseEvent(new KeyEventArgs(Keyboard.PrimaryDevice, PresentationSource.FromVisual(box)!, 0, Key.Enter) { RoutedEvent = Keyboard.PreviewKeyDownEvent });
            return Task.CompletedTask;
        }, ideas, () => ideas.Pending.IsCompleted && host.Asked.Count == 3);
        Expect("새 제안은 다음 번호로 위 · 앞서 받은 제안은 번호 그대로 아래에", LabelsOf(ideas.Shown) == "3.거친 숨/1.땀과 열기/2.보물 더미 위"
            && Find<TextBlock>(ideas).Count(t => t.Text.StartsWith(IdeasWindow.OlderText, StringComparison.Ordinal)) == 1, LabelsOf(ideas.Shown));
        Expect("의견 칸의 글은 남고 · 보냈다고 알림", box.Text == feedback && host.Asked[2].Feedback == feedback
            && Find<TextBlock>(ideas).Any(t => t.Text.StartsWith("제안 1개", StringComparison.Ordinal) && t.Text.Contains(IdeasWindow.FeedbackSentText, StringComparison.Ordinal)));
        var useCard = Find<Button>(ideas).First(b => Equals(b.Content, IdeasWindow.UseText) && b.Tag is ExpressionIdea { Label: "보물 더미 위" });
        await Do("[이걸로] — 새 장면", () => Click(useCard), _window);
        Expect("고른 제안으로 닫힘", ideas.Chosen is { Label: "보물 더미 위", No: 2 } && !ideas.IsVisible);

        var broken = OffScreen(new IdeasWindow((_, _) => Task.FromException<WriterCall<IdeasResult>>(new InvalidOperationException("점검 오류"))), 620, 520);
        await Do("오류 나는 제안 창", broken.Show, broken);
        await Do("제안 받기(오류)", () => Task.CompletedTask, broken, () => broken.Pending.IsCompleted);
        Expect("예상 밖 오류도 한국어 한 줄 · 창은 그대로", broken.Pending.IsCompletedSuccessfully && broken.IsVisible
            && Find<TextBlock>(broken).Any(t => t.Text.StartsWith("알 수 없는 오류로 제안을 받지 못했습니다", StringComparison.Ordinal)),
            string.Join(" / ", Find<TextBlock>(broken).Select(t => t.Text)));
        broken.Close();

        // 모델이 중국어로 답한 제안은 빼고, 몇 개 뺐는지 한국어로 알린다
        var chinese = new IdeasHost(withBundle: true);
        chinese.Replies.Enqueue(new(new IdeasResult([], 2, WriterFailure.None) { NotKorean = 2 }, null));
        chinese.Replies.Enqueue(new(new IdeasResult([newIdea], 3, WriterFailure.None) { NotKorean = 1 }, null));
        var foreign = OffScreen(new IdeasWindow((ask, ct) => chinese.IdeasAsync(ask, ct)), 620, 520);
        await Do("중국어로 온 제안 창", foreign.Show, foreign);
        await Do("제안 받기(모두 중국어)", () => Task.CompletedTask, foreign, () => foreign.Pending.IsCompleted && chinese.Asked.Count > 0);
        Expect("모두 중국어면 뺐다고 · 다시 제안 안내", foreign.Shown.Count == 0
            && Find<TextBlock>(foreign).Any(t => t.Text.StartsWith(IdeasWindow.AllForeignText, StringComparison.Ordinal) && t.Text.Contains(IdeasWindow.AgainText, StringComparison.Ordinal)),
            string.Join(" / ", Find<TextBlock>(foreign).Select(t => t.Text)));
        await Do("다시 제안(하나는 중국어)", () => Click(Find<Button>(foreign).First(b => Equals(b.Content, IdeasWindow.AgainText))), foreign,
            () => foreign.Pending.IsCompleted && chinese.Asked.Count == 2);
        Expect("중국어로 온 수와 다른 까닭으로 뺀 수를 따로 알림", LabelsOf(foreign.Shown) == "1.거친 숨"
            && Find<TextBlock>(foreign).Any(t => t.Text.Contains("한국어가 아닌 말(중국어 등)로 온 1개", StringComparison.Ordinal) && t.Text.Contains(" 2개는 이미 있는 이름", StringComparison.Ordinal)),
            string.Join(" / ", Find<TextBlock>(foreign).Select(t => t.Text)));
        foreign.Close();

        var writer = OffScreen(new SentenceWriterWindow(host, new WriteToNewAxis()), 800, 680);
        await Do("문장 만들기 열기", writer.Show, writer);
        Expect("[표현 제안…] 버튼", Find<Button>(writer).Any(b => Equals(b.Content, "표현 제안…") && b.IsEnabled));
        var target = Find<ComboBox>(writer).First(c => c.ItemsSource is IEnumerable<WriterTargetOption>);
        var request = Find<TextBox>(writer).First(t => t.MaxLength == WriterPrompts.MaxRequest);
        await Do("제안 채우기 — 새 장면", () => writer.UseIdea(cardIdea), writer);
        Expect("자리는 묶음의 새 카드 · 요청은 제안", target.SelectedItem is WriterTargetOption { Target: WriteToNewCard } && request.Text == cardIdea.Request, request.Text);
        Expect("넣을 이름을 알림", Find<TextBlock>(writer).Any(t => t.Text.Contains("'보물 더미 위' 이름의 새 장면 카드", StringComparison.Ordinal)));
        host.ModelOn = false;
        host.SlowStart = true;
        await MakeAndInsertAsync(writer, started: true, split: "(모델 켜기 1초 미만 · 쓰기 1초)");
        host.ModelOn = true;
        Expect("새 카드 이름은 제안 이름", host.Inserted.LastOrDefault() is WriteToNewCard { Label: "보물 더미 위" }, $"{host.Inserted.LastOrDefault()}");

        await Do("제안 채우기 — 축", () => writer.UseIdea(axisIdea), writer);
        Expect("자리는 새 변주 축", target.SelectedItem is WriterTargetOption { Target: WriteToNewAxis } && request.Text == axisIdea.Request);
        await MakeAndInsertAsync(writer, started: false);
        Expect("새 축 이름은 제안 이름", host.Inserted.LastOrDefault() is WriteToNewAxis { Label: "땀과 열기" }, $"{host.Inserted.LastOrDefault()}");

        await Do("요청 고쳐 쓰기", () => request.Text = "온몸이 땀범벅", writer);
        await MakeAndInsertAsync(writer);
        Expect("고친 요청은 요청으로 이름", host.Inserted.LastOrDefault() is WriteToNewAxis { Label: "온몸이 땀범벅" }, $"{host.Inserted.LastOrDefault()}");

        // 받은 제안은 글쓰기 창이 기억한다 — 다시 열면 고른 것을 뺀 나머지를 모델 없이 바로, [다시 제안]이면 그것도 빼고 새로.
        await Do("앞의 제안 창(보물 더미 위를 고름)을 기억", () => writer.AfterIdeas(ideas), writer);
        Expect("고른 것은 빼고 번호째 기억 · 의견도 기억", LabelsOf(writer.KeptIdeas) == "3.거친 숨/1.땀과 열기" && writer.IdeaFeedback == feedback, LabelsOf(writer.KeptIdeas));
        int asked = host.Asked.Count;
        var reopened = OffScreen(writer.NewIdeasWindow(), 620, 520);
        await Do("제안 창 다시 열기", reopened.Show, reopened);
        Expect("다시 열면 남은 제안을 바로(모델에 묻지 않음) · 번호 · 의견 그대로", host.Asked.Count == asked && LabelsOf(reopened.Shown) == "3.거친 숨/1.땀과 열기"
            && reopened.Feedback == feedback && Find<TextBlock>(reopened).Any(t => t.Text.StartsWith("앞서 받은 제안 2개", StringComparison.Ordinal)),
            string.Join(" / ", Find<TextBlock>(reopened).Select(t => t.Text).Take(4)));
        var fresh = new ExpressionIdea("젖은 시트", "시트가 땀으로 젖어 몸에 붙게", IdeaPlace.Axis);
        host.Replies.Enqueue(new(new IdeasResult([fresh], 0, WriterFailure.None), null));
        host.ModelOn = false;
        await Do("다시 제안(기억한 것 빼고)", () => Click(Find<Button>(reopened).First(b => Equals(b.Content, IdeasWindow.AgainText))), reopened,
            () => reopened.Pending.IsCompleted && host.Asked.Count == asked + 1);
        Expect("기억한 제안도 빼라고 · 의견도 같이 · 새 것은 다음 번호로 위", LabelsOf(host.Asked[^1].Shown) == "3.거친 숨/1.땀과 열기" && host.Asked[^1].Feedback == feedback
            && LabelsOf(reopened.Shown) == "4.젖은 시트/3.거친 숨/1.땀과 열기", LabelsOf(reopened.Shown));
        Expect("모델이 꺼져 있었으면 켜기 포함이라고", Find<TextBlock>(reopened).Any(t => t.Text.Contains("(모델 켜기 포함)", StringComparison.Ordinal)));
        host.ModelOn = true;
        reopened.Close();
        writer.AfterIdeas(reopened);
        Expect("닫아도 받은 것은 기억", LabelsOf(writer.KeptIdeas) == "4.젖은 시트/3.거친 숨/1.땀과 열기");
        // 가장 큰 번호를 골라 닫아도 그 번호는 다시 쓰지 않는다(남은 의견의 "4번"이 다른 제안이 되지 않게)
        var top = OffScreen(writer.NewIdeasWindow(), 620, 520);
        await Do("제안 창 다시 열기(4번을 고름)", top.Show, top);
        await Do("[이걸로] — 4번", () => Click(Find<Button>(top).First(b => Equals(b.Content, IdeasWindow.UseText) && b.Tag is ExpressionIdea { No: 4 })), _window);
        writer.AfterIdeas(top);
        var after = new ExpressionIdea("흐트러진 시트", "시트가 흐트러지게", IdeaPlace.Axis);
        host.Replies.Enqueue(new(new IdeasResult([after], 0, WriterFailure.None), null));
        var next = OffScreen(writer.NewIdeasWindow(), 620, 520);
        await Do("제안 창 다시 열기(4번 없이)", next.Show, next);
        await Do("다시 제안(다음 번호)", () => Click(Find<Button>(next).First(b => Equals(b.Content, IdeasWindow.AgainText))), next,
            () => next.Pending.IsCompleted && host.Replies.Count == 0);
        Expect("고른 4번은 다시 쓰지 않고 5번부터", LabelsOf(next.Shown) == "5.흐트러진 시트/3.거친 숨/1.땀과 열기", LabelsOf(next.Shown));
        next.Close();
        writer.Close();

        var lone = OffScreen(new SentenceWriterWindow(new IdeasHost(withBundle: false), new WriteToNewAxis()), 800, 680);
        await Do("묶음 없는 문장 만들기", lone.Show, lone);
        await Do("제안 채우기 — 새 장면(묶음 없음)", () => lone.UseIdea(cardIdea), lone);
        var loneTarget = Find<ComboBox>(lone).First(c => c.ItemsSource is IEnumerable<WriterTargetOption>);
        Expect("묶음이 없으면 새 변주 축 · 알림", loneTarget.SelectedItem is WriterTargetOption { Target: WriteToNewAxis }
            && Find<TextBlock>(lone).Any(t => t.Text.Contains("장면 묶음이 없어 새 변주 축", StringComparison.Ordinal)));
        lone.Close();

        var recipe = workbench.Document.Recipe;
        recipe.Slots.Add(new RandomPoolSlot { Label = "점검 축", Tags = { "(she smiles softly at the viewer:1.2)" } });
        workbench.Commit("점검 축");
        var (ctx, axes, labels) = workbench.IdeaInputs(["보인 제안"]);
        Expect("축 이름(전제 축 빼고) · 뺄 이름(축 · 카드 · 보인 것)", axes.Contains("점검 축") && !axes.Contains(SentenceAssembler.PremiseLabel)
            && labels.Contains("점검 축") && labels.Contains("보인 제안"), string.Join(", ", axes));
        Expect("맥락은 컨셉 전체", ctx.ShowConcept && ctx.Existing.Contains("she smiles softly at the viewer"), string.Join(" | ", ctx.Existing.TakeLast(3)));
        var (pictures, written) = ConceptBase.CountCards(recipe, workbench.Document.Meta);
        Expect("제안에 컨셉 바탕(그림 카드 · 글 카드 수)", ctx.Base.PictureCards == pictures && ctx.Base.WrittenCards == written, $"{ctx.Base}");
        // 축 갈래(표정 등)는 태그 사전의 갈래 별칭으로 정해져 이 점검의 사전(태그 파일 하나)에는 없다 — 단위 시험이 본다.
        // 여기서는 사전 없이 맡은 칸이 되는 옷 고르기로 작업대가 바탕을 싣는지 본다.
        var settings = workbench.Document.Meta.Settings;
        workbench.Document.Meta.Settings = settings with { Parts = new ConceptParts(PartUse.Leave, PartUse.Picture) };
        var clothing = Core.Workbench.Reading.Elsewhere.Clothing;
        Expect("옷을 빼기로 고르면 제안 · 새 카드 · 축 모두 옷을 맡은 칸으로", workbench.IdeaInputs([]).Ctx.Base.Owned.HasFlag(clothing)
            && workbench.BaseFor(new WriteToNewCard(new AlternativeSlot())).Owned.HasFlag(clothing)
            && workbench.BaseFor(new WriteToAxis(recipe.Slots.OfType<RandomPoolSlot>().Last())).Owned.HasFlag(clothing));
        workbench.Document.Meta.Settings = settings;
        Expect("툴바 명령", workbench.SuggestIdeasCommand.CanExecute(null));
        await Do("점검 축 지우기", () => workbench.UndoCommand.Execute(null), _window);
    }

    /// <param name="started">null이 아니면 결과 줄의 걸린 시간과, 모델을 켰다는 말이 붙었는지(꺼져 있었으면 true)를 본다.</param>
    /// <param name="split">null이 아니면 넣기 전 결과 줄에 이 말(켜기 · 쓰기로 나눈 시간)이 있는지 본다.</param>
    private static async Task MakeAndInsertAsync(SentenceWriterWindow writer, bool? started = null, string? split = null)
    {
        await Do("만들기", () => Click(Find<Button>(writer).First(b => Equals(b.Content, "만들기"))), writer, () => writer.Pending.IsCompleted);
        if (started is { } on)
            Expect(on ? "만들기 결과에 걸린 시간 · 모델 켜기" : "만들기 결과에 걸린 시간(켜 둔 모델)", Find<TextBlock>(writer).Any(t => t.Text.Contains("걸린 시간", StringComparison.Ordinal)
                && t.Text.Contains("(모델 켜기", StringComparison.Ordinal) == on), string.Join(" / ", Find<TextBlock>(writer).Select(t => t.Text).Where(t => t.Contains("걸린", StringComparison.Ordinal))));
        if (split is not null)
            Expect("켜는 시간을 알면 둘로 나눠", Find<TextBlock>(writer).Any(t => t.Text.Contains(split, StringComparison.Ordinal)),
                string.Join(" / ", Find<TextBlock>(writer).Select(t => t.Text).Where(t => t.Contains("걸린", StringComparison.Ordinal))));
        await Do("모두 선택", () => Click(Find<Button>(writer).First(b => Equals(b.Content, "모두 선택"))), writer);
        await Do("넣기", () => Click(Find<Button>(writer).First(b => b.Content is string s && s.StartsWith("넣기", StringComparison.Ordinal))), writer);
    }
}
