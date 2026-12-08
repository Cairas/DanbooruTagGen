namespace DanbooruTagGen.Core.Workbench.Writing;

/// <summary>요청에 든 한국어 체위 · 표현 낱말의 뜻(실측 2026-12-09: 8B 모델이 "후배위"를 누운 자세로 읽었다).
/// 요청에 든 낱말만 프롬프트에 붙인다. 긴 낱말이 먼저 — "역기승위"에서 "기승위"를 따로 잡지 않는다.</summary>
public static class WriterGlossary
{
    private static readonly (string Word, string Meaning)[] Words =
    {
        ("후배위", "sex from behind (doggy style): she is on all fours or bent forward and her partner takes her from behind"),
        ("정상위", "missionary position: she lies on her back and her partner is on top of her, facing her"),
        ("역기승위", "reverse cowgirl: she sits astride her partner and rides him, facing away from him"),
        ("기승위", "cowgirl position: she sits astride her partner and rides him, facing him"),
        ("측위", "side position (spooning): both lie on their sides, her partner behind her"),
        ("입위", "standing sex: both are standing"),
        ("대면좌위", "she sits in her partner's lap facing him during sex"),
        ("배면좌위", "she sits in her partner's lap facing away from him during sex"),
        ("아헤가오", "ahegao: eyes rolled up, tongue out, face overwhelmed by pleasure"),
        ("사후", "right after sex"),
    };

    public static IReadOnlyList<(string Word, string Meaning)> For(string request)
    {
        var found = new List<(string Word, string Meaning)>();
        foreach (var entry in Words.OrderByDescending(w => w.Word.Length))
        {
            if (!request.Contains(entry.Word, StringComparison.Ordinal)) continue;
            if (found.Any(f => f.Word.Contains(entry.Word, StringComparison.Ordinal))) continue;
            found.Add(entry);
        }
        return found;
    }
}
