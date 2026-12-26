using System.Windows;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using DanbooruTagGen.App.Services;
using DanbooruTagGen.App.ViewModels.Fixing;
using DanbooruTagGen.App.Views.Fixing;
using DanbooruTagGen.Core.Fixing;
using DanbooruTagGen.Core.Generation;
using DanbooruTagGen.Core.Models;

namespace DanbooruTagGen.App.ViewModels;

/// <summary>결과 한 줄만 고치기(설계 2026-12-22): [이 줄만 다시 뽑기](같은 레시피, 새 시드, 목록에 있는 줄과 다르게) ·
/// [이 줄 고치기…](손으로) · [↶]. 고친 줄과 다시 뽑은 줄은 📌 잠근다 — 잠근 줄이 다음 생성과 출력 파일에 그대로 들어간다.
/// 같은 자리(번호 · 순서)에서 바뀌고 다른 줄은 그대로.</summary>
public sealed partial class GenerationViewModel
{
    /// <summary>모델 없이 손으로만 고치는 줄(결과 줄): 다시 받기 · 말로 고치기 · 뜻이 없다.</summary>
    private sealed class HandOnlyHost : IFixHost
    {
        public static readonly HandOnlyHost Instance = new();
        public bool CanRetry(FixRowViewModel row) => false;
        public bool CanRefine(FixRowViewModel row) => false;
        public Task<FixReply> RetryAsync(FixRowViewModel row, CancellationToken ct) => Task.FromResult(FixReply.Failed(""));
        public Task<FixReply> RefineAsync(FixRowViewModel row, string instruction, CancellationToken ct) => Task.FromResult(FixReply.Failed(""));
        public Task<FixReply> KoreanAsync(FixRowViewModel row, CancellationToken ct) => Task.FromResult(FixReply.Failed(""));
    }

    /// <summary>[이 줄만 다시 뽑기]: 그 줄의 레시피를 지금 설정(옵션 · 켜진 훅)으로 한 줄, 새 시드로. 같은 레시피의 목록에 있는 줄은 피한다.</summary>
    [RelayCommand]
    private async Task RerollLine(ResultLineItem? item)
    {
        if (_lineJobBusy) { _main.Status = LineJobBusyText; return; }
        item ??= SelectedResultLine;
        if (item is null) { _main.Status = "다시 뽑을 줄을 먼저 고르세요."; return; }
        if (RerollSource(item.LockKey) is not { } source)
        {
            _main.Status = $"'{item.RecipeName}'이(가) 지금 목록에 없어 이 줄을 다시 뽑을 수 없습니다.";
            return;
        }
        var recipe = Clone(source);
        var pools = _main.PoolSnapshot();
        HookApplier.Apply(recipe, EnabledHooks(), pools);
        var reserved = _allResults.Where(r => r.LockKey == item.LockKey && r.LineKey.Length > 0).Select(r => r.LineKey).ToHashSet(StringComparer.Ordinal);
        var options = CopyWith(BuildOptions(), 1, Random.Shared.Next()) with { CaptureOrigins = true, ReservedLineKeys = reserved };
        var (rules, tags, prefix, model) = (_main.Conflicts, _main.TagInfo, CurrentPrefix(), ProfileModel);
        GenerationResult result;
        string display = "";
        int tokens = 0;
        try
        {
            (result, display, tokens) = await Task.Run(() =>
            {
                var r = _generator.Generate(recipe, pools, options, rules, tags);
                if (r.Lines.Count == 0) return (r, "", 0);
                var shown = WithPrefix(new[] { r.Lines[0] }, prefix)[0];
                return (r, shown, Core.Tokenization.TokenCounters.CountLine(Core.Tokenization.TokenCounters.For(model, AppPaths.TokenizersDir), shown));
            });
        }
        catch (GenerationValidationException ex) { _main.Status = "검증 오류: " + ex.Message; return; }
        if (!_allResults.Contains(item)) return;   // 그사이 결과를 새로 띄웠다
        if (result.Lines.Count == 0)
        {
            _main.Status = $"새 줄을 뽑지 못했습니다 — '{item.RecipeName}'에서 목록에 없는 다른 줄이 나오지 않습니다(조합이 바닥남).";
            return;
        }
        var hits = result.Conflicts.FirstOrDefault(c => c.LineIndex == 0)?.Hits ?? Array.Empty<ConflictHit>();
        var state = new ResultLineState(result.LineKeys.Count > 0 ? result.LineKeys[0] : "", result.Origins is { Count: > 0 } o ? o[0] : null, hits);
        if (!item.History.Push(new FixVersion(result.Lines[0], "", FixSource.Retry, state)))
        {
            _main.Status = "같은 줄이 나왔습니다 — 한 번 더 해 보세요.";
            return;
        }
        item.ShowCurrent(display, tokens, tokens > CurrentTokenLimit());
        item.IsLocked = true;
        AfterLineChange(item);
        _main.Status = $"{item.Number}번째 줄을 다시 뽑아 📌 잠갔습니다(앞 줄은 ↶로)." + (hits.Count > 0 ? " ⚠ 이 줄에 모순이 남았습니다." : "");
    }

