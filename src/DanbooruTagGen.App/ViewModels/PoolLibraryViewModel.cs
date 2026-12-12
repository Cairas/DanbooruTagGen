using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using DanbooruTagGen.App.Services;
using DanbooruTagGen.Core.Meaning;
using DanbooruTagGen.Core.Models;
using DanbooruTagGen.Core.Workbench;
using DanbooruTagGen.Core.Workbench.Reading;
using DanbooruTagGen.Core.Workbench.Writing;

namespace DanbooruTagGen.App.ViewModels;

/// <summary>풀 후보 한 항목의 표시용 뷰. Pool.Candidates는 생성기가 쓰는 순수 태그명
/// 문자열이라 설명/카테고리 정보가 없다 — 태그 DB에서 조회해 여기 채운다. DB에 없는
/// 태그(예: 사용자가 직접 타이핑한 값)는 이름만 있고 나머지가 빈 상태로 최소 표시된다.</summary>
public sealed record PoolCandidateView(string Name, string Description, string CategoryLabel, int PostCount, string AliasesText, bool IsNsfw);

public sealed partial class PoolLibraryViewModel : ObservableObject
{
    private readonly MainViewModel _main;

    [ObservableProperty] private Pool? _selectedPool;
    /// <summary>전체 풀(마스터). 추가·삭제·저장은 전부 여기에 하고, 화면 목록은 검색을 거친
    /// FilteredPools가 담당한다.</summary>
    public ObservableCollection<Pool> Pools { get; }
    /// <summary>검색을 통과한 표시용 목록. 축 풀이 95개까지 늘어 이름 나열만으로는 못 찾는다.</summary>
    public ObservableCollection<Pool> FilteredPools { get; } = new();
    /// <summary>풀 이름 검색(부분 일치). 이름에 안 걸리면 그 풀의 후보 태그에서도 찾는다 —
    /// "이 태그 어느 축에 있더라"를 바로 확인할 수 있다.</summary>
    [ObservableProperty] private string _poolSearchText = "";

    partial void OnPoolSearchTextChanged(string value) => RefreshPoolFilter();

    /// <summary>검색 칸 아래 안내(뜻으로 찾은 풀 수). 비면 숨긴다.</summary>
    [ObservableProperty] private string _poolMeaningNote = "";

    private readonly LatestOnly _latest = new();
    private static readonly TimeSpan MeaningDelay = TimeSpan.FromMilliseconds(400);

    private void RefreshPoolFilter()
    {
        FilteredPools.Clear();
        var search = PoolSearchText.Trim();
        foreach (var p in Pools)
            if (string.IsNullOrWhiteSpace(search)
                || p.Name.Contains(search, StringComparison.OrdinalIgnoreCase)
                || p.Candidates.Any(c => c.Contains(search, StringComparison.OrdinalIgnoreCase)))
                FilteredPools.Add(p);

        if (SelectedPool != null && !FilteredPools.Contains(SelectedPool)) SelectedPool = null;

        int ticket = _latest.Next();
        PoolMeaningNote = "";
        if (ReadingParser.HasHangul(search) && _main.Meaning is { IsReady: true } meaning)
            _ = FindPoolsByMeaningAsync(ticket, search, meaning);
    }

