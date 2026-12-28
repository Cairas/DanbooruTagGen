namespace DanbooruTagGen.Core.Workbench;

/// <summary>작업대 판단 규칙의 상수. 설계 문서 "판단 규칙"의 값을 한 곳에 둔다.</summary>
public static class WorkbenchRules
{
    /// <summary>캐릭터의 생김새(머리·눈)와 품질은 컨셉이 아니라 생성 설정의 몫이라 레시피에 넣지 않는다.
    /// "형식" 분류는 그림 속 효과도 섞여 있어 분류로 빼지 않고 <see cref="FormatTags"/> 목록으로 뺀다.</summary>
    public static readonly IReadOnlySet<string> ExcludedGroups = new HashSet<string>(StringComparer.Ordinal) { "머리", "눈", "품질" };

    /// <summary>줄마다 바뀌어야 다양성이 생기는 분류. 모든 이미지에 같은 값이 나와도 고정하지 않고 축으로 보낸다.
    /// 순서는 새 축을 만들 때의 슬롯 순서다.</summary>
    public static readonly IReadOnlyList<string> VariationGroupsInOrder = ["표정", "시점"];

    /// <summary>그 장면과 함께 있어야 하는 분류. 공용 축으로 보내면 다른 장면의 체위가 붙으므로 나온 이미지의 장면 카드에 두고,
    /// 모든 이미지에 나왔을 때만 고정한다(고정 기준 비율과 무관 — 절반 기준이면 서로 다른 체위 둘이 함께 고정될 수 있다).
    /// 사용자 결정 2026-12-06. 옷 · 장소도 그렇다(2026-12-22): 절반 기준으로 고정하면 그 옷 · 장소가 아닌 그림의 장면 문장과 한 줄에서 부딪힌다.</summary>
    public static readonly IReadOnlySet<string> SceneBoundGroups = new HashSet<string>(StringComparer.Ordinal) { "포즈", "체위", "의상", "배경" };

    /// <summary>입었는지 벗었는지(사전에 분류가 없다). 옷과 같은 까닭으로 나온 그림의 장면 카드에 둔다.</summary>
    public static bool IsClothingState(string key) => ClothingStates.Contains(key) || key.StartsWith("naked_", StringComparison.Ordinal);

    private static readonly HashSet<string> ClothingStates = new(StringComparer.Ordinal)
    {
        "nude", "completely_nude", "partially_nude", "topless", "bottomless", "no_bra", "no_panties",
    };

    /// <summary>옷을 얼마나 벗었는지 · 풀었는지(사전에서 '노출'이기도 '의상'이기도 하다 — open_shirt · clothes_pull · unbuttoned는 '의상').
    /// 옷 · 부가 요소 선택(<see cref="ConceptParts"/>)과 상관없이 그림마다 남는다 — 같은 옷이어도 그림마다 다르고, 옷을 빼도 벗은 정도는 그림이다.</summary>
    public static bool IsUndressState(string key) =>
        IsClothingState(key) || key.StartsWith("open_", StringComparison.Ordinal) || key.StartsWith("torn_", StringComparison.Ordinal)
        || UndressEnds.Any(e => key.EndsWith(e, StringComparison.Ordinal)) || UndressParts.Any(p => key.Contains(p, StringComparison.Ordinal));

    private static readonly string[] UndressEnds = ["_pull", "_lift", "_aside", "_down", "_around_waist", "_removed", "_slip", "_malfunction"];
    private static readonly string[] UndressParts = ["unbuttoned", "unzipped", "untied", "undressing", "undone", "see-through"];

    /// <summary>몸에 그린 · 바른 · 단 장식(문신 · 화장 · 매니큐어 · 몸에 쓴 글씨 · 몸 피어싱). 사전에서는 '신체'나 '노출'이지만,
    /// 옷 · 부가 요소 선택에서는 소품과 함께 '부가 요소'다(사용자 지적 2026-12-28 Q — 컨셉의 일부인지 그림에만 있는지 모호했다).</summary>
    public static bool IsBodyDecoration(string key) =>
        BodyDecorations.Contains(key) || key.EndsWith("_tattoo", StringComparison.Ordinal)
        || key.EndsWith("_nail_polish", StringComparison.Ordinal) || key.EndsWith("_lipstick", StringComparison.Ordinal);

