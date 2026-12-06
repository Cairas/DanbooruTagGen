using DanbooruTagGen.Core.Generation;

namespace DanbooruTagGen.Core.Workbench;

/// <summary>작업대 판단 규칙의 상수. 설계 문서 "판단 규칙"의 값을 한 곳에 둔다.</summary>
public static class WorkbenchRules
{
    /// <summary>캐릭터의 생김새(머리·눈)와 그림 형식·품질은 컨셉이 아니라 생성 설정의 몫이라 레시피에 넣지 않는다.</summary>
    public static readonly IReadOnlySet<string> ExcludedGroups = new HashSet<string>(StringComparer.Ordinal) { "머리", "눈", "형식", "품질" };

    /// <summary>줄마다 바뀌어야 다양성이 생기는 분류. 모든 이미지에 같은 값이 나와도 고정하지 않고 축으로 보낸다.
    /// 순서는 새 축을 만들 때의 슬롯 순서다.</summary>
    public static readonly IReadOnlyList<string> VariationGroupsInOrder = ["표정", "시점", "포즈", "체위"];

    public const string ExpressionGroup = "표정";

    /// <summary>머리 모양 축 풀. 사전에 "머리" 그룹이 없는 머리 모양 태그도 머리·눈과 같은 이유(캐릭터 생김새)로 뺀다.
    /// 체형·가슴·피부·문신 같은 몸 특징 풀은 넣지 않는다 — 장면의 일부로 보고 빈도대로 고정·장면에 둔다(사용자 결정 2026-12-06).</summary>
    public static readonly IReadOnlyList<string> AppearancePoolNames = ["[축] 헤어스타일"];

    /// <summary>만화 형식 태그. 참고 이미지가 만화여도 결과는 한 장짜리 그림이므로 뺀다.
    /// 전부 data/danbooru.csv에 있음을 확인했다(2026-12-06, 메타·일반 분류). speech_bubble 등은 ko-categories에 그룹이 없어
    /// "형식" 그룹 판정으로는 안 잡히므로 목록이 따로 필요하다.</summary>
    public static readonly IReadOnlyList<string> MangaFormatTags =
        ["comic", "monochrome", "greyscale", "speech_bubble", "multiple_views", "4koma", "english_text", "translated"];

    public static readonly IReadOnlySet<string> MangaKeys =
        new HashSet<string>(MangaFormatTags.Select(TagKey.KeyOf), StringComparer.Ordinal);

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
