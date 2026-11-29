namespace DanbooruTagGen.Mcp.Services;

public static class TextCut
{
    /// <summary>글자 수로 자르되 이모지(서로게이트 쌍) 가운데는 자르지 않는다. 잘렸으면 끝에 …를 붙인다(길이 안에서).</summary>
    public static string Cut(string text, int max)
    {
        if (text.Length <= max) return text;
        int end = Math.Max(0, max - 1);
        if (end > 0 && char.IsHighSurrogate(text[end - 1])) end--;
        return text[..end] + "…";
    }
}
