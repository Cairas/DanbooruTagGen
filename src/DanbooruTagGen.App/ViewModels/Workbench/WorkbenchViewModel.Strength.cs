using CommunityToolkit.Mvvm.Input;
using DanbooruTagGen.App.Views.Workbench;
using DanbooruTagGen.Core.Models;
using DanbooruTagGen.Core.Workbench;
using DanbooruTagGen.Core.Workbench.Reading;
using DanbooruTagGen.Core.Workbench.Writing;

namespace DanbooruTagGen.App.ViewModels.Workbench;

/// <summary>세기를 한 번에 바꿀 줄 하나: 장면 카드 한 장이거나(<see cref="Raw"/> null — 그 카드의 문장 전부) 고정 슬롯의 문장 하나.
/// <see cref="Owner"/>는 카드 · 슬롯 자체 — 번호가 밀려도 고른 것이 다른 카드로 옮겨 가지 않게.</summary>
public sealed record StrengthRow(string Text, string Tip, TagLocation At, object Owner, string? Raw);

/// <summary>장면 묶음 · 고정의 [세기 한 번에] 칸(사용자 요청 2026-12-13). 변주 축은 축 줄과 표에 따로 있다.</summary>
public sealed class StrengthPanelViewModel(WorkbenchViewModel owner, string place, string unit, IReadOnlyList<StrengthRow> rows)
{
    public IReadOnlyList<StrengthRow> Rows => rows;
    public string Unit => unit;

    public bool WithTags
    {
        get => owner.StrengthWithTags;
        set => owner.StrengthWithTags = value;
    }

    internal IReadOnlyList<int> PickedIndices =>
        Enumerable.Range(0, rows.Count).Where(i => owner.IsPickedForStrength(rows[i])).ToList();

    internal void RememberPicked(IReadOnlyList<int> picked)
    {
        var set = picked.ToHashSet();
        for (int i = 0; i < rows.Count; i++) owner.PickForStrength(rows[i], set.Contains(i));
    }

    internal void Change(IReadOnlyList<int>? picked, StrengthChange change, double value) =>
        owner.ChangeBoardStrength(place, picked is null ? rows : picked.Where(i => i < rows.Count).Select(i => rows[i]).ToList(), change, value, whole: picked is null);
}

public sealed partial class WorkbenchViewModel
{
    private readonly Dictionary<int, bool> _strengthOpenBySlot = new();
    private readonly HashSet<(object Owner, string? Raw)> _pickedForStrength = new();
    private bool _strengthWithTags;

    internal bool IsStrengthOpen(int slotIndex) => _strengthOpenBySlot.GetValueOrDefault(slotIndex);
    internal void RememberStrengthOpen(int slotIndex, bool value) => _strengthOpenBySlot[slotIndex] = value;

    internal bool IsPickedForStrength(StrengthRow row) => _pickedForStrength.Contains((row.Owner, row.Raw));

    internal void PickForStrength(StrengthRow row, bool picked)
    {
        if (picked) _pickedForStrength.Add((row.Owner, row.Raw));
        else _pickedForStrength.Remove((row.Owner, row.Raw));
    }

    /// <summary>[태그도 같이]: 기본은 문장만 — 카드와 고정 줄에는 세기를 줄 생각이 없는 태그가 많다.</summary>
    internal bool StrengthWithTags
    {
        get => _strengthWithTags;
        set
        {
            if (_strengthWithTags == value) return;
            _strengthWithTags = value;
            Rebuild();
        }
    }

    // ── 고정 ──

    private bool _isFixedStrengthOpen;

    /// <summary>고정 칸의 [세기 한 번에]를 열었는가(화면 상태).</summary>
    public bool IsFixedStrengthOpen
    {
        get => _isFixedStrengthOpen;
        set
        {
            if (!SetProperty(ref _isFixedStrengthOpen, value)) return;
            OnPropertyChanged(nameof(FixedStrength));
        }
    }

    public StrengthPanelViewModel? FixedStrength
    {
        get
        {
            if (!IsFixedStrengthOpen) return null;
            var rows = new List<StrengthRow>();
            for (int i = 0; i < Document.Recipe.Slots.Count; i++)
                if (Document.Recipe.Slots[i] is FixedSlot slot)
                    foreach (int t in BulkStrength.Targets(slot.Tags, StrengthWithTags))
                        rows.Add(new StrengthRow($"[{StrengthOf(slot.Tags[t])}]  {slot.Label}  ·  {BulkStrength.TextOf(slot.Tags[t])}", slot.Tags[t], new TagLocation(i), slot, slot.Tags[t]));
            return new StrengthPanelViewModel(this, "고정", "개", rows);
        }
    }

    // ── 장면 묶음 ──

    internal StrengthPanelViewModel? BundleStrength(int slotIndex)
    {
        if (Document.Recipe.Slots.ElementAtOrDefault(slotIndex) is not AlternativeSlot bundle) return null;
        var rows = bundle.Groups.Select((card, g) =>
        {
            var raws = BulkStrength.Targets(card.Tags, StrengthWithTags).Select(t => card.Tags[t]).ToList();
            var what = raws.Count == 0 ? (StrengthWithTags ? "비어 있음" : "문장 없음")
                : $"{(StrengthWithTags ? "문장 · 태그" : "문장")} {raws.Count}개 [{string.Join(", ", raws.Select(StrengthOf).Distinct())}]";
            return new StrengthRow($"{NameOr(card.Label, "(이름 없음)")}{(card.Weight > 0 ? "" : " (꺼짐)")}  ·  {what}", string.Join("\n", raws), new TagLocation(slotIndex, g), card, null);
        }).ToList();
        return new StrengthPanelViewModel(this, $"'{NameOr(bundle.Label, "장면 묶음")}'", "장", rows);
    }

