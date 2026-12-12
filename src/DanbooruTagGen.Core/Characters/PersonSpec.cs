namespace DanbooruTagGen.Core.Characters;

/// <summary>문장에 꼭 들어가야 하는 특징 하나(영어).</summary>
public sealed record PersonTrait(TraitKind Kind, string En);

/// <summary>만들 사람 하나. 문장은 <paramref name="Head"/>("a Russian female knight")로 시작한다 — 성별과 인종은 여기 들어 있다.</summary>
public sealed record PersonSpec(string Head, IReadOnlyList<PersonTrait> Traits, PersonSex Sex)
{
    /// <summary>문장 머리: 인종 + 역할(없으면 woman / man). 역할에 성별이 없으면 붙인다.</summary>
    public static string MakeHead(PersonSex sex, string? ethnicity, string? role)
    {
        var body = (role ?? "").Trim().TrimEnd('.');
        foreach (var article in new[] { "a ", "an ", "the " })
            if (body.StartsWith(article, StringComparison.OrdinalIgnoreCase)) { body = body[article.Length..].Trim(); break; }
        bool male = sex == PersonSex.Male;
        if (body.Length == 0) body = male ? "man" : "woman";
        else if (!body.Split(' ', '-').Any(w => GenderWords.Contains(w.ToLowerInvariant()))) body = (male ? "male " : "female ") + body;
        if (ethnicity is { Length: > 0 } && !body.Contains(ethnicity, StringComparison.OrdinalIgnoreCase)) body = ethnicity.Trim() + " " + body;
        return ("aeiouAEIOU".Contains(body[0]) ? "an " : "a ") + body;
    }

    private static readonly HashSet<string> GenderWords = new(StringComparer.Ordinal)
        { "woman", "man", "female", "male", "lady", "gentleman", "witch", "queen", "king", "priestess", "goddess", "empress", "emperor", "princess", "prince", "sorceress", "enchantress", "nun", "monk", "duchess", "duke", "swordswoman", "swordsman", "huntress", "heroine", "actress", "waitress", "maid", "businesswoman", "businessman", "noblewoman", "nobleman", "mother", "father", "wife", "husband", "bride", "groom", "elfess", "succubus", "incubus" };

    /// <summary>모델이 두 번 다 틀렸을 때 앱이 특징을 이어 붙인 문장.</summary>
    public string Plain()
    {
        var items = Traits.Where(t => t.Kind is not (TraitKind.Outfit or TraitKind.Extra)).Select(t => t.En).ToList();
        // "red hair" + "long hair" → "long red hair"
        var length = Traits.Where(t => t.Kind == TraitKind.HairLength && t.En.EndsWith(" hair", StringComparison.Ordinal)).ToList();
        var color = Traits.Where(t => t.Kind == TraitKind.HairColor && t.En.EndsWith(" hair", StringComparison.Ordinal)).ToList();
        if (length.Count == 1 && color.Count > 0)
        {
            items.Remove(length[0].En);
            foreach (var c in color) items.Remove(c.En);
            items.Insert(0, length[0].En[..^"hair".Length] + string.Join(" and ", color.Select(c => c.En[..^" hair".Length])) + " hair");
        }
        var text = Head + (items.Count > 0 ? " with " + Join(items) : "");
        var worn = Traits.Where(t => t.Kind == TraitKind.Outfit).Select(t => t.En).ToList();
        if (worn.Count > 0) text += ", wearing " + Join(worn);
        foreach (var extra in Traits.Where(t => t.Kind == TraitKind.Extra)) text += ", " + extra.En;
        return text;
    }

    private static string Join(IReadOnlyList<string> items) =>
        items.Count <= 1 ? string.Concat(items) : string.Join(", ", items.Take(items.Count - 1)) + " and " + items[^1];
}
