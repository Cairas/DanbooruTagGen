using System.Collections.ObjectModel;
using System.Globalization;
using DanbooruTagGen.Core.Models;

namespace DanbooruTagGen.Core.Workbench.Reading;

/// <summary>문장 분석이 레시피에 넣은 문장 하나. <see cref="ImageId"/>가 null이면 전제, 아니면 그 이미지의 장면 문장.
/// <see cref="Text"/>는 넣은 문자열 그대로(<c>"(문장:1.7)"</c>) — 다시 돌릴 때 사용자가 고쳤는지를 이것과 같은지로 본다.</summary>
public sealed record AutoSentence(string? ImageId, string Text, string Ko);

/// <summary>넣을 것. <see cref="Premises"/>가 비어 있으면 전제는 건드리지 않는다("전제 빼고 넣기").
/// <see cref="Lines"/>는 이미지 Id → 장면 문장, <see cref="DisableImageIds"/>는 끌 카드의 이미지(이야기 쪽).</summary>
public sealed record SentencePlan(IReadOnlyList<PremiseCandidate> Premises, IReadOnlyDictionary<string, SceneLine> Lines, IReadOnlySet<string> DisableImageIds);

public sealed record SentenceApplyResult(int PremisesPlaced, int LinesPlaced, int LinesKeptByUser, int CardsDisabled);

/// <summary>전제와 장면 문장을 레시피에 넣는다. 전제가 하나면 첫 고정 슬롯 맨 앞(없으면 고정 슬롯을 만든다),
/// 여럿이면 줄마다 하나를 뽑는 "전제" 칸(고정 슬롯 바로 앞)에. 장면 문장은 그 이미지에 연결된 카드 맨 앞.
/// 다시 돌릴 때 사용자가 고친 문장은 건드리지 않는다.</summary>
public static class SentenceAssembler
{
    public const double PremiseWeight = 1.3;
    public const double SceneWeight = 1.7;
    public const string PremiseLabel = "전제";
    private const string FixedLabel = "고정";

    public static string Weighted(string text, double weight) => $"({text}:{weight.ToString(CultureInfo.InvariantCulture)})";

    public static SentenceApplyResult Apply(Recipe recipe, WorkbenchMeta meta, SentencePlan plan)
    {
        int premises = PlacePremises(recipe, meta, plan.Premises);
        var (placed, kept) = PlaceLines(recipe, meta, plan.Lines);
        int disabled = 0;
        foreach (var imageId in plan.DisableImageIds)
            foreach (var (group, key) in Cards(recipe, meta, imageId))
                if (group.Weight > 0)
                {
                    SceneGroups.Disable(group, key, meta);
                    disabled++;
                }
        return new SentenceApplyResult(premises, placed, kept, disabled);
    }

    /// <summary>사용자가 확인 창에서 직접 고른 전제들이라, 지난번 전제가 기록 그대로 남아 있으면 걷어 내고 그 자리에 넣는다
    /// (고친 것은 기록과 달라 남는다). 여럿이 한 줄에 다 나오면 안 되므로 여럿일 때는 줄마다 하나를 뽑는 칸에만 넣는다.</summary>
    private static int PlacePremises(Recipe recipe, WorkbenchMeta meta, IReadOnlyList<PremiseCandidate> premises)
    {
        var texts = premises.Where(p => p.En.Length > 0)
            .Select(p => new AutoSentence(null, Weighted(p.En, PremiseWeight), p.Ko))
            .DistinctBy(p => p.Text, StringComparer.Ordinal).ToList();
        if (texts.Count == 0) return 0;

        var old = meta.AutoSentences.Where(a => a.ImageId is null).Select(a => a.Text).ToHashSet(StringComparer.Ordinal);
        var lists = TagLists(recipe).ToList();
        var holder = lists.FirstOrDefault(l => l.Tags.Any(old.Contains));
        int at = holder.Tags is null ? 0 : holder.Tags.ToList().FindIndex(old.Contains);
        foreach (var (_, tags) in lists)
            for (int i = tags.Count - 1; i >= 0; i--)
                if (old.Contains(tags[i])) tags.RemoveAt(i);

        ObservableCollection<string> target;
        if (texts.Count == 1 && holder.Tags is not null) target = holder.Tags;
        else if (texts.Count > 1 && holder.Slot is RandomPoolSlot pool) target = pool.Tags;
        else
        {
            at = 0;
            target = texts.Count > 1 ? PremiseSlot(recipe).Tags : FirstFixed(recipe).Tags;
        }
        foreach (var t in texts)
            if (!lists.Any(l => l.Tags.Contains(t.Text))) target.Insert(Math.Min(at++, target.Count), t.Text);

        meta.AutoSentences.RemoveAll(a => a.ImageId is null);
        meta.AutoSentences.AddRange(texts);
        return texts.Count;
    }

    /// <summary>줄마다 전제 하나를 뽑는 칸. 이미 있으면(이름으로) 그것을, 없으면 첫 고정 슬롯 바로 앞에 만든다 — 프롬프트 맨 앞에 오게.</summary>
    internal static RandomPoolSlot PremiseSlot(Recipe recipe)
    {
        if (recipe.Slots.OfType<RandomPoolSlot>().FirstOrDefault(s => s.Label == PremiseLabel) is { } existing) return existing;
        var slot = new RandomPoolSlot { Label = PremiseLabel, MinCount = 1, MaxCount = 1, ChancePercent = 100 };
        int fixedAt = recipe.Slots.FindIndex(s => s is FixedSlot);
        recipe.Slots.Insert(fixedAt < 0 ? 0 : fixedAt, slot);
        return slot;
    }

    internal static FixedSlot FirstFixed(Recipe recipe)
    {
        if (recipe.Slots.OfType<FixedSlot>().FirstOrDefault() is { } existing) return existing;
        var slot = new FixedSlot { Label = FixedLabel };
        recipe.Slots.Insert(0, slot);
        return slot;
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

    private static IEnumerable<(Slot Slot, ObservableCollection<string> Tags)> TagLists(Recipe recipe)
    {
        foreach (var slot in recipe.Slots)
            switch (slot)
            {
                case FixedSlot f: yield return (f, f.Tags); break;
                case RandomPoolSlot r: yield return (r, r.Tags); break;
                case AlternativeSlot a:
                    foreach (var g in a.Groups) yield return (a, g.Tags);
                    break;
            }
    }
}
