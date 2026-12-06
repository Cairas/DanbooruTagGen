using System.Text.RegularExpressions;
using DanbooruTagGen.Core.Generation;

namespace DanbooruTagGen.Core.Workbench;

/// <summary>그림 속 내용이 아니라 그림의 형식·출처·화풍을 말하는 태그. 참고 이미지에 나와도 레시피에 넣지 않는다.
/// <para>태그 사전의 "형식" 분류는 5천 개가 넘고 연기·김·피·빛·효과선 같은 그림 속 효과도 섞여 있어, 분류로 통째로 빼지 않고
/// 이 목록으로 뺀다(사용자 결정 2026-12-06). 목록은 WD 태거(wd-eva02-large-tagger-v3) 어휘 중 "형식" 분류 860개를 하나씩 보고 골랐다.
/// 목록에 없는 형식 태그는 빈도대로 고정·장면에 들어온다 — 거슬리면 사용자가 제외 칸으로 옮긴다.</para></summary>
public static class FormatTags
{
    /// <summary>이름이 이렇게 끝나면 형식이다. 태거 어휘에서 형식 분류가 아닌 태그와 겹치지 않음을 확인한 것만 둔다
    /// ("_cover"는 nude_cover, "_logo"는 작품 속 문장, "_challenge"는 jack-o'_challenge 자세와 겹쳐 쓰지 않는다).</summary>
    private static readonly string[] Suffixes = ["_text", "_username", "_border", "koma", "_(style)", "_(medium)", "_connection"];

    private static readonly string[] Prefixes = ["spoken_", "genderswap"];

    /// <summary>연도 태그(2021 등). 숫자 태그 전부가 아니다 — "69"는 체위다.</summary>
    private static readonly Regex Year = new(@"^(19|20)\d\d$", RegexOptions.CultureInvariant);

