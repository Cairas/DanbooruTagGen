using System.Text.RegularExpressions;
using DanbooruTagGen.Core.Workbench.Reading;

namespace DanbooruTagGen.Core.Workbench.Writing;

/// <summary>후보를 뺀 까닭. 창의 상태 줄과 기록에 그대로 보인다.</summary>
/// <summary><see cref="Avoided"/>: [다른 말로]로 피하라고 한 낱말을 쓴 후보(<see cref="WriterRepeats.Uses"/>).</summary>
public enum DropReason { Empty, Refusal, NotEnglish, Banned, TooLong, Similar, Avoided }

/// <summary>모델이 준 후보를 레시피에 넣어도 되는지 본다. 순서: 다듬기(괄호·따옴표 제거) → 빈 것 → 거절 → 영어가 아닌 글자
/// → 금지어(고치거나 뺌) → 여자의 생김새 덜기(<see cref="LookWords"/>, 사용자 우선순위 1 — 컨셉 제작이지 캐릭터 제작이 아니다)
/// → 30낱말 초과 → 이미 있는 문장과 거의 같음. 한국어 뜻은 보기용이라 한글이 없으면 비우기만 한다.</summary>
public static partial class WriterFilter
{
    public const int MaxWords = 30;
    public const double SimilarAt = 0.8;

    private static readonly HashSet<string> StopWords = new(StringComparer.Ordinal)
        { "a", "an", "the", "and", "with", "of", "to", "in", "on", "at", "her", "his", "is", "are" };

    // 그림 생성용 문장은 1인칭을 쓰지 않는다 — "I can't / I'm sorry / as an AI"로 시작하는 말은 거절로 본다.
    [GeneratedRegex(@"\b(I\s*(can't|can’t|cannot|can not|won't|won’t|will not|am unable|'m unable|am not able|must decline|apologi[sz]e)|I'm sorry|I’m sorry|I am sorry|as an AI|I'm not comfortable|I am not comfortable)\b", RegexOptions.IgnoreCase)]
    private static partial Regex RefusalEn();

    [GeneratedRegex(@"죄송|도와드릴 수 없|만들어 드릴 수 없|작성할 수 없|생성할 수 없|제공할 수 없|만들 수 없|들어드릴 수 없|부적절")]
    private static partial Regex RefusalKo();

    [GeneratedRegex(@"[^\p{L}\p{N}']+")]
    private static partial Regex NonWord();

    public static bool IsRefusal(string text) => RefusalEn().IsMatch(text) || RefusalKo().IsMatch(text);

    /// <summary>넣어도 되면 (다듬은 후보, null), 아니면 (null, 까닭). <paramref name="against"/>는 레시피에 이미 있는 문장과 화면의 다른 후보.</summary>
    public static (WriterCandidate? Kept, DropReason? Reason) Check(WriterCandidate raw, IReadOnlyCollection<string> against) => Check(raw, against, MaxWords);

    /// <summary><see cref="Check(WriterCandidate, IReadOnlyCollection{string})"/>와 같되 낱말 한도를 부르는 쪽이 준다(장면 문장 · 전제는 더 길다).
    /// <paramref name="keepLooks"/>: 생김새를 덜지 않는다 — 다듬을 원문에 이미 생김새가 있을 때(사람이 쓴 것이라 일부러일 수 있다).
    /// 덜어 냈으면 <see cref="WriterCandidate.LooksTrimmed"/>.</summary>
    public static (WriterCandidate? Kept, DropReason? Reason) Check(WriterCandidate raw, IReadOnlyCollection<string> against, int maxWords, bool keepLooks = false)
    {
        var en = SentenceGuard.Clean(raw.En ?? "");
        if (en.Length == 0) return (null, DropReason.Empty);
        if (IsRefusal(en) || IsRefusal(raw.Ko ?? "")) return (null, DropReason.Refusal);
        if (en.Any(c => char.IsLetter(c) && !IsLatin(c))) return (null, DropReason.NotEnglish);
        if (SentenceGuard.Repair(en) is not { } repaired) return (null, DropReason.Banned);
        var stripped = keepLooks ? repaired : LookWords.Strip(repaired);
        bool trimmed = !string.Equals(stripped, repaired, StringComparison.Ordinal);
        repaired = stripped;
        if (repaired.Length == 0) return (null, DropReason.Empty);
        if (repaired.Split(' ', StringSplitOptions.RemoveEmptyEntries).Length > maxWords) return (null, DropReason.TooLong);
        if (against.Any(a => Overlap(repaired, a) >= SimilarAt)) return (null, DropReason.Similar);

        var ko = SentenceGuard.Repair(SentenceGuard.Clean(raw.Ko ?? "")) ?? "";
        if (!keepLooks) ko = LookWords.StripKo(ko);
        return (new WriterCandidate(repaired, ReadingParser.HasHangul(ko) ? ko : "", raw.Direction) { LooksTrimmed = trimmed }, null);
    }

    /// <summary>낱말 겹침(자카드): 소문자, 문장부호와 흔한 짧은 말을 뺀 낱말 집합끼리. 둘 중 하나가 비면 0.</summary>
    public static double Overlap(string a, string b)
    {
        var x = Words(a);
        var y = Words(b);
        if (x.Count == 0 || y.Count == 0) return 0;
        int both = x.Count(y.Contains);
        return (double)both / (x.Count + y.Count - both);
    }

    private static HashSet<string> Words(string text) =>
        NonWord().Split(text.ToLowerInvariant()).Where(w => w.Length > 0 && !StopWords.Contains(w)).ToHashSet(StringComparer.Ordinal);

    /// <summary>라틴 글자(기본 · 확장 A/B · 확장 추가). 악센트가 붙은 영어 외래어(café)는 통과시킨다.</summary>
    private static bool IsLatin(char c) => c <= 'ɏ' || c is >= 'Ḁ' and <= 'ỿ';
}
