using DanbooruTagGen.Core.Workbench.Writing;
using static DanbooruTagGen.ScreenCheck.Probe;

namespace DanbooruTagGen.ScreenCheck;

internal static partial class Checks
{
    private static IReadOnlyList<SimilarGroup>? _similar;

    private static async Task WorkbenchAsync()
    {
        Section($"컨셉 작업대: 이미지 {FakeData.Cards}장");
        await TabAsync(MainViewModel.WorkbenchTabIndex, "컨셉 작업대");
        var workbench = _main.Workbench!;
        SceneBundleViewModel Bundle() => workbench.SceneBundles[0];
        SceneCardViewModel Card(int i) => Bundle().Cards[i];

        await Do("컨셉 열기", () => workbench.OpenRecipeCommand.ExecuteAsync(Stored(FakeData.CardsId)), _window);
        Expect("카드가 모두 있음", Bundle().Cards.Count == FakeData.Cards, $"{Bundle().Cards.Count}장");
        var safety = workbench.Document.Recipe.Slots.OfType<AlternativeSlot>().First().Groups.Select(g => g.Tags.Where(AnimaTags.IsSafetyRaw).ToList()).ToList();
        Expect("카드마다 그림 등급의 안전 태그 하나", safety.All(s => s.Count == 1) && safety.Select(s => s[0]).Distinct().Count() == 4,
            string.Join(" ", safety.Take(4).Select(s => string.Join("+", s))));
        await Do("카드 보기", () => Bundle().IsListView = false, _window);
        await Do("목록 보기", () => Bundle().IsListView = true, _window);
        await Do("카드 보기로", () => Bundle().IsListView = false, _window);
        await Do("태그 하나 지우기", () => workbench.RemoveChip(Card(3).Chips[0]), _window);
        await Do("칩 고르기", () => workbench.SelectChip(Card(2).Chips[1]), _window);
        await Do("찾기", () => Bundle().SearchText = "그", _window);
        await Do("찾기 지우기", () => Bundle().SearchText = "", _window);
        await Do("전부 끄기", () => workbench.SetGroupsOn(Bundle().SlotIndex, Bundle().AltOrdinal, Enumerable.Range(0, FakeData.Cards).ToList(), false), _window);
        await Do("되돌리기", () => workbench.UndoCommand.Execute(null), _window);

        await Do("태그 모아 보기", () => Bundle().IsTagsOpen = true, _window);
        await Do("모아 보기에서 태그 찾기", () => Bundle().TagSearchText = "hair", _window);
        Expect("찾은 태그만 보임", Bundle().ShownTags.Count > 0 && Bundle().ShownTags.Count < Bundle().BundleTagList.Count);
        await Do("찾기 지우고 더 보기", () => { Bundle().TagSearchText = ""; Bundle().ShowMoreTagsCommand.Execute(null); }, _window);
        await Do("모아 보기를 연 채 태그 지우기", () => workbench.RemoveChip(Card(6).Chips[0]), _window);
        await Do("모아 보기에서 한 번에 빼기", () => workbench.RemoveBundleTag(Bundle().SlotIndex, Bundle().BundleTagList[0].Key), _window);
        await Do("모아 보기 닫기", () => Bundle().IsTagsOpen = false, _window);

        workbench.StrengthWithTags = true;
        await Do("세기 한 번에 열기", () => Bundle().IsStrengthOpen = true, _window);
        await Do("모든 카드 세기 +0.1", () => workbench.ChangeBoardStrength("가짜", Bundle().Strength!.Rows, StrengthChange.Up, 0.1), _window);
        await Do("세기 되돌리기", () => workbench.UndoCommand.Execute(null), _window);
        await Do("세기 닫기", () => Bundle().IsStrengthOpen = false, _window);
        await ChipFixAsync(workbench, Bundle());
        await PlacedReviewAsync(workbench, Bundle());
        await AxisNoteFollowsCardsAsync(workbench);
        await RetryWorkbenchAsync(workbench, Bundle());
        await PairBlocksAsync(workbench);
        await SceneLabelsAsync(workbench);
        await PoseFixAsync(workbench);
        await LineFixAsync(workbench);
        await ManyCardsAsync(workbench);

        await Do("후보 300개 축 표 펼치기", () => workbench.Axes[^1].IsExpanded = true, _window);
        await Do("표를 연 채 태그 지우기", () => workbench.RemoveChip(Card(7).Chips[0]), _window);
        await Do("표 접기", () => workbench.Axes[^1].IsExpanded = false, _window);

        await Do("저장", () => workbench.SaveCommand.Execute(null), _window);
        Expect("저장됨", workbench.Document.ChangeCount == 0);
        await TitleRowAsync(workbench);
        await NavigateAsync(workbench);
        await EmptyAsync(workbench);

        await Do("비슷한 그림 찾기", async () => _similar = await workbench.SearchSimilarAsync(workbench.Document.Meta.KeptTogether), _window);
        Expect("두 장씩 묶음", _similar!.Count == FakeData.Cards / 2, $"{_similar.Count}묶음");
        var pictures = OffScreen(workbench.SimilarWindow(_similar), 920, 760);
        await Do($"견주는 창: {_similar.Count}묶음", pictures.Show, pictures);
        await Do("끝까지 내리기", () => Find<ScrollViewer>(pictures).First(s => s.ScrollableHeight > 1000).ScrollToEnd(), pictures);
        pictures.Close();

        const int edits = 100;
        GC.Collect();
        long before = GC.GetTotalMemory(forceFullCollection: true);
        for (int i = 0; i < edits; i++)
        {
            ((AlternativeSlot)workbench.Document.Recipe.Slots[Bundle().SlotIndex]).Groups[i % 50].Weight = 2 + i % 7;
            workbench.Document.Commit("점검");
        }
        long used = (GC.GetTotalMemory(forceFullCollection: true) - before) / (1024 * 1024);
        Expect($"되돌리기 {edits}단계 메모리({used} MB)가 60 MB 이하", used <= 60);
    }
}
