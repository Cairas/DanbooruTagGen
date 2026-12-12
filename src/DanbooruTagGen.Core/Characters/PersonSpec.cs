namespace DanbooruTagGen.Core.Characters;

/// <summary>문장에 꼭 들어가야 하는 특징 하나(영어).</summary>
public sealed record PersonTrait(TraitKind Kind, string En);

/// <summary>만들 사람 하나. 문장은 <paramref name="Head"/>("a Russian female knight")로 시작한다 — 성별과 인종은 여기 들어 있다.</summary>
public sealed record PersonSpec(string Head, IReadOnlyList<PersonTrait> Traits, PersonSex Sex)
{
    /// <summary>문장 머리: 인종 + 역할(없으면 woman / man) + 나이대. 역할에 성별이 없으면 붙인다.</summary>
    /// <param name="age">"early twenties". 없으면 나이를 말하지 않는다.</param>
    public static string MakeHead(PersonSex sex, string? ethnicity, string? role, string? age = null)
    {
        var body = (role ?? "").Trim().TrimEnd('.');
        foreach (var article in new[] { "a ", "an ", "the " })
            if (body.StartsWith(article, StringComparison.OrdinalIgnoreCase)) { body = body[article.Length..].Trim(); break; }
        bool male = sex == PersonSex.Male;
        if (body.Length == 0) body = male ? "man" : "woman";
        else if (!body.Split(' ', '-').Any(w => GenderWords.Contains(w.ToLowerInvariant()))) body = (male ? "male " : "female ") + body;
        if (ethnicity is { Length: > 0 } && !body.Contains(ethnicity, StringComparison.OrdinalIgnoreCase)) body = ethnicity.Trim() + " " + body;
        // 글자는 모음이지만 "유"로 소리 나는 말(Ukrainian · Eurasian)은 a
        bool an = "aeiouAEIOU".Contains(body[0]) && !new[] { "uk", "eu", "uni" }.Any(p => body.StartsWith(p, StringComparison.OrdinalIgnoreCase));
        return (an ? "an " : "a ") + body + (age is { Length: > 0 } ? $" in {(male ? "his" : "her")} {age}" : "");
    }

    private static readonly HashSet<string> GenderWords = new(StringComparer.Ordinal)
        { "woman", "man", "female", "male", "lady", "gentleman", "witch", "queen", "king", "priestess", "goddess", "empress", "emperor", "princess", "prince", "sorceress", "enchantress", "nun", "monk", "duchess", "duke", "swordswoman", "swordsman", "huntress", "heroine", "actress", "waitress", "maid", "businesswoman", "businessman", "noblewoman", "nobleman", "mother", "father", "wife", "husband", "bride", "groom", "elfess", "succubus", "incubus" };

    /// <summary>모델이 두 번 다 틀렸을 때 앱이 특징을 이어 붙인 문장.</summary>
    public string Plain()
    {
        var items = Merged(Traits.Where(t => t.Kind is not (TraitKind.Outfit or TraitKind.Accessory or TraitKind.Extra)).ToList());
        var text = Head + (items.Count > 0 ? " with " + Join(items) : "");
        var worn = Traits.Where(t => t.Kind is TraitKind.Outfit or TraitKind.Accessory).Select(t => t.En).ToList();
        if (worn.Count > 0) text += ", wearing " + Join(worn);
        foreach (var extra in Traits.Where(t => t.Kind == TraitKind.Extra)) text += ", " + extra.En;
        return text;
    }

    /// <summary>특징들의 영어. 머리 길이와 색은 하나로 합친다("red hair" + "long hair" → "long red hair") — 따로 주면 모델이 길이를 빠뜨린다.</summary>
    public static List<string> Merged(IReadOnlyList<PersonTrait> traits)
    {
        var items = traits.Select(t => t.En).ToList();
        var length = traits.Where(t => t.Kind == TraitKind.HairLength && t.En.EndsWith(" hair", StringComparison.Ordinal)).ToList();
        var color = traits.Where(t => t.Kind == TraitKind.HairColor && t.En.Split(' ').Contains("hair")).ToList();
        if (length.Count == 1 && (color.Count == 1 || color.Count > 1 && color.All(c => c.En.EndsWith(" hair", StringComparison.Ordinal))))
        {
            items.Remove(length[0].En);
            foreach (var c in color) items.Remove(c.En);
            // 색이 하나면 "black hair fading to red tips"처럼 뒤에 말이 더 있을 수 있어 앞에 길이만 붙인다
            items.Insert(0, length[0].En[..^"hair".Length] + (color.Count == 1 ? color[0].En : string.Join(" and ", color.Select(c => c.En[..^" hair".Length])) + " hair"));
        }
        return items;
    }

    private static string Join(IReadOnlyList<string> items) =>
        items.Count <= 1 ? string.Concat(items) : string.Join(", ", items.Take(items.Count - 1)) + " and " + items[^1];
}
