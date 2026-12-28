namespace DanbooruTagGen.Core.Workbench.Reading;

/// <summary>확인 창의 [문제 고치기]가 고칠 것(설계 2026-12-26 F): 문제 낱말(<see cref="LineIssues"/>), 그림과 맞대보기가 짚고 글에 아직 남은 곳,
/// 태거에 없는 남자, 사람 수보다 많은 손(<see cref="HandsOver"/>), 너무 긴 글. 판단은 <see cref="PictureLineCheck"/>의 ⚠와 같다.
/// 문장을 다시 받아야 하는 것(못 만듦 · 너무 짧음 · 똑같음)은 들지 않는다. <see cref="Most"/>: 이보다 길면 너무 김(고른 길이 — <see cref="SceneLengths.MostWords"/>).</summary>
public sealed record LineProblems(LineIssues Issues, IReadOnlyList<string> Unseen, bool Man, int Hands, int? Persons, int Words, int Most)
{
    /// <summary>사람 수를 아는 그림에서 한 사람에 둘을 넘는 손의 수. 모르면 0.</summary>
    public int HandsOver => Persons is int persons ? Math.Max(0, Hands - persons * 2) : 0;

    public bool TooLong => Words > Most;

    /// <summary>문제의 수: 짚은 낱말 · 남은 곳마다 하나, 남자 하나, 넘는 손마다 하나, 너무 김 하나.</summary>
    public int Count => Issues.Count + Unseen.Count + (Man ? 1 : 0) + HandsOver + (TooLong ? 1 : 0);

    public bool Any => Count > 0;

    /// <summary>남은 문제의 이름(알림에 쓴다).</summary>
    public IReadOnlyList<string> Names
    {
        get
        {
            var names = new List<string>();
            if (Issues.Looks.Count > 0) names.Add("생김새");
            if (Issues.Clothing.Count > 0) names.Add("옷");
            if (Issues.Absent.Count > 0) names.Add("없는 것을 말하는 말");
            if (Issues.Vague.Count > 0) names.Add("추측 · 추상 말");
            if (Issues.Inside.Count > 0) names.Add("몸속 보기");
            if (Unseen.Count > 0) names.Add("그림에 없는 것");
            if (Man) names.Add("남자");
            if (HandsOver > 0) names.Add("손 개수");
            if (TooLong) names.Add("너무 김");
            return names;
        }
    }

    /// <summary><paramref name="en"/>의 문제. <paramref name="image"/>: 태거 점수(남자 · 사람 수 — 없으면 보지 않는다),
    /// <paramref name="unseen"/>: 그림과 맞대보기가 짚은 말(글에 남은 것만 센다). <paramref name="size"/>: 장면 문장 길이(너무 김의 기준).
    /// <paramref name="owned"/>: 캐릭터 몫(<see cref="LineIssues.Of"/>).</summary>
    public static LineProblems Of(string en, AnalyzedImage? image, IReadOnlyList<string>? unseen, SceneLength size = SceneLengths.Default,
        CharacterOwned owned = default)
    {
        en = en.Trim();
        bool man = image is { General.Count: > 0 } && PictureLineCheck.MentionsMan(en) && !PictureCast.ManTagged(image);
        int? persons = image is null ? null : PictureCast.Of(image).Persons;
        return new(LineIssues.Of(en, owned), unseen is { Count: > 0 } ? PictureCheck.Remaining(en, unseen) : [], man, PictureLineCheck.Hands(en), persons,
            en.Split(' ', StringSplitOptions.RemoveEmptyEntries).Length, size.MostWords());
    }

    /// <summary>어느 종류도 <paramref name="before"/>보다 늘지 않았다(고친 답이 다른 문제를 새로 만들지 않았다).</summary>
    public bool NoWorseThan(LineProblems before) =>
        Issues.Looks.Count <= before.Issues.Looks.Count && Issues.Clothing.Count <= before.Issues.Clothing.Count && Issues.Absent.Count <= before.Issues.Absent.Count
        && Issues.Vague.Count <= before.Issues.Vague.Count && Issues.Inside.Count <= before.Issues.Inside.Count
        && Unseen.Count <= before.Unseen.Count && (!Man || before.Man) && HandsOver <= before.HandsOver && (!TooLong || before.TooLong);
}

/// <summary>[문제 고치기]의 답: 고친 줄(뜻을 못 받았으면 빈 뜻)과 아직 남은 문제 · 물은 수. 받을 답이 하나도 없었으면 <see cref="Line"/>은 null(<see cref="Left"/>는 처음 문제).
/// <see cref="Miss"/>: 마지막에 더 고치지 못한 까닭(다 고쳤으면 <see cref="FixMiss.None"/>), <see cref="Blocked"/>: 버린 답의 못 쓰는 낱말.</summary>
public sealed record ProblemFix(SceneLine? Line, LineProblems Left, int Asks, FixMiss Miss = FixMiss.None, IReadOnlyList<string>? Blocked = null)
{
    /// <summary>길게 쓴 답을 끝내 받지 못해 짧은 답을 썼다(설계 2026-12-27 N): 처음 낱말 수 → 쓴 답의 낱말 수. 아니면 null.</summary>
    public (int From, int To)? Shrunk { get; init; }

    /// <summary>끝내 못 고쳐 앱이 뺀 곳(마디나 문장)의 수(설계 2026-12-27 P) — 알림에 밝히고, ↶로 되돌린다.</summary>
    public int Cut { get; init; }
}

/// <summary>고친 답을 받지 않은 까닭(설계 2026-12-27 — 알림에 밝힌다).</summary>
public enum FixMiss
{
    None,
    /// <summary>답을 읽지 못했다(JSON이 아님 · 잘림).</summary>
    Unreadable,
    /// <summary>못 쓰는 낱말(<see cref="SentenceGuard"/>)이 들어 버렸다.</summary>
    Blocked,
    /// <summary>앞 문장을 그대로 돌려줬다.</summary>
    Same,
    /// <summary>처음보다 너무 짧아졌다.</summary>
    Short,
    /// <summary>문제가 줄지 않았거나 다른 종류의 문제가 생겼다.</summary>
    NotFewer,
}