    /// <summary>한글 검색어: 입력이 멈추면 이름 · 후보로 못 찾은 풀 중 뜻이 가까운 것을 뒤에 붙인다(<see cref="MeaningSearch.Pick"/>).
    /// 뜻 비교 모델이 있을 때만(받으라고 묻지 않는다). 풀 글의 뜻은 앱이 기억해 두 번째부터는 빠르다.</summary>
    private async Task FindPoolsByMeaningAsync(int ticket, string search, MeaningService meaning)
    {
        try
        {
            await Task.Delay(MeaningDelay);
            if (!_latest.IsLatest(ticket)) return;
            var rest = Pools.Where(p => !FilteredPools.Contains(p)).ToList();
            if (rest.Count == 0) return;
            PoolMeaningNote = "뜻으로도 찾는 중…";
            var docs = await meaning.EmbedAsync(rest.Select(MeaningSearch.PoolText).ToList(), MeaningKind.Document, CancellationToken.None);
            var query = docs is null ? null : await meaning.EmbedAsync(new[] { search }, MeaningKind.Query, CancellationToken.None);
            if (!_latest.IsLatest(ticket)) return;
            if (docs is null || query is null) { PoolMeaningNote = ""; return; }

            var picked = MeaningSearch.Pick(rest.Select((p, i) => (p, MeaningMath.Cosine(query[0], docs[i]))),
                MeaningSearch.PoolAt, MeaningSearch.PoolMargin, MeaningSearch.PoolLimit);
            foreach (var (pool, _) in picked) FilteredPools.Add(pool);
            PoolMeaningNote = picked.Count > 0 ? $"아래 {picked.Count}개는 이름이 아니라 뜻으로 찾은 풀입니다." : "";
        }
        catch (Exception ex)
        {
            AppLog.Exception("풀 뜻 검색 실패", ex);
            if (_latest.IsLatest(ticket)) PoolMeaningNote = "";
        }
    }
    /// <summary>SelectedPool.Candidates(문자열)를 태그 DB로 보강한 표시용 목록. 호버 툴팁이 여길 바라본다.</summary>
    public ObservableCollection<PoolCandidateView> SelectedPoolCandidates { get; } = new();

    public PoolLibraryViewModel(MainViewModel main)
    {
        _main = main;
        Pools = new ObservableCollection<Pool>(main.Pools);
        RefreshPoolFilter();
    }

    /// <summary>선택한 풀을 쓰는 레시피 목록 안내("이 풀을 지우면 무엇이 깨지는가").
    /// 풀 공유가 이 프로그램의 핵심 구조인데 영향 범위가 화면에 전혀 안 보였다.</summary>
    [ObservableProperty] private string _selectedPoolUsage = "";

    partial void OnSelectedPoolChanged(Pool? value)
    {
        RefreshSelectedPoolCandidates();
        RefreshSelectedPoolUsage();
        StrengthNote = "";
        OnPropertyChanged(nameof(CanUndoStrength));
    }

    private void RefreshSelectedPoolUsage()
    {
        if (SelectedPool == null) { SelectedPoolUsage = ""; return; }
        var users = PoolReferences.FindRecipesUsing(SelectedPool.Id, _main.SavedRecipes);
        SelectedPoolUsage = users.Count == 0
            ? "이 풀을 참조하는 레시피 없음"
            : $"레시피 {users.Count}개가 참조 중: {string.Join(", ", users.Take(6))}"
              + (users.Count > 6 ? $" …외 {users.Count - 6}개" : "");
    }

    /// <summary>선택 풀의 후보 문자열 목록을 태그 DB 조회로 다시 채운다. 풀을 바꿀 때뿐 아니라
    /// 태그를 추가/삭제한 뒤에도 호출해 툴팁 목록을 동기화한다.</summary>
    private void RefreshSelectedPoolCandidates()
    {
        // 세기만 바뀌었으면 바뀐 줄만 갈아 끼운다 — 비우고 다시 채우면 목록이 맨 위로 튄다
        if (SelectedPool is { } same && same.Candidates.Count == SelectedPoolCandidates.Count)
        {
            for (int i = 0; i < same.Candidates.Count; i++)
                if (SelectedPoolCandidates[i].Name != same.Candidates[i]) SelectedPoolCandidates[i] = ToView(same.Candidates[i]);
            return;
        }
        SelectedPoolCandidates.Clear();
        if (SelectedPool == null) return;
        foreach (var name in SelectedPool.Candidates)
            SelectedPoolCandidates.Add(ToView(name));
    }

    private PoolCandidateView ToView(string name)
    {
        // 세기가 붙은 태그 하나((smile:1.2))도 설명이 보이게
        var tag = _main.TagInfo is not { } info ? null
            : info.Lookup(name) ?? (BulkStrength.Of(name) is null ? null : CandidateKeys.Of(name).Select(info.Lookup).FirstOrDefault(t => t is not null));
        return tag is null
            ? new PoolCandidateView(name, "", "", 0, "", false)
            : new PoolCandidateView(name, tag.Description, tag.Category.ToString(), tag.PostCount,
                string.Join(", ", tag.Aliases), tag.IsNsfw);
    }

    /// <summary>풀 편집 창이 활성일 때 태그 검색 결과를 선택 풀로 보낸다.</summary>
    public void AttachTagSearch() => _main.TagSearch.OnAddTag = AddTagToSelected;