    private static readonly HashSet<string> BodyDecorations = new(StringComparer.Ordinal)
    {
        "tattoo", "body_writing", "body_paint", "bodypaint", "makeup", "lipstick", "nail_polish", "eyeshadow", "eyeliner", "mascara", "blush_stickers",
        "tally", "navel_piercing", "nipple_piercing", "clitoris_piercing", "tongue_piercing", "henna",
    };

    /// <summary>캐릭터 쪽에서 정할 몸 특징(사전 "신체" 분류 가운데): 피부색 · 동물 귀 · 꼬리 · 뿔 · 날개 · 종족 · 점 · 주근깨 · 흉터 · 체형.
    /// 사용자 결정 2026-12-22(12-06의 "몸 특징은 장면의 일부"를 바꿈). 같은 분류의 노출 · 상태(배꼽 · 쇄골 · 땀 · 맨발)와 꾸밈(문신 · 화장 · 손톱)은 남긴다.
    /// 남자 쪽 특징(<c>dark-skinned_male</c> · 수염 · <c>muscular</c>)도 남긴다 — 캐릭터는 여자 쪽이고, 상대의 생김새는 컨셉일 수 있다.
    /// 가슴 크기는 <see cref="BreastRule"/>이 따로 판단한다.</summary>
    public static bool IsBodyTrait(string key) =>
        !key.Contains("_male", StringComparison.Ordinal)
        && (BodyTraits.Contains(key) || BodyTraitEnds.Any(e => key.EndsWith(e, StringComparison.Ordinal))
            || key.StartsWith("mole_", StringComparison.Ordinal) || key.StartsWith("scar_", StringComparison.Ordinal));

    private static readonly string[] BodyTraitEnds = ["_ears", "_ear_fluff", "_tail", "_tails", "_horns", "_horn", "_wings", "_wing", "_girl", "_musume"];

    private static readonly HashSet<string> BodyTraits = new(StringComparer.Ordinal)
    {
        "dark_skin", "dark-skinned_female", "pale_skin", "white_skin", "colored_skin", "blue_skin", "green_skin", "grey_skin", "red_skin",
        "purple_skin", "multicolored_skin", "two-tone_skin", "deep_skin", "tan", "tanlines", "one-piece_tan",
        "tail", "horns", "wings", "pointy_ears", "animal_ears", "extra_ears", "kemonomimi_mode", "antlers", "antennae", "fins", "scales",
        "claws", "animal_hands", "animal_nose", "body_fur", "white_fur", "whisker_markings", "third_eye", "one-eyed",
        "elf", "furry", "furry_female", "oni", "android", "angel", "fairy", "vampire", "mermaid", "kitsune", "inkling", "draph",
        "mole", "freckles", "body_freckles", "scar", "facial_mark", "forehead_mark",
        "muscular_female", "toned", "curvy", "plump", "petite", "skinny", "thick_thighs", "wide_hips", "narrow_waist", "long_legs", "androgynous",
        // 사전 분류로 걸러지지 않던 피부색(설계 2026-12-28 R)
        "very_dark_skin", "black_skin", "brown_skin", "pink_skin", "yellow_skin", "orange_skin", "gradient_skin", "patchwork_skin",
    };

    private static readonly HashSet<string> HairColourWords = new(StringComparer.Ordinal)
    {
        "light", "dark", "very", "pale", "blonde", "black", "brown", "red", "silver", "white", "grey", "gray", "pink", "blue", "green", "purple",
        "orange", "aqua", "yellow", "platinum", "auburn", "ginger",
    };

    /// <summary>머리색(<c>light_brown_hair</c> 등 — 사전에 분류가 없는 것도). 앞 낱말이 모두 색이어야 한다(<c>blonde_pubic_hair</c>는 아니다).
    /// 캐릭터 쪽에서 정할 생김새다(설계 2026-12-28 R — 사용자 "머리색 및 특징").</summary>
    public static bool IsHairColour(string key) =>
        key.EndsWith("_hair", StringComparison.Ordinal) && key[..^"_hair".Length].Split('_') is { Length: > 0 } words && words.All(HairColourWords.Contains);

