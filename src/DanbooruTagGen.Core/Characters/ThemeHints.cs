namespace DanbooruTagGen.Core.Characters;

/// <summary>주제에 든 특징. <paramref name="Found"/>는 주제에서 잡힌 글자(모델에게 보낼 때 뺀다).</summary>
public sealed record ThemeHint(TraitKind Kind, MixValue Value, string Found);

/// <summary>쉼표로 나눈 역할 하나와 거기 붙은 특징("은발 여기사, 마녀" → 은발 + 여기사 / 마녀).</summary>
public sealed record RolePlan(string Role, IReadOnlyList<ThemeHint> Hints);

/// <summary>주제("차가운 인상의 은발 마녀")에서 종류를 고정할 특징을 찾는다. 창이 제안하고 사용자가 바꿀 수 있다.</summary>
public static class ThemeHints
{
    private static readonly (string Pattern, TraitKind Kind, string Ko, string En)[] Table =
    [
        ("20대 ?초반", TraitKind.Age, "20대 초반", "early twenties"), ("20대 ?후반", TraitKind.Age, "20대 후반", "late twenties"), ("20대(?: ?중반)?", TraitKind.Age, "20대 중반", "mid-twenties"),
        ("30대(?: ?(?:초반|중반|후반))?", TraitKind.Age, "30대", "thirties"), ("40대(?: ?(?:초반|중반|후반))?|중년", TraitKind.Age, "40대", "forties"), ("50대(?: ?(?:초반|중반|후반))?", TraitKind.Age, "50대", "fifties"), ("[6-9]0대|노년", TraitKind.Age, "60대 이상", "sixties"),
        ("은발|은색 머리|silver[- ]hair(?:ed)?", TraitKind.HairColor, "은색", "silver hair"), ("백금발", TraitKind.HairColor, "백금색", "platinum blonde hair"), ("금발|blonde?(?:[- ]hair(?:ed)?)?", TraitKind.HairColor, "금색", "golden blonde hair"),
        ("흑발|검은 머리|black[- ]hair(?:ed)?", TraitKind.HairColor, "검은색", "black hair"), ("백발|흰 머리|white[- ]hair(?:ed)?", TraitKind.HairColor, "흰색", "white hair"), ("적발|빨간 머리|붉은 머리|red[- ]hair(?:ed)?", TraitKind.HairColor, "붉은색", "crimson red hair"),
        ("갈색 머리|brown[- ]hair(?:ed)?", TraitKind.HairColor, "짙은 갈색", "dark brown hair"), ("분홍 머리|핑크 머리|pink[- ]hair(?:ed)?", TraitKind.HairColor, "분홍색", "pink hair"), ("파란 머리|푸른 머리|blue[- ]hair(?:ed)?", TraitKind.HairColor, "파란색", "blue hair"), ("보라 머리|보라색 머리|purple[- ]hair(?:ed)?", TraitKind.HairColor, "보라색", "purple hair"),
        ("단발|짧은 머리|short[- ]hair(?:ed)?", TraitKind.HairLength, "짧은", "short hair"), ("장발|긴 머리|긴머리|long[- ]hair(?:ed)?", TraitKind.HairLength, "긴", "long hair"),
        ("포니테일|ponytail", TraitKind.HairStyle, "높은 포니테일", "a high ponytail"),
        ("벽안|푸른 눈|파란 눈|blue[- ]eye[sd]", TraitKind.EyeColor, "파란색", "blue eyes"), ("적안|붉은 눈|빨간 눈|red[- ]eye[sd]", TraitKind.EyeColor, "붉은색", "red eyes"), ("녹안|초록 눈|green[- ]eye[sd]", TraitKind.EyeColor, "초록색", "green eyes"), ("금안|금색 눈|golden[- ]eye[sd]", TraitKind.EyeColor, "금색", "golden eyes"),
        ("(?:차가운|냉정한) (?:인상|표정)|차가운", TraitKind.Look, "차갑고 침착한", "a cold, composed look"), ("(?:온화한|다정한) 인상|온화한", TraitKind.Look, "온화한", "a gentle, warm look"), ("도도한 인상|도도한", TraitKind.Look, "도도한", "a haughty look"), ("우아한", TraitKind.Look, "우아한", "an elegant, refined look"),
        ("근육질|muscular", TraitKind.Body, "근육질", "a muscular build"), ("글래머|풍만한|voluptuous", TraitKind.Body, "풍만한", "a voluptuous figure"), ("날씬한|slender", TraitKind.Body, "날씬한", "a slender figure"),
        ("다크 ?엘프|dark elf", TraitKind.Skin, "짙은 피부", "dark skin"), ("엘프|elf", TraitKind.Species, "엘프 귀", "long pointed elf ears"),
        ("한국인?|korean", TraitKind.Ethnicity, "한국인", "Korean"), ("일본인?|japanese", TraitKind.Ethnicity, "일본인", "Japanese"), ("중국인?|chinese", TraitKind.Ethnicity, "중국인", "Chinese"), ("러시아인?|russian", TraitKind.Ethnicity, "러시아인", "Russian"),
        ("동양인?|아시아인?|asian", TraitKind.Ethnicity, "아시아계", "Asian"), ("북유럽인?|scandinavian", TraitKind.Ethnicity, "북유럽인", "Scandinavian"), ("백인|서양인?|caucasian", TraitKind.Ethnicity, "서양인", "Caucasian"), ("흑인", TraitKind.Ethnicity, "아프리카계", "African"),
        ("갈색 피부|태닝|tanned", TraitKind.Skin, "햇볕에 탄 피부", "tanned skin"),
    ];

