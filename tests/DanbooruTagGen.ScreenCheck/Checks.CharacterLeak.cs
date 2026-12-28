using DanbooruTagGen.App.ViewModels.Fixing;
using DanbooruTagGen.Core.Fixing;
using DanbooruTagGen.Core.Workbench.Reading;
using static DanbooruTagGen.ScreenCheck.Probe;

namespace DanbooruTagGen.ScreenCheck;

/// <summary>캐릭터 몫 덜기(사용자 지적 2026-12-28 R — "캐릭터의 의상을 그리게 되어서 아쉬움 · 머리색 및 특징"): 옷이 빼기(기본)면 묻는 장면 설명 · 받은 줄 ·
/// 고친 줄 · 다시 받은 줄의 옷을 앱이 덜고, 덜 수 없는 옷 이름은 ⚠ '옷'으로 짚어 [문제 고치기]로 뺀다. 가슴 컨셉이 아니면 가슴 크기도 캐릭터 쪽이다
/// (고정 · 카드에 크기를 끌어오면 컨셉 것). 모델은 켜지 않는다 — 가짜 모델로.</summary>
internal static partial class Checks
{
    private const string DressLine = "She kneels on the bed in a red dress and smiles at the camera";
    private const string DressStripped = "She kneels on the bed and smiles at the camera";
    private const string DressKo = "빨간 원피스를 입고 침대에 무릎을 꿇고 웃는다";
    /// <summary>못 쓰는 낱말이 옷 이름 안에만 있는 답 — 옷째 덜면 쓸 수 있다(2026-12-28 T).</summary>
    private const string UniformLine = "She sits on the bed in a school uniform and smiles at the camera";
    private const string UniformStripped = "She sits on the bed and smiles at the camera";
    /// <summary>앱이 덜 수 없는 옷 문장(be 뒤 in이 술어 — 덜면 "She is with her hands …"가 된다). 예전 예문 "Her red dress clings to her hips as she …"는
    /// 옷 문장 덜기가 생겨(2026-12-28 AA) 앱이 혼자 "She kneels …"로 덜게 되었다.</summary>
    private const string StuckDressLine = "She is in a red dress with her hands behind her back as she smiles at the camera";
    private const string StuckDressMended = "She kneels on the soft bed with her hips raised high as she smiles at the camera";
    private const string ClothingMark = "These words name her clothing";
    private const string SizeLine = "Her large breasts bounce as she rides him on the bed";
    private const string LooksLeft = "생김새(머리 · 눈 · 몸 특징)가 남은 곳";

