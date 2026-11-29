using System.Security.Cryptography;
using System.Text;

namespace DanbooruTagGen.Mcp.Services;

/// <summary>레시피 파일의 글. 해시로 "읽은 뒤 바뀌었는가"를 판정한다.</summary>
public sealed class RecipeDoc
{
    /// <summary>내용 해시. 줄바꿈 차이는 무시한다 — 앱이 저장하면서 LF를 CRLF로 바꾼 것만으로 "바뀜"이 되지 않게.</summary>
    public static string HashOf(string fileText) =>
        Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(fileText.Replace("\r\n", "\n"))))[..12].ToLowerInvariant();
}