    private void AddTagToSelected(string tag)
    {
        // 예전엔 풀을 선택 안 해둔 상태로 검색에서 더블클릭하면 아무 메시지 없이 조용히
        // 아무 일도 안 일어났다 — "몇몇 태그는 안 들어간다"는 문제의 실제 원인 중 하나.
        // 성공/실패 모두 상태 표시줄에 남겨 왜 안 들어갔는지 바로 보이게 한다.
        if (SelectedPool == null)
        {
            _main.Status = "태그를 추가할 풀을 먼저 왼쪽 목록에서 선택하세요.";
            return;
        }
        if (SelectedPool.Candidates.Contains(tag))
        {
            _main.Status = $"'{tag}' 은(는) 이미 풀 '{SelectedPool.Name}'에 있음";
            return;
        }
        SelectedPool.Candidates.Add(tag);
        OnPropertyChanged(nameof(SelectedPool));
        RefreshSelectedPoolCandidates();
        _main.Status = $"'{tag}' 추가됨 → 풀 '{SelectedPool.Name}' ({SelectedPool.Candidates.Count}개)";
    }

    [RelayCommand]
    private void AddPool()
    {
        var p = new Pool { Name = "새 풀" };
        Pools.Add(p);
        SyncToMain();
        // 검색어가 걸려 있으면 새 풀이 필터에 안 잡혀 화면에서 사라진다 — 검색을 비워 바로 보이게 한다.
        PoolSearchText = "";
        RefreshPoolFilter();
        SelectedPool = p;
    }

    /// <summary>MainViewModel.Pools가 바깥에서 바뀐 뒤(번들 프리셋 갱신) 다시 읽는다.
    /// <para>왜: Pools는 앱 시작 때 뜬 사본이라, 워처가 번들 풀을 새 객체로 교체·추가해도 이 목록은 시작 시점
    /// 그대로였다. 그 상태로 풀 창을 열었다 닫으면 Persist가 옛 목록을 되써서 갱신이 되돌려지고, 그사이
    /// 새로 시딩된 풀은 사용자 데이터에서 빠졌다(시딩 장부엔 남아 다시 들어오지도 않는다).</para></summary>
    public void Refresh()
    {
        var selectedId = SelectedPool?.Id;
        Pools.Clear();
        foreach (var p in _main.Pools) Pools.Add(p);
        RefreshPoolFilter();
        if (selectedId != null)
            SelectedPool = FilteredPools.FirstOrDefault(p => p.Id == selectedId);
    }

    /// <summary>풀 추가·삭제를 바로 MainViewModel과 디스크에 반영한다(창을 닫을 때까지 미루지 않는다) —
    /// 미루는 사이 번들 갱신이 <see cref="Refresh"/>로 목록을 다시 읽으면 방금 만든/지운 풀이 되돌려진다.</summary>
    private void SyncToMain()
    {
        _main.Pools.Clear();
        _main.Pools.AddRange(Pools);
        _main.SavePools();
        _main.RecipeBuilder?.RefreshPools();
    }

    /// <summary>바깥(레시피 빌더의 "슬롯을 풀로 저장")에서 만든 풀을 목록에 넣는다.
    /// Pools에 직접 Add하면 검색 필터를 거친 화면 목록에는 안 나타나므로 이 경로로 받는다.</summary>
    public void AddExistingPool(Pool pool)
    {
        Pools.Add(pool);
        RefreshPoolFilter();
    }

    /// <summary>[캐릭터 만들기…]: 이름을 생김새 문장으로 늘리거나 새 인물을 만들어 풀로 저장한다.</summary>
    internal async Task BuildCharactersAsync(System.Windows.Window owner)
    {
        try { await _main.OpenCharacterBuilderAsync(owner); }
        catch (Exception ex)
        {
            AppLog.Exception("캐릭터 만들기 창 오류", ex);
            System.Windows.MessageBox.Show(owner, "캐릭터 만들기를 하던 중 문제가 생겼습니다 — " + ex.Message, "캐릭터 만들기", System.Windows.MessageBoxButton.OK, System.Windows.MessageBoxImage.Warning);
        }
    }