    private static async Task CharacterLeakAsync(WorkbenchViewModel workbench)
    {
        Section("캐릭터 몫 덜기: 옷 · 가슴 크기");
        var doc = workbench.Document;
        if (workbench.Parts.Clothing != PartUse.Leave) { Expect("옷이 빼기(짐작)", false, $"{workbench.Parts}"); return; }
        Expect("옷이 빼기면 문장 분석이 옷을 덞", workbench.Owned().Clothing && workbench.NewReader(new ScriptedAnswer()).Owned.Clothing);

        bool breastConcept = new BreastRule(doc.Meta.Images, doc.Meta.Settings).IsConcept;
        var card = doc.Recipe.Slots.OfType<AlternativeSlot>().Where(s => s.IsEnabled).SelectMany(s => s.Groups).FirstOrDefault();
        bool sizeIn = doc.Recipe.Slots.Where(s => s.IsEnabled).SelectMany(s => s switch
        {
            FixedSlot f => f.Tags,
            AlternativeSlot a => a.Groups.SelectMany(g => g.Tags),
            _ => [],
        }).Any(t => BreastRule.IsSize(TagKey.KeyOf(t)));
        if (breastConcept || sizeIn || card is null)
            Expect("점검할 수 있는 컨셉(가슴 컨셉 아님 · 크기 태그 없음 · 켜진 카드)", false, $"{breastConcept} · {sizeIn} · {card is null}");
        else
        {
            Expect("가슴 컨셉이 아니면 크기도 덞", workbench.Owned().BreastSize && workbench.NewReader(new ScriptedAnswer()).Owned.BreastSize);
            // 넣은 뒤 알림: 크기 말이 남은 카드 · 전제를 생김새로 알린다(손으로 고친 줄은 덜지 않으므로 남을 수 있다)
            var link = doc.Meta.SceneLinks.FirstOrDefault(l => SceneLinks.Resolve(doc.Recipe, l) is AlternativeGroup);
            var sized = link is null ? new Dictionary<string, SceneLine>() : new() { [link.ImageId] = new SceneLine(true, SizeLine, "") };
            PremiseCandidate[] sizedPremise = [new(SizeLine, "")];
            Expect("크기 말이 남은 카드 · 전제를 알림", link is not null && workbench.LooksNote([], sized).Contains(LooksLeft + ": 장면 카드", StringComparison.Ordinal)
                && workbench.LooksNote(sizedPremise, new Dictionary<string, SceneLine>()).Contains(LooksLeft + ": 전제", StringComparison.Ordinal),
                link is null ? "카드에 이은 그림 없음" : workbench.LooksNote(sizedPremise, sized));
            // 고정 슬롯 하나를 잠깐 더한다(점검 컨셉에 켜진 고정이 없을 수 있다) — 꺼진 고정의 크기는 치지 않는다
            var fixedSlot = new FixedSlot { Label = "크기 점검", Tags = { "large_breasts" }, IsEnabled = false };
            doc.Recipe.Slots.Add(fixedSlot);
            try
            {
                Expect("꺼진 고정의 크기는 치지 않음", workbench.Owned().BreastSize);
                fixedSlot.IsEnabled = true;
                Expect("고정에 크기를 끌어오면 크기는 컨셉 것", !workbench.Owned().BreastSize && !workbench.NewReader(new ScriptedAnswer()).Owned.BreastSize);
                Expect("· 알림도 크기 말을 생김새로 치지 않음", workbench.LooksNote(sizedPremise, sized) == "", workbench.LooksNote(sizedPremise, sized));
            }
            finally { doc.Recipe.Slots.Remove(fixedSlot); }
            card.Tags.Add("small_breasts");
            try { Expect("카드에 끌어와도", !workbench.Owned().BreastSize); }
            finally { card.Tags.Remove("small_breasts"); }
            Expect("빼면 다시 덞", workbench.Owned().BreastSize);
            if (link is not null)
                Expect("옷 이름이 남은 카드도 알림", workbench.LooksNote([], new Dictionary<string, SceneLine> { [link.ImageId] = new(true, StuckDressLine, "") })
                    .Contains("옷 이름이 남은 곳: 장면 카드", StringComparison.Ordinal));
        }

        var picks = doc.Meta.Images.Where(i => !PictureLineCheck.Find([(i, CleanLine)]).ContainsKey(i.Id)).Take(2).ToList();
        if (picks.Count < 2) { Expect("⚠ 없는 그림 둘", false); return; }
        var pages = picks.Select((img, n) => new PageNote(img.Id, img.DisplayName, new ImageReading { Scene = $"leak-{n}: a woman in a red dress on a bed" })).ToList();
        var chat = new RecordingChat(ask =>
            ask.User.Contains(KoreanMark, StringComparison.Ordinal) ? """{"korean":"엉덩이를 들고 침대에 무릎을 꿇고 웃는다"}"""
            : ask.User.Contains(FixMark, StringComparison.Ordinal) ? $$"""{"line":"{{StuckDressMended}}"}"""
            : ask.User.Contains("leak-0", StringComparison.Ordinal) ? $$"""{"line":"{{DressLine}}","line_ko":"{{DressKo}}"}"""
            : $$"""{"line":"{{StuckDressLine}}","line_ko":"빨간 원피스를 입고 손을 등 뒤로 모은 채 카메라를 보며 웃는다"}""");
        using var job = _main.Progress.Begin(WorkKind.SentenceReading, "캐릭터 몫 덜기");
        var composing = new WorkbenchViewModel.Composing(pages, pages);
        await Do("그림 2장 분석(가짜 모델)", () => workbench.ComposePicturesAsync(chat, composing, job, default), _window);
        var text = composing.Result();
        var lineAsks = chat.Asks.Where(a => !a.User.Contains(FixMark, StringComparison.Ordinal) && !a.User.Contains(KoreanMark, StringComparison.Ordinal)).ToList();
        Expect("묻는 장면 설명에서도 옷을 덞", lineAsks.Count == 2 && lineAsks.All(a => a.User.Contains("a woman on a bed", StringComparison.Ordinal)
            && !a.User.Contains("red dress", StringComparison.Ordinal)), $"{lineAsks.Count}번");
        Expect("받은 줄의 옷을 덜고 처음 뜻은 버림", text.Lines[picks[0].Id] is { En: DressStripped } first && first.Ko != DressKo, $"{text.Lines[picks[0].Id]}");
        var fixes = chat.Asks.Where(a => a.User.Contains(FixMark, StringComparison.Ordinal)).ToList();
        Expect("덜 수 없는 옷 이름은 같은 모델이 고침 · 옷을 빼라고 물음", fixes.Count == 1 && fixes[0].User.Contains(ClothingMark, StringComparison.Ordinal)
            && fixes[0].User.Contains("\"red dress\"", StringComparison.Ordinal) && text.Lines[picks[1].Id].En == StuckDressMended && text.Before.ContainsKey(picks[1].Id),
            $"{fixes.Count}번 · {text.Lines[picks[1].Id].En}");

        var lastBefore = doc.Meta.LastAnalysis;
        await using var session = workbench.ChipSession();
        try
        {
            var setup = workbench.PicturesReviewOf(text, pages, session);
            var window = OffScreen(new SentenceReviewWindow(setup), 920, 760);
            await Do("확인 창", window.Show, window);
            await Do("전체 보기", () => window.ShowRows(ReviewFilter.All), window);
            var mended = setup.Rows.First(r => r.ImageId == picks[1].Id);
            var row = setup.Rows.First(r => r.ImageId == picks[0].Id);
            Expect("알림이 고친 것을 '옷'이라 부름", mended.Fix.Message.StartsWith("앱이 고쳤습니다(옷)", StringComparison.Ordinal), mended.Fix.Message);
            Expect("덜어 낸 줄은 ⚠ 없음", !row.HasDoubts, string.Join(" · ", row.Doubts));

            await Do("줄에 옷 이름을 손으로", () => { row.Fix.En = StuckDressLine; return Task.CompletedTask; }, window, until: () => row.HasFixable);
            Expect("⚠에 '옷' · [문제 고치기]", row.Doubts.Contains(PictureLineCheck.Clothing) && row.FixProblemsCommand.CanExecute(null), string.Join(" · ", row.Doubts));
            var fix = new RecordingChat(ask => ask.User.Contains(KoreanMark, StringComparison.Ordinal) ? """{"korean":"뜻"}""" : $$"""{"line":"{{StuckDressMended}}"}""");
            session.ChatOverride = _ => fix;
            await Do("[문제 고치기](가짜 모델)", () => { row.FixProblemsCommand.Execute(null); return Task.CompletedTask; }, window,
                until: () => !row.Fix.IsBusy && fix.Asks.Count > 0);
            var asked = fix.Asks.Where(IsProblemFix).ToList();
            Expect("옷 이름을 짚어 빼라고 물음 · 고침", asked.Count > 0 && asked.All(a => a.User.Contains(ClothingMark, StringComparison.Ordinal) && a.User.Contains("\"red dress\"", StringComparison.Ordinal))
                && row.Fix.En == StuckDressMended, $"{asked.Count}번 · {row.Fix.En} · {row.Fix.Message}");

            var retry = new RecordingChat(ask => ask.User.Contains(KoreanMark, StringComparison.Ordinal) ? """{"korean":"뜻"}"""
                : IsProblemFix(ask) ? $$"""{"line":"{{DressStripped}}"}""" : $$"""{"line":"{{DressLine}}","line_ko":"{{DressKo}}"}""");
            session.ChatOverride = _ => retry;
            await Do("[다시 받기] — 덜 수 있는 옷이 든 답(가짜 모델)", () => row.Fix.RetryWithAsync(RetryModel.Writer), window, until: () => !row.Fix.IsBusy);
            Expect("다시 받은 줄도 옷을 덞 · 처음 뜻은 버림", row.Fix.En == DressStripped && row.Fix.Ko != DressKo, $"{row.Fix.En} · {row.Fix.Ko} · {row.Fix.Message}");

            // 못 쓰는 낱말이 옷 이름 안에만 있으면 옷째 덜고 받는다 — 전에는 줄을 버리고 그 낱말을 짚어 두 번 더 물었다(2026-12-28 T)
            // (이 점검의 그림은 원본이 없어 글 모델로 — JoyCaption 쪽은 Core 시험이 본다)
            var uniform = new RecordingChat(ask => ask.User.Contains(KoreanMark, StringComparison.Ordinal) ? """{"korean":"뜻"}"""
                : IsProblemFix(ask) ? $$"""{"line":"{{UniformStripped}}"}""" : $$"""{"line":"{{UniformLine}}","line_ko":"교복 차림으로 침대에 앉아 웃는다"}""");
            session.ChatOverride = _ => uniform;
            await Do("[다시 받기] — 옷 이름 안에만 못 쓰는 낱말(가짜 모델)", () => row.Fix.RetryWithAsync(RetryModel.Writer), window, until: () => !row.Fix.IsBusy);
            var lines = uniform.Asks.Where(a => !IsProblemFix(a) && !a.User.Contains(KoreanMark, StringComparison.Ordinal)).ToList();
            Expect("옷째 덜고 받음 · 다시 묻지 않음 · 교복이 든 뜻은 버림", row.Fix.En == UniformStripped && lines.Count == 1
                && !lines[0].User.Contains("could not be used", StringComparison.Ordinal) && !row.Fix.Ko.Contains("교복", StringComparison.Ordinal),
                $"{lines.Count}번 · {row.Fix.En} · {row.Fix.Ko} · {row.Fix.Message}");

            var mendRetry = new RecordingChat(ask => ask.User.Contains(KoreanMark, StringComparison.Ordinal) ? """{"korean":"뜻"}"""
                : IsProblemFix(ask) ? $$"""{"line":"{{StuckDressMended}}"}""" : $$"""{"line":"{{StuckDressLine}}","line_ko":"뜻"}""");
            session.ChatOverride = _ => mendRetry;
            await Do("[다시 받기] — 덜 수 없는 옷 이름을 앱이 고침", () => row.Fix.RetryWithAsync(RetryModel.Writer), window, until: () => !row.Fix.IsBusy);
            Expect("받은 줄의 옷 이름을 같은 요청 안에서 고침 · 알림이 '옷'이라 부름", row.Fix.En == StuckDressMended
                && row.Fix.Message.StartsWith("새로 받아 앱이 고쳤습니다(옷)", StringComparison.Ordinal), $"{row.Fix.En} · {row.Fix.Message}");

            var left = new RecordingChat(ask => ask.User.Contains(KoreanMark, StringComparison.Ordinal) ? """{"korean":"뜻"}"""
                : IsProblemFix(ask) ? $$"""{"line":"{{StuckDressLine}}"}""" : $$"""{"line":"{{StuckDressLine}}","line_ko":"뜻"}""");
            session.ChatOverride = _ => left;
            await Do("[다시 받기] — 덜 수 없는 옷 이름이 든 답", () => row.Fix.RetryWithAsync(RetryModel.Writer), window, until: () => !row.Fix.IsBusy);
            Expect("남은 옷 이름을 알림", row.Fix.En == StuckDressLine && row.Fix.Message.Contains("아직 남음: 옷", StringComparison.Ordinal), $"{row.Fix.En} · {row.Fix.Message}");
            // 여러 줄을 함께 다시 받을 때(설계 2026-12-26 H)도 같은 기준으로 알린다
            await Do("줄을 손으로 다른 문장으로", () => { row.Fix.En = StuckDressMended; return Task.CompletedTask; }, window, until: () => !row.Doubts.Contains(PictureLineCheck.Clothing));
            int before = left.Asks.Count;
            await Do("두 줄 함께 [다시 받기]", () => window.RetryRows([row, mended]), window,
                until: () => !row.Fix.IsBusy && !mended.Fix.IsBusy && left.Asks.Count > before + 1);
            Expect("함께 받은 줄도 남은 옷 이름을 알림", new[] { row, mended }.All(r => r.Fix.En == StuckDressLine && r.Fix.Message.Contains("아직 남음: 옷", StringComparison.Ordinal)),
                $"{row.Fix.Message} / {mended.Fix.Message}");
            window.Finish();
        }
        finally
        {
            workbench.WaitForAnalysisWrite();   // 창을 닫으며 남긴 지난 결과를 되돌린다
            if (lastBefore is not null) workbench.KeepAnalysis(lastBefore);
            else
            {
                doc.Meta.LastAnalysis = null;
                WorkbenchStore.DeleteAnalysis(AppPaths.WorkbenchDir, doc.Recipe.Id);
            }
        }
    }

