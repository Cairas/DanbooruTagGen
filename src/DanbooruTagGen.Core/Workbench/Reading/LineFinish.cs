namespace DanbooruTagGen.Core.Workbench.Reading;

/// <summary>넣을 문장 다듬기 — 분석이 넣는 문장과 고치기 도구가 넣는 문장이 같은 거름을 지난다.
/// 가중치 문법을 깨는 글자를 빼고(<see cref="SentenceGuard.Clean"/>), 금지어를 고치고(<see cref="SentenceGuard.Repair"/>), 여자의 생김새를 덜어 낸다.</summary>
public static class LineFinish
{
    /// <summary>못 고치는 금지어가 있으면 null.</summary>
    public static string? En(string en) => SentenceGuard.Repair(SentenceGuard.Clean(en)) is { } s ? LookWords.Strip(s) : null;

    /// <summary>못 고치면 빈 글.</summary>
    public static string Ko(string ko) => SentenceGuard.Repair(SentenceGuard.Clean(ko)) is { } s ? LookWords.StripKo(s) : "";
}
