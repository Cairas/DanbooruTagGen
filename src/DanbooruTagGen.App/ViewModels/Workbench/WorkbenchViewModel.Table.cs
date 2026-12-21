using System.Windows.Threading;
using DanbooruTagGen.App.Views;
using DanbooruTagGen.App.Views.Workbench;
using DanbooruTagGen.Core.Generation;
using DanbooruTagGen.Core.Models;
using DanbooruTagGen.Core.Workbench;
using DanbooruTagGen.Core.Workbench.Writing;

namespace DanbooruTagGen.App.ViewModels.Workbench;

/// <summary>변주 축 표 · 축 가져오기 · 미리보기(Task 12).</summary>
public sealed partial class WorkbenchViewModel
{
    /// <summary>미리보기 줄 수.</summary>
    private const int PreviewLineCount = 5;
    /// <summary>확률 표의 명목 확률을 잴 때 축 하나를 굴리는 횟수(±0.5%p 안팎 — 표시용으로 충분하고 편집마다 돌려도 가볍다).</summary>
    private const int RateDraws = 20_000;
    private static readonly TimeSpan RateDelay = TimeSpan.FromMilliseconds(300);
    private static readonly TimeSpan PreviewDelay = TimeSpan.FromMilliseconds(400);

    private PreviewPanelViewModel? _preview;
    private DispatcherTimer? _rateTimer;
    private DispatcherTimer? _previewTimer;
    private int _rateGeneration;
    /// <summary>공용 풀을 전용 사본으로 바꾼 바로 그 편집에서만 그 축 표에 띄우는 안내.</summary>
    private (int SlotIndex, string Text)? _localCopyBanner;

    /// <summary>장면 목록 보기에서 펼친 행(슬롯 번호, 카드 번호).</summary>
    private readonly HashSet<(int Slot, int Group)> _expandedRows = new();

    internal bool IsRowExpanded(int slotIndex, int groupIndex) => _expandedRows.Contains((slotIndex, groupIndex));

    internal void RememberRowExpanded(int slotIndex, int groupIndex, bool value)
    {
        if (value) _expandedRows.Add((slotIndex, groupIndex));
        else _expandedRows.Remove((slotIndex, groupIndex));
    }

    public PreviewPanelViewModel Preview => _preview ??= new PreviewPanelViewModel(this);

    partial void RebuildExtras()
    {
        foreach (var axis in Axes)
            if (axis.IsExpanded) axis.Table = BuildTable(axis, axis.Table as VariationTableViewModel);
        _localCopyBanner = null;   // 한 번 보였으면 끝(되돌리기·다음 편집 뒤에는 안 보인다)
        Restart(ref _rateTimer, RateDelay, ComputeRates);
        Preview.IsStale = true;
        Restart(ref _previewTimer, PreviewDelay, RefreshPreview);
        RefreshAnalysisState();
    }

    /// <summary>편집이 멎고 delay 뒤에 한 번 돈다(연달아 고치면 계속 미룬다).</summary>
    private static void Restart(ref DispatcherTimer? timer, TimeSpan delay, Action action)
    {
        if (timer is null)
        {
            var t = new DispatcherTimer { Interval = delay };
            t.Tick += (_, _) => { t.Stop(); action(); };
            timer = t;
        }
        timer.Stop();
        timer.Start();
    }

    /// <summary>창을 닫을 때 남은 예약을 버린다.</summary>
    internal void StopBackgroundWork()
    {
        _rateTimer?.Stop();
        _previewTimer?.Stop();
        _previewGeneration++;
        _rateGeneration++;
    }

    // ───────────── 표 ─────────────

    /// <summary>[표 펼치기]를 눌렀을 때: 표를 만들고 확률을 잰다.</summary>
    internal void ShowTable(VariationAxisRowViewModel axis)
    {
        axis.Table = BuildTable(axis);
        Restart(ref _rateTimer, TimeSpan.FromMilliseconds(1), ComputeRates);
    }

