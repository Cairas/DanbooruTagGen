using System.Text.Json.Serialization;
using DanbooruTagGen.Core.Output;
using DanbooruTagGen.Core.Workbench.Reading;

namespace DanbooruTagGen.App.Services;

public sealed class Settings
{
    /// <summary>사용자 지정 csv 경로. 비어 있으면 동봉본 사용.</summary>
    public string CustomCsvPath { get; set; } = "";
    public string LastOutputDir { get; set; } = "";
    /// <summary>DefaultLineCount는 실제로 생성 탭의 줄 수(GenerationViewModel.LineCount)를
    /// 재시작 후에도 복원하는 데 쓰인다.</summary>
    public int DefaultLineCount { get; set; } = 100;

    // 아래는 생성 탭의 나머지 설정값들. 재시작해도 이전 값이 남아 있도록
    // GenerationViewModel이 생성 성공 시점과 앱 종료 시점에 저장한다.
    public string LastOutputPath { get; set; } = "";
    public WriteMode LastMode { get; set; } = WriteMode.Append;
    public bool DedupeWithinLine { get; set; } = true;
    public bool AvoidDuplicateLines { get; set; } = true;
    public bool AvoidConflicts { get; set; } = true;
    /// <summary>모순 회피를 슬롯 단위로 먼저 할지(GenerationOptions.LocalConflictFiltering). 기본 켬 — 단계 표식을 쓰는
    /// 레시피는 이것 없이 줄 전체 재추첨만으로는 모순을 못 피한다(꺼 두면 22개 레시피가 모순 줄을 냄, 2026-12-04).</summary>
    public bool LocalConflictFiltering { get; set; } = true;
    public bool InsertBlankLine { get; set; } = true;
    public bool UnderscoreToSpace { get; set; } = true;
    /// <summary>Anima에 넣을 줄에서 작가 이름 앞에 @를 붙일지(GenerationOptions.MarkArtists).</summary>
    public bool MarkArtists { get; set; } = true;
    public bool WeightedSampling { get; set; }
    public bool AutoOrderTags { get; set; }
    /// <summary>일괄 생성을 레시피마다 별도 파일로 쓸지(출력 경로의 폴더에 "레시피 이름.txt").
    /// 기본 꺼짐 — 예전처럼 한 파일로 이어붙인다.</summary>
    public bool SplitFilesPerRecipe { get; set; }
    /// <summary>서로 다른 줄이 바닥나면 요청 줄 수를 못 채워도 멈춘다(중복 줄을 넣지 않음, GenerationOptions.StopWhenExhausted). 기본 켜짐.</summary>
    public bool StopWhenExhausted { get; set; } = true;
    /// <summary>생성할 때마다 결과 크게 보기 창을 자동으로 연다. 기본 꺼짐(매번 뜨면 번거롭다).</summary>
    public bool AutoOpenResults { get; set; }
    /// <summary>생성 카드의 '토큰 기준': 모델과 숫자(0 = 모델 기본값). 지난번 고른 출력 프로필 이름(콤보 복원용).</summary>
    public Core.Tokenization.ModelKind OutputModel { get; set; } = Core.Tokenization.ModelKind.IL;
    public int OutputTokenLimit { get; set; }
    public string LastOutputProfileName { get; set; } = "";
    /// <summary>개발 모드(AppPaths.DevMode): 프리셋·규칙을 저장소 data/에서 직접 읽는다. 다음 실행부터 적용.</summary>
    public bool DevModeReadRepoData { get; set; }
    /// <summary>레시피를 마지막으로 생성·불러오기에 쓴 시각(라이브러리 "최근 사용순" 정렬).</summary>
    public Dictionary<string, DateTime> RecipeLastUsed { get; set; } = new();
    /// <summary>레시피 라이브러리 정렬 방식·분류별 묶기.</summary>
    public string RecipeSortMode { get; set; } = "";
    public bool RecipeGroupByCategory { get; set; }
    /// <summary>일괄 생성에서 레시피별로 따로 정한 줄 수(레시피 id → 줄 수). 없으면 생성 탭의 '줄 수'.</summary>
    public Dictionary<string, int> BatchLineCounts { get; set; } = new();
    /// <summary>출력 프로필(모델별 출력 설정 묶음).</summary>
    public List<OutputProfile> OutputProfiles { get; set; } = new();
    /// <summary>메인 창 위치·크기·최대화와 좌우 칸 너비(0 이하 = 아직 저장 안 됨 → XAML 기본값).</summary>
    [JsonNumberHandling(JsonNumberHandling.AllowNamedFloatingPointLiterals)]   // NaN은 그냥은 못 써서, 처음 켠 컴퓨터에서 설정 저장이 실패했다
    public double MainWindowLeft { get; set; } = double.NaN;
    [JsonNumberHandling(JsonNumberHandling.AllowNamedFloatingPointLiterals)]
    public double MainWindowTop { get; set; } = double.NaN;
    public double MainWindowWidth { get; set; }
    public double MainWindowHeight { get; set; }
    public bool MainWindowMaximized { get; set; }
    public double MainLeftColumnWidth { get; set; }
    public double MainRightColumnWidth { get; set; }
    /// <summary>진행 표시를 꺼 둔 일(<see cref="ViewModels.WorkKind"/> 이름). 기본은 모두 켬.</summary>
    public List<string> HiddenProgress { get; set; } = new();
    /// <summary>작업대 탭에서 오른쪽 생성 칸을 접어 둘지.</summary>
    public bool FoldGenerationInWorkbench { get; set; }