    // ───────────── 여러 줄 한 번에(설계 2026-12-26 K) ─────────────
    // 결과가 수천 줄이어도: 고른 줄 · 모순 있는 줄 · 토큰 넘는 줄을 한 번에 다시 뽑고(레시피마다 한 번 뽑는다), 고른 줄을 한 번에 잠그고 · 풀고 · 복사한다.
    // 마지막 여러 줄 일이 바꾼 줄은 [방금 바뀐 N줄 되돌리기]로 한 번에 — 그 뒤로 다시 고친 줄은 그대로(문장 확인 창과 같은 규칙, 설계 2026-12-26 I).

    internal const string LineJobBusyText = "앞의 여러 줄 다시 뽑기가 끝나기를 기다리는 중입니다.";

    /// <summary>결과 창에서 고른 줄(Shift · Ctrl). 창이 고를 때마다 넣는다.</summary>
    private IReadOnlyList<ResultLineItem> _pickedLines = Array.Empty<ResultLineItem>();
    /// <summary>마지막 여러 줄 일이 바꾼 줄과 그 앞뒤 때.</summary>
    private List<(ResultLineItem Item, FixMark Before, FixMark After)> _lastLineJob = new();
    private bool _lineJobBusy;
    /// <summary>여러 줄을 한꺼번에 잠그는 동안은 줄마다 잠근 수를 다시 세지 않는다(끝에 한 번).</summary>
    private bool _bulkLocking;

    [ObservableProperty] private bool _hasManyPicked;
    /// <summary>고른 줄이 하나 이하일 때만 한 줄 버튼(이 줄만 다시 뽑기 · 고치기 · ↶)을 보인다.</summary>
    [ObservableProperty] private bool _showLineButtons;
    [ObservableProperty] private string _rerollPickedText = "";
    [ObservableProperty] private string _lockPickedText = "";
    [ObservableProperty] private string _copyPickedText = "";
    [ObservableProperty] private bool _hasConflictLines;
    [ObservableProperty] private string _rerollConflictsText = "";
    [ObservableProperty] private bool _hasOverLines;
    [ObservableProperty] private string _rerollOverText = "";
    [ObservableProperty] private bool _hasUndoLines;
    [ObservableProperty] private string _undoLinesText = "";

    internal static string RerollPickedLabel(int n) => $"고른 {n:N0}줄 다시 뽑기";
    internal static string RerollConflictsLabel(int n) => $"모순 있는 {n:N0}줄 다시 뽑기";
    internal static string RerollOverLabel(int n) => $"토큰 넘는 {n:N0}줄 다시 뽑기";
    internal static string UndoLinesLabel(int n) => $"방금 바뀐 {n:N0}줄 되돌리기";

    /// <summary>결과 창이 고른 줄을 넣는다.</summary>
    internal void SetPickedResultLines(IReadOnlyList<ResultLineItem> picked)
    {
        _pickedLines = picked;
        RefreshPickedButtons();
    }

    /// <summary>고른 줄 버튼만(고를 때마다 — 결과 전체는 세지 않는다).</summary>
    private void RefreshPickedButtons()
    {
        int picked = _pickedLines.Count;
        HasManyPicked = picked > 1;
        ShowLineButtons = SelectedResultLine is not null && picked <= 1;
        RerollPickedText = RerollPickedLabel(picked);
        LockPickedText = picked > 0 && _pickedLines.All(l => l.IsLocked) ? $"고른 {picked:N0}줄 잠금 풀기" : $"고른 {picked:N0}줄 잠그기";
        CopyPickedText = $"고른 {picked:N0}줄 복사";
    }