    private static string StrengthOf(string raw) => BulkStrength.Of(raw) is { } w ? SentenceStrength.Format(w) : "묶음";

    /// <summary>여러 카드 · 고정 줄의 세기를 한 번에(되돌리기 한 번). 장면 카드 전체(<paramref name="whole"/>)의 문장을 한 값으로 맞추면
    /// 그 값을 새로 넣는 장면 문장의 세기로 기억한다.</summary>
    internal void ChangeBoardStrength(string place, IReadOnlyList<StrengthRow> rows, StrengthChange change, double value, bool whole = false)
    {
        var plans = new List<StrengthPlan>();
        var sentenceWeights = new HashSet<double>();
        var changed = new HashSet<string>(StringComparer.Ordinal);   // 자동 배치 기록은 끝에 한 번만 훑어 뺀다(카드 수백 장이면 기록이 수천 개다)
        foreach (var at in rows.GroupBy(r => r.At))
        {
            if (RecipeEdits.TagsAt(Document.Recipe, at.Key) is not { } tags) continue;
            var wanted = at.Any(r => r.Raw is null) ? null : at.Select(r => r.Raw!).ToHashSet(StringComparer.Ordinal);
            var raws = tags.ToList();
            var plan = BulkStrength.Plan(raws, BulkStrength.Targets(raws, StrengthWithTags).Where(i => wanted is null || wanted.Contains(raws[i])).ToList(), change, value);
            plans.Add(plan);
            BulkStrength.Apply(tags, plan.Edits);
            foreach (var edit in plan.Edits)
            {
                if (at.First().Owner is AlternativeGroup && SentenceStrength.Of(edit.New) is { } weight) sentenceWeights.Add(Math.Round(weight, 2));
                Document.Meta.Pin(edit.New);
                changed.Add(edit.Old);
                if (_selected is { } chip && chip.Location == at.Key && chip.Raw == edit.Old) _selected = (chip.Column, chip.Location, edit.New);
                if (wanted is not null && _pickedForStrength.Remove((at.First().Owner, edit.Old))) _pickedForStrength.Add((at.First().Owner, edit.New));
            }
        }
        Document.Meta.AutoPlaced.RemoveAll(a => changed.Contains(a.Tag));
        var total = BulkStrength.Sum(plans);
        var report = $"{place}: {BulkStrength.Report(total)}";
        if (total.Edits.Count == 0) { StatusText = report; return; }
        Commit("세기 한 번에");
        var remembered = "";
        if (whole && sentenceWeights.Count == 1 && sentenceWeights.First() is var w && w >= SentenceStrength.Min && w <= SentenceStrength.Max)
        {
            _main.SceneSentenceWeight = w;
            remembered = $" 다음에 넣는 장면 문장도 세기 {SentenceStrength.Format(w)}로 넣습니다.";
        }
        StatusText = report + " — Ctrl+Z로 되돌립니다." + remembered;
    }

    // ── 그림 문장(설계 2026-12-23) ──

    internal const string NoPictureSentences = "그림에서 나온 장면 문장이 없습니다 — [문장 분석]으로 넣은 문장만 여기서 바꿉니다.";

    /// <summary>도구줄의 [그림 문장 세기…]: 문장 분석으로 넣은 장면 문장만 모든 묶음에서 한 값으로. 없으면 알리기만.</summary>
    [RelayCommand]
    private void ChangePictureStrength()
    {
        if (!IsIdle) return;
        var weights = SentenceAssembler.PictureWeights(Document.Recipe, Document.Meta);
        if (weights.Count == 0) { StatusText = NoPictureSentences; return; }
        if (PictureStrengthDialog.Ask(OwnerWindow, weights) is { } weight) SetPictureStrength(weight);
    }

    /// <summary>그림 문장 모두의 세기를 한 값으로(되돌리기 한 번). 그 값은 다음에 넣는 장면 문장의 세기로도 기억한다. 바꾼 수.</summary>
    internal int SetPictureStrength(double weight)
    {
        var changed = SentenceAssembler.SetPictureWeight(Document.Recipe, Document.Meta, weight);
        weight = Math.Clamp(Math.Round(weight, 2), SentenceStrength.Min, SentenceStrength.Max);
        _main.SceneSentenceWeight = weight;
        var w = SentenceStrength.Format(weight);
        if (changed.Count == 0)
        {
            StatusText = $"그림 문장이 이미 모두 세기 {w}입니다. 다음에 넣는 장면 문장도 이 세기로 넣습니다.";
            return 0;
        }
        foreach (var raw in changed) Document.Meta.Pin(raw);   // 칩 세기 · [세기 한 번에]와 같이 — 사람이 손댄 문장
        Commit("그림 문장 세기");
        StatusText = $"그림 문장 {changed.Count}개의 세기를 {w}로 바꿨습니다 — Ctrl+Z로 되돌립니다. 다음에 넣는 장면 문장도 이 세기로 넣습니다.";
        return changed.Count;
    }
}