    /// <summary>매 줄 맨 앞에 품질/안전 등급 태그를 붙일지. 기본 꺼짐 — 이미 자기만의
    /// 품질 태그를 ComfyUI 쪽에서 따로 쓰는 사용자를 위한 옵트인. 이 기능이 있는 이유는
    /// 그런 워크플로를 안 가진 사용자도 이 프로그램만으로 바로 완성된 프롬프트를 뽑을 수
    /// 있게 하기 위함이다.</summary>
    public bool QualityTagsEnabled { get; set; }
    /// <summary>QualityTagsEnabled가 켜졌을 때 매 줄 앞에 붙는 텍스트. 사용자가 자유롭게 수정 가능.
    /// 기본은 Anima 공식 권장(<see cref="Core.Generation.AnimaPrefix.Recommended"/>, 2026-12-27) — 이미 저장된 설정의 글은 바꾸지 않는다.</summary>
    public string QualityTagsText { get; set; } = Core.Generation.AnimaPrefix.Recommended;

    /// <summary>한 번이라도 사용자 데이터에 주입한 번들 프리셋 id 목록(PresetSeeder).
    /// 여기 있는 프리셋은 사용자가 지워도 다시 살아나지 않는다 — 삭제도 커스텀이므로.</summary>
    public List<string> SeededPresetIds { get; set; } = new();

    /// <summary>프리셋 갱신으로 새로 들어왔거나(🆕) 바뀐(✏️) 레시피 id → 표시. 라이브러리에서 그 레시피를 열면 지운다.</summary>
    public Dictionary<string, Core.Persistence.RecipeChangeMark> RecipeChangeMarks { get; set; } = new();

    /// <summary>고치기 도구 "말로 고치기"에 저장해 둔 말(☆, 30개까지)과 최근에 쓴 말(10개). 모든 창이 함께 쓴다.</summary>
    public List<string> FixSaved { get; set; } = new();
    public List<string> FixRecent { get; set; } = new();

    /// <summary>새로 넣는 장면 문장의 세기 — 문장 분석 확인 창에서 고르거나 [세기 한 번에] 전체로 맞춘 마지막 값.</summary>
    public double SceneSentenceWeight { get; set; } = Core.Workbench.Reading.SentenceAssembler.SceneWeight;

    /// <summary>즐겨찾기한 태그명(⭐). 태그 검색의 "⭐ 즐겨찾기" 카테고리가 이 목록을 보여준다.</summary>
    public List<string> FavoriteTags { get; set; } = new();

    /// <summary>즐겨찾기한 레시피 Id(⭐). 레시피 라이브러리의 "⭐ 즐겨찾기만" 필터가 이 목록을 쓴다.</summary>
    public List<string> FavoriteRecipeIds { get; set; } = new();

    // 라이브러리 창 크기(사용자가 조절한 값을 기억). 0 이하면 XAML 기본값 사용.
    public double RecipeLibraryWidth { get; set; }
    public double RecipeLibraryHeight { get; set; }
    public double PoolLibraryWidth { get; set; }
    public double PoolLibraryHeight { get; set; }

    /// <summary>레시피 라이브러리 창 왼쪽 목록 패널의 너비(GridSplitter로 조절). 0 이하면
    /// XAML 기본값(220) 사용. 사용자별 화면 설정이라 git엔 안 올라가고 %APPDATA%에만 남는다.</summary>
    public double RecipeLibraryLeftPanelWidth { get; set; }

    /// <summary>사용자가 "이미 가진 파일 지정"으로 고른 태거 모델·라벨 경로. 비어 있으면 AppPaths.ModelsDir에 받은 것을 쓴다.</summary>
    public string? TaggerModelPath { get; set; }
    public string? TaggerLabelsPath { get; set; }

    /// <summary>문장 분석 언어 모델: "가진 파일 지정"으로 고른 llama-server.exe · 모델 .gguf · mmproj .gguf. 셋 다 있어야 쓰고,
    /// 비어 있으면 AppPaths.ModelsDir에 받은 것을 쓴다.</summary>
    public string? LlmServerPath { get; set; }
    public string? LlmModelPath { get; set; }
    public string? LlmProjectorPath { get; set; }

