using System.Text.RegularExpressions;

namespace DanbooruTagGen.Core.Workbench.Reading;

/// <summary>자동 다듬기가 고칠 문제 종류(자율 정책 C, 설계 2026-12-25): 고른 것만 앱이 고치고, 나머지는 확인 창의 문제 표시로만 남는다.
/// <see cref="All"/>은 글로 찾는 네 종류다. <see cref="Unseen"/>(그림에 없는 것, 설계 2026-12-26 E)은 그림과 맞대봐야 알아 <see cref="All"/>에 넣지 않는다 —
/// 예전 설정(모두 = 15)을 그대로 읽으면 이 칸은 꺼져 있다. <see cref="LeftOut"/>(글에 빠진 것, 설계 2026-12-30 AL)도 맞대보기에서 찾고, 고치는 대신 더한다 —
/// 설정에는 따로 저장해 예전 설정 파일에서도 켜진 채 읽힌다(Settings.AddLeftOut).</summary>
[Flags]
public enum IssueKinds { None = 0, Looks = 1, Absent = 2, Vague = 4, Inside = 8, All = Looks | Absent | Vague | Inside, Unseen = 16, LeftOut = 32 }

/// <summary>장면 문장에 남은 고칠 것(설계 2026-12-24): 지우고도 남은 여자의 생김새, 없는 것을 말하는 말(그림 모델은 말한 것을 그려 넣는다 —
/// docs/tagqna-tips.md), 추측 · 추상 · 돌려 말하기(그릴 것이 없다), 몸속 보기(x-ray · 단면 — 몸에 구멍처럼 그려진다, 설계 2026-12-25).
/// 모델 없이 글로만 찾는다. 나온 만큼 담는다 — 고친 답이 나아졌는지 <see cref="Count"/>로 본다.</summary>
public sealed partial record LineIssues(IReadOnlyList<string> Looks, IReadOnlyList<string> Absent, IReadOnlyList<string> Vague, IReadOnlyList<string> Inside)
{
    /// <summary>남은 옷 이름(<see cref="ClothingWords.Found"/>) — 옷이 캐릭터 몫일 때만(<see cref="CharacterOwned.Clothing"/>, 설계 2026-12-28 R).
    /// 자동 다듬기 종류로는 생김새(<see cref="IssueKinds.Looks"/>)가 함께 켠다 — 저장된 설정값은 그대로다.</summary>
    public IReadOnlyList<string> Clothing { get; init; } = [];

    public int Count => Looks.Count + Absent.Count + Vague.Count + Inside.Count + Clothing.Count;

    public bool Any => Count > 0;

    /// <summary>고른 종류만 남긴 것 — 자동 다듬기가 짚어 줄 것.</summary>
    public LineIssues Only(IssueKinds kinds) => new(
        kinds.HasFlag(IssueKinds.Looks) ? Looks : [], kinds.HasFlag(IssueKinds.Absent) ? Absent : [],
        kinds.HasFlag(IssueKinds.Vague) ? Vague : [], kinds.HasFlag(IssueKinds.Inside) ? Inside : [])
    {
        Clothing = kinds.HasFlag(IssueKinds.Looks) ? Clothing : [],
    };

    private static readonly LineIssues None = new([], [], [], []);

    /// <param name="owned">캐릭터 몫 — 가슴 크기면 생김새에 크기 말을, 옷이면 <see cref="Clothing"/>에 옷 이름을 더한다. 기본값이면 지금과 같다.</param>
    public static LineIssues Of(string en, CharacterOwned owned = default) =>
        string.IsNullOrWhiteSpace(en) ? None
        : new(LookWords.Found(en, owned.BreastSize), Found(AbsentWords(), en), Found(VagueWords(), en), Found(InsideWords(), en))
        {
            Clothing = owned.Clothing ? ClothingWords.Found(en, owned.Keep) : [],
        };

    // 낱말 전체만 — nose · knot · notice는 아니다.
    [GeneratedRegex(@"\b(?:not|no|without|never|nothing|none|neither|nor|nobody|nowhere|cannot|missing|absent|lacks?|lacking)\b|\b[a-z]+n['’]t\b",
        RegexOptions.IgnoreCase)]
    private static partial Regex AbsentWords();

