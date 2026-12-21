using System.Text;
using System.Text.RegularExpressions;
using DanbooruTagGen.Core.Models;

namespace DanbooruTagGen.Core.Generation;

/// <summary>고른 태그를 모델이 배운 표기로 바꾼다. 출력 줄을 만들 때만 쓴다 — 저장된 글과 판정에 쓰는 이름은 바꾸지 않는다.</summary>
internal static partial class OutputNotation
{
    private const string ArtistMark = "@";
    private const string ScoreHead = "score_";

    /// <summary>점수 태그(<c>score_7</c>, <c>score_8_up</c>). 이것을 아는 모델(Anima · Pony)은 밑줄째로 배워서, 공백으로 바꾸면 다른 말이 된다.</summary>
    [GeneratedRegex(@"(?<![\p{L}\p{N}_])score_\d+(?:_up)?(?![\p{L}\p{N}_])", RegexOptions.IgnoreCase)]
    private static partial Regex ScoreTag();

    /// <summary>'_'를 공백으로. <c>@_@</c>처럼 **글자가 없는 기호 태그**는 건드리지 않는다(바꾸면 "@ @"가 되어 뜻을 잃는다). 점수 태그의 밑줄도 남긴다.</summary>
    public static string Spaced(string text)
    {
        if (!text.Any(char.IsLetter)) return text;
        if (!text.Contains(ScoreHead, StringComparison.OrdinalIgnoreCase)) return text.Replace('_', ' ');

        var result = new StringBuilder(text.Length);
        int from = 0;
        foreach (var score in ScoreTag().EnumerateMatches(text))
        {
            result.Append(text[from..score.Index].Replace('_', ' ')).Append(text, score.Index, score.Length);
            from = score.Index + score.Length;
        }
        return result.Append(text[from..].Replace('_', ' ')).ToString();
    }

    /// <summary>사전의 작가 이름 앞에 <c>@</c>를 붙인다. Anima는 @가 없으면 작가 태그가 거의 듣지 않는다(공식 모델 카드).
    /// 따로 쓴 태그만 본다 — 문장 속에 섞인 이름은 그대로 둔다. 이미 @가 붙은 것은 사전에 없는 이름이라 두 번 붙지 않는다.</summary>
    public static string WithArtistMarks(string text, ITagLookup tags)
    {
        StringBuilder? result = null;
        int from = 0, copied = 0;
        foreach (var piece in TagKey.Split(text))
        {
            int at = text.IndexOf(piece.Text, from, StringComparison.Ordinal);
            if (at < 0) continue;
            from = at + piece.Text.Length;
            if (tags.Lookup(piece.Key)?.Category != TagCategory.Artist) continue;
            (result ??= new StringBuilder(text.Length + ArtistMark.Length)).Append(text, copied, at - copied).Append(ArtistMark);
            copied = at;
        }
        return result is null ? text : result.Append(text, copied, text.Length - copied).ToString();
    }
}
