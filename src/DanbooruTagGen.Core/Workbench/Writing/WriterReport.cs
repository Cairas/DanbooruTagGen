using DanbooruTagGen.Core.Workbench.Reading;

namespace DanbooruTagGen.Core.Workbench.Writing;

/// <summary>문장 만들기 창의 상태 줄 문구. 원칙은 조용히 넘기지 않기 — 무엇을 몇 개 왜 뺐는지 한국어로 보인다.</summary>
public static class WriterReport
{
    public static string Batch(WriterBatch batch)
    {
        switch (batch.Failure)
        {
            case WriterFailure.Refused: return "모델이 이 요청을 거절했습니다 — 표현을 바꿔 보세요.";
            case WriterFailure.Unreadable: return "답을 읽지 못했습니다(형식) — 다시 해 보세요.";
        }
        var drops = Drops(batch);
        if (batch.Candidates.Count == 0) return "쓸 만한 후보가 없습니다" + (drops.Length > 0 ? " — " + drops : ".");
        return $"후보 {batch.Candidates.Count}개를 받았습니다." + (drops.Length > 0 ? " " + drops : "") + Trimmed(batch);
    }

    /// <summary>후보 줄 아래 표시(설계 2026-12-25): 덜어 낸 생김새와 살펴볼 말(<see cref="LineIssues"/>) — 거르지 않고 보여 준다. 할 말이 없으면 빈 문자열.</summary>
    /// <param name="owned">캐릭터 몫(설계 2026-12-28 R) — 가슴 크기는 생김새로, 옷 이름은 '옷'으로 보인다. 기본값이면 보이지 않는다.</param>
    public static string Note(bool looksTrimmed, string en, CharacterOwned owned = default)
    {
        var issues = LineIssues.Of(en, owned);
        static string Words(string kind, IReadOnlyList<string> found) =>
            found.Count == 0 ? "" : kind + " " + string.Join(", ", found.Distinct(StringComparer.OrdinalIgnoreCase).Select(w => "'" + w + "'"));
        var parts = new[] { Words("애매한 말", issues.Vague), Words("몸속 보기", issues.Inside), Words("없는 것", issues.Absent), Words("생김새", issues.Looks), Words("옷", issues.Clothing) }
            .Where(p => p.Length > 0).ToList();
        var check = parts.Count == 0 ? "" : "살펴볼 말: " + string.Join(" · ", parts) + " — 그대로 넣어도 되고, 다듬기로 고칠 수 있습니다.";
        var trimmed = looksTrimmed ? "여자의 생김새를 덜어 냈습니다(캐릭터 쪽에서 정함)." : "";
        return string.Join(" ", new[] { trimmed, check }.Where(s => s.Length > 0));
    }

    /// <summary>" 2개는 여자의 생김새를 덜어 냈습니다(캐릭터 쪽에서 정함)." — 덜어 낸 것이 없으면 빈 문자열(조용히 바꾸지 않기).</summary>
    private static string Trimmed(WriterBatch batch) =>
        batch.Candidates.Count(c => c.LooksTrimmed) is > 0 and var n ? $" {n}개는 여자의 생김새를 덜어 냈습니다(캐릭터 쪽에서 정함)." : "";

    /// <summary>나눠 받은 결과. 부탁한 만큼 못 받았으면 몇 개 중 몇 개인지와 까닭을 먼저 밝힌다.</summary>
    public static string Bulk(WriterBulkResult result, int asked)
    {
        int got = result.Batch.Candidates.Count;
        if (result.Stop == WriterBulkStop.Failed)
            return (got > 0 ? $"{asked}개 중 {got}개까지 받고 멈췄습니다 — " : "") + (result.Error ?? "모델을 쓸 수 없습니다.");
        if (result.Stop == WriterBulkStop.Done || got == 0) return Batch(result.Batch);
        var drops = Drops(result.Batch);
        if (result.Stop == WriterBulkStop.Stopped) return $"{asked}개 중 {got}개까지 받고 멈췄습니다. 받은 후보는 그대로 있습니다." + (drops.Length > 0 ? " " + drops : "") + Trimmed(result.Batch);
        return $"{asked}개 중 {got}개 — 이 요청으로는 새 후보가 더 나오지 않습니다(요청을 넓히거나 나눠 보세요)." + (drops.Length > 0 ? " " + drops : "") + Trimmed(result.Batch);
    }

