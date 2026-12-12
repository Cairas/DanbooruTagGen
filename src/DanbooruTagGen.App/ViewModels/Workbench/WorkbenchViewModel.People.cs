using DanbooruTagGen.App.ViewModels.Characters;
using DanbooruTagGen.App.Views.Workbench;
using DanbooruTagGen.Core.Models;
using DanbooruTagGen.Core.Workbench.Reading;
using DanbooruTagGen.Core.Workbench.Writing;

namespace DanbooruTagGen.App.ViewModels.Workbench;

/// <summary>캐릭터 만들기 탭과 변주 축을 잇는다(사용자 요청 2026-12-13).</summary>
public sealed partial class WorkbenchViewModel
{
    private sealed record PeopleTarget(RandomPoolSlot? Axis, string Text);

    internal void MakePeopleFor(string axisLabel) => _main.ShowCharacters(axisLabel);

    /// <summary>만든 인물들을 고른 변주 축에 넣는다(글자 그대로 — 이름의 <c>\(</c>를 지킨다). 되돌리기는 한 번. 취소하면 null.</summary>
    internal CharacterSaved? AddPeople(IReadOnlyList<string> lines, string? preferred, string newAxisLabel)
    {
        if (IsAnalyzing) return new CharacterSaved("작업대가 분석 중입니다 — 끝난 뒤에 넣어 주세요. 문장은 그대로 있습니다.", null, Kept: false);

        var targets = Document.Recipe.Slots.OfType<RandomPoolSlot>().Where(s => s.Label != SentenceAssembler.PremiseLabel)
            .Select(s => new PeopleTarget(s, $"변주 축 — {NameOr(s.Label, "(이름 없음)")}")).ToList();
        var fresh = new PeopleTarget(null, "새 변주 축 (줄마다 한 명)");
        var first = preferred is null ? null : targets.FirstOrDefault(t => t.Axis!.Label == preferred);
        if (first is not null) targets.Remove(first);
        targets.Insert(0, fresh);
        if (first is not null) targets.Insert(0, first);

        var title = $"'{NameOr(Document.Recipe.Name, "새 컨셉")}'의 어디에 넣을까요?";
        if (ListPickerWindow.Pick(OwnerWindow, targets, t => t.Text, title, "넣기") is not { } target) return null;
        return PlacePeople(target.Axis, lines, newAxisLabel);
    }

    internal CharacterSaved PlacePeople(RandomPoolSlot? axis, IReadOnlyList<string> lines, string newAxisLabel)
    {
        if (axis is null)
        {
            axis = new RandomPoolSlot { Label = UniqueSlotLabel(SentenceInsert.AxisLabelOf(newAxisLabel)), MinCount = 1, MaxCount = 1, ChancePercent = 100 };
            Document.Recipe.Slots.Add(axis);
        }
        var added = lines.Where(l => l.Length > 0 && !axis.Tags.Contains(l)).Distinct(StringComparer.Ordinal).ToList();
        if (added.Count == 0) return new CharacterSaved($"작업대의 '{axis.Label}' 축에 이미 있는 줄이라 넣은 것이 없습니다.", null);
        foreach (var line in added)
        {
            axis.Tags.Add(line);
            Document.Meta.Pin(line);
        }
        Commit("인물 넣기");
        int skipped = lines.Count - added.Count;
        StatusText = $"'{axis.Label}' 축에 인물 {added.Count}명을 넣었습니다 — Ctrl+Z로 되돌립니다.";
        return new CharacterSaved($"작업대 '{NameOr(Document.Recipe.Name, "새 컨셉")}'의 '{axis.Label}' 축에 {added.Count}명을 넣었습니다" +
                                  (skipped > 0 ? $" — {skipped}명은 이미 있어 건너뜀" : "") + ". 저장은 작업대에서 하고(Ctrl+S), 되돌리기도 작업대의 Ctrl+Z입니다.", null);
    }
}
