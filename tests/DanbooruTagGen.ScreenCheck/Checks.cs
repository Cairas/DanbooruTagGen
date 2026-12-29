using static DanbooruTagGen.ScreenCheck.Probe;

namespace DanbooruTagGen.ScreenCheck;

/// <summary>무엇을 열어 보는가. 새 화면이나 목록을 만들면 여기에 한 줄 더한다.</summary>
internal static partial class Checks
{
    private static FakeData _data = null!;
    private static MainViewModel _main = null!;
    private static MainWindow _window = null!;

    public static async Task RunAsync(string repo, string? only)
    {
        await CalibrateAsync();
        _data = new FakeData(repo);
        _data.Write();
        await StartAsync();
        foreach (var (name, check) in new (string, Func<Task>)[]
                 {
                     ("batch", BatchAsync), ("library", LibraryAsync), ("edit", EditTabAsync), ("workbench", WorkbenchAsync), ("import", ImportAsync), ("windows", WindowsAsync),
                 })
            if (only is null || only.Split(',').Contains(name)) await check();
    }

    private static async Task StartAsync()
    {
        Section($"앱 시작: 레시피 {FakeData.Recipes}개 · 풀 {FakeData.Pools}개");
        await Do("자료 읽고 창 띄우기", () =>
        {
            _main = new MainViewModel();
            _window = OffScreen(new MainWindow { DataContext = _main });
            _window.Show();
        }, null);
        await Do("태그 사전 읽고 탭 채우기", _main.InitializeAsync, _window);
    }

    private static async Task TabAsync(int index, string name) => await Do($"[{name}] 탭 열기", () => _main.SelectedTabIndex = index, _window);

    private static async Task BatchAsync()
    {
        Section("일괄 생성");
        await TabAsync(0, "일괄 생성");
        var gen = _main.Generation;
        gen.LineCount = 60;
        await Do("모두 고르기", () => { foreach (var item in gen.BatchItems) item.IsChecked = true; }, _window);
        await Do($"미리보기(레시피 {gen.BatchItems.Count}개)", () => gen.PreviewCommand.ExecuteAsync(null), _window);
        await Do("토큰 기준 바꾸기", () => gen.ProfileTokenLimitText = "100", _window);
        await Do("줄 잠그기", () => { if (gen.ResultLines.Count > 5) gen.ResultLines[5].IsLocked = true; }, _window);
        await Do("찾기", () => gen.BatchSearchText = "1", _window);
        await Do("찾기 지우기", () => gen.BatchSearchText = "", _window);
        await ResultLineAsync(gen);
        await ManyLinesAsync(gen);
        await AnimaPrefixAsync(gen);
    }

    /// <summary>결과 한 줄만 다시 뽑기 · 고치기 · ↶: 그 자리만 바뀌고 잠기며, 다른 레시피의 줄과 순서는 그대로.</summary>
    private static async Task ResultLineAsync(GenerationViewModel gen)
    {
        Section("결과 한 줄 고치기");
        var lines = gen.ResultLines.ToList();
        var group = lines.GroupBy(l => l.LockKey).First(g => g.Count() >= 3 && g.All(l => !l.IsLocked)).ToList();
        var target = group[1];
        int at = lines.IndexOf(target), number = target.Number;
        var others = lines.Where(l => l != target).Select(l => (l, l.DisplayText)).ToList();
        string first = target.RawText;
        await Do("가운데 줄 다시 뽑기", () => gen.RerollLineCommand.ExecuteAsync(target), _window);
        string rerolled = target.RawText;
        Expect("그 줄만 바뀌고 잠김", rerolled != first && target.IsLocked && target.Number == number && gen.ResultLines.IndexOf(target) == at, rerolled);
        Expect("다른 줄 그대로", others.All(o => o.l.DisplayText == o.DisplayText));
        Expect("미리보기 글에 새 줄", gen.PreviewText.Split('\n')[at] == target.DisplayText);

        await Do("손으로 고치기", () => gen.SetLine(target, "1girl, solo, reading, window"), _window);
        Expect("표시 · 토큰이 새 줄로", target.RawText == "1girl, solo, reading, window" && target.DisplayText.EndsWith("1girl, solo, reading, window") && target.Tokens > 0
            && target.IsLocked && target.Origin is null, target.DisplayText);
        await Do("↶", () => gen.UndoLineCommand.Execute(target), _window);
        Expect("다시 뽑은 줄로", target.RawText == rerolled, target.RawText);
        await Do("↶ 한 번 더", () => gen.UndoLineCommand.Execute(target), _window);
        Expect("처음 줄로 · 더 되돌릴 것 없음", target.RawText == first && !target.CanUndo && gen.PreviewText.Split('\n')[at] == target.DisplayText, target.RawText);

        var window = OffScreen(new ResultsWindow { DataContext = gen }, 1050, 700);
        await Do("결과 창 열고 줄 고르기", () => { window.Show(); gen.SelectedResultLine = target; }, window);
        Expect("고른 줄 버튼이 보임", Find<Button>(window).Any(b => b.Content as string == "이 줄만 다시 뽑기" && b.IsVisible));
        await Do("결과 창에서 다시 뽑기", () => gen.RerollLineCommand.ExecuteAsync(null), window);
        string kept = target.RawText;
        window.Close();
        await Do("다시 미리보기", () => gen.PreviewCommand.ExecuteAsync(null), _window);
        Expect("다시 뽑은 줄이 다음 미리보기에 잠긴 채 남음", gen.ResultLines.Any(l => l.IsLocked && l.RawText == kept), kept);
        gen.UnlockAllCommand.Execute(null);
    }