    /// <summary>[모두에 요청]의 '남은 생김새'도 캐릭터 몫을 안다(넣은 뒤 알림이 그리로 보낸다): 옷 이름 · 가슴 크기가 남은 줄을 거르고 줄 표시에 보이며,
    /// 옷도 빼라는 요청을 채우고, 답에 남은 것을 앱이 마저 덜고 뜻은 비운다. 모델은 가짜 — 받은 문장 뒤에 말을 붙여 돌려준다.</summary>
    private static async Task CharacterRequestAsync(WorkbenchViewModel workbench)
    {
        Section("모두에 요청: 캐릭터 몫");
        var owned = workbench.Owned();
        if (!owned.Clothing || !owned.BreastSize) { Expect("옷 · 크기가 캐릭터 몫인 컨셉", false, $"{owned}"); return; }
        const string clean = "she bites her lower lip and looks at the camera", sweat = ", her skin wet with sweat";
        var recipe = workbench.Document.Recipe;
        var axis = new RandomPoolSlot { Label = "점검 캐릭터 몫" };
        foreach (var t in new[] { DressLine, SizeLine, clean }) axis.Tags.Add($"({t}:1.2)");
        recipe.Slots.Add(axis);
        workbench.Commit("점검 캐릭터 몫");
        int slot = recipe.Slots.Count - 1;
        var chat = new RecordingChat(ask =>
        {
            var original = ask.User.Split('\n').FirstOrDefault(l => l.StartsWith("Original sentence: ", StringComparison.Ordinal))?["Original sentence: ".Length..].Trim() ?? "";
            return System.Text.Json.JsonSerializer.Serialize(new { change = "wet with sweat", en = original + sweat, ko = "땀에 젖은" });
        });
        await using (var session = new FixSession(workbench.Llm, () => _window, "점검") { ChatOverride = _ => chat })
        {
            var rows = workbench.RequestRowsOf(session);
            var mine = rows.Where(r => r.Sentence.At.SlotIndex == slot).ToList();
            var window = OffScreen(new ConceptRequestWindow(rows, session), 940, 760);
            await Do("창 열기", window.Show, window);
            Expect("줄 표시에 옷 · 가슴 크기", mine.Count == 3 && mine[0].Note.Contains("옷 'red dress'", StringComparison.Ordinal)
                && mine[1].Note.Contains("생김새 'large breasts'", StringComparison.Ordinal) && mine[2].Note.Length == 0, string.Join(" / ", mine.Select(r => r.Note)));
            var problem = Find<ComboBox>(window).First(c => ReferenceEquals(c.ItemsSource, ConceptRequestWindow.Problems));
            var request = Find<TextBox>(window).First(t => t.ToolTip is string tip && tip.StartsWith("예: 더 노골적으로", StringComparison.Ordinal));
            await Do("줄: 남은 생김새", () => problem.SelectedItem = ConceptRequestWindow.Problems.First(p => p.Kinds == IssueKinds.Looks), window);
            var seen = window.VisibleRows.Where(mine.Contains).ToList();
            Expect("옷 · 크기가 남은 줄만 · 옷도 빼라는 요청", seen.SequenceEqual(mine.Take(2)) && request.Text == ConceptRequestWindow.LooksClothingRequest,
                string.Join(" / ", seen.Select(r => r.Fix.En)) + " | " + request.Text);
            await Do("보내기", () => Click(Find<Button>(window).First(b => Equals(b.Content, ConceptRequestWindow.SendText))),
                window, () => window.Pending.IsCompleted && mine.Take(2).All(r => r.Fix.Current.Source == FixSource.Auto));
            Expect("모델이 남긴 옷 · 크기를 앱이 마저 덞 · 뜻은 비움", mine[0].Fix.En == DressStripped + sweat
                && mine[1].Fix.En == "Her breasts bounce as she rides him on the bed" + sweat && mine.Take(2).All(r => r.Fix.Current.Ko.Length == 0 && r.Fix.KoStale),
                string.Join(" / ", mine.Take(2).Select(r => $"{r.Fix.En} ({r.Fix.Current.Ko})")));
            Expect("알림이 '생김새 · 옷'이라 부름", Find<TextBlock>(window).Any(t => t.Text.Contains("모델이 남긴 생김새 · 옷은 2줄에서 앱이 마저 덜었습니다", StringComparison.Ordinal)));
            window.Close();
        }
        await Do("점검 축 지우기", () => workbench.UndoCommand.Execute(null), _window);
    }
}
