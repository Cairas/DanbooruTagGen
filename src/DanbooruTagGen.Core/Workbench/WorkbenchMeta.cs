using DanbooruTagGen.Core.Generation;
using DanbooruTagGen.Core.Models;
using DanbooruTagGen.Core.Workbench.Reading;

namespace DanbooruTagGen.Core.Workbench;

/// <summary>장면 카드(대안 그룹)와 이미지의 연결. 레시피 형식을 바꾸지 않으려고 레시피 밖에 둔다.
/// 순번·인덱스만으로는 다른 곳에서 순서를 바꾸면 엉뚱한 카드로 가므로 라벨도 같이 기억한다(<see cref="SceneLinks.Resolve"/>).</summary>
public sealed record SceneLink(int AltOrdinal, int GroupIndex, string GroupLabel, string ImageId);

/// <summary>분석이 자동으로 넣은 태그. 기준을 바꿔 다시 나눌 때 이것만 걷어 낸다(사용자가 넣은 것은 건드리지 않는다).</summary>
public sealed record AutoPlacedTag(string Tag, WorkbenchColumn Column, string Reason);

/// <summary>참고 이미지들이 어떤 묶음인가. 앱이 짐작하지 않고 사용자가 고른다 — 서로 다른 그림을 한 작품으로 읽으면
/// 몇 장의 특징이 전제가 되어 모든 줄에 붙는다. 저장 파일에 숫자로 남으므로 값을 바꾸지 않는다.</summary>
public enum ImagesKind
{
    /// <summary>만화 · 같은 인물의 CG처럼 이어지는 한 작품: 줄거리 → 전제 → 장면 문장.</summary>
    Story = 1,
    /// <summary>서로 다른 그림: 그림마다 한 문장(전제 없음).</summary>
    Separate = 2,
}

public sealed record ExcludedTag(string Tag, string Reason, int Count);

/// <summary>판단·조립에 필요한 바깥 정보.</summary>
public sealed record WorkbenchContext(ITagLookup Lookup, IReadOnlySet<string> AppearanceKeys,
    IReadOnlyDictionary<string, Pool> PoolsById);

/// <summary>레시피 하나에 딸린 작업대 정보(부가 파일 meta.json).</summary>
public sealed class WorkbenchMeta
{
    public int SchemaVersion { get; set; } = 1;

    /// <summary>작업대에서 분석으로 새로 만든 컨셉이면 true. 이때만 기준을 바꾸면 고정까지 다시 나눈다.
    /// 기존 레시피에 이미지를 더한 경우는 이미 있는 고정·축 구성을 다시 나누지 않는다(설계 판단 규칙 8).</summary>
    public bool AnalysisBorn { get; set; }

    public List<AnalyzedImage> Images { get; set; } = new();
    public List<SceneLink> SceneLinks { get; set; } = new();
    public List<AutoPlacedTag> AutoPlaced { get; set; } = new();

    /// <summary>사용자가 손으로 옮기거나 넣은 태그의 판정 키. 다시 나눌 때 이 태그는 그 자리에 둔다.</summary>
    public HashSet<string> PinnedTags { get; set; } = new(StringComparer.Ordinal);

    public List<ExcludedTag> Excluded { get; set; } = new();
    public SplitSettings Settings { get; set; } = new();

    /// <summary>지금 카드 · 고정이 따르는 옷 · 부가 요소 — 마지막으로 다시 나눌 때 쓴 값(고른 것 또는 그때의 짐작, 설계 2026-12-28 Q).
    /// 짐작이 바뀐 뒤(옷 축을 켬 등) 첫 창이 알리고 [시작]하면 그 값으로 다시 나눈다. null이면 이 기능 전에 나눴다 — 모른다.</summary>
    public ConceptParts? SplitParts { get; set; }

    /// <summary>끈 장면 카드의 원래 비중("대안 순번/그룹 인덱스" → 비중). 켜면 이 값으로 돌아간다.</summary>
    public Dictionary<string, int> DisabledGroupWeights { get; set; } = new(StringComparer.Ordinal);

    /// <summary>전용 사본이 된 축(슬롯 라벨) → 원래 공용 풀 이름. 화면에 "「풀」에서 만든 사본"이라고 보이려고.</summary>
    public Dictionary<string, string> LocalCopyOrigins { get; set; } = new(StringComparer.Ordinal);

    /// <summary>문장 분석에서 고른 묶음 종류. 아직 고른 적이 없으면 null.</summary>
    public ImagesKind? ImagesKind { get; set; }

    /// <summary>문장 분석이 넣은 전제·장면 문장. 다시 돌릴 때 사용자가 고친 문장을 덮어쓰지 않으려고 넣은 문자열을 기억한다.</summary>
    public List<AutoSentence> AutoSentences { get; set; } = new();

    /// <summary>지난 문장 분석의 결과(확인 창을 모델 없이 다시 열 때). 되돌리기로 바뀌지 않는다.</summary>
    public SavedAnalysis? LastAnalysis { get; set; }

    /// <summary>어긋난 조합 찾기에서 사용자가 괜찮다고 한 짝(<see cref="CoherenceCheck.OkKey"/>). 다음 점검에서는 묻지 않는다.
    /// 글로 기억하므로 문장을 고치면 다시 묻는다.</summary>
    public HashSet<string> ClashOk { get; set; } = new(StringComparer.Ordinal);

    /// <summary>거의 같은 장면 찾기에서 사용자가 괜찮다고 한 카드 짝(<see cref="SameScenes.OkKey"/>). <see cref="ClashOk"/>와 같은 규칙.</summary>
    public HashSet<string> SameSceneOk { get; set; } = new(StringComparer.Ordinal);

    /// <summary>어긋난 조합 찾기가 카드마다 읽은 큰 자세 · 장소(카드 글 <see cref="PairText.Card"/> → 읽은 것). 카드에 보인다.
    /// 글로 기억하므로 카드 글을 바꾸면 보이지 않는다. 되돌리기 단계에 찍지 않는다(<see cref="WorkbenchDocument"/>가 지금 것을 이어 간다).</summary>
    public Dictionary<string, SceneLabel> SceneLabels { get; set; } = new(StringComparer.Ordinal);

    /// <summary>비슷하지만 함께 남기기로 한 그림(이미지 Id → 묶음 번호). 번호가 같은 그림끼리는 비슷하다고 다시 알리지 않는다.</summary>
    public Dictionary<string, int> KeptTogether { get; set; } = new(StringComparer.Ordinal);

    /// <summary>작업대에서 새로 만드는 컨셉의 작업대 정보: 분석으로 태어났고, 고정 기준은 <see cref="SplitSettings.NewConcept"/>.</summary>
    public static WorkbenchMeta NewConcept() => new() { AnalysisBorn = true, Settings = SplitSettings.NewConcept };

    public void Pin(string raw) => PinnedTags.UnionWith(CandidateKeys.Of(raw));

    public bool IsPinned(string raw) => PinnedTags.Count > 0 && CandidateKeys.Of(raw).Any(PinnedTags.Contains);
}
