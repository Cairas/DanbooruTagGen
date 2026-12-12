namespace DanbooruTagGen.Core.Characters;

/// <summary>백지부터 만들 때 섞을 값의 기본 목록. 창에서 골라 줄이거나 직접 더할 수 있다.</summary>
public static class MixValues
{
    /// <summary>창에 보이는 차례.</summary>
    public static readonly IReadOnlyList<TraitKind> Kinds =
    [
        TraitKind.Ethnicity, TraitKind.Skin, TraitKind.HairColor, TraitKind.HairLength, TraitKind.HairStyle,
        TraitKind.EyeColor, TraitKind.EyeShape, TraitKind.Look, TraitKind.Body, TraitKind.Species, TraitKind.Outfit,
    ];

    /// <summary>처음에 섞는 종류. 피부 · 종족 · 복장은 꺼져 있다.</summary>
    public static bool MixedByDefault(TraitKind kind) => kind is not (TraitKind.Skin or TraitKind.Species or TraitKind.Outfit);

    public static IReadOnlyList<MixValue> For(TraitKind kind, PersonSex sex) => kind switch
    {
        TraitKind.Ethnicity => Ethnicity,
        TraitKind.Skin => Skin,
        TraitKind.HairColor => HairColor,
        TraitKind.HairLength => HairLength,
        TraitKind.HairStyle => sex == PersonSex.Male ? MaleStyle : FemaleStyle,
        TraitKind.EyeColor => EyeColor,
        TraitKind.EyeShape => EyeShape,
        TraitKind.Look => Look,
        TraitKind.Body => sex == PersonSex.Male ? MaleBody : FemaleBody,
        TraitKind.Species => Species,
        TraitKind.Outfit => Outfit,
        _ => Array.Empty<MixValue>(),
    };

    private static readonly MixValue[] Ethnicity =
    [
        new("한국인", "Korean"), new("일본인", "Japanese"), new("중국인", "Chinese"), new("몽골인", "Mongolian"), new("태국인", "Thai"), new("인도인", "Indian"),
        new("페르시아계", "Persian"), new("아랍계", "Arab"), new("터키인", "Turkish"), new("그리스인", "Greek"), new("이탈리아인", "Italian"), new("스페인인", "Spanish"),
        new("프랑스인", "French"), new("독일인", "German"), new("북유럽인", "Scandinavian"), new("러시아인", "Russian"), new("아일랜드인", "Irish"), new("브라질인", "Brazilian"), new("아프리카계", "African"),
    ];

    private static readonly MixValue[] Skin =
    [
        new("아주 흰 피부", "very pale skin"), new("흰 피부", "fair skin"), new("올리브빛 피부", "olive skin"), new("햇볕에 탄 피부", "tanned skin"), new("갈색 피부", "brown skin"), new("짙은 피부", "dark skin"),
    ];

    private static readonly MixValue[] HairColor =
    [
        new("검은색", "black hair"), new("짙은 갈색", "dark brown hair"), new("밤색", "chestnut brown hair"), new("백금색", "platinum blonde hair"), new("금색", "golden blonde hair"),
        new("은색", "silver hair"), new("흰색", "white hair"), new("잿빛", "ash grey hair"), new("적갈색", "auburn hair"), new("붉은색", "crimson red hair"),
        new("남색", "navy blue hair"), new("하늘색", "light blue hair"), new("보라색", "purple hair"), new("분홍색", "pink hair"), new("초록색", "dark green hair"),
    ];

    private static readonly MixValue[] HairLength =
    [
        new("아주 짧은", "very short hair", 0, 0), new("짧은", "short hair", 1, 1), new("어깨 길이", "shoulder-length hair", 2, 2), new("긴", "long hair", 3, 3), new("아주 긴", "very long hair", 4, 4),
    ];

    private static readonly MixValue[] FemaleStyle =
    [
        new("생머리", "straight hair", 1), new("굵은 웨이브", "loose wavy hair", 1), new("곱슬머리", "curly hair"), new("높은 포니테일", "a high ponytail", 2), new("낮은 포니테일", "a low ponytail", 2),
        new("옆으로 땋은 머리", "a side braid", 3), new("한 갈래로 땋은 머리", "a single thick braid", 3), new("양 갈래로 땋은 머리", "twin braids", 3), new("정수리를 두른 땋은 머리", "a crown braid", 2),
        new("낮게 틀어 올린 머리", "a low bun", 2), new("반묶음", "a half-up hairstyle", 2), new("일자 앞머리", "straight blunt bangs", 1), new("한쪽 눈을 덮은 앞머리", "bangs covering one eye", 1),
        new("단정한 보브", "a neat bob cut", 1, 1), new("헝클어진 머리", "tousled messy hair", 0, 2), new("옆을 민 머리", "a side-shaved cut", 0, 2), new("뒤로 넘긴 머리", "slicked-back hair", 0, 3),
    ];

