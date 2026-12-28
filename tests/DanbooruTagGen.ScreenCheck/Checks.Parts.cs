using System.Text.Json;
using DanbooruTagGen.Core.Workbench.Reading;
using DanbooruTagGen.Llm;
using static DanbooruTagGen.ScreenCheck.Probe;

namespace DanbooruTagGen.ScreenCheck;

/// <summary>옷 · 부가 요소(사용자 지적 2026-12-28 Q — "의상과 부가적인 것이 컨셉의 일원인지, 빼야 할지 넣어야 할지 AI가 보기에 모호하다"):
/// [문장 분석] 첫 창의 한 줄(버튼은 늘리지 않는다)에서 칸마다 컨셉 것 · 그림대로 · 빼기를 고르고, 고른 적이 없으면 짐작과 까닭을 보인다.
/// 바꾸면 저장해 둔 점수로 다시 나누고(Ctrl+Z 한 번), 장면 문장에 줄 태그 힌트 · 빼라는 말도 따른다. 점검 사전에는 한국어 분류가 없어 두 태그만 옷 · 소품으로 읽힌다.</summary>
internal static partial class Checks
{
    private static async Task PartsAsync(WorkbenchViewModel workbench)
    {
        Section("옷 · 부가 요소: 첫 창");
        var guess = new PartsChoice(new(PartUse.Concept, PartUse.Picture), Guessed: true, "그림 10장 중 9장에 옷이 있고 대부분 같아 컨셉 것으로 짐작했습니다", "그림에 부가 요소 태그가 없어 그림대로로 두었습니다");
        var dialog = OffScreen(new ReadKindDialog(ImagesKind.Story, (_, _, _) => new ReadCounts(3, 0, 0), new ReadMode(LlmModels.Qwen3Vl8B.Id, Caption: false), null, parts: guess), 520, 900);
        await Do("창 열기(짐작)", dialog.Show, dialog);
        // 제목 줄은 굵은 이름 + 회색 풀이(Run 둘)라 Text가 비어 Run을 잇는다
        string Texts(Window w) => string.Join(" | ", Find<TextBlock>(w).Select(t => t.Inlines.Count > 1
            ? string.Concat(t.Inlines.OfType<System.Windows.Documents.Run>().Select(r => r.Text)) : t.Text));
        List<ComboBox> PartBoxes(Window w) => Find<ComboBox>(w).Where(c => c.Items.OfType<string>().Any(i => i.StartsWith("그림대로 — ", StringComparison.Ordinal))).ToList();
        var boxes = PartBoxes(dialog);
        Expect("한 줄에 두 칸 · 칸마다 세 가지(컨셉 것 · 그림대로 · 빼기)", boxes.Count == 2
            && boxes[0].Items.OfType<string>().SequenceEqual(ReadKindDialog.Uses.Select(u => ReadKindDialog.UseText(ConceptPart.Clothing, u)))
            && boxes[1].Items.OfType<string>().SequenceEqual(ReadKindDialog.Uses.Select(u => ReadKindDialog.UseText(ConceptPart.Extras, u))), $"{boxes.Count}칸");
        Expect("이름 · 풀이", Texts(dialog).Contains(ReadKindDialog.PartsLabel + ReadKindDialog.PartsAbout, StringComparison.Ordinal)
            && Texts(dialog).Contains(ReadKindDialog.ClothingLabel, StringComparison.Ordinal) && Texts(dialog).Contains(ReadKindDialog.ExtrasLabel, StringComparison.Ordinal));
        Expect("짐작을 골라 두고 까닭을 보임", boxes is [{ SelectedIndex: 0 }, { SelectedIndex: 1 }]
            && Texts(dialog).Contains("짐작 — 옷: " + guess.ClothingWhy + " · 부가 요소: " + guess.ExtrasWhy, StringComparison.Ordinal), Texts(dialog));
        Expect("칸 이름 다음 · 종류 고르기 앞", Find<FrameworkElement>(dialog).ToList() is var all
            && all.FindIndex(e => e is RadioButton) < all.IndexOf(boxes[0]) && all.IndexOf(boxes[1]) < all.FindIndex(e => e is ComboBox c && c.Items.OfType<string>().Any(i => i.StartsWith(LlmModels.Qwen3Vl8B.Name, StringComparison.Ordinal))));
        // 고른 글이 칸 안에 다 보이는가(잘리면 무엇을 골랐는지 모른다)
        var cut = new List<string>();
        foreach (var box in boxes)
            foreach (var item in box.Items.OfType<string>())
            {
                var probe = new TextBlock { Text = item, FontFamily = box.FontFamily, FontSize = box.FontSize };
                probe.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
                if (probe.DesiredSize.Width + 28 > box.ActualWidth) cut.Add($"{item}({probe.DesiredSize.Width:0}/{box.ActualWidth:0})");
            }
        Expect("고르는 글이 칸에서 잘리지 않음(창 폭 520)", cut.Count == 0, string.Join(", ", cut));
        Expect("창이 화면 높이를 넘지 않음(넘치면 스크롤)", dialog.MaxHeight <= SystemParameters.WorkArea.Height + 0.5 && Find<ScrollViewer>(dialog).Any());

        await Do("부가 요소를 빼기로", () => boxes[1].SelectedIndex = 2, dialog);
        var start = Find<Button>(dialog).First(b => b.Content as string == "시작");
        await Do("[시작]", () => start.RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Primitives.ButtonBase.ClickEvent)), dialog);
        Expect("고른 것이 결과에", dialog.Result?.Parts == new ConceptParts(PartUse.Concept, PartUse.Leave), $"{dialog.Result?.Parts}");
        if (dialog.IsVisible) dialog.Close();

        var chosen = OffScreen(new ReadKindDialog(ImagesKind.Story, (_, _, _) => new ReadCounts(3, 0, 0), new ReadMode(LlmModels.Qwen3Vl8B.Id, Caption: false), null,
            parts: new PartsChoice(new(PartUse.Leave, PartUse.Concept), Guessed: false)), 520, 900);
        await Do("창 열기(고른 것)", chosen.Show, chosen);
        Expect("고른 것을 골라 두고 짐작이라 하지 않음", PartBoxes(chosen) is [{ SelectedIndex: 2 }, { SelectedIndex: 0 }]
            && Texts(chosen).Contains("이 컨셉에서 고른 것입니다", StringComparison.Ordinal) && !Texts(chosen).Contains("짐작 —", StringComparison.Ordinal));
        chosen.Close();
        var none = OffScreen(new ReadKindDialog(ImagesKind.Story, (_, _, _) => new ReadCounts(3, 0, 0), new ReadMode(LlmModels.Qwen3Vl8B.Id, Caption: false), null), 520, 900);
        await Do("창 열기(줄 없이)", none.Show, none);
        Expect("고를 것을 주지 않으면 줄이 없고 결과도 비움", PartBoxes(none).Count == 0 && !Texts(none).Contains(ReadKindDialog.PartsLabel, StringComparison.Ordinal));
        none.Close();

        await PartsOnWorkbenchAsync(workbench);
    }

    /// <summary>작업대: 고른 것으로 다시 나누고 Ctrl+Z 한 번에 돌아오는가, 같은 것 · 분석 중이면 그대로인가, 문장 힌트 · 빼라는 말이 따르는가.</summary>
    private static async Task PartsOnWorkbenchAsync(WorkbenchViewModel workbench)
    {
        var doc = workbench.Document;
        float threshold = doc.Meta.Settings.Threshold;
        int total = doc.Meta.Images.Count;
        var ctx = workbench.Context;
        int InCards(string tag) => workbench.Document.Recipe.Slots.OfType<AlternativeSlot>().SelectMany(s => s.Groups).Count(g => g.Tags.Contains(tag));
        // 그림 절반 이상 · 80% 미만에 나오고 지금 카드에 있는 태그 둘(짐작은 그림대로) — 하나는 옷, 하나는 소품으로 읽게 한다.
        // 몸 장식 · 벗은 정도는 사전과 상관없이 칸이 정해지고, 가슴 · 생김새는 따로 다뤄 뺀다
        var counts = doc.Meta.Images.SelectMany(i => i.General.Where(kv => kv.Value > threshold).Select(kv => kv.Key)).GroupBy(t => t).Select(g => (Tag: g.Key, Count: g.Count()))
            .Where(x => x.Count >= Math.Ceiling(total * 0.55) && x.Count < Math.Floor(total * 0.75) && !doc.Meta.IsPinned(x.Tag) && TagHints.Words([x.Tag], null).Length > 0
                && !WorkbenchRules.IsBodyDecoration(x.Tag) && !WorkbenchRules.IsUndressState(x.Tag) && !BreastRule.Covers(x.Tag)
                && !TagJudge.IsCharacterLook(x.Tag, ctx.Lookup, ctx.AppearanceKeys) && InCards(x.Tag) > 0)
            .OrderByDescending(x => x.Count).ThenBy(x => x.Tag, StringComparer.Ordinal).ToList();
        Section($"옷 · 부가 요소: 작업대(그림 {total}장)");
        if (counts.Count < 2) { Expect("점검할 태그 둘", false, $"{counts.Count}개"); return; }
        // 낱말은 통째로 견준다(skirt가 miniskirt 안에서 걸리지 않게)
        static bool Has(string words, string word) => words.Split(", ").Contains(word, StringComparer.Ordinal);
        // 옷은 카드 힌트에도 JoyCaption 힌트에도 드는 그림이 있는 것 — JoyCaption 힌트는 점수 높은 것만 주고 사람 수는 빼서,
        // 그런 그림이어야 빼기가 힌트에서 지우는지 볼 수 있다. 소품은 남은 것 중 JoyCaption 힌트에 드는(사람 수가 아닌) 가장 많은 것
        var ids = workbench.Document.Meta.SceneLinks.Select(l => l.ImageId).Distinct(StringComparer.Ordinal).ToList();
        var (pick, linked) = counts.Select(x => (x, Id: ids.FirstOrDefault(id => Has(workbench.CaptionTagsOf(id), TagHints.Words([x.Tag], null))
            && Has(workbench.CardTagsOf(id), TagHints.Words([x.Tag], null))))).FirstOrDefault(p => p.Id is not null);
        if (linked is null) { Expect("옷이 카드 · JoyCaption 힌트에 다 드는 그림", false, string.Join(", ", counts.Select(x => x.Tag))); return; }
        var outfitCount = pick;
        string outfit = pick.Tag;
        string? prop = counts.Select(x => x.Tag).FirstOrDefault(t => t != outfit && ids.Any(id => Has(workbench.CaptionTagsOf(id), TagHints.Words([t], null))));
        if (prop is null) { Expect("소품으로 읽힐 태그", false, string.Join(", ", counts.Select(x => x.Tag))); return; }
        string outfitWord = TagHints.Words([outfit], null), propWord = TagHints.Words([prop], null);
        string Recipe() => WorkbenchDocument.Serialize(workbench.Document.Recipe);
        string Meta() => JsonSerializer.Serialize(workbench.Document.Meta, JsonStore.Options);
        var (recipeBefore, metaBefore, canUndo) = (Recipe(), Meta(), doc.CanUndo);
        IEnumerable<string> FixedTags() => workbench.Document.Recipe.Slots.OfType<FixedSlot>().SelectMany(s => s.Tags);
        int cardsBefore = InCards(outfit);
        var splitBefore = doc.Meta.SplitParts;
        workbench.LookupOverride = new PartsLookup(workbench.Context.Lookup, outfit, prop);
        try
        {
            // 옷은 늘 빼기로 짐작한다(설계 2026-12-28 R — 참고 그림의 옷은 캐릭터의 것이기 쉽다)
            var guessed = new ConceptParts(PartUse.Leave, PartUse.Picture);
            var now = workbench.PartsChoiceNow();
            Expect($"짐작: 옷은 빼기 · 부가 요소는 그림대로({outfit} {outfitCount.Count}장 · {prop})", now is { Guessed: true } && now.Current == guessed
                && now.ClothingWhy == ConceptParts.ClothingLeft && now.ExtrasWhy.Contains($"{total}장 중", StringComparison.Ordinal), $"{now.Current} · {now.ClothingWhy} · {now.ExtrasWhy}");
            Expect("짐작이 빼기면 빼라는 말 · 카드 · JoyCaption 힌트에서 옷이 빠짐", workbench.SentenceElsewhere().HasFlag(Elsewhere.Clothing)
                && !Has(workbench.CardTagsOf(linked), outfitWord) && !Has(workbench.CaptionTagsOf(linked), outfitWord));
            // 켜진 칸 없이 만드는 쪽(맞대보기 · 점검 뒤 고치기 · 남자 덜기)도 옷을 던다
            Expect("문장 분석이 옷을 덜어 냄(켜진 칸 없이 만들어도)", workbench.Owned().Clothing && workbench.NewReader(new ScriptedAnswer()).Owned.Clothing);

            await Do("같은 것(짐작 그대로)으로 시작", () => workbench.ApplyParts(guessed), _window);
            Expect("같으면 다시 나누지도 남기지도 않음", Recipe() == recipeBefore && workbench.Document.Meta.Settings.Parts is null && workbench.Document.CanUndo == canUndo);

            var concept = new ConceptParts(PartUse.Concept, PartUse.Picture);
            await Do("옷을 컨셉 것으로", () => workbench.ApplyParts(concept), _window);
            Expect("절반 넘게 나온 옷은 고정으로 · 카드에서 빠짐", FixedTags().Contains(outfit) && InCards(outfit) == 0 && InCards(prop) > 0, $"카드 {InCards(outfit)}장");
            Expect("이 컨셉에 남음 · 알림에 되돌리기", workbench.Document.Meta.Settings.Parts == concept && workbench.StatusText.Contains("옷: 컨셉 것", StringComparison.Ordinal)
                && workbench.StatusText.Contains("Ctrl+Z", StringComparison.Ordinal), workbench.StatusText);
            Expect("첫 창은 고른 것으로", workbench.PartsChoiceNow() is { Guessed: false } c && c.Current == concept);
            var reader = workbench.NewReader(new ScriptedAnswer());
            Expect("장면 문장이 옷을 고정 태그 낱말로 부름", Has(reader.Concept.Clothing, outfitWord) && reader.Concept.Extras.Length == 0, reader.Concept.ToString());
            Expect("컨셉 옷이면 문장의 옷을 덜지 않음", !reader.Owned.Clothing);
            await Do("Ctrl+Z", () => workbench.UndoCommand.Execute(null), _window);
            Expect("한 번에 돌아옴(카드 · 기록)", Recipe() == recipeBefore && Meta() == metaBefore && InCards(outfit) == cardsBefore);

            var leave = new ConceptParts(PartUse.Leave, PartUse.Leave);
            await Do("둘 다 빼기로", () => workbench.ApplyParts(leave), _window);
            Expect("카드에도 고정에도 없음 · 제외 칸에 까닭", InCards(outfit) == 0 && InCards(prop) == 0 && !FixedTags().Contains(outfit) && !FixedTags().Contains(prop)
                && workbench.Document.Meta.Excluded.Any(e => e.Tag == outfit && e.Reason == "옷(빼기) → 제외") && workbench.Document.Meta.Excluded.Any(e => e.Tag == prop && e.Reason == "부가 요소(빼기) → 제외"));
            Expect("장면 문장 · 고치기에 빼라는 말", workbench.SentenceElsewhere().HasFlag(Elsewhere.Clothing | Elsewhere.Props));
            Expect("카드 · JoyCaption 태그 힌트에서 빠짐", !Has(workbench.CardTagsOf(linked), outfitWord)
                && !Has(workbench.CaptionTagsOf(linked), outfitWord) && !Has(workbench.CaptionTagsOf(linked), propWord));
            // 빼기로 골라도 카드에 남는 것(직접 넣은 것 · 고정한 것)은 그림에 들어가지만 문장 힌트로는 주지 않는다
            var card = SceneLinks.Resolve(workbench.Document.Recipe, workbench.Document.Meta.SceneLinks.First(l => l.ImageId == linked));
            card?.Tags.Add(outfit);
            try { Expect("빼기면 카드에 직접 넣은 옷도 문장 힌트에서 빠짐", card is not null && !Has(workbench.CardTagsOf(linked), outfitWord)); }
            finally { card?.Tags.Remove(outfit); }

            workbench.IsAnalyzing = true;
            try { await Do("분석하는 동안 바꾸기", () => workbench.ApplyParts(ConceptParts.AsPictures), _window); }
            finally { workbench.IsAnalyzing = false; }
            Expect("분석하는 동안에는 그대로", workbench.Document.Meta.Settings.Parts == leave);
            await Do("Ctrl+Z", () => workbench.UndoCommand.Execute(null), _window);
            Expect("빼기도 한 번에 돌아옴", Recipe() == recipeBefore && Meta() == metaBefore && workbench.Document.CanUndo == canUndo);
            Expect("나눌 때 쓴 값이 남음", workbench.Document.Meta.SplitParts == splitBefore, $"{workbench.Document.Meta.SplitParts}");

            // 나눈 뒤 짐작이 바뀜(소품 축을 켬): 문장은 새 짐작을 따르는데 카드는 예전 나눔 — 첫 창이 알리고, 짐작 그대로 [시작]해도 그 값으로 다시 나눈다(남기지는 않음).
            // 옷은 늘 빼기라 옷 축으로는 짐작이 바뀌지 않는다 — 부가 요소로 본다
            var axis = new RandomPoolSlot { Label = "소품 점검", IsEnabled = true, Tags = { prop } };
            workbench.Document.Recipe.Slots.Add(axis);
            try
            {
                var stale = workbench.PartsChoiceNow();
                Expect("소품 축을 켜면 짐작이 빼기 · 카드가 예전 짐작이라 알림", stale is { Guessed: true, Stale: true } && stale.Current == new ConceptParts(PartUse.Leave, PartUse.Leave)
                    && stale.ExtrasWhy.Contains("소품 점검", StringComparison.Ordinal), $"{stale}");
                var dialog = OffScreen(new ReadKindDialog(ImagesKind.Story, (_, _, _) => new ReadCounts(3, 0, 0), new ReadMode(LlmModels.Qwen3Vl8B.Id, Caption: false), null, parts: stale), 520, 900);
                await Do("창 열기(예전 짐작으로 나뉨)", dialog.Show, dialog);
                Expect("첫 창이 [시작]하면 다시 나눈다고 알림", Find<TextBlock>(dialog).Any(t => t.Text.Contains(ReadKindDialog.StaleText, StringComparison.Ordinal)));
                dialog.Close();
                await Do("짐작 그대로 [시작]", () => workbench.ApplyParts(stale.Current), _window);
                Expect("보인 값으로 다시 나눔 · 남기지는 않음 · 알림", InCards(prop) == 0 && workbench.Document.Meta.Settings.Parts is null && workbench.Document.Meta.SplitParts == stale.Current
                    && workbench.StatusText.Contains("짐작이 바뀌어", StringComparison.Ordinal), workbench.StatusText);
                Expect("다시 나눈 뒤에는 알리지 않음 · 다시 [시작]해도 그대로", workbench.PartsChoiceNow() is { Stale: false });
                string again = Recipe();
                await Do("한 번 더 [시작]", () => workbench.ApplyParts(stale.Current), _window);
                Expect("그대로", Recipe() == again);
                await Do("Ctrl+Z", () => workbench.UndoCommand.Execute(null), _window);
                Expect("한 번에 돌아옴", Recipe() == recipeBefore && Meta() == metaBefore);
            }
            finally { workbench.Document.Recipe.Slots.Remove(axis); }

            // 이 기능 전에 나눈 컨셉(나눈 값 기록 없음): 무엇으로 나눴는지 몰라 한 번 다시 나누게 한다 — 옷 기본이 빼기로 바뀌어(설계 R) 예전 카드에는 옷이 남아 있다
            var split = workbench.Document.Meta.SplitParts;
            workbench.Document.Meta.SplitParts = null;
            try
            {
                var old = workbench.PartsChoiceNow();
                Expect("나눈 값 기록이 없으면 다시 나눈다고 알림", old is { Guessed: true, Stale: true } && old.Current == guessed && InCards(outfit) > 0, $"{old}");
                await Do("그대로 [시작](기록 없는 컨셉)", () => workbench.ApplyParts(old.Current), _window);
                Expect("다시 나눠 옷이 카드에서 빠짐 · 값을 남김 · 고른 것으로 남기지는 않음", InCards(outfit) == 0 && workbench.Document.Meta.SplitParts == old.Current
                    && workbench.Document.Meta.Settings.Parts is null, $"카드 {InCards(outfit)}장 · {workbench.Document.Meta.SplitParts}");
                await Do("Ctrl+Z", () => workbench.UndoCommand.Execute(null), _window);
                Expect("한 번에 돌아옴(카드)", Recipe() == recipeBefore);
            }
            finally { workbench.Document.Meta.SplitParts = split; }
        }
        finally { workbench.LookupOverride = null; }
    }

    /// <summary>점검 사전에 한국어 분류가 없어 두 태그만 '의상' · '소품'으로 읽게 한다.</summary>
    private sealed class PartsLookup(ITagLookup inner, string outfit, string prop) : ITagLookup
    {
        public Tag? Lookup(string tagName) =>
            tagName == outfit ? new Tag(tagName, TagCategory.General, 1, ["의상"])
            : tagName == prop ? new Tag(tagName, TagCategory.General, 1, ["소품"])
            : inner.Lookup(tagName);
    }

    /// <summary>묻지 않는 대화(읽는 쪽이 무엇을 실었는지만 본다).</summary>
    private sealed class ScriptedAnswer : ILlmChat
    {
        public Task<ChatReply> AskAsync(ChatAsk ask, CancellationToken ct) => Task.FromResult(new ChatReply("", "stop"));
    }
}
