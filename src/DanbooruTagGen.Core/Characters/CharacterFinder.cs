namespace DanbooruTagGen.Core.Characters;

/// <summary>Found: 찾음, Several: 여럿이라 사용자가 고른다, None: 자료 없음(특징을 직접 적으면 만들 수 있다),
/// Young: 어린 모습으로 표시된 캐릭터라 만들지 않는다, AdultOnly: 표시가 있지만 원작에 성인 모습이 있어, 사용자가 적은 성인 때 외형으로만 만든다.</summary>
public enum CharacterState { Found, Several, None, Young, AdultOnly }

/// <param name="Choices">낱말이 같은 다른 캐릭터들(잘못 찾았을 때 바꿀 수 있게 찾았을 때도 준다).</param>
/// <param name="Exact">쓴 이름 그대로 찾았나. 아니면 창이 찾은 이름을 보인다.</param>
/// <param name="MarkUnknown">둘째 자료에 없어 어린 쪽 표시를 확인하지 못했다.</param>
public sealed record CharacterMatch(CharacterState State, CharacterEntry? Entry, IReadOnlyList<CharacterEntry> Choices, bool Exact, bool MarkUnknown = false);

/// <summary>이름 → 자료의 캐릭터(설계 2026-12-12): 그대로 → 낱말이 같은 것(순서 무관, 작품으로 가림) → Rule34 대응표.</summary>
public static class CharacterFinder
{
    /// <summary>같은 낱말의 캐릭터가 여럿이어도 그림 수가 이만큼 앞서면 그쪽으로 본다(찾은 이름을 보이고 바꿀 수 있다).</summary>
    private const int Dominant = 20;

    private const int MaxGuesses = 12;

    private static readonly HashSet<string> YoungWords = new(StringComparer.Ordinal) { "young", "younger", "child", "childhood", "kid", "loli", "shota", "baby", "teen", "toddler", "aged" };

    public static CharacterMatch Find(CharacterData data, string name)
    {
        var tag = CharacterInput.TagOf(name);
        if (tag.Length == 0) return new CharacterMatch(CharacterState.None, null, Array.Empty<CharacterEntry>(), false);
        var baseName = CharacterInput.BaseOf(tag);
        var same = data.SameWords(baseName);
        if (data.Find(tag) is { } exact) return Judge(data, exact, same, true);
        if (IsYoungVersion(tag)) return new CharacterMatch(CharacterState.Young, null, same, false);

        var wanted = CharacterInput.Words(CharacterInput.QualifierOf(tag)).ToList();
        if (same.Count > 0)
        {
            var fitting = wanted.Count == 0 ? same : same.Where(e => Fits(e, wanted)).ToList();
            if (fitting.Count == 0) return new CharacterMatch(CharacterState.Several, null, same, false);   // 작품이 다르다 — 사용자가 본다
            return One(fitting) is { } one ? Judge(data, one, same, false) : new CharacterMatch(CharacterState.Several, null, fitting, false);
        }
        if ((data.MapOf(tag) ?? data.MapOf(baseName)) is { } mapped && data.Find(mapped) is { } viaMap)
            return Judge(data, viaMap, new[] { viaMap }, false);
        // 이름을 일부만 썼을 때(asuka langley). 한 낱말이면 너무 많이 걸린다 — 보이기만 하고 고르는 것은 사용자다
        var words = CharacterInput.Words(baseName).ToList();
        if (words.Count >= 2 && data.Containing(words, MaxGuesses) is { Count: > 0 } guesses) return new CharacterMatch(CharacterState.Several, null, guesses, false);
        return new CharacterMatch(CharacterState.None, null, Array.Empty<CharacterEntry>(), false);
    }

    /// <summary>캐릭터를 정한 뒤의 판정(사용자가 고른 것도 이리로).</summary>
    public static CharacterMatch Judge(CharacterData data, CharacterEntry entry, IReadOnlyList<CharacterEntry> choices, bool exact)
    {
        if (data.IsAdultException(entry.Tag)) return new CharacterMatch(CharacterState.AdultOnly, entry, choices, exact);
        var marked = data.IsMarkedYoung(entry.Tag);
        // 둘째 자료에 없으면 같은 이름의 표시를 대신 본다 — 모르면 막는 쪽으로
        bool young = IsYoungVersion(entry.Tag) || (marked ?? data.SameWords(entry.BaseName).Any(e => data.IsMarkedYoung(e.Tag) == true));
        return new CharacterMatch(young ? CharacterState.Young : CharacterState.Found, entry, choices, exact, marked is null);
    }

    /// <summary>하나로 정해지면 그것: 하나뿐이거나, 같은 작품의 옷차림 변형들이거나(구별 말 없는 것 → 그림 많은 것), 하나가 훨씬 흔하거나.</summary>
    private static CharacterEntry? One(IReadOnlyList<CharacterEntry> found)
    {
        if (found.Count == 1) return found[0];
        if (found[0].Copyright.Length > 0 && found.All(e => e.Copyright == found[0].Copyright))
            return found.FirstOrDefault(e => e.Qualifier.Length == 0) ?? found[0];
        return found[0].Posts >= Dominant * Math.Max(1, found[1].Posts) ? found[0] : null;
    }

    private static bool Fits(CharacterEntry entry, IReadOnlyList<string> wanted)
    {
        var words = CharacterInput.Words(entry.Copyright + " " + entry.Qualifier).ToHashSet(StringComparer.Ordinal);
        return words.Count > 0 && (wanted.All(words.Contains) || words.All(wanted.Contains));
    }

    private static bool IsYoungVersion(string tag) => CharacterInput.Words(CharacterInput.QualifierOf(tag)).Any(YoungWords.Contains);
}