    public static readonly IReadOnlyList<string> Names =
    [
        // 칸 나눔 · 여러 컷 · 설정화
        "comic", "silent_comic", "segmented_comic", "left-to-right_manga", "multiple_views", "split_screen",
        "inset", "chibi_inset", "reference_inset", "photo_inset", "projected_inset", "zoom_layer", "collage",
        "sequential", "variations", "comparison", "before_and_after", "lineup", "column_lineup", "turnaround",
        "reference_sheet", "expression_chart", "expressions", "height_chart", "color_guide", "character_profile",
        "stats", "character_age", "round_image", "rounded_corners", "circle_cut", "border", "letterboxed", "pillarboxed",
        "flashback", "remembering", "imagining",
        // 표지 · 쪽 · 카드
        "cover", "cover_page", "cover_image", "doujin_cover", "album_cover", "magazine_cover", "manga_cover", "novel_cover",
        "dvd_cover", "fake_cover", "fake_magazine_cover", "box_art", "title", "page_number", "credits", "credits_page",
        "numbered", "nengajou", "shikishi", "trading_card", "tachi-e",
        // 글자 · 말풍선
        "speech_bubble", "thought_bubble", "blank_speech_bubble", "shared_speech_bubble", "dialogue_box", "sound_effects",
        "narration", "subtitled", "translated", "bilingual", "furigana", "cyrillic", "cursive", "lyrics", "chat_log",
        "timestamp", "typo", "profanity", "catchphrase", "nanodesu_(phrase)", "ranguage", "text_focus", "song_name",
        "happy_birthday", "merry_christmas", "happy_new_year", "happy_halloween", "happy_valentine", "akeome", "thank_you",
        "congratulations", "like_and_retweet", "what", "yes", "truth", "debt", "kono_lolicon_domome", "yukkuri_shiteitte_ne",
        // 서명 · 출처 · 워터마크
        "signature", "character_signature", "artist_name", "character_name", "copyright_name", "company_name", "circle_name",
        "group_name", "dated", "watermark", "sample_watermark", "web_address", "pixiv_id", "logo", "artist_logo", "patreon_logo",
        "twitter_logo", "weibo_logo", "pixiv_logo", "instagram_logo", "copyright_notice", "content_rating", "39",
        // 색 처리 · 화풍 · 매체
        "monochrome", "greyscale", "sepia", "spot_color", "partially_colored", "limited_palette",
        "greyscale_with_colored_background", "multiple_monochrome", "pale_color", "muted_color", "pastel_colors",
        "high_contrast", "contrast", "flat_color", "anime_coloring", "sketch", "lineart", "no_lineart", "oekaki", "tegaki",
        "child's_drawing", "realistic", "photorealistic", "photo_background", "3d_background", "retro_artstyle",
        "official_style", "style_parody", "animification", "faux_traditional_media", "faux_figurine", "painterly", "halftone",
        "screentones", "hatching_(texture)", "linear_hatching", "crosshatching", "dithering", "pixelated", "jaggy_lines",
        "film_grain", "chromatic_aberration", "color_trace", "blending", "unmoving_pattern", "outline", "white_outline",
        "black_outline", "blue_outline", "drop_shadow", "fine_fabric_emphasis", "negative_space", "ligne_claire",
        "art_nouveau", "deformed", "chibi", "chibi_only", "blurry", "cellphone_photo",
        // 화면 UI
        "user_interface", "heads-up_display", "health_bar", "battery_indicator", "cursor", "window_(computing)", "viewfinder",
        "livestream", "gameplay_mechanics", "fake_screenshot", "fake_phone_screenshot",
        // 원작 · 패러디 · 밈 · 설정 바꾸기
        "virtual_youtuber", "parody", "crossover", "multiple_crossover", "in-franchise_crossover", "meme",
        "sailor_moon_redraw_challenge_(meme)", "one-hour_drawing_challenge", "multiple_drawing_challenge", "bubble_tea_challenge",
        "borrowed_character", "borrowed_design", "personification", "creature_and_personification",
        "vehicle_and_personification", "humanization", "animalization", "furrification", "monsterification", "mechanization",
        "dual_persona", "multiple_persona", "dark_persona", "alternate_color", "alternate_universe", "alternate_form",
        "redesign", "prototype_design", "artist_self-insert", "cameo", "look-alike", "costume_switch", "body_switch",
        "personality_switch", "if_they_mated", "fourth_wall", "against_fourth_wall", "out_of_character", "meta",
        "scene_reference", "fine_art_parody", "card_parody", "logo_parody", "title_parody", "real_life_insert",
        "product_placement", "brand_name_imitation", "shindan_maker", "take_your_pick", "when_you_see_it", "too_literal",
        "mundane_utility", "pun", "object_namesake", "odd_one_out", "too_many", "time_paradox", "fusion", "evolutionary_line",
        "starter_pokemon_trio", "shiny_and_normal", "pokedex_number", "age_progression", "age_regression", "age_comparison",
        "milestone_celebration", "anniversary", "announcement_celebration", "april_fools", "ad", "how_to", "countdown",
        "chart", "voice_actor", "player_2", "no_eyewear", "no_eyepatch", "no_blindfold", "no_mask", "no_mole", "no_wings",
        "no_tail", "no_feet",
        // 작화 오류
        "bad_anatomy", "bad_feet", "bad_hands", "bad_proportions", "bad_perspective", "artistic_error", "fewer_digits",
    ];

    private static readonly HashSet<string> Keys = new(Names.Select(TagKey.KeyOf), StringComparer.Ordinal);

    /// <summary>검열 처리(모자이크·막대·하트·김 검열 등). 그림 내용이 아니라 처리 방식이라 뺀다(사용자 요청 2026-12-06).
    /// 태거 어휘의 검열 태그는 모두 이름에 "censor"가 들어 있다. "uncensored"는 반대 뜻이라 남긴다.
    /// <paramref name="key"/> = <see cref="TagKey.KeyOf"/>로 만든 판정 키.</summary>
    public static bool IsCensor(string key) =>
        key.Contains("censor", StringComparison.Ordinal) && !key.StartsWith("uncensor", StringComparison.Ordinal);

    /// <summary><paramref name="key"/> = <see cref="TagKey.KeyOf"/>로 만든 판정 키.</summary>
    public static bool IsFormat(string key) =>
        Keys.Contains(key)
        || Suffixes.Any(s => key.EndsWith(s, StringComparison.Ordinal))
        || Prefixes.Any(p => key.StartsWith(p, StringComparison.Ordinal))
        || Year.IsMatch(key);
}
