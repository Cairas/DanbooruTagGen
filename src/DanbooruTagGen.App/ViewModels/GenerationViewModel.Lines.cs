using System.Windows;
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

    /// <summary>한 줄이 바뀐 뒤: 미리보기 글 · 생성 카드의 미리보기 칸 · 잠근 줄 수 · 넘는 줄 수를 맞춘다(목록은 다시 만들지 않는다 — 스크롤이 튄다).</summary>
    private void AfterLineChange(ResultLineItem item)
    {
        SyncOutputs();
        RefreshPreviewPanel();
        PreviewText = string.Join("\n", _allResults.Select(i => i.DisplayText));
        RefreshLockedCount();
        RefreshResultCount(ResultLines);
        if (ReferenceEquals(SelectedResultLine, item)) SelectedOriginText = BuildOriginText(item);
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