    private static async Task LibraryAsync()
    {
        Section("레시피 라이브러리");
        var library = _main.RecipeLibrary;
        await Do("창 열기 전 준비", library.OnWindowOpening);
        var window = OffScreen(new RecipeLibraryWindow { DataContext = library }, 1100, 800);
        await Do("창 열기", window.Show, window);
        await Do("하나 고르기", () => library.SelectedRecipe = _main.SavedRecipes[5], window);
        await Do("찾기", () => library.SearchText = "1", window);
        await Do("찾기 지우기", () => library.SearchText = "", window);
        await Do("카드 300장 · 오타 많은 레시피 고르기", () => library.SelectedRecipe = Stored(FakeData.TyposId), window);
        await Do("이미지 300장 컨셉 고르기", () => library.SelectedRecipe = Stored(FakeData.CardsId), window);
        await Do("후보 3,000개 레시피 고르기", () => library.SelectedRecipe = Stored(FakeData.BigId), window);
        await Do("그 슬롯 펼치기", () =>
        {
            foreach (var expander in Find<Expander>(window).Where(e => e.DataContext is SlotPreviewViewModel).ToList()) expander.IsExpanded = true;
        }, window);
        var chips = Find<ChipList>(window).First(c => c.Items.Count > 100);
        var tags = ((RandomPoolSlot)library.SelectedRecipe!.Slots[0]).Tags;
        object? Last() => chips.Items[^1];
        int before = chips.Items.Count;
        await Do("더 보기", () => ((Button)chips.Items[^1]).RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Primitives.ButtonBase.ClickEvent)), window);
        Expect("다음 태그가 이어서 나옴", chips.Items.Count == before + 200 && Equals(chips.Items[before - 1], tags[before - 1]) && Equals(chips.Items[^2], tags[before + 198]), $"{before} → {chips.Items.Count}");
        tags.Add("made_up_tag");
        Expect("접힌 채 새로 넣은 태그도 보임", Equals(Last(), "made_up_tag"));
        tags.RemoveAt(tags.Count - 1);
        Expect("다시 빼면 사라짐", Last() is Button);
        await Do("다른 레시피로", () => library.SelectedRecipe = _main.SavedRecipes[9], window);
        window.Close();
    }

    private static async Task EditTabAsync()
    {
        Section("레시피 편집");
        await TabAsync(1, "레시피 편집");
        await Do("보통 레시피 불러오기", () => _main.RecipeBuilder.LoadRecipe(_main.SavedRecipes[2]), _window);
        await Do("후보 3,000개 레시피 불러오기", () => _main.RecipeBuilder.LoadRecipe(Stored(FakeData.BigId)), _window);
        await Do("태그 하나 더하기", () => ((RandomPoolSlot)_main.RecipeBuilder.Slots[0]).Tags.Add("made_up_tag"), _window);
        await Do("되돌리기", () => _main.RecipeBuilder.UndoCommand.Execute(null), _window);
        await Do("카드 300장 레시피 불러오기", () => _main.RecipeBuilder.LoadRecipe(Stored(FakeData.TyposId)), _window);
        await Do("태그 찾기", () => _main.TagSearch.Query = "a", _window);
    }

    private static Recipe Stored(string id) => _main.SavedRecipes.First(r => r.Id == id);

    private static async Task WindowsAsync()
    {
        await ModelChoiceAsync();
        await FixRowsAsync();
        await ReviewAsync();
        await RetryChoicesAsync();
        await CharacterFixAsync();
        await WriterInstructionsAsync();
        await WriterNotesAsync();
        await WriterDirectionsAsync();
        await WriterClashAsync();
        Section("그 밖의 창");
        var hooks = OffScreen(new HookLibraryWindow { DataContext = _main.HookLibrary }, 900, 700);
        for (int i = 0; i < _main.HookLibrary.Hooks.Count; i++) _main.HookLibrary.Hooks[i].SelectedPool = _main.Pools[1 + i];
        await Do("생성 훅 100개", hooks.Show, hooks);
        var list = Find<ScrollViewer>(hooks).First(s => s.ScrollableHeight > 1000);
        await Do("끝까지 내리기", list.ScrollToEnd, hooks);
        await Do("처음으로", list.ScrollToHome, hooks);
        Expect("내렸다 올려도 훅마다 고른 풀이 그대로", _main.HookLibrary.Hooks.Select((h, i) => ReferenceEquals(h.SelectedPool, _main.Pools[1 + i])).All(ok => ok));
        hooks.Close();
        var pools = OffScreen(new PoolLibraryWindow { DataContext = _main.PoolLibrary }, 900, 700);
        await Do("풀 라이브러리", pools.Show, pools);
        await Do("후보 3,000개 풀 고르기", () => _main.PoolLibrary.SelectedPool = _main.Pools[0], pools);
        await Do("풀 찾기", () => _main.PoolLibrary.PoolSearchText = "a", pools);
        pools.Close();
        await TabAsync(MainViewModel.CharactersTabIndex, "캐릭터 만들기");
    }
}