    /// <summary>여러 줄 버튼의 글 · 보이기를 지금 줄에 맞춘다(줄이 바뀐 뒤).</summary>
    private void RefreshLineBulk()
    {
        RefreshPickedButtons();
        int conflicts = _allResults.Count(r => r.HasConflict), over = _allResults.Count(r => r.IsOverLimit);
        (HasConflictLines, RerollConflictsText) = (conflicts > 0, RerollConflictsLabel(conflicts));
        (HasOverLines, RerollOverText) = (over > 0, RerollOverLabel(over));
        int undoable = UndoableLines().Count;
        (HasUndoLines, UndoLinesText) = (undoable > 0, UndoLinesLabel(undoable));
        RerollPickedCommand.NotifyCanExecuteChanged();
        RerollConflictsCommand.NotifyCanExecuteChanged();
        RerollOverCommand.NotifyCanExecuteChanged();
        UndoLinesCommand.NotifyCanExecuteChanged();
    }

    private bool CanLineJob() => !_lineJobBusy;

    /// <summary>[고른 N줄 다시 뽑기].</summary>
    [RelayCommand(CanExecute = nameof(CanLineJob))]
    private Task RerollPicked() => RerollManyAsync(_pickedLines, "고른");

    /// <summary>[모순 있는 N줄 다시 뽑기]: 찾기로 가려진 줄까지.</summary>
    [RelayCommand(CanExecute = nameof(CanLineJob))]
    private Task RerollConflicts() => RerollManyAsync(_allResults.Where(r => r.HasConflict).ToList(), "모순 있는");

    /// <summary>[토큰 넘는 N줄 다시 뽑기]: 찾기로 가려진 줄까지.</summary>
    [RelayCommand(CanExecute = nameof(CanLineJob))]
    private Task RerollOver() => RerollManyAsync(_allResults.Where(r => r.IsOverLimit).ToList(), "토큰 넘는");

