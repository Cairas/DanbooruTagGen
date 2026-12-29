namespace DanbooruTagGen.Core.Workbench.Writing;

/// <summary>후보마다 붙일 표시(<see cref="CandidateClash.Note"/> — 없으면 null, 후보 순서 그대로)와 상태 줄에 쓸 한 줄(<see cref="CandidateClash.Summary"/>).</summary>
public sealed record ClashNotes(IReadOnlyList<string?> Notes, string Summary);

/// <summary>후보 옆에 바로 짚기(설계 2026-12-29 AH B): 문장 만들기의 후보마다 큰 자세 · 장소를 한 번 읽고(<see cref="CoherenceCheck.ReadScenesAsync"/>),
/// 카드마다 기억해 둔 자세 · 장소(<see cref="WorkbenchMeta.SceneLabels"/>)와 앱이 견준다 — 후보마다 카드 × 후보 짝을 묻지 않는다(수백 장에서 느리다).
/// 보이기만 한다: 거르지 않고 넣기를 막지 않는다. 표정 · 상태 같은 그 밖의 충돌은 [어긋난 조합 찾기]가 본다.</summary>
public static class CandidateClash
{
    /// <summary>자세가 적힌 후보와 켜진 자세 · 체위 축(그 축 자신은 빼고)이 함께 나올 때.</summary>
    public const string PoseOwnedNote = "자세가 적혀 있음 — 켜진 자세 · 체위 축과 부딪힐 수 있음";

    /// <summary>후보 줄에 붙일 한 줄. 부딪히는 것이 없으면 null.</summary>
    /// <param name="candidate">후보에서 읽은 자세 · 장소.</param>
    /// <param name="cards">자세 · 장소를 읽어 둔 켜진 카드(읽지 못한 카드는 넣지 않는다). 자세가 none인 카드는 어떤 자세든 붙어 세지 않는다.</param>
    /// <param name="forAxis">축 · 새 축 · 공용 풀 자리 — 후보가 어느 카드에든 붙는다. 카드 자리는 다른 카드와 갈마들어 카드와 견주지 않는다.</param>
    /// <param name="poseOwned">자세 · 체위 축이 켜져 있다(쓰는 축 자신은 뺀 것).</param>
    public static string? Note(SceneLabel candidate, IReadOnlyList<(string Where, SceneLabel Label)> cards, bool forAxis, bool poseOwned)
    {
        var parts = new List<string>(3);
        var posture = candidate.Posture.Trim();
        var place = candidate.Place.Trim();
        if (forAxis && cards.Count > 0)
        {
            var differ = cards.Where(c => CoherenceCheck.PosturesDiffer(c.Label.Posture, posture)).ToList();
            if (differ.Count > 0)
                parts.Add($"장면 {cards.Count}개 중 {differ.Count}개와 자세가 다름(후보: {CoherenceCheck.PostureKo[posture]} · " +
                          $"예: {differ[0].Where} — {CoherenceCheck.PostureKo[differ[0].Label.Posture]})");
            var away = CoherenceCheck.Stated(place)
                ? cards.Where(c => CoherenceCheck.Stated(c.Label.Place) && !CoherenceCheck.SamePlace(PlaceCore(c.Label.Place), PlaceCore(place))).ToList()
                : [];
            if (away.Count > 0)
                parts.Add($"장면 {cards.Count}개 중 {away.Count}개와 장소가 다름(후보: {place} · 예: {away[0].Where} — {away[0].Label.Place})");
        }
        if (poseOwned && CoherenceCheck.Stated(posture)) parts.Add(PoseOwnedNote);
        return parts.Count > 0 ? string.Join(" / ", parts) : null;
    }

    private static readonly HashSet<string> LeadingWords = new(StringComparer.OrdinalIgnoreCase)
        { "in", "on", "at", "inside", "by", "near", "under", "the", "a", "an", "her", "his", "their" };

    /// <summary>장소 말의 앞말(전치사 · 관사 · 소유격)을 뗀 것 — 모델은 "on the bed" · "bedroom"처럼 적어 글자로만 견주면 같은 곳도 다르다고 나온다.</summary>
    private static string PlaceCore(string place)
    {
        var words = place.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        int i = 0;
        while (i < words.Length - 1 && LeadingWords.Contains(words[i])) i++;
        return string.Join(' ', words.Skip(i));
    }

    /// <summary>상태 줄 한 줄: 견준 후보 수와 표시한 수, 읽지 못해 견주지 않은 카드 · 후보 수.</summary>
    public static string Summary(int candidates, int marked, int unreadCards, int unreadCandidates)
    {
        var text = marked > 0
            ? $"후보 {candidates}개 중 {marked}개에 장면 · 자세 축과 부딪힐 수 있는 곳을 표시했습니다(후보 아래 갈색 줄 — 넣기는 막지 않습니다)."
            : $"후보 {candidates}개를 장면 · 자세 축과 견주었습니다 — 부딪히는 자세 · 장소는 없습니다.";
        var unread = new List<string>(2);
        if (unreadCards > 0) unread.Add($"카드 {unreadCards}장");
        if (unreadCandidates > 0) unread.Add($"후보 {unreadCandidates}개");
        if (unread.Count == 0) return text;
        var particle = unreadCandidates > 0 ? "는" : "은";   // 끝 낱말(개 / 장)에 맞춘다
        return $"{text} {string.Join(" · ", unread)}{particle} 읽지 못해 견주지 않았습니다.";
    }
}
