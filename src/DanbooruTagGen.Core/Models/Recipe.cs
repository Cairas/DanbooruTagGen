namespace DanbooruTagGen.Core.Models;

public sealed class Recipe
{
    /// <summary>레시피 식별자. 번들 프리셋(data/presets)은 고정 id를 갖고 있어,
    /// 시딩(PresetSeeder)이 "이미 넣었는지/사용자가 지웠는지"를 이 값으로 판단한다.
    /// 사용자가 만든 레시피는 임의 GUID — id가 없던 옛 저장 파일도 로드 시 자동 발급된다.</summary>
    public string Id { get; set; } = Guid.NewGuid().ToString("N");
    public string Name { get; set; } = "Untitled";
    /// <summary>레시피 라이브러리의 카테고리 필터용 분류(예: "촉수", "구속·BDSM").
    /// 빈 문자열이면 미분류 — 옛 저장 파일에 필드가 없어도 기본값이라 그대로 로드된다.</summary>
    public string Category { get; set; } = "";
    /// <summary>사용자 정의 자유 라벨(예: "전쟁", "불륜", "네토라레"). danbooru 태그가 아니라
    /// 컨셉 분류·검색용이며 한 레시피에 여러 개 붙일 수 있다. 이름을 Tags로 짓지 않은 이유는
    /// RandomPoolSlot.Tags(danbooru 태그)와 헷갈리지 않기 위해서다. 빈 리스트면 라벨 없음 —
    /// 옛 저장 파일에 필드가 없어도 기본값이라 그대로 로드된다.</summary>
    public List<string> Labels { get; set; } = new();
    public List<Slot> Slots { get; set; } = new();
    public int DefaultLineCount { get; set; } = 100;

    /// <summary>한 줄에 같이 나오지 않게 한 장면 카드 × 축 후보([어긋난 조합 찾기]의 [같이 안 나오게], 설계 2026-12-24).
    /// 없으면 null이고 파일에 쓰지 않는다 — 옛 파일과 막은 짝이 없는 레시피는 한 글자도 안 바뀐다. 생성기는 모순 회피 옵션과 무관하게 지킨다.</summary>
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public List<PairBlock>? PairBlocks { get; set; }

    /// <summary>레시피 라이브러리 목록에 보여줄 모순 배지("‼"=고정 태그끼리 항상 충돌,
    /// "⚠"=풀 후보까지 포함하면 충돌 가능, ""=없음). 저장하지 않는 계산값 — 라이브러리
    /// 창이 목록을 채울 때마다 RecipeLibraryViewModel이 다시 계산해 넣는다.</summary>
    [System.Text.Json.Serialization.JsonIgnore]
    public string ConflictBadge { get; set; } = "";

    /// <summary>MAJOR 축 조합 수가 VarietyAnalyzer.Threshold(200) 미만일 때 표시하는 배지
    /// ("🔸조합수", ""=충분함). ConflictBadge와 같은 이유로 저장하지 않는 계산값.</summary>
    [System.Text.Json.Serialization.JsonIgnore]
    public string VarietyBadge { get; set; } = "";

    /// <summary>프로그램 제공(번들) 팩이면 "📦". 번들 팩을 앱 안에서 고쳐도 다음 프리셋
    /// 갱신 때 덮어써지므로, 고치기 전에 그 사실이 보여야 한다. 위 두 배지와 같은 이유로
    /// 저장하지 않는 계산값.</summary>
    [System.Text.Json.Serialization.JsonIgnore]
    public string OriginBadge { get; set; } = "";

    /// <summary>프리셋 갱신으로 새로 들어왔으면 "🆕", 내용이 바뀌었으면 "✏️"(아직 안 열어 봤을 때만).
    /// 표시 기록은 사용자 설정(RecipeChangeMarks)에 있고, 이건 목록용 계산값이다.</summary>
    [System.Text.Json.Serialization.JsonIgnore]
    public string ChangeBadge { get; set; } = "";
}