    /// <summary>여러 줄을 다시 뽑는다: 레시피마다 한 번에 그 줄 수만큼, 목록에 있는 그 레시피의 줄(바꿀 줄 포함)은 피한다. 바뀐 줄은 📌 잠그고,
    /// 이 일을 [방금 바뀐 줄 되돌리기]로 기억한다(바뀐 줄이 없으면 앞 일을 그대로).</summary>
    internal async Task RerollManyAsync(IReadOnlyList<ResultLineItem> lines, string what)
    {
        if (_lineJobBusy) { _main.Status = LineJobBusyText; return; }
        var alive = _allResults.ToHashSet();
        var todo = lines.Where(alive.Contains).Distinct().ToList();
        if (todo.Count == 0) { _main.Status = what == "고른" ? "다시 뽑을 줄을 먼저 고르세요." : $"{what} 줄이 없습니다."; return; }
        _lineJobBusy = true;
        RefreshLineBulk();
        try
        {
            var pools = _main.PoolSnapshot();
            var hooks = EnabledHooks();
            var options = BuildOptions() with { CaptureOrigins = true };
            var (rules, tags, prefix, model) = (_main.Conflicts, _main.TagInfo, CurrentPrefix(), ProfileModel);
            var keysOf = _allResults.Where(r => r.LineKey.Length > 0).GroupBy(r => r.LockKey)
                .ToDictionary(g => g.Key, g => g.Select(r => r.LineKey).ToHashSet(StringComparer.Ordinal));
            var jobs = new List<(List<ResultLineItem> Items, Recipe Recipe, GenerationOptions Options)>();
            int missing = 0;
            foreach (var group in todo.GroupBy(i => i.LockKey))
            {
                if (RerollSource(group.Key) is not { } source) { missing += group.Count(); continue; }
                var recipe = Clone(source);
                HookApplier.Apply(recipe, hooks, pools);
                var items = group.ToList();
                jobs.Add((items, recipe, CopyWith(options, items.Count, Random.Shared.Next()) with
                {
                    ReservedLineKeys = keysOf.GetValueOrDefault(group.Key) ?? new HashSet<string>(StringComparer.Ordinal),
                }));
            }
            List<(List<ResultLineItem> Items, GenerationResult Result, IReadOnlyList<string> Shown, List<int> Tokens)> made;
            try
            {
                made = await Task.Run(() =>
                {
                    var counter = Core.Tokenization.TokenCounters.For(model, AppPaths.TokenizersDir);
                    return jobs.Select(j =>
                    {
                        var r = _generator.Generate(j.Recipe, pools, j.Options, rules, tags);
                        var shown = WithPrefix(r.Lines, prefix);
                        return (j.Items, r, shown, shown.Select(l => Core.Tokenization.TokenCounters.CountLine(counter, l)).ToList());
                    }).ToList();
                });
            }
            catch (GenerationValidationException ex) { _main.Status = "검증 오류: " + ex.Message; return; }

            alive = _allResults.ToHashSet();   // 그사이 결과를 새로 띄웠으면 옛 줄은 건드리지 않는다
            int limit = CurrentTokenLimit(), stuck = 0, conflicts = 0, over = 0;
            var job = new List<(ResultLineItem, FixMark, FixMark)>();
            _bulkLocking = true;
            try
            {
                foreach (var (items, result, shown, tokens) in made)
                {
                    var hitsAt = result.Conflicts.ToDictionary(c => c.LineIndex, c => c.Hits);
                    for (int i = 0; i < items.Count; i++)
                    {
                        var item = items[i];
                        if (!alive.Contains(item)) continue;
                        if (i >= result.Lines.Count) { stuck++; continue; }
                        var hits = hitsAt.GetValueOrDefault(i) ?? Array.Empty<ConflictHit>();
                        var state = new ResultLineState(i < result.LineKeys.Count ? result.LineKeys[i] : "", result.Origins is { } o && i < o.Count ? o[i] : null, hits);
                        var before = item.History.Mark();
                        if (!item.History.Push(new FixVersion(result.Lines[i], "", FixSource.Retry, state))) { stuck++; continue; }
                        item.ShowCurrent(shown[i], tokens[i], tokens[i] > limit);
                        item.IsLocked = true;
                        job.Add((item, before, item.History.Mark()));
                        if (hits.Count > 0) conflicts++;
                        if (tokens[i] > limit) over++;
                    }
                }
            }
            finally { _bulkLocking = false; }
            if (job.Count > 0) _lastLineJob = job;
            AfterLineChange();
            var notes = new List<string>();
            if (conflicts > 0) notes.Add($"⚠ {conflicts:N0}줄에 모순이 남았습니다");
            if (over > 0) notes.Add($"토큰 기준을 넘는 줄 {over:N0}");
            if (stuck > 0) notes.Add($"{stuck:N0}줄은 목록에 없는 다른 줄이 나오지 않아 그대로(조합이 바닥남)");
            if (missing > 0) notes.Add($"{missing:N0}줄은 그 레시피가 지금 목록에 없어 그대로");
            _main.Status = (job.Count == 0 ? $"{what} {todo.Count:N0}줄 중 바뀐 줄이 없습니다" : $"{what} {todo.Count:N0}줄 중 {job.Count:N0}줄을 다시 뽑아 📌 잠갔습니다")
                + (notes.Count > 0 ? " — " + string.Join(" · ", notes) : "") + "."
                + (job.Count > 0 ? $" [{UndoLinesLabel(job.Count)}]로 한 번에, 줄마다 ↶로 앞 줄로 돌아갑니다." : "");
        }
        finally
        {
            _lineJobBusy = false;
            RefreshLineBulk();
        }
    }

    /// <summary>마지막 여러 줄 일이 바꾼 줄 중 아직 그대로인 것(그 뒤로 다시 뽑았거나 고쳤거나 ↶한 줄 · 새 결과로 사라진 줄은 빠진다).</summary>
    private List<(ResultLineItem Item, FixMark Before, FixMark After)> UndoableLines()
    {
        if (_lastLineJob.Count == 0) return new();
        var alive = _allResults.ToHashSet();
        return _lastLineJob.Where(x => alive.Contains(x.Item) && x.Item.History.CanUndoTo(x.Before, x.After)).ToList();
    }