    // 추측(seems · maybe …)과 그릴 것이 없는 추상 말(taboo · atmosphere …). appear는 "appears to"만 — "a man appears in the doorway"는 보이는 일이다.
    [GeneratedRegex(
        @"\b(?:seem(?:s|ed|ingly)?|appear(?:s|ed|ing)?\s+to|apparently|possibly|perhaps|maybe|might|could\s+be|may\s+be|likely|probably|presumably|" +
        @"suggest\w*|impl(?:y|ies|ied|ying)|as\s+if|as\s+though|somehow|something|sort\s+of|kind\s+of|" +
        @"taboo|betray\w*|violat\w*|illicit|forbidden|secret(?:ly)?|intima\w*|sensual\w*|passion\w*|atmosphere|mood|sense\s+of|conve(?:y|ys|ying)|evok(?:e|es|ing)|" +
        // 돌려 말하기(설계 2026-12-25) — 몸과 행위는 바로 이름으로. member · core처럼 다른 뜻이 흔한 말은 넣지 않는다.
        @"mak(?:e|es|ing)\s+love|lovemaking|love-making|private\s+(?:parts?|areas?|regions?)|nether\s+regions?|nethers|womanhood|manhood|" +
        @"(?:most\s+)?sensitive\s+(?:spots?|areas?|places?)|down\s+there|lower\s+regions?)\b",
        RegexOptions.IgnoreCase)]
    private static partial Regex VagueWords();

    // 몸속 보기. 자궁 문신(womb tattoo · womb mark)은 겉에 있는 것이고, "inside her"만으로는 흔한 삽입 묘사라 넣지 않는다.
    // 자연어로 쓴 것(설계 2026-12-25 D): 안쪽 벽 · 속 · 속살 · 관(canal) · 배를 뚫고 보임 · 안을 보임. 볼록한 배(stomach bulge)는 겉에서 본 것이라 넣지 않는다.
    [GeneratedRegex(
        @"\b(?:x-?rays?|cross-?sections?|cutaways?|internal\s+views?|inside\s+(?:her|his|the)\s+(?:womb|uterus|stomach|belly|abdomen)|" +
        @"(?:inner|vaginal|anal|rectal|pussy)\s+walls?|walls?\s+of\s+(?:her|his|the)\s+(?:pussy|vagina|anus|rectum|asshole|womb)|insides|" +
        @"(?:inner|internal)\s+(?:flesh|organs?|anatomy)|(?:interior|inside)\s+of\s+(?:her|his|the)\s+(?:pussy|vagina|anus|rectum|asshole|body|belly|stomach)|" +
        @"(?:vaginal|rectal|anal|body)\s+(?:cavity|canal)|birth\s+canal|" +
        @"(?:visible|seen|shown|outlined)\s+(?:through|beneath|under)\s+(?:her|his|the)\s+(?:skin|belly|stomach|abdomen)|" +
        @"show(?:s|ing)?\s+the\s+inside|views?\s+inside\s+(?:her|his|the)\s+(?:body|belly|stomach|pussy|vagina|womb)|" +
        @"womb(?![\s-]+(?:tattoo|mark|crest|pattern))|uterus|ovar(?:y|ies)|cervix|sperm\s+cells?|ovum|egg\s+cells?|" +
        @"see-through\s+(?:body|belly|stomach|skin)|transparent\s+(?:body|belly|stomach|skin))\b",
        RegexOptions.IgnoreCase)]
    private static partial Regex InsideWords();

    /// <summary>추측 · 추상 말(<see cref="Vague"/>)이 있는가 — 그림 · 캐릭터 몫과 상관없어 낱말만 본다. [문제 고치기]가 JoyCaption에게 그림을 다시 보게 할지(2026-12-29 AF).</summary>
    public static bool HasVague(string en) => VagueWords().IsMatch(en);

    private static List<string> Found(Regex words, string en) => words.Matches(en).Select(m => m.Value).ToList();
}