    /// <param name="shown">지금 화면에 있는 표. 새로 만든 것과 똑같으면 이것을 그대로 돌려준다(화면도 다시 그리지 않는다).</param>
    private VariationTableViewModel BuildTable(VariationAxisRowViewModel axis, VariationTableViewModel? shown = null)
    {
        var ctx = Context;
        var slot = (RandomPoolSlot)Document.Recipe.Slots[axis.SlotIndex];
        string? banner = _localCopyBanner is { } b && b.SlotIndex == axis.SlotIndex ? b.Text : null;
        var table = new VariationTableViewModel(this, axis.SlotIndex, slot, banner);

        var candidates = AxisGroups.CandidatesOf(slot, ctx.PoolsById);
        var direct = new HashSet<string>(slot.Tags, StringComparer.Ordinal);
        var slotPools = new[] { slot.PoolId }.Concat(slot.ExtraPoolIds)
            .Where(id => !string.IsNullOrEmpty(id) && ctx.PoolsById.ContainsKey(id))
            .Select(id => ctx.PoolsById[id]).ToList();
        var poolOf = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var pool in slotPools)
            foreach (var c in pool.Candidates) poolOf.TryAdd(c, pool.Name);
        table.Rows = candidates.Select(c =>
        {
            var tag = CandidateKeys.Of(c).Select(ctx.Lookup.Lookup).FirstOrDefault(t => t is not null);
            bool fromPool = !direct.Contains(c);
            var source = fromPool
                ? $"공용 풀 「{poolOf.GetValueOrDefault(c, "?")}」"
                : ImageSourceOf(c) ?? "직접";
            return new CandidateRowViewModel(table, c, ChipViewModel.ShortMeaning(tag), source, fromPool);
        }).ToList();