    /// <summary>[방금 바뀐 N줄 되돌리기]: 마지막 여러 줄 일 앞 줄로 한 번에. 잠금은 그대로(↶와 같이).</summary>
    [RelayCommand(CanExecute = nameof(CanLineJob))]
    private void UndoLines()
    {
        int total = _lastLineJob.Count;
        var undo = UndoableLines();
        if (undo.Count == 0) return;
        foreach (var (item, before, after) in undo)
            if (item.History.UndoTo(before, after)) ShowLine(item);
        _lastLineJob = new();
        AfterLineChange();
        int kept = total - undo.Count;
        _main.Status = $"방금 바뀐 {total:N0}줄 중 {undo.Count:N0}줄을 앞 줄로 되돌렸습니다" + (kept > 0 ? $" — 그 뒤로 다시 고친 {kept:N0}줄은 그대로입니다." : ".");
    }

    /// <summary>[고른 N줄 잠그기] · [잠금 풀기]: 고른 줄이 모두 잠겨 있으면 풀고, 아니면 모두 잠근다.</summary>
    [RelayCommand]
    private void LockPicked()
    {
        var picked = _pickedLines.ToList();
        if (picked.Count == 0) return;
        bool unlock = picked.All(l => l.IsLocked);
        _bulkLocking = true;
        try { foreach (var line in picked) line.IsLocked = !unlock; }
        finally { _bulkLocking = false; }
        RefreshLockedCount();   // 고른 줄 버튼 글도(잠그기 ↔ 잠금 풀기)
        _main.Status = unlock ? $"고른 {picked.Count:N0}줄의 잠금을 풀었습니다." : $"고른 {picked.Count:N0}줄을 📌 잠갔습니다 — 다음 미리보기 · 생성에 그대로 남습니다.";
    }

    /// <summary>고른 줄을 목록 순서대로 한 줄씩(품질 태그 붙은 그대로).</summary>
    internal string PickedLinesText() => string.Join("\n", _pickedLines.OrderBy(l => l.Number).Select(l => l.DisplayText));

    /// <summary>[고른 N줄 복사]: 목록 순서대로(품질 태그 붙은 그대로).</summary>
    [RelayCommand]
    private void CopyPicked()
    {
        if (_pickedLines.Count == 0) { _main.Status = "복사할 줄을 먼저 고르세요."; return; }
        try
        {
            System.Windows.Clipboard.SetText(PickedLinesText());
            _main.Status = $"고른 {_pickedLines.Count:N0}줄을 클립보드에 복사했습니다.";
        }
        catch (System.Runtime.InteropServices.ExternalException)
        {
            _main.Status = "클립보드를 다른 프로그램이 쓰고 있어 복사하지 못했습니다. 잠시 후 다시 시도하세요.";
        }
    }

    /// <summary>[이 줄 고치기…]: 품질 태그를 뺀 원문을 손으로 고친다.</summary>
    [RelayCommand]
    private void EditLine(ResultLineItem? item)
    {
        item ??= SelectedResultLine;
        if (item is null) { _main.Status = "고칠 줄을 먼저 고르세요."; return; }
        var row = new FixRowViewModel(new FixVersion(item.RawText, "", FixSource.First), HandOnlyHost.Instance, _main.FixInstructions) { ShowKo = false };
        var owner = Application.Current?.Windows.OfType<Views.ResultsWindow>().FirstOrDefault() ?? Application.Current?.MainWindow;
        var note = "품질 태그는 빼고 고칩니다(붙이는 것은 그대로). 넣으면 📌 잠깁니다 — 다음 생성과 출력 파일에 이 줄이 들어갑니다.";
        if (FixDialog.Ask(owner, $"{item.Number}번째 줄 고치기 — {item.RecipeName}", row, "넣기", note: note) is not { } picked) return;
        SetLine(item, picked.En);
    }