    [RelayCommand]
    private void RemovePool()
    {
        // 되돌리기가 없고, 창을 닫기만 해도 자동 저장으로 확정된다 — 공들여 만든 풀이
        // 실수로 사라지는 걸 막는 마지막 방어선으로 확인창을 둔다.
        if (SelectedPool == null) return;
        var name = SelectedPool.Name;
        var count = SelectedPool.Candidates.Count;

        // 참조하는 레시피가 있으면 그 레시피들은 다음 생성 때 "참조하는 풀을 찾을 수 없습니다"로
        // 막힌다. 지우기 전에 무엇이 깨지는지 눈으로 보여 준다.
        var users = PoolReferences.FindRecipesUsing(SelectedPool.Id, _main.SavedRecipes);
        var warning = users.Count == 0
            ? ""
            : $"\n\n⚠ 이 풀을 참조하는 레시피 {users.Count}개가 생성 불가 상태가 됩니다:\n· "
              + string.Join("\n· ", users.Take(10))
              + (users.Count > 10 ? $"\n· …외 {users.Count - 10}개" : "");

        var confirm = System.Windows.MessageBox.Show(
            $"풀 '{name}' ({count}개 태그)를 삭제할까요? 되돌릴 수 없습니다.{warning}",
            "풀 삭제", System.Windows.MessageBoxButton.YesNo, System.Windows.MessageBoxImage.Warning);
        if (confirm != System.Windows.MessageBoxResult.Yes) return;

        Pools.Remove(SelectedPool);
        SyncToMain();
        RefreshPoolFilter();
        _main.Status = $"풀 '{name}' 삭제됨";
    }

    /// <summary>[선택 태그 제거]: 고른 후보 전부. 되돌리기가 없어 여럿이면 한 번 묻는다.</summary>
    public void RemoveCandidates(IReadOnlyList<int> indices, System.Windows.Window owner)
    {
        if (SelectedPool is not { } pool || indices.Count == 0) return;
        if (indices.Count > 1 && System.Windows.MessageBox.Show(owner, $"'{pool.Name}'에서 고른 후보 {indices.Count}개를 지울까요? 되돌릴 수 없습니다.",
                "선택 태그 제거", System.Windows.MessageBoxButton.YesNo, System.Windows.MessageBoxImage.Warning) != System.Windows.MessageBoxResult.Yes) return;
        foreach (int i in indices.OrderByDescending(i => i))
            if (i < pool.Candidates.Count) pool.Candidates.RemoveAt(i);
        _main.SavePoolEdit(pool);
        _main.Status = $"풀 '{pool.Name}'에서 {indices.Count}개 제거됨 ({pool.Candidates.Count}개 남음)";
    }

    // ───── 세기 한 번에 ─────

    private (Pool Pool, IReadOnlyList<StrengthEdit> Edits)? _lastStrength;

    /// <summary>세기를 바꾼 결과 한 줄(풀을 바꾸면 비운다).</summary>
    [ObservableProperty] private string _strengthNote = "";

    public bool CanUndoStrength => _lastStrength is { } last && last.Pool == SelectedPool;

    /// <param name="indices">바꿀 후보 번호. null이면 전부.</param>
    public void ChangeStrength(IReadOnlyList<int>? indices, StrengthChange change, double value, System.Windows.Window owner)
    {
        if (SelectedPool is not { } pool) return;
        var plan = BulkStrength.Plan(pool.Candidates, indices, change, value);
        if (plan.Edits.Count == 0) { StrengthNote = BulkStrength.Report(plan); return; }

        var copied = "";
        if (_main.IsBundled(pool.Id))
        {
            if (!_main.AskCopyBundledPool(owner, pool, "변경")) return;
            copied = " — 원래 풀은 그대로 두고 복사한 풀에서 바꿨습니다.";
            pool = PoolAppend.CopyOf(pool, _main.Pools);
            Pools.Add(pool);
            PoolSearchText = "";   // 검색어에 걸려 새 풀이 안 보이지 않게
            RefreshPoolFilter();
            SyncToMain();
            SelectedPool = pool;
        }
        BulkStrength.Apply(pool.Candidates, plan.Edits);
        _lastStrength = (pool, plan.Edits);
        _main.SavePoolEdit(pool);
        StrengthNote = BulkStrength.Report(plan) + copied;
        OnPropertyChanged(nameof(CanUndoStrength));
    }