    /// <summary>모델 요청에 걸린 시간(설계 2026-12-25 B — 빨라졌는지 사용자가 말할 수 있게): "걸린 시간 12초.", 1분부터 "1분 15초", 1초 안이면 "1초 미만".
    /// <paramref name="started"/>: 시작할 때 모델이 꺼져 있었다 — 켜는 시간이 섞였다고 붙인다.
    /// <paramref name="warm"/>: 켜는 데 걸린 시간(설계 2026-12-26 E) — 알면 둘로 나눠 "(모델 켜기 25초 · 쓰기 15초)". 0이거나 전체보다 길면 모르는 것으로 본다.</summary>
    public static string Took(TimeSpan took, bool started = false, TimeSpan? warm = null)
    {
        if (!started) return $"걸린 시간 {Span(took)}.";
        if (warm is not { } w || w <= TimeSpan.Zero || w >= took) return $"걸린 시간 {Span(took)}(모델 켜기 포함).";
        return $"걸린 시간 {Span(took)}(모델 켜기 {Span(w)} · 쓰기 {Span(took - w)}).";
    }

    /// <summary>켜는 데 걸린 시간: 요청한 때(<paramref name="asked"/>) 뒤에 켜졌으면(<paramref name="readyAt"/>) 그 사이. 앞서 켜져 있었거나 모르면 null.</summary>
    public static TimeSpan? Warm(DateTime asked, DateTime? readyAt) => readyAt is { } ready && ready >= asked ? ready - asked : null;

    private static string Span(TimeSpan span)
    {
        int seconds = (int)Math.Round(span.TotalSeconds, MidpointRounding.AwayFromZero);
        return span.TotalSeconds < 1 ? "1초 미만"
            : seconds < 60 ? $"{seconds}초"
            : seconds % 60 == 0 ? $"{seconds / 60}분" : $"{seconds / 60}분 {seconds % 60}초";
    }

    public static string Refine(RefineResult result) => result.Outcome switch
    {
        RefineOutcome.Changed => "다듬었습니다. ↶로 이전 문장으로 돌릴 수 있습니다." + (result.Candidate is { LooksTrimmed: true } ? " 모델이 넣은 여자의 생김새는 덜어 냈습니다." : ""),
        RefineOutcome.Unchanged => "바뀐 것이 없습니다 — 지시를 바꿔 보세요.",
        RefineOutcome.Refused => "모델이 이 지시를 거절했습니다 — 원문을 그대로 둡니다. 표현을 바꿔 보세요.",
        RefineOutcome.Unreadable => "답을 읽지 못했습니다(형식) — 원문을 그대로 둡니다.",
        _ => $"다듬은 문장을 뺐습니다({ReasonOf(result.Reason)}) — 원문을 그대로 둡니다.",
    };

    /// <summary>"5개 중 2개는 거절이라, 1개는 비슷해서 뺐습니다."(많은 까닭부터). 뺀 것이 없으면 빈 문자열.</summary>
    private static string Drops(WriterBatch batch)
    {
        if (batch.DroppedDirections is { Count: > 0 } lost)
            return string.Join(", ", lost.GroupBy(l => l.Reason).OrderByDescending(g => g.Count()).ThenBy(g => g.Key)
                       .Select(g => Topic(string.Join(" · ", g.Select(l => l.Label))) + " " + Because(g.Key))) + " 뺐습니다.";
        var parts = batch.Dropped.Where(d => d.Value > 0).OrderByDescending(d => d.Value).ThenBy(d => d.Key)
            .Select(d => $"{d.Value}개는 {Because(d.Key)}").ToList();
        if (parts.Count == 0) return "";
        int total = batch.Candidates.Count + batch.Dropped.Values.Sum();
        return $"{total}개 중 " + string.Join(", ", parts) + " 뺐습니다.";
    }

    /// <summary>"직후는" · "표정·시선은" — 끝 글자에 받침이 있으면 "은".</summary>
    private static string Topic(string words)
    {
        char last = words.Length > 0 ? words[^1] : ' ';
        bool batchim = last is >= '가' and <= '힣' && (last - '가') % 28 != 0;
        return words + (batchim ? "은" : "는");
    }

    private static string Because(DropReason reason) => reason switch
    {
        DropReason.Empty => "비어 있어서",
        DropReason.Refusal => "거절이라",
        DropReason.NotEnglish => "영어가 아니라서",
        DropReason.Banned => "나이 같은 쓸 수 없는 낱말 때문에",
        DropReason.TooLong => "너무 길어서",
        DropReason.Avoided => "피할 낱말을 써서",
        DropReason.TooShort => "너무 짧아져서",
        _ => "비슷해서",
    };

    private static string ReasonOf(DropReason? reason) => reason switch
    {
        DropReason.Empty => "빈 답",
        DropReason.Refusal => "거절",
        DropReason.NotEnglish => "영어가 아닌 글자",
        DropReason.Banned => "나이 같은 쓸 수 없는 낱말",
        DropReason.TooLong => "낱말 한도 넘음",   // 긴 줄은 한도가 30이 아니다(설계 2026-12-30 AK)
        DropReason.Avoided => "피할 낱말을 씀",
        DropReason.TooShort => "원래보다 많이 짧아져 그림 내용이 빠짐",
        _ => "이미 있는 문장과 거의 같음",
    };
}
