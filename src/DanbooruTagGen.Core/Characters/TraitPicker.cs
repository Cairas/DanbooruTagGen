namespace DanbooruTagGen.Core.Characters;

/// <summary>자료에서 나온 특징 하나. <paramref name="On"/>은 처음에 켜 둘지.</summary>
public sealed record PickedTrait(TraitKind Kind, string Tag, double? Share, bool On);

/// <param name="Unsure">1등이 뚜렷하지 않은 종류("갈림") — 1등을 켜 두고 사용자에게 알린다.</param>
public sealed record TraitPick(IReadOnlyList<PickedTrait> Traits, IReadOnlySet<TraitKind> Unsure);

/// <summary>캐릭터의 태그들에서 인물에 쓸 특징을 고른다(설계 2026-12-12). 값은 예시 캐릭터 11명으로 맞췄다.</summary>
public static class TraitPicker
{
    /// <summary>이보다 드문 것은 다른 사람이나 다른 차림의 것으로 보고 보이지도 않는다.</summary>
    private const double Shown = 0.15;
    /// <summary>머리 모양처럼 여럿일 수 있는 종류에서 켜 둘 비율.</summary>
    private const double Common = 0.35;
    /// <summary>2등이 1등의 이만큼이면 갈림.</summary>
    private const double Close = 0.7;

    private static readonly (string Generic, string[] Specific)[] Generics =
    {
        ("braid", ["braid", "braids", "braided"]), ("ponytail", ["ponytail"]), ("twintails", ["twintails"]), ("hair_bun", ["bun"]),
        ("drill_hair", ["drills"]), ("animal_ears", ["ears"]), ("tail", ["tail", "tails"]), ("horns", ["horns", "horn"]), ("wings", ["wings"]),
        ("mole", ["mole"]), ("scar", ["scar"]), ("scar_on_face", ["eye", "cheek", "nose"]), ("facial_mark", ["forehead", "facial", "whisker"]), ("tattoo", ["tattoo"]), ("facial_hair", ["beard", "mustache", "stubble", "goatee"]),
        ("muscular", ["muscular"]), ("toned", ["toned"]), ("colored_skin", ["skin"]), ("colored_sclera", ["sclera"]), ("symbol-shaped_pupils", ["pupils"]), ("eyelashes", ["eyelashes"]), ("eyeshadow", ["eyeshadow"]),
    };

    public static TraitPick Pick(CharacterEntry entry, Func<string, string?> slotOf, PersonSex sex)
    {
        var all = entry.Traits.Where(t => t.Share is null or >= Shown)
            .Select(t => (t.Tag, t.Share, Kind: TraitKinds.KindOf(t.Tag, slotOf(t.Tag))))
            .Where(t => t.Kind is not null && !(TraitKinds.IsBreastSize(t.Tag) && sex != PersonSex.Female))
            .OrderByDescending(t => t.Share ?? 0).ToList();
        var on = new HashSet<string>(StringComparer.Ordinal);
        var dropped = new HashSet<string>(StringComparer.Ordinal);
        var unsure = new HashSet<TraitKind>();

        foreach (var group in all.GroupBy(t => t.Kind!.Value))
        {
            var kind = group.Key;
            var items = group.Select(t => (t.Tag, t.Share)).ToList();
            switch (kind)
            {
                case TraitKind.HairColor: One(kind, items, TwoHairColors(entry, items)); break;
                case TraitKind.EyeColor: One(kind, items, entry.Traits.Any(t => t.Tag == "heterochromia" && t.Share is null or >= Common)); break;
                case TraitKind.HairLength: Length(items); break;
                case TraitKind.Skin:
                    DropGeneric(items);
                    if (items.Count > 0 && items[0].Share is null or >= Common) on.Add(items[0].Tag);
                    break;
                case TraitKind.Outfit: Several(items, 5); break;
                case TraitKind.Body:
                    if (items.FirstOrDefault(i => TraitKinds.IsBreastSize(i.Tag)).Tag is { } size) on.Add(size);
                    items.RemoveAll(i => TraitKinds.IsBreastSize(i.Tag));
                    Several(items, 2);
                    break;
                default: Several(items, kind == TraitKind.Species ? 4 : 3); break;
            }
        }
        var traits = all.Where(t => !dropped.Contains(t.Tag)).OrderBy(t => t.Kind).ThenByDescending(t => on.Contains(t.Tag))
            .Select(t => new PickedTrait(t.Kind!.Value, t.Tag, t.Share, on.Contains(t.Tag))).ToList();
        return new TraitPick(traits, unsure);

        void One(TraitKind kind, List<(string Tag, double? Share)> items, bool two)
        {
            on.Add(items[0].Tag);
            if (items.Count == 1) return;
            if (two) { on.Add(items[1].Tag); return; }
            if (items[1].Share is not { } second || second >= Close * items[0].Share) unsure.Add(kind);
        }

        // "아주 긴"은 "긴"과 늘 함께 달린다
        void Length(List<(string Tag, double? Share)> items)
        {
            var longHair = items.FirstOrDefault(i => i.Tag == "long_hair");
            var longer = items.FirstOrDefault(i => i.Tag is "very_long_hair" or "absurdly_long_hair");
            if (longHair.Tag is not null && longer.Tag is not null)
            {
                bool useLonger = longer.Share is null || longer.Share >= 0.5 * longHair.Share;
                var gone = useLonger ? longHair : longer;
                items.Remove(gone);
                dropped.Add(gone.Tag);
                if (useLonger) { items.Remove(longer); items.Insert(0, (longer.Tag, longHair.Share)); }
                items.Sort((a, b) => (b.Share ?? 0).CompareTo(a.Share ?? 0));
            }
            One(TraitKind.HairLength, items, false);
        }

        void Several(List<(string Tag, double? Share)> items, int max)
        {
            DropGeneric(items);
            foreach (var (tag, _) in items.Where(i => i.Share is null or >= Common).Take(max)) on.Add(tag);
        }

        // 넓은 말(braid)은 자세한 말(braided_ponytail)이 있으면 뺀다. 자세한 말은 넓은 말의 절반만 되어도 켠다.
        void DropGeneric(List<(string Tag, double? Share)> items)
        {
            // 옷: 흰 셔츠가 있으면 그냥 셔츠는 뺀다
            foreach (var plain in items.Where(i => TraitKinds.KindOf(i.Tag, slotOf(i.Tag)) == TraitKind.Outfit).ToList())
                if (items.Any(i => i.Tag.EndsWith("_" + plain.Tag, StringComparison.Ordinal) && (i.Share is null || i.Share >= 0.5 * plain.Share)))
                {
                    items.Remove(plain);
                    dropped.Add(plain.Tag);
                }
            foreach (var (generic, specific) in Generics)
            {
                int at = items.FindIndex(i => i.Tag == generic);
                if (at < 0) continue;
                int better = items.FindIndex(i => i.Tag != generic && i.Tag.Split('_', '-').Any(specific.Contains) && (i.Share is null || i.Share >= 0.5 * items[at].Share));
                if (better < 0) continue;
                items[better] = (items[better].Tag, items[at].Share ?? items[better].Share);
                dropped.Add(generic);
                items.RemoveAt(at);
            }
        }
    }

    private static bool TwoHairColors(CharacterEntry entry, List<(string Tag, double? Share)> items) =>
        items.Count > 1 && entry.Traits.Any(t => TraitKinds.TwoColorHair.Contains(t.Tag) && (t.Share is null || t.Share >= 0.5 * items[0].Share));
}