        if (axis.AxisGroup is { } group)
        {
            var raws = AllRecipeRaws(ctx).ToList();
            bool allowNsfw = AllowNsfw(raws, ctx);
            var fixedTags = Document.Recipe.Slots.OfType<FixedSlot>().Where(f => f.IsEnabled).SelectMany(f => f.Tags).ToList();
            table.TagSuggestions = Recommender.SuggestTags(group, CandidateKeys.Collect(raws), fixedTags, allowNsfw)
                .Select(t => new TagSuggestionViewModel(this, axis, t)).ToList();
            var attached = slotPools.Select(p => p.Id).ToHashSet();
            table.PoolSuggestions = Recommender.SuggestPools(group, ImageTags.Keys, allowNsfw)
                .Where(s => !attached.Contains(s.Pool.Id)).Take(3)
                .Select(s => new PoolSuggestionViewModel(table, s)).ToList();
            table.SuggestionHeader = $"'{group}' 추천 — 누르면 이 축에 넣습니다";
        }
        else table.SuggestionHeader = "분류를 몰라 추천이 없습니다(축 이름을 분류 이름으로 하거나 태그를 넣으면 생깁니다).";
        return shown is not null && shown.Shows(table) ? shown : table;
    }

    private ImageTagIndex? _imageTags;

    /// <summary>분석 이미지의 태그 찾기 표. 이미지나 확신도 기준이 바뀌었을 때만 새로 만든다.</summary>
    private ImageTagIndex ImageTags
    {
        get
        {
            var (images, threshold) = (Document.Meta.Images, Document.Meta.Settings.Threshold);
            return _imageTags is { } index && index.IsFor(images, threshold) ? index : _imageTags = new ImageTagIndex(images, threshold);
        }
    }

    /// <summary>이 후보가 나온 참고 이미지 번호("이미지 ①③"). 분석 이미지에 없으면 null.</summary>
    private string? ImageSourceOf(string raw)
    {
        var found = ImageTags.ImagesWith(raw);
        if (found.Count == 0) return null;
        return "이미지 " + string.Concat(found.Take(MaxSourceMarks).Select(i => i < 20 ? ((char)('①' + i)).ToString() : $"({i + 1})"))
               + (found.Count > MaxSourceMarks ? $" 외 {found.Count - MaxSourceMarks}장" : "");
    }

    /// <summary>출처 칸에 적는 이미지 번호 수(칸이 좁아 그보다 많으면 어차피 안 보인다).</summary>
    private const int MaxSourceMarks = 30;

    /// <summary>후보 켜기·자주도. 공용 풀 후보면 먼저 이 축을 레시피 전용 사본으로 바꾼다(공용 풀은 다른 레시피도 쓰므로 고치지 않는다).</summary>
    internal void SetCandidateWeight(int slotIndex, string raw, int weight)
    {
        if (Document.Recipe.Slots[slotIndex] is not RandomPoolSlot slot) return;
        weight = Math.Clamp(weight, 0, PickWeights.Max);
        string? origin = null;
        if (!slot.Tags.Contains(raw))
        {
            origin = LocalCopy.MakeLocal(slot, Context.PoolsById);
            if (origin is null) return;
            Document.Meta.LocalCopyOrigins[slot.Label] = origin;
        }
        int i = slot.Tags.IndexOf(raw);
        if (i < 0) return;
        var updated = PickWeights.Set(raw, weight);
        if (updated == raw && origin is null) return;
        slot.Tags[i] = updated;
        if (origin is not null)
        {
            _localCopyBanner = (slotIndex, $"이 축이 이 컨셉 전용 사본이 되었습니다 · 공용 풀 「{origin}」은 그대로입니다.");
            StatusText = $"'{slot.Label}' 축을 전용 사본으로 바꾸고 후보를 고쳤습니다(Ctrl+Z로 되돌리기).";
        }
        Commit(weight == 0 ? "후보 끄기" : "후보 자주도");
    }

    /// <summary>작업대 밖(풀 라이브러리 · 문장 만들기)에서 공용 풀이 바뀌었다 — 붙은 축의 후보와 추천을 다시 맞춘다. 레시피는 그대로다.</summary>
    internal void OnPoolsChanged()
    {
        _recommender = null;
        Rebuild();
    }

    /// <summary>후보 여럿의 세기를 한 번에(되돌리기 한 번). 공용 풀 후보가 들어 있으면 <see cref="SetCandidateWeight"/>처럼 먼저 전용 사본으로 바꾼다.</summary>
    /// <param name="picked">고른 후보(원문). null이면 이 축의 후보 전부.</param>
    internal void ChangeAxisStrength(int slotIndex, IReadOnlyList<string>? picked, StrengthChange change, double value)
    {
        if (Document.Recipe.Slots.ElementAtOrDefault(slotIndex) is not RandomPoolSlot slot) return;
        var pools = Context.PoolsById;
        var raws = AxisGroups.CandidatesOf(slot, pools).ToList();
        var pickedSet = picked?.ToHashSet(StringComparer.Ordinal);
        var plan = BulkStrength.Plan(raws, pickedSet is null ? null : Enumerable.Range(0, raws.Count).Where(i => pickedSet.Contains(raws[i])).ToList(), change, value);
        var report = $"'{slot.Label}' 축: {BulkStrength.Report(plan)}";
        if (plan.Edits.Count == 0) { StatusText = report; return; }

        string? origin = null;
        var direct = slot.Tags.ToHashSet(StringComparer.Ordinal);
        if (plan.Edits.Any(e => !direct.Contains(e.Old)))
        {
            origin = LocalCopy.MakeLocal(slot, pools);
            if (origin is null) return;
            Document.Meta.LocalCopyOrigins[slot.Label] = origin;
            _localCopyBanner = (slotIndex, $"이 축이 이 컨셉 전용 사본이 되었습니다 · 공용 풀 「{origin}」은 그대로입니다.");
        }
        // 후보 · 자동 배치 기록이 수천 개라, 고칠 때마다 처음부터 훑지 않는다
        var at = new Dictionary<string, int>(StringComparer.Ordinal);
        for (int i = 0; i < slot.Tags.Count; i++) at.TryAdd(slot.Tags[i], i);
        var changed = new HashSet<string>(StringComparer.Ordinal);
        foreach (var (_, old, edited) in plan.Edits)
        {
            if (!at.TryGetValue(old, out int i)) continue;
            slot.Tags[i] = edited;
            Document.Meta.Pin(edited);
            changed.Add(old);
            if (_selected is { } chip && chip.Location == new TagLocation(slotIndex) && chip.Raw == old) _selected = (chip.Column, chip.Location, edited);
        }
        Document.Meta.AutoPlaced.RemoveAll(a => changed.Contains(a.Tag));
        if (pickedSet is not null)
        {
            var renamed = plan.Edits.ToDictionary(e => e.Old, e => e.New, StringComparer.Ordinal);
            RememberPickedRows(slot, picked!.Select(r => renamed.GetValueOrDefault(r, r)).ToList());
        }
        Commit("세기 한 번에");
        StatusText = report + " — Ctrl+Z로 되돌립니다." + (origin is null ? "" : $" 이 축을 전용 사본으로 바꿨습니다(공용 풀 「{origin}」은 그대로).");
    }

    /// <summary>축 표에서 고른 후보(원문). 편집마다 표를 새로 만들어 고른 것이 풀리지 않게 축마다 기억한다.</summary>
    private readonly Dictionary<RandomPoolSlot, IReadOnlyList<string>> _pickedRows = new();

    internal void RememberPickedRows(RandomPoolSlot slot, IReadOnlyList<string> raws) => _pickedRows[slot] = raws;

    internal IReadOnlyList<string> PickedRowsOf(RandomPoolSlot slot) => _pickedRows.GetValueOrDefault(slot, Array.Empty<string>());

    internal void SetAxisCount(int slotIndex, int min, int max)
    {
        if (Document.Recipe.Slots[slotIndex] is not RandomPoolSlot slot) return;
        if (slot.MinCount == min && slot.MaxCount == max) return;
        slot.MinCount = min;
        slot.MaxCount = max;
        Commit("축 개수");
    }

    internal string? AskText(string title, string prompt, string initial) => NamePromptWindow.Ask(title, prompt, initial, OwnerWindow);

    /// <summary>[⋯ 직접]: "1~3"이나 "2" 같은 글로 개수 범위를 넣는다.</summary>
    internal void PromptAxisCount(int slotIndex)
    {
        if (slotIndex >= Document.Recipe.Slots.Count || Document.Recipe.Slots[slotIndex] is not RandomPoolSlot slot) return;
        var text = NamePromptWindow.Ask("한 줄에 몇 개", "한 줄에 뽑을 개수(예: 2 또는 0~3)", $"{slot.MinCount}~{slot.MaxCount}", OwnerWindow);
        if (text is null) return;
        var parts = text.Split('~', '-');
        if (parts.Length is < 1 or > 2 || !int.TryParse(parts[0].Trim(), out var min) ||
            !int.TryParse(parts[^1].Trim(), out var max) || min < 0 || max < min || max > 20)
        {
            StatusText = "개수는 0~20 사이의 '최소~최대'로 넣어 주세요.";
            return;
        }
        SetAxisCount(slotIndex, min, max);
    }

    /// <summary>발동 칸의 [직접…]: 0~100 사이 숫자로 발동 확률을 넣는다.</summary>
    internal void PromptAxisChance(int slotIndex)
    {
        if (slotIndex >= Document.Recipe.Slots.Count || Document.Recipe.Slots[slotIndex] is not RandomPoolSlot slot) return;
        var text = NamePromptWindow.Ask("발동 확률", "이 축이 한 줄에 들어갈 확률(0~100)", slot.ChancePercent.ToString(), OwnerWindow);
        if (text is null) return;
        if (!int.TryParse(text.Trim().TrimEnd('%'), out var percent) || percent is < 0 or > 100)
        {
            StatusText = "발동 확률은 0~100 사이 숫자로 넣어 주세요.";
            return;
        }
        SetAxisChance(slotIndex, percent);
    }

    internal void SetAxisChance(int slotIndex, int percent)
    {
        if (Document.Recipe.Slots[slotIndex] is not RandomPoolSlot slot || slot.ChancePercent == percent) return;
        slot.ChancePercent = percent;
        Commit("축 발동 확률");
    }

    /// <summary>[풀 바꾸기]: 붙은 풀을 모두 떼고 고른 풀 하나로 바꾼다(직접 넣은 태그는 그대로).</summary>
    internal void ReplacePool(int slotIndex)
    {
        if (Document.Recipe.Slots[slotIndex] is not RandomPoolSlot slot) return;
        var pool = PickPool($"'{slot.Label}' 축의 풀 바꾸기", "바꾸기");
        if (pool is null) return;
        if (slot.PoolId == pool.Id && slot.ExtraPoolIds.Count == 0) return;
        slot.PoolId = pool.Id;
        slot.ExtraPoolIds.Clear();
        Commit("풀 바꾸기");
    }

    private Pool? PickPool(string title, string okText, System.Windows.Window? owner = null) =>
        ListPickerWindow.Pick(owner ?? OwnerWindow, _main.Pools,
            p => $"{p.Name}  ·  후보 {p.Candidates.Count}  ·  {string.Join(", ", p.Candidates.Take(5))}", title, okText);

    internal void AttachPoolById(int slotIndex, string poolId)
    {
        if (Document.Recipe.Slots[slotIndex] is not RandomPoolSlot slot) return;
        if (slot.PoolId == poolId || slot.ExtraPoolIds.Contains(poolId)) { StatusText = "이미 붙어 있는 풀입니다."; return; }
        if (string.IsNullOrEmpty(slot.PoolId)) slot.PoolId = poolId;
        else slot.ExtraPoolIds.Add(poolId);
        Commit("풀 붙이기");
    }

    /// <summary>[🎲 이 축만 굴려 보기]: 이 축 하나만 많이 굴린 분포를 보고서 창으로.</summary>
    internal void RollAxis(int slotIndex)
    {
        var slot = Document.Recipe.Slots[slotIndex];
        var options = _main.Generation?.SnapshotOptions() ?? new GenerationOptions();
        string text;
        try { text = SlotPreview.Describe(slot, _main.Pools.ToDictionary(p => p.Id), options, _main.TagInfo); }
        catch (Exception ex) when (ex is GenerationValidationException or InvalidOperationException) { text = "굴릴 수 없습니다 — " + ex.Message; }
        new ReportWindow($"'{slot.Label}' 축만 굴려 보기", text) { Owner = OwnerWindow }.Show();
    }

    /// <summary>배경 추천을 누르면: 그 풀을 붙인 새 축(1개, 100%).</summary>
    internal void AddAxisWithPool(string group, string poolId)
    {
        var recipe = Document.Recipe;
        recipe.Slots.Add(new RandomPoolSlot { Label = UniqueSlotLabel(group), PoolId = poolId, MinCount = 1, MaxCount = 1, ChancePercent = 100 });
        _expandedBySlot[recipe.Slots.Count - 1] = true;
        Commit($"{group} 축 더하기");
    }

    /// <summary>[축 가져오기…]: 다른 레시피의 랜덤·장면 슬롯을 깊은 복사로 가져온다.</summary>
    [CommunityToolkit.Mvvm.Input.RelayCommand]
    private void ImportAxis()
    {
        var source = ListPickerWindow.Pick(OwnerWindow, _main.SavedRecipes.Where(r => r.Id != Document.Recipe.Id),
            r => $"{r.Name}  ·  슬롯 {r.Slots.Count}개", "축을 가져올 레시피 고르기", "다음");
        if (source is null) return;
        var choices = source.Slots.Select((s, i) => new SlotChoice(s, i)).Where(x => x.Slot is RandomPoolSlot or AlternativeSlot).ToList();
        if (choices.Count == 0) { StatusText = $"'{source.Name}'에는 가져올 랜덤·장면 슬롯이 없습니다."; return; }
        var pools = _main.Pools.ToDictionary(p => p.Id);
        var pick = ListPickerWindow.Pick(OwnerWindow, choices, x => SlotSummary(x.Slot, pools), $"'{source.Name}'에서 가져올 축", "가져오기");
        if (pick is null) return;
        var copy = RecipeEdits.CopySlotFrom(source, pick.Index, Document.Recipe);
        int at = Document.Recipe.Slots.IndexOf(copy);
        if (at < Document.Recipe.Slots.Count - 1) ShiftViewState(at, +1);
        if (copy is RandomPoolSlot) _expandedBySlot[at] = true;
        StatusText = $"'{source.Name}'의 '{pick.Slot.Label}'을(를) '{copy.Label}'(으)로 가져왔습니다.";
        Commit("축 가져오기");
    }

    private sealed record SlotChoice(Slot Slot, int Index);

    private static string SlotSummary(Slot slot, IReadOnlyDictionary<string, Pool> pools) => slot switch
    {
        RandomPoolSlot r => $"[변주] {r.Label}  ·  한 줄 {r.MinCount}~{r.MaxCount}개 · {r.ChancePercent}%  ·  " +
                            string.Join(", ", AxisGroups.CandidatesOf(r, pools).Take(6)),
        AlternativeSlot a => $"[장면] {a.Label}  ·  카드 {a.Groups.Count}개  ·  " + string.Join(", ", a.Groups.Take(6).Select(g => g.Label)),
        _ => slot.Label,
    };

    // ───────────── 확률 ─────────────

    /// <summary>펼친 표마다 그 축만 따로 굴린 명목 확률을 백그라운드에서 잰다. 늦게 온 결과(그사이 또 고침)는 버린다.</summary>
    private void ComputeRates()
    {
        var tables = Axes.Select(a => a.Table).OfType<VariationTableViewModel>().ToList();
        if (tables.Count == 0) return;
        int generation = ++_rateGeneration;
        var copy = WorkbenchDocument.Clone(Document.Recipe);
        var pools = _main.PoolSnapshot();
        var options = _main.Generation?.SnapshotOptions() ?? new GenerationOptions();
        options.LineCount = 1;
        var tagInfo = _main.TagInfo;
        var jobs = tables.Select(t => (Table: t, Slot: copy.Slots[t.SlotIndex])).ToList();
        Task.Run(() => jobs.Select(j => (j.Table, Rates: RatesOf(j.Slot, pools, options, tagInfo))).ToList())
            .ContinueWith(task =>
            {
                if (task.Exception is not null || generation != _rateGeneration) return;
                foreach (var (table, rates) in task.Result) table.ApplyRates(rates);
            }, TaskScheduler.FromCurrentSynchronizationContext());
    }

    private static IReadOnlyDictionary<string, double> RatesOf(Slot slot, IReadOnlyDictionary<string, Pool> pools, GenerationOptions options, ITagLookup? tagInfo)
    {
        slot.IsEnabled = true;   // 꺼진 축도 "켜면 이렇게 나온다"를 보인다
        var single = new Recipe { Id = "workbench-rate", Name = "rate" };
        single.Slots.Add(slot);
        try
        {
            return PickRateReport.Run(single, pools, options, null, tagInfo, RateDraws).Rows
                .Where(r => r.Kind == "POOL")
                .GroupBy(r => r.Item, StringComparer.Ordinal)
                .ToDictionary(g => g.Key, g => g.First().NominalPercent, StringComparer.Ordinal);
        }
        catch (GenerationValidationException)
        {
            return new Dictionary<string, double>();   // 후보가 없거나 전부 꺼진 축: 전부 0%
        }
    }

    // ───────────── 미리보기 ─────────────

    /// <summary>미리보기 한 번의 결과.</summary>
    private sealed record PreviewResult(string Combinations, string Conflicts, string Validation, string ValidationDetail,
        IReadOnlyList<PreviewLineViewModel> Lines, string Error, string Tokens);

    private const int MaxPreviewIssues = 12;

    /// <summary>미리보기를 새로 시작할 때마다 오르는 번호. 그사이 또 고쳤으면 늦게 온 결과를 버린다.</summary>
    private int _previewGeneration;

    /// <summary>지금 레시피로 몇 줄 뽑고 조합 수 · 모순 · 토큰 · 검증을 다시 잰다. 편집이 멎고 400ms 뒤, 또는 [다시 뽑기].
    /// 읽을 것만 베껴 두고 뒤에서 돈다 — 화면에서 돌던 때는 카드 300장 컨셉에서 편집마다 0.5초 넘게 멎었다.</summary>
    internal async void RefreshPreview()
    {
        int generation = ++_previewGeneration;
        PreviewResult result;
        try
        {
            var (recipe, pools, hooks) = (WorkbenchDocument.Clone(Document.Recipe), _main.PoolSnapshot(), _main.HookSnapshot());
            var (tags, requires, conflicts) = (_main.TagInfo, _main.Requires, _main.Conflicts);
            var gen = _main.Generation;
            bool anySlotOn = recipe.Slots.Any(s => s.IsEnabled);
            var sample = gen is not null && anySlotOn ? gen.CaptureSampler(recipe, PreviewLineCount) : null;
            var rule = gen?.CurrentTokenRule();
            result = await Task.Run(() =>
            {
                var issues = RecipeValidator.Validate(recipe, pools, tags, hooks: hooks, requires: requires, conflicts: conflicts);
                var (lines, error, tokens) = sample is null
                    ? (Array.Empty<PreviewLineViewModel>(), gen is null ? "생성 설정을 아직 읽지 못했습니다." : "켜진 슬롯이 없습니다.", "")
                    : PreviewLinesOf(sample, rule!.Value.Counter, rule.Value.Limit);
                return new PreviewResult(
                    $"조합 {VarietyAnalyzer.ComputeAllCombinations(recipe.Slots, pools):N0}가지",
                    RecipeBuilderViewModel.ConflictWarningFor(recipe.Slots, pools, conflicts).Text,
                    issues.Count == 0 ? "검증: 문제 없음" : $"검증: {issues.Count}건 — 저장은 됩니다",
                    string.Join("\n", issues.Take(MaxPreviewIssues).Select(i => "· " + i.Message)) + (issues.Count > MaxPreviewIssues ? $"\n… 외 {issues.Count - MaxPreviewIssues}건" : ""),
                    lines, error, tokens);
            });
        }
        catch (Exception ex)
        {
            // 편집할 때마다 저절로 도는 화면이라, 예상 못 한 오류도 오류 창을 연달아 띄우지 않고 여기 적고 로그에 남긴다.
            Services.AppLog.Exception("작업대 미리보기 실패", ex);
            result = new PreviewResult("", "", "", "", Array.Empty<PreviewLineViewModel>(), "미리보기 오류(로그에 남김) — " + ex.Message, "");
        }
        if (generation != _previewGeneration) return;
        var p = Preview;
        p.CombinationText = result.Combinations;
        p.ConflictText = result.Conflicts;
        p.ValidationText = result.Validation;
        p.ValidationDetail = result.ValidationDetail;
        p.Lines = result.Lines;
        p.ErrorText = result.Error;
        p.TokenText = result.Tokens;
        p.BackgroundSuggestions = Document.Meta.Images.Count == 1 ? BackgroundSuggestions() : Array.Empty<BackgroundSuggestionViewModel>();
        p.IsStale = false;
    }

    private static (PreviewLineViewModel[] Lines, string Error, string Tokens) PreviewLinesOf(
        Func<(IReadOnlyList<string> Lines, int Seed)> sample, Core.Tokenization.ITokenCounter counter, int limit)
    {
        try
        {
            var rows = sample().Lines.Select(l =>
            {
                int t = Core.Tokenization.TokenCounters.CountLine(counter, l);
                return new PreviewLineViewModel(l, t, t > limit);
            }).ToArray();
            return rows.Length == 0
                ? (rows, "뽑힌 줄이 없습니다(조합이 바닥났거나 모순 회피로 전부 걸렸습니다).", "")
                : (rows, "", $"토큰 평균 {rows.Average(r => r.Tokens):0} · 최대 {rows.Max(r => r.Tokens)} / 기준 {limit}");
        }
        catch (Exception ex) when (ex is GenerationValidationException or InvalidOperationException)
        {
            return (Array.Empty<PreviewLineViewModel>(), "뽑을 수 없음 — " + ex.Message, "");
        }
    }

    /// <summary>참고 이미지가 한 장일 때: 그 이미지의 배경 태그와 겹치는 배경 풀(이미 쓰는 풀은 뺀다).</summary>
    private IReadOnlyList<BackgroundSuggestionViewModel> BackgroundSuggestions()
    {
        var ctx = Context;
        var used = Document.Recipe.Slots.OfType<RandomPoolSlot>().SelectMany(r => new[] { r.PoolId }.Concat(r.ExtraPoolIds)).ToHashSet();
        return Recommender.SuggestPools("배경", ImageTags.Keys, AllowNsfw(AllRecipeRaws(ctx).ToList(), ctx))
            .Where(s => !used.Contains(s.Pool.Id) && s.Overlap > 0).Take(3)
            .Select(s => new BackgroundSuggestionViewModel(this, s)).ToList();
    }
}