    /// <summary>종류마다 처음 잡힌 하나.</summary>
    public static IReadOnlyList<ThemeHint> Find(string theme)
    {
        var found = new List<ThemeHint>();
        foreach (var (pattern, kind, ko, en) in Table)
        {
            if (found.Any(f => f.Kind == kind)) continue;
            var m = Match(theme ?? "", pattern);
            if (!m.Success) continue;
            var known = MixValues.For(kind, PersonSex.Female).FirstOrDefault(v => v.En == en);
            found.Add(new ThemeHint(kind, known ?? new MixValue(ko, en), m.Value));
        }
        return found;
    }

    /// <summary>쉼표마다 다른 역할. 특징만 적은 조각("은발, 여기사, 마녀"의 은발)은 모두에게 걸린다. 늘 하나 이상이다(역할이 없으면 빈 글).</summary>
    public static IReadOnlyList<RolePlan> Plans(string theme)
    {
        var parts = (theme ?? "").Split([',', '，', '、', '\n'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Select(p => { var hints = Find(p); return new RolePlan(Rest(p, hints), hints); }).ToList();
        var everyone = parts.Where(p => p.Role.Length == 0).SelectMany(p => p.Hints).DistinctBy(h => h.Kind).ToList();
        var roles = parts.Where(p => p.Role.Length > 0)
            .Select(p => p with { Hints = p.Hints.Concat(everyone.Where(e => p.Hints.All(h => h.Kind != e.Kind))).ToList() }).ToList();
        return roles.Count > 0 ? roles : [new RolePlan("", everyone)];
    }

    /// <summary>특징을 뺀 나머지("차가운 인상의 은발 마녀" → "마녀"). 종족 말(엘프)은 역할이기도 해서 남긴다.</summary>
    public static string Rest(string theme, IEnumerable<ThemeHint> hints)
    {
        foreach (var h in hints.Where(h => h.Kind != TraitKind.Species && !h.Found.Contains("엘프") && !h.Found.Contains("elf", StringComparison.OrdinalIgnoreCase)))
            theme = System.Text.RegularExpressions.Regex.Replace(theme, System.Text.RegularExpressions.Regex.Escape(h.Found) + "(?:의|에|인)?(?= |,|$)|" + System.Text.RegularExpressions.Regex.Escape(h.Found) + "(?=[가-힣])", " ");
        return string.Join(' ', theme.Split([' ', ','], StringSplitOptions.RemoveEmptyEntries));
    }

    private static System.Text.RegularExpressions.Match Match(string text, string pattern) =>
        System.Text.RegularExpressions.Regex.Match(text, @"(?<![a-zA-Z가-힣])(?:" + pattern + ")(?![a-zA-Z])", System.Text.RegularExpressions.RegexOptions.IgnoreCase);
}