    /// <summary>[방금 바꾼 세기 되돌리기]: 마지막 한 번. 그사이 고친 후보는 그대로 둔다.</summary>
    public void UndoStrength()
    {
        if (_lastStrength is not { } last || last.Pool != SelectedPool) return;
        _lastStrength = null;
        int undone = BulkStrength.Undo(last.Pool.Candidates, last.Edits);
        _main.SavePoolEdit(last.Pool);
        StrengthNote = $"{undone}개의 세기를 되돌렸습니다" + (undone < last.Edits.Count ? $"({last.Edits.Count - undone}개는 그사이 바뀌어 그대로 둠)." : ".");
        OnPropertyChanged(nameof(CanUndoStrength));
    }

    /// <summary>풀의 후보가 바뀌었다(여기서든 문장 만들기에서든). 보고 있는 풀이면 목록을 다시 채운다.</summary>
    internal void OnPoolEdited(Pool pool)
    {
        if (SelectedPool == pool) RefreshSelectedPoolCandidates();
    }

    [RelayCommand]
    private void Save() => Persist();

    /// <summary>Pools 목록을 MainViewModel과 디스크에 반영. 저장 버튼뿐 아니라 라이브러리 창을
    /// 닫을 때도 호출돼(MainViewModel.OpenPoolLibrary), 저장 버튼을 깜빡 잊어도 태그
    /// 추가/삭제나 풀 이름 변경이 사라지지 않게 하는 안전망 역할을 한다.</summary>
    public void Persist()
    {
        SyncToMain();
        _main.Status = "풀 저장됨";
    }

    /// <summary>선택한 풀을 레시피 빌더의 [랜덤] 슬롯에 연결한다. 풀 라이브러리에서
    /// 만든 풀을 쓰려면 레시피 빌더로 돌아가 슬롯을 만들고 콤보에서 이름을 찾아야 했는데,
    /// 여기서 한 번에 끝내는 지름길. 레시피 빌더에서 이미 [랜덤] 슬롯을 선택해 둔 상태면
    /// 새 슬롯을 만들지 않고 그 슬롯의 풀만 바꿔치기한다 — 매번 새 슬롯이 생기면 풀을
    /// 갈아 끼울 때마다 슬롯이 계속 늘어나 헷갈리기 때문.</summary>
    [RelayCommand]
    private void AddAsRandomSlot()
    {
        if (SelectedPool == null)
        {
            _main.Status = "레시피에 추가할 풀을 먼저 선택하세요.";
            return;
        }
        if (_main.RecipeBuilder.SelectedSlot is RandomPoolSlot existing)
        {
            existing.PoolId = SelectedPool.Id;
            _main.Status = $"[랜덤] {existing.Label} → 풀 '{SelectedPool.Name}'로 교체됨";
            return;
        }
        var slot = new RandomPoolSlot { Label = SelectedPool.Name, PoolId = SelectedPool.Id, MinCount = 1, MaxCount = 1 };
        _main.RecipeBuilder.Slots.Add(slot);
        _main.RecipeBuilder.SelectedSlot = slot;
        _main.Status = $"풀 '{SelectedPool.Name}' → 레시피에 새 랜덤 슬롯으로 추가됨";
    }

    /// <summary>선택한 풀의 태그를 그대로 복사해 레시피 빌더에 새 [고정] 슬롯으로 넣는다
    /// (매 줄 전부 출력 — 랜덤 슬롯과 달리 일부만 뽑지 않음). 고정 슬롯은 풀을 참조하지 않고
    /// 스냅샷만 뜨므로, 나중에 풀 내용을 바꿔도 이 슬롯엔 반영되지 않는다.</summary>
    [RelayCommand]
    private void AddAsFixedSlot()
    {
        if (SelectedPool == null)
        {
            _main.Status = "레시피에 추가할 풀을 먼저 선택하세요.";
            return;
        }
        var slot = new FixedSlot { Label = SelectedPool.Name };
        foreach (var tag in SelectedPool.Candidates) slot.Tags.Add(tag);
        _main.RecipeBuilder.Slots.Add(slot);
        _main.RecipeBuilder.SelectedSlot = slot;
        _main.Status = $"풀 '{SelectedPool.Name}' → 레시피에 새 고정 슬롯으로 추가됨 ({slot.Tags.Count}개, 항상 전부 출력)";
    }
}
