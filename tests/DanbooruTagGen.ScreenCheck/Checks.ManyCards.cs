using System.Text.Json;
using System.Windows.Input;
using static DanbooruTagGen.ScreenCheck.Probe;

namespace DanbooruTagGen.ScreenCheck;

/// <summary>고른 카드 여러 장 · 연결 없는 이미지 여러 장(설계 2026-12-26 J): 카드 200장의 비중 · 저장한 점수로 다시 분석 · 이미지 떼기가 되돌리기 한 번씩,
/// 연결 없는 이미지 창은 여러 장 골라 한 번에 지우고(되돌리기 한 번) 보이는 줄만 그린다. 모델은 쓰지 않는다.</summary>
internal static partial class Checks
{
    private static async Task ManyCardsAsync(WorkbenchViewModel workbench)
    {
        const int Picked = 200, Off = 50, Weight = 37;
        Section($"고른 카드 {Picked}장 · 연결 없는 이미지 {Picked}장");
        SceneBundleViewModel Bundle() => workbench.SceneBundles[0];
        AlternativeSlot Slot() => (AlternativeSlot)workbench.Document.Recipe.Slots[Bundle().SlotIndex];
        string State() => WorkbenchDocument.Serialize(workbench.Document.Recipe) + JsonSerializer.Serialize(workbench.Document.Meta, JsonStore.Options);
        List<int> Indexes() => Bundle().Cards.Where(c => c.HasLink).Take(Picked).Select(c => c.GroupIndex).ToList();
        void Pick()
        {
            var picked = Indexes().ToHashSet();
            Bundle().IsPicking = true;
            foreach (var card in Bundle().Cards) card.IsPicked = picked.Contains(card.GroupIndex);
        }
        Task Undo(string what) => Do(what, () => workbench.UndoCommand.Execute(null), _window);

        var start = State();
        var picked = Indexes();
        if (picked.Count < Picked) { Expect($"이미지가 이어진 카드 {Picked}장", false, $"{picked.Count}장"); return; }
        await Do($"카드 {Picked}장 고르기", Pick, _window);
        string[] bulk = ["비중…", "저장한 점수로 다시 분석", "이미지 떼기"];
        var buttons = Find<Button>(_window).Where(b => b.Content is string s && bulk.Contains(s) && b.IsVisible).ToList();
        Expect("고른 카드 줄에 [비중…] · [저장한 점수로 다시 분석] · [이미지 떼기]", buttons.Count == bulk.Length && buttons.All(b => b.IsEnabled),
            string.Join(", ", buttons.Select(b => $"{b.Content}{(b.IsEnabled ? "" : "(꺼짐)")}")));

        string[] wrong = ["0", "100", "-3", "abc", "", "3.5"];
        Expect("[비중…]은 1~99 숫자만(0으로 끄지 않음)", SceneBundleViewModel.WeightOf(" 37 ") == 37 && SceneBundleViewModel.WeightOf("1") == 1
            && SceneBundleViewModel.WeightOf("99") == 99 && wrong.All(w => SceneBundleViewModel.WeightOf(w) is null));

        // 비중: 켜진 카드는 비중을, 꺼진 카드는 꺼진 채로 켤 때의 비중만
        var off = picked.Take(Off).ToList();
        await Do($"{Off}장 끄기", () => workbench.SetGroupsOn(Bundle().SlotIndex, Bundle().AltOrdinal, off, false), _window);
        var afterOff = State();
        await Do($"고른 {Picked}장 비중 {Weight}", () => workbench.SetGroupsWeight(Bundle().SlotIndex, Bundle().AltOrdinal, picked, Weight), _window);
        var groups = Slot().Groups;
        var offWeights = workbench.Document.Meta.DisabledGroupWeights;
        Expect("켜진 카드는 그 비중 · 꺼진 카드는 꺼진 채로 켤 때의 비중", picked.Skip(Off).All(g => groups[g].Weight == Weight)
            && off.All(g => groups[g].Weight == 0 && offWeights.GetValueOrDefault(SceneGroups.Key(Bundle().AltOrdinal, g)) == Weight), workbench.StatusText);
        Expect("끝 글에 꺼진 카드 수", workbench.StatusText.Contains($"카드 {Picked}장의 비중을 {Weight}", StringComparison.Ordinal)
            && workbench.StatusText.Contains($"꺼진 {Off}장은 꺼진 채로", StringComparison.Ordinal), workbench.StatusText);
        var weighed = State();
        await Do("같은 비중 다시", () => workbench.SetGroupsWeight(Bundle().SlotIndex, Bundle().AltOrdinal, picked, Weight), _window);
        Expect("바뀐 것이 없으면 되돌리기를 쌓지 않음", State() == weighed && workbench.StatusText == $"고른 카드 {Picked}장은 이미 모두 비중 {Weight}입니다.", workbench.StatusText);
        await Undo("비중 되돌리기 한 번");
        Expect($"되돌리기 한 번에 {Picked}장 비중이 앞으로", State() == afterOff);
        await Undo("끄기 되돌리기");
        Expect("처음 그대로", State() == start);

        // 저장한 점수로 다시 분석: 묶음에서 뺀 태그가 고른 카드에 돌아오고, 되돌리기 한 번에 다시 빠진다
        var key = BundleTags.Of(Slot()).FirstOrDefault(t => !BundleTags.IsSentence(t.Raw))?.Key;
        if (key is null) { Expect("카드에 태그가 있음", false); return; }
        await Do("묶음에서 태그 하나 빼기", () => workbench.RemoveBundleTag(Bundle().SlotIndex, key), _window);
        var removed = State();
        Expect("뺀 태그가 카드에 없음", BundleTags.Of(Slot()).All(t => t.Key != key), key);
        await Do($"고른 {Picked}장 [저장한 점수로 다시 분석]", () => { Pick(); Bundle().ReanalyzePickedCommand.Execute(null); }, _window);
        Expect("뺀 태그가 돌아옴 · 끝 글", BundleTags.Of(Slot()).Any(t => t.Key == key)
            && workbench.StatusText == $"카드 {Picked}장을 저장해 둔 점수로 다시 나눴습니다 — Ctrl+Z로 한 번에 되돌립니다.", $"{key} · {workbench.StatusText}");
        await Undo("다시 분석 되돌리기 한 번");
        Expect("다시 분석 앞으로", State() == removed);
        await Undo("태그 빼기 되돌리기");
        Expect("처음 그대로", State() == start);

        // 이미지 떼기 → 연결 없는 이미지 창에서 여러 장 지우기
        int orphansBefore = workbench.OrphanCount, images = workbench.Document.Meta.Images.Count;
        await Do($"고른 {Picked}장 [이미지 떼기]", () => { Pick(); Bundle().DetachPickedCommand.Execute(null); }, _window);
        var detached = State();
        bool all200 = workbench.OrphanCount == orphansBefore + Picked;
        Expect($"연결 없는 이미지 {Picked}장 늘어남 · 태그는 그대로", all200
            && Slot().Groups.Count == groups.Count && workbench.StatusText.StartsWith($"카드에서 이미지 {Picked}장을 뗐습니다", StringComparison.Ordinal),
            $"{workbench.OrphanCount} · {workbench.StatusText}");
        if (!all200) return;

        int thumbs = 0;
        var window = OffScreen(new OrphanImagesWindow(workbench, id => { thumbs++; return workbench.ThumbnailOf(id); }), 560, 560);
        await Do($"연결 없는 이미지 창: {workbench.OrphanCount}장", window.Show, window);
        var list = Find<ListBox>(window).First();
        Button Named(string prefix) => Find<Button>(window).First(b => b.Content is string s && s.StartsWith(prefix, StringComparison.Ordinal));
        int realized = Find<ListBoxItem>(window).Count();
        Expect("보이는 줄만 그리고 그 썸네일만 읽음 · 장 수가 보임", realized < 40 && thumbs <= realized && window.Rows.Count == orphansBefore + Picked
            && Find<TextBlock>(window).Any(t => t.Text == $"연결 없는 이미지 {window.Rows.Count}장"), $"그린 줄 {realized} · 읽은 썸네일 {thumbs} · {window.Rows.Count}장");
        Expect("한 장 고르면 [카드에 붙이기…]", Named("카드에 붙이기").IsEnabled && Equals(Named("고른 ").Content, OrphanImagesWindow.DeleteLabel(1)));

        await Do("세 장 고르기", () => { list.SelectedItems.Clear(); foreach (var row in window.Rows.Take(3)) list.SelectedItems.Add(row); }, window);
        Expect("여러 장이면 붙이기는 꺼지고 [고른 3장 지우기]", !Named("카드에 붙이기").IsEnabled && Equals(Named("고른 ").Content, OrphanImagesWindow.DeleteLabel(3)));
        var fourth = window.Rows[3];
        await Do("Delete 키로 지우기", () => list.RaiseEvent(new KeyEventArgs(Keyboard.PrimaryDevice, PresentationSource.FromVisual(list)!, 0, Key.Delete) { RoutedEvent = Keyboard.PreviewKeyDownEvent }), window);
        Expect("세 장 빠지고 그 자리 다음 줄이 골라짐", window.Rows.Count == orphansBefore + Picked - 3 && workbench.Document.Meta.Images.Count == images - 3
            && list.SelectedItems.Count == 1 && ReferenceEquals(((OrphanRow)list.SelectedItem!).Image, fourth.Image), $"{window.Rows.Count}장");

        await Do("[모두 고르기]", () => Click(Named("모두 고르기")), window);
        int all = window.Rows.Count;
        Expect($"[고른 {all}장 지우기]", Equals(Named("고른 ").Content, OrphanImagesWindow.DeleteLabel(all)) && !Named("카드에 붙이기").IsEnabled && !Named("모두 고르기").IsEnabled);
        await Do($"고른 {all}장 지우기", () => Click(Named("고른 ")), window);
        Expect("다 지우면 창이 닫힘 · 이미지가 빠짐", !window.IsVisible && workbench.OrphanCount == 0 && workbench.Document.Meta.Images.Count == images - orphansBefore - Picked,
            $"{workbench.OrphanCount} · {workbench.Document.Meta.Images.Count}");
        await Undo($"{all}장 지우기 되돌리기 한 번");
        Expect($"{all}장이 돌아옴", workbench.OrphanCount == all && workbench.Document.Meta.Images.Count == images - 3, $"{workbench.OrphanCount}");
        await Undo("Delete 키 지우기 되돌리기");
        Expect("떼기 바로 뒤로", State() == detached);
        await Undo("이미지 떼기 되돌리기 한 번");
        Expect("처음 그대로 · 연결 없는 이미지도 처음 수", State() == start && workbench.OrphanCount == orphansBefore, $"{workbench.OrphanCount}");

        // 카드 지우기 = 그림째 빼기(설계 2026-12-29 AF): 그 카드에만 이어진 그림도 빠지고 고정을 다시 나눈다. 분석 중이면 그림은 남긴다.
        var ten = Indexes().Take(10).ToList();
        IReadOnlySet<string> Only(IEnumerable<int> indexes) => WorkbenchAssembler.ImagesOnlyOn(workbench.Document.Recipe, workbench.Document.Meta, indexes.Select(g => Slot().Groups[g]).ToList());
        var leaving = Only(ten);
        int imagesNow = workbench.Document.Meta.Images.Count;
        await Do($"그림이 이어진 카드 {ten.Count}장 지우기(그림 {imagesNow}장)", () => workbench.DeleteCards(Bundle().SlotIndex, Bundle().AltOrdinal, ten), _window);
        Expect("그 카드에만 이어진 그림이 함께 빠짐 · 연결 없는 이미지는 그대로", leaving.Count > 0 && workbench.Document.Meta.Images.Count == imagesNow - leaving.Count
            && workbench.Document.Meta.Images.All(i => !leaving.Contains(i.Id)) && workbench.OrphanCount == orphansBefore, $"{leaving.Count} · {workbench.Document.Meta.Images.Count} · {workbench.OrphanCount}");
        Expect("알림에 뺀 그림 수 · 다시 나눔 · 되돌리기", workbench.StatusText.Contains($"이어진 그림 {leaving.Count}장과 함께 지웠습니다", StringComparison.Ordinal)
            && workbench.StatusText.Contains("다시 나눴습니다", StringComparison.Ordinal) && workbench.StatusText.Contains("Ctrl+Z", StringComparison.Ordinal), workbench.StatusText);
        await Undo("카드 지우기 되돌리기 한 번");
        Expect("카드 · 그림 · 고정이 처음 그대로", State() == start);

        workbench.IsAnalyzing = true;
        try { await Do($"분석 중 카드 {ten.Count}장 지우기", () => workbench.DeleteCards(Bundle().SlotIndex, Bundle().AltOrdinal, ten), _window); }
        finally { workbench.IsAnalyzing = false; }
        Expect("분석 중이면 그림은 남아 연결 없는 이미지로 · 알림", workbench.Document.Meta.Images.Count == imagesNow && workbench.OrphanCount == orphansBefore + leaving.Count
            && workbench.StatusText.Contains(WorkbenchViewModel.KeptWhileAnalyzing.Trim(), StringComparison.Ordinal), workbench.StatusText);
        await Undo("분석 중 지우기 되돌리기");
        Expect("되돌리면 처음 그대로", State() == start);

        var bundleOnly = Only(Enumerable.Range(0, Slot().Groups.Count));
        await Do($"[묶음 지우기](카드 {Slot().Groups.Count}장)", () => workbench.DeleteSlot(Bundle().SlotIndex), _window);
        Expect("묶음에만 이어진 그림이 함께 빠짐", workbench.Document.Meta.Images.Count == imagesNow - bundleOnly.Count && workbench.StatusText.Contains($"이어진 그림 {bundleOnly.Count}장과 함께", StringComparison.Ordinal),
            $"{bundleOnly.Count} · {workbench.Document.Meta.Images.Count} · {workbench.StatusText}");
        await Undo("묶음 지우기 되돌리기");
        Expect("묶음 · 그림이 처음 그대로", State() == start);
        await Do("고르기 끝", () => { Bundle().UnpickAllCommand.Execute(null); Bundle().IsPicking = false; }, _window);
    }
}