    /// <summary>고친 원문을 그 줄에 넣는다: 줄바꿈은 빈칸으로(한 줄이 프롬프트 하나), 표시 · 토큰 · 모순을 지금 설정으로 다시 보고 📌 잠근다.</summary>
    internal void SetLine(ResultLineItem item, string raw)
    {
        raw = raw.Replace("\r\n", " ").Replace('\r', ' ').Replace('\n', ' ').Trim();
        if (raw.Length == 0 || raw == item.RawText) return;
        var hits = _main.Conflicts.Detect(new[] { raw });
        if (!item.History.Push(new FixVersion(raw, "", FixSource.Hand, new ResultLineState(item.LineKey, null, hits))))
        {
            _main.Status = "고친 것이 없습니다(대소문자 · 앞뒤 빈칸만 달랐습니다).";
            return;
        }
        ShowLine(item);
        item.IsLocked = true;
        AfterLineChange(item);
        _main.Status = $"{item.Number}번째 줄을 고쳐 📌 잠갔습니다(앞 줄은 ↶로)." + (hits.Count > 0 ? " ⚠ 모순 규칙에 걸립니다." : "");
    }

    /// <summary>[↶]: 그 줄의 앞 판으로(표시 · 토큰은 지금 설정으로). 잠금은 그대로 둔다.</summary>
    [RelayCommand]
    private void UndoLine(ResultLineItem? item)
    {
        item ??= SelectedResultLine;
        if (item is null || !item.CanUndo) return;
        item.History.Undo();
        ShowLine(item);
        AfterLineChange(item);
        _main.Status = $"{item.Number}번째 줄을 앞 판으로 돌렸습니다.";
    }

    private void ShowLine(ResultLineItem item)
    {
        var display = WithPrefix(new[] { item.History.Current.En }, CurrentPrefix())[0];
        int tokens = Core.Tokenization.TokenCounters.CountLine(Core.Tokenization.TokenCounters.For(ProfileModel, AppPaths.TokenizersDir), display);
        item.ShowCurrent(display, tokens, tokens > CurrentTokenLimit());
    }

    /// <summary>그 줄의 레시피(일괄 생성 목록 또는 지금 레시피 하나 대상). 없으면 null.</summary>
    private Recipe? RerollSource(string lockKey)
    {
        if (_allBatchItems.FirstOrDefault(b => b.Recipe.Id == lockKey) is { } batch) return batch.Recipe;
        var single = SingleSource();
        return single.Key == lockKey ? single.Recipe : null;
    }

    /// <summary>줄이 바뀐 뒤(한 줄이면 <paramref name="item"/>, 여러 줄이면 null): 미리보기 글 · 생성 카드의 미리보기 칸 · 잠근 줄 수 · 넘는 줄 수 ·
    /// 여러 줄 버튼을 맞춘다(목록은 다시 만들지 않는다 — 스크롤이 튄다).</summary>
    private void AfterLineChange(ResultLineItem? item = null)
    {
        SyncOutputs();
        RefreshPreviewPanel();
        PreviewText = string.Join("\n", _allResults.Select(i => i.DisplayText));
        RefreshLockedCount();
        RefreshResultCount(ResultLines);
        if (SelectedResultLine is { } s && (item is null || ReferenceEquals(s, item))) SelectedOriginText = BuildOriginText(s);
    }

    /// <summary>마지막 결과(<see cref="_lastOutputs"/>)를 결과 줄에 맞춘다 — 카드의 미리보기 칸과 다시 세기가 고친 줄을 보게.
    /// 결과 줄은 결과를 레시피 순서대로 이어 만든 것이라 자리로 맞춘다.</summary>
    private void SyncOutputs()
    {
        int at = 0;
        var synced = new List<MeasuredOutput>(_lastOutputs.Count);
        foreach (var o in _lastOutputs)
        {
            int n = o.Result.Lines.Count;
            if (at + n > _allResults.Count) return;   // 맞지 않으면 건드리지 않는다
            var items = _allResults.GetRange(at, n);
            at += n;
            var empty = new LineOrigin(Array.Empty<SlotOrigin>(), 0);
            var result = o.Result with
            {
                Lines = items.Select(r => r.RawText).ToList(),
                LineKeys = items.Select(r => r.LineKey).ToList(),
                Origins = o.Result.Origins is null ? null : items.Select(r => r.Origin ?? empty).ToList(),
                Conflicts = items.Select((r, j) => (r, j)).Where(x => x.r.Hits.Count > 0).Select(x => new LineConflict(x.j, x.r.Hits)).ToList(),
            };
            synced.Add(o with { Output = o.Output with { Result = result }, Lines = items.Select(r => r.DisplayText).ToList(), Tokens = items.Select(r => r.Tokens).ToList() });
        }
        _lastOutputs = synced;
    }
}
