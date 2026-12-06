using System.Collections.ObjectModel;
using System.Globalization;
using DanbooruTagGen.Core.Models;

namespace DanbooruTagGen.Core.Workbench.Reading;

/// <summary>문장 분석이 레시피에 넣은 문장 하나. <see cref="ImageId"/>가 null이면 전제, 아니면 그 이미지의 장면 문장.
/// <see cref="Text"/>는 넣은 문자열 그대로(<c>"(문장:1.7)"</c>) — 다시 돌릴 때 사용자가 고쳤는지를 이것과 같은지로 본다.</summary>
public sealed record AutoSentence(string? ImageId, string Text, string Ko);

/// <summary>넣을 것. <see cref="Premise"/>가 null이면 전제는 건드리지 않는다("전제 빼고 넣기").
/// <see cref="Lines"/>는 이미지 Id → 장면 문장, <see cref="DisableImageIds"/>는 끌 카드의 이미지(이야기 쪽).</summary>
public sealed record SentencePlan(PremiseCandidate? Premise, IReadOnlyDictionary<string, SceneLine> Lines, IReadOnlySet<string> DisableImageIds);

public sealed record SentenceApplyResult(bool PremisePlaced, int LinesPlaced, int LinesKeptByUser, int CardsDisabled);

/// <summary>전제와 장면 문장을 레시피에 넣는다. 전제는 첫 고정 슬롯 맨 앞(없으면 고정 슬롯을 만든다),
/// 장면 문장은 그 이미지에 연결된 카드 맨 앞. 다시 돌릴 때 사용자가 고친 장면 문장은 건드리지 않는다.</summary>
public static class SentenceAssembler
{
    public const double PremiseWeight = 1.3;
    public const double SceneWeight = 1.7;
    private const string FixedLabel = "고정";

    public static string Weighted(string text, double weight) => $"({text}:{weight.ToString(CultureInfo.InvariantCulture)})";

    public static SentenceApplyResult Apply(Recipe recipe, WorkbenchMeta meta, SentencePlan plan)
    {
        bool premisePlaced = plan.Premise is { En.Length: > 0 } premise && PlacePremise(recipe, meta, premise);
        var (placed, kept) = PlaceLines(recipe, meta, plan.Lines);
        int disabled = 0;
        foreach (var imageId in plan.DisableImageIds)
            foreach (var (group, key) in Cards(recipe, meta, imageId))
                if (group.Weight > 0)
                {
                    SceneGroups.Disable(group, key, meta);
                    disabled++;
                }
        return new SentenceApplyResult(premisePlaced, placed, kept, disabled);
    }

    /// <summary>사용자가 확인 창에서 직접 고른 전제라 기록한 문자열이 어디에 있든 그 자리에서 바꾼다. 없으면 맨 앞에 넣는다.</summary>
    private static bool PlacePremise(Recipe recipe, WorkbenchMeta meta, PremiseCandidate premise)
    {
        var text = Weighted(premise.En, PremiseWeight);
        var old = meta.AutoSentences.FirstOrDefault(a => a.ImageId is null);
        var lists = TagLists(recipe).ToList();
        var holder = old is null ? null : lists.FirstOrDefault(l => l.Contains(old.Text));
        if (holder is not null) holder[holder.IndexOf(old!.Text)] = text;
        else if (!lists.Any(l => l.Contains(text)))
        {
            var target = recipe.Slots.OfType<FixedSlot>().FirstOrDefault();
            if (target is null) recipe.Slots.Insert(0, target = new FixedSlot { Label = FixedLabel });
            target.Tags.Insert(0, text);
        }
        meta.AutoSentences.RemoveAll(a => a.ImageId is null);
        meta.AutoSentences.Add(new AutoSentence(null, text, premise.Ko));
        return true;
    }

    private static (int Placed, int Kept) PlaceLines(Recipe recipe, WorkbenchMeta meta, IReadOnlyDictionary<string, SceneLine> lines)
    {
        int placed = 0, kept = 0;
        var filled = new HashSet<AlternativeGroup>(ReferenceEqualityComparer.Instance);
        foreach (var (imageId, line) in lines.OrderBy(l => meta.Images.FindIndex(i => i.Id == l.Key)))   // 작업대 순서대로
        {
            if (!line.NudeOrSex || line.En.Length == 0) continue;
            var text = Weighted(line.En, SceneWeight);
            var old = meta.AutoSentences.FirstOrDefault(a => a.ImageId == imageId);
            foreach (var (card, _) in Cards(recipe, meta, imageId))
            {
                if (!filled.Add(card)) continue;   // 한 카드에 이미지가 여럿 연결돼 있으면 문장은 하나만(같이 나오므로)
                if (old is not null)
                {
                    int at = card.Tags.IndexOf(old.Text);
                    if (at < 0) { kept++; continue; }   // 사용자가 고치거나 지웠다 — 그대로 둔다
                    card.Tags[at] = text;
                }
                else if (!card.Tags.Contains(text)) card.Tags.Insert(0, text);
                meta.AutoSentences.RemoveAll(a => a.ImageId == imageId);
                meta.AutoSentences.Add(new AutoSentence(imageId, text, line.Ko));
                placed++;
            }
        }
        return (placed, kept);
    }

    /// <summary>이미지에 연결된 카드와 그 카드의 끄기 키(대안 순번/그룹 인덱스). 연결을 못 찾으면 없다.</summary>
    private static IEnumerable<(AlternativeGroup Group, string Key)> Cards(Recipe recipe, WorkbenchMeta meta, string imageId)
    {
        var alts = recipe.Slots.OfType<AlternativeSlot>().ToList();
        foreach (var link in meta.SceneLinks.Where(l => l.ImageId == imageId))
        {
            if (SceneLinks.Resolve(recipe, link) is not { } group) continue;
            int index = alts[link.AltOrdinal].Groups.IndexOf(group);
            yield return (group, SceneGroups.Key(link.AltOrdinal, index));
        }
    }

    private static IEnumerable<ObservableCollection<string>> TagLists(Recipe recipe)
    {
        foreach (var slot in recipe.Slots)
            switch (slot)
            {
                case FixedSlot f: yield return f.Tags; break;
                case RandomPoolSlot r: yield return r.Tags; break;
                case AlternativeSlot a:
                    foreach (var g in a.Groups) yield return g.Tags;
                    break;
            }
    }
}