    private static readonly HashSet<string> BrowShapes = new(StringComparer.Ordinal) { "thick", "short", "forked", "curly", "bushy", "thin", "colored", "multicolored" };

    /// <summary>눈썹 · 속눈썹의 모양 · 색 — 사전은 '표정'으로 묶지만 생김새다(표정인 v-shaped · raised · furrowed는 아니다).</summary>
    public static bool IsFaceLook(string key) =>
        key.EndsWith("_eyebrows", StringComparison.Ordinal) && key[..^"_eyebrows".Length] is var brow && (BrowShapes.Contains(brow) || HairColourWords.Contains(brow))
        || key.EndsWith("_eyelashes", StringComparison.Ordinal) && key[..^"_eyelashes".Length] is var lash && (lash is "long" or "colored" || HairColourWords.Contains(lash));

    private static readonly HashSet<string> Fangs = new(StringComparer.Ordinal) { "fang", "fangs", "skin_fang", "skin_fangs", "fang_out", "fangs_out" };

    /// <summary>분류와 상관없이 캐릭터 표식인 것: 헤일로(사전은 소품 · 의상 — <c>no_halo</c> · 가짜는 아니다)와 송곳니(사전은 표정).</summary>
    public static bool IsCharacterMark(string key) =>
        Fangs.Contains(key) || key == "halo" || key.EndsWith("_halo", StringComparison.Ordinal) && key != "no_halo" && !key.StartsWith("fake_", StringComparison.Ordinal);

    /// <summary>시각 축 분류(기존 제작 규칙: 매 줄 하나). 0개 줄 경고와 [+ 축 추가] 메뉴 순서에 쓴다.</summary>
    public static readonly IReadOnlyList<string> VisualAxisGroups = ["표정", "시점", "포즈", "체위"];

    public const string ExpressionGroup = "표정";

    /// <summary>사전에서 "눈"으로 분류됐지만 생김새가 아니라 표정인 태그. 작업대는 빼지 않고 표정 축으로 보내 줄마다 바뀌게 한다
    /// (사용자 결정 2026-12-06: 표정은 넣되 다양해지게). 사전 분류 자체는 바꾸지 않는다(태그 순서 정렬 등 다른 곳도 쓴다).
    /// 눈 모양·색·동공 모양처럼 캐릭터 생김새인 것은 넣지 않는다.</summary>
    public static readonly IReadOnlySet<string> EyeExpressionKeys = new HashSet<string>(StringComparer.Ordinal)
    {
        "closed_eyes", "half-closed_eyes", "jitome", "heart-shaped_pupils", "blank_eyes", "sparkling_eyes",
    };

    /// <summary>머리 모양 축 풀. 사전에 "머리" 그룹이 없는 머리 모양 태그도 머리·눈과 같은 이유(캐릭터 생김새)로 뺀다.
    /// 체형·피부·문신 같은 몸 특징 풀은 넣지 않는다 — 장면의 일부로 보고 빈도대로 고정·장면에 둔다(사용자 결정 2026-12-06).
    /// 가슴 크기는 <see cref="BreastRule"/>이 따로 판단한다.</summary>
    public static readonly IReadOnlyList<string> AppearancePoolNames = ["[축] 헤어스타일"];

    /// <summary>고정 태그가 이보다 많으면 장면마다 다를 여지가 줄어 경고한다(guide.md: 고정은 8개 안팎).</summary>
    public const int FixedBandWarnAbove = 10;

    public const string NsfwPoolMarker = "[축🔞]";

    /// <summary>Core는 Tagging을 참조하지 않으므로 같은 값을 여기에 둔다(TaggerModel.CharacterThreshold와 같아야 한다).</summary>
    public const float CharacterThreshold = 0.85f;

    /// <summary>고정이 되려면 나와야 하는 최소 장수. 2장 이상이면 최소 2장 — 한 장에만 나온 태그가
    /// 비율 반올림으로 고정되면 그 장면의 특징이 모든 줄에 붙기 때문이다.</summary>
    public static int FixedMinCount(int total, double ratio) =>
        total <= 1 ? 1 : Math.Max(2, (int)Math.Ceiling(total * ratio - 1e-9));
}