    private static readonly MixValue[] MaleStyle =
    [
        new("생머리", "straight hair", 1), new("웨이브", "wavy hair", 1), new("곱슬머리", "curly hair"), new("헝클어진 머리", "tousled messy hair", 0, 2), new("뒤로 넘긴 머리", "slicked-back hair", 0, 3),
        new("가르마 머리", "neatly parted hair", 0, 3), new("삐죽한 머리", "spiky hair", 0, 2), new("옆을 민 머리", "an undercut", 0, 2), new("눈을 가리는 앞머리", "bangs falling over the eyes", 1), new("뒤로 묶은 머리", "a low ponytail", 2), new("반묶음", "a half-up topknot", 2),
        new("땋은 머리", "a single braid", 3),
    ];

    private static readonly MixValue[] EyeColor =
    [
        new("파란색", "blue eyes"), new("얼음빛", "icy pale blue eyes"), new("초록색", "green eyes"), new("갈색", "brown eyes"), new("회색", "grey eyes"), new("호박색", "amber eyes"),
        new("금색", "golden eyes"), new("보라색", "violet eyes"), new("붉은색", "red eyes"), new("검은색", "black eyes"),
    ];

    private static readonly MixValue[] EyeShape =
    [
        new("날카롭게 올라간", "sharp upturned eyes"), new("순하게 처진", "gentle downturned eyes"), new("크고 둥근", "large round eyes"), new("가느다란", "narrow eyes"),
        new("아몬드 모양", "almond-shaped eyes"), new("나른하게 반쯤 감긴", "heavy-lidded eyes"), new("깊은", "deep-set eyes"), new("속눈썹이 긴", "long thick eyelashes"),
    ];

    private static readonly MixValue[] Look =
    [
        new("차갑고 침착한", "a cold, composed look"), new("온화한", "a gentle, warm look"), new("도도한", "a haughty look"), new("지적인", "a calm, intelligent look"), new("위엄 있는", "a commanding presence"), new("나른한", "a languid look"),
        new("강인한", "a tough, battle-hardened look"), new("장난기 있는", "a mischievous look"), new("신비로운", "a mysterious air"), new("우아한", "an elegant, refined look"), new("강렬한", "a fierce, intense look"), new("자신만만한", "a confident look"),
    ];

    private static readonly MixValue[] FemaleBody =
    [
        new("날씬한", "a slender figure"), new("굴곡 있는", "a curvy figure"), new("탄탄한", "a toned athletic body"), new("키가 크고 늘씬한", "a tall, slim figure"), new("풍만한", "a voluptuous figure"), new("근육질", "a muscular build"), new("통통한", "a plump, soft figure"),
    ];

    private static readonly MixValue[] MaleBody =
    [
        new("마른", "a lean build"), new("탄탄한", "a toned athletic build"), new("어깨가 넓은 근육질", "a broad-shouldered muscular build"), new("키가 크고 늘씬한", "a tall, slim build"), new("다부진", "a stocky build"), new("우람한", "a huge, burly build"), new("살집 있는", "a heavyset build"),
    ];

    private static readonly MixValue[] Species =
    [
        new("엘프 귀", "long pointed elf ears"), new("고양이 귀와 꼬리", "cat ears and a cat tail"), new("여우 귀와 꼬리", "fox ears and a fluffy fox tail"), new("늑대 귀와 꼬리", "wolf ears and a wolf tail"), new("토끼 귀", "rabbit ears"),
        new("용의 뿔과 꼬리", "dragon horns and a dragon tail"), new("말린 악마 뿔", "curled demon horns"), new("깃털 날개", "feathered wings"),
    ];

    private static readonly MixValue[] Outfit =
    [
        new("판금 갑옷", "silver plate armor"), new("가죽 갑옷", "fitted leather armor"), new("긴 망토", "a long hooded cloak"), new("우아한 드레스", "an elegant gown"), new("정장", "a tailored suit"), new("셔츠와 바지", "a plain shirt and trousers"), new("긴 코트", "a long coat"), new("로브", "ornate robes"),
    ];
}

/// <summary>주제에 든 특징. <paramref name="Found"/>는 주제에서 잡힌 글자(모델에게 보낼 때 뺀다).</summary>
public sealed record ThemeHint(TraitKind Kind, MixValue Value, string Found);

/// <summary>주제("차가운 인상의 은발 마녀")에서 종류를 고정할 특징을 찾는다. 창이 제안하고 사용자가 바꿀 수 있다.</summary>
public static class ThemeHints
{
    private static readonly (string Pattern, TraitKind Kind, string Ko, string En)[] Table =
    [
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