    /// <summary>문장 분석 · 문장 만들기 · 고치기가 쓰는 언어 모델(<c>LlmModels.WriterOf</c>). 모르는 이름이면 Qwen3-VL 8B.
    /// "가진 파일 지정"의 모델 · mmproj는 Qwen3-VL 8B일 때만 쓴다(서버는 모든 모델이 같이 쓴다).</summary>
    public string LlmModelId { get; set; } = "qwen3-vl-8b";

    /// <summary>문장 분석의 그림 묘사를 그림 묘사 모델(<see cref="CaptionModelId"/>)이 한다(고른 언어 모델은 대사와 글 단계만).</summary>
    public bool CaptionInReading { get; set; }

    /// <summary>문장 분석의 그림 묘사 모델(<c>LlmModels.DescriberOf</c> — "joycaption" · "toriigate-0.5", 설계 2026-12-30 AO). 모르는 이름이면 JoyCaption.
    /// JoyCaption만 · 확인 창의 JoyCaption 다시 받기는 이 값과 상관없이 JoyCaption이다.</summary>
    public string CaptionModelId { get; set; } = "joycaption";

    /// <summary>문장 분석을 JoyCaption만으로 한다(그림을 보고 카드 문장을 바로 — 모델 비교용). 글을 쓰는 모델(<see cref="LlmModelId"/>)은 그대로.</summary>
    public bool ReadingDirect { get; set; }

    /// <summary>문장 확인 창에서 [다시 받기]에 쓸 모델("writer" · "caption" · "both"). null이면 받은 방식대로(JoyCaption만이면 JoyCaption).</summary>
    public string? ReviewRetryModel { get; set; }

    /// <summary>문장 분석에서 장면 문장을 쓸 때 그 그림도 모델에 보인다(느림 — 문장을 하나씩, 이어지는 작품은 모델을 한 번 더 켠다). JoyCaption만이면 쓰지 않는다.</summary>
    public bool LinesSeePicture { get; set; }

    /// <summary>그림대로 보강(설계 2026-12-25): 문장 분석의 글 모델 요청에 그림을 글보다 먼저 보이고, 낱말 후보 폭을 Qwen 권장값으로 좁히고,
    /// 그림 묘사 · 태그 힌트에 "확실히 보이는 것만"을 더한다. 끄면 예전 방식(견주기용). 처음 값은 참 — 예전 설정 파일에 없으면 참으로 읽힌다.</summary>
    public bool FaithfulReading { get; set; } = true;

    /// <summary>JoyCaption에 그 그림의 태거 태그와 헷갈리는 낱말 풀이를 함께 준다(설계 2026-12-26 E). 처음 값은 참 — 예전 설정 파일에 없으면 참으로 읽힌다.</summary>
    public bool CaptionTags { get; set; } = true;

    /// <summary>문장 분석의 자동 다듬기가 고칠 문제 종류(자율 정책 C, 설계 2026-12-25 — 생김새 · 없는 것 · 애매한 말 · 몸속 보기, 2026-12-26 E — 그림에 없는 것).
    /// 처음 값은 모두와 그림에 없는 것 — 예전 설정 파일에 없으면 그렇게 읽힌다. 예전에 '모두'(그림에 없는 것이 생기기 전)로 저장했으면 그림에 없는 것은 꺼진 채다
    /// (고르지 않은 종류는 고치지 않고 보이기만 한다).</summary>
    public IssueKinds AutoMendKinds { get; set; } = IssueKinds.All | IssueKinds.Unseen;

    /// <summary>그림과 맞대보기가 짚은 글에 빠진 것을 앱이 더한다(설계 2026-12-30 AL — 자동 다듬기 종류 <see cref="IssueKinds.LeftOut"/>를 따로 저장한다).
    /// 처음 값은 참 — 예전 설정 파일에 없으면 참으로 읽힌다(<see cref="AutoMendKinds"/>에 넣었으면 예전 파일에서는 꺼진 채였다).</summary>
    public bool AddLeftOut { get; set; } = true;

    /// <summary>장면 문장을 다 쓴 뒤 그림과 맞대보기(설계 2026-12-26 E): 그림을 싣는 차림에서 줄마다 그림에 없는 곳을 짚어 확인 창에 보인다. 처음 값은 참.</summary>
    public bool CheckWithPicture { get; set; } = true;

    /// <summary>장면 문장 길이(설계 2026-12-27 N — <see cref="SceneLengths"/>): 짧게는 예전 그대로, 자세히부터는 구도 · 위치 · 자세를 먼저 쓰게 묻고 묘사도 길게.
    /// 처음 값은 자세히 — 예전 설정 파일에 없으면 자세히로 읽힌다(이미 읽은 그림은 '다르게 읽은 그림'으로 세어 고르면 다시 묘사한다).</summary>
    public SceneLength SceneLength { get; set; } = SceneLengths.Default;

    /// <summary>문장 분석 전에 생성이 끝나길 기다리고 모델을 내리게 할 ComfyUI 주소.</summary>
    public string ComfyUiUrl { get; set; } = "http://127.0.0.1:8188";
}
