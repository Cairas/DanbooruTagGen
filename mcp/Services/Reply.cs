using System.Globalization;

namespace DanbooruTagGen.Mcp.Services;

/// <summary>도구 결과 끝에 붙는 한 줄(진행 중인 작업과 지금 볼 룰).</summary>
public interface IFooter
{
    string Line(string tool);
}

/// <summary>작업 기록이 붙기 전의 빈 꼬리말.</summary>
public sealed class NoFooter : IFooter
{
    public string Line(string tool) => "";
}

/// <summary>도구 결과의 길이를 묶는다. 결과가 길면 대화 압축이 빨라져 룰과 합의가 먼저 사라지므로,
/// 넘치는 것은 reports/에 전부 쓰고 앞부분과 경로만 준다.</summary>
public sealed class Reply(McpPaths paths, WriteGate gate, IFooter footer)
{
    public const int Lines = 30, Chars = 4000;
    public const int DetailLines = 120, DetailChars = 12000;
    /// <summary>잘렸을 때 붙는 "전체: 경로" 줄과 빈 줄이 차지하는 줄 수.</summary>
    private const int SpillLines = 2;

    public string Build(string tool, string body, bool detail = false)
    {
        body = body.Replace("\r\n", "\n").TrimEnd();
        var tail = "\n\n" + footer.Line(tool);
        int maxLines = (detail ? DetailLines : Lines) - 2;
        int maxChars = (detail ? DetailChars : Chars) - tail.Length;
        var lines = body.Split('\n');
        if (lines.Length <= maxLines && body.Length <= maxChars) return body + tail;

        var file = Path.Combine(paths.Sub("reports"),
            $"{DateTime.Now.ToString("yyyyMMdd-HHmmss-fff", CultureInfo.InvariantCulture)}-{tool}-{Guid.NewGuid().ToString("N")[..4]}.txt");
        gate.WriteText(file, body);
        var note = $"\n… 전체 {lines.Length}줄: {file}";
        var head = Cut(string.Join("\n", lines.Take(maxLines - SpillLines)), maxChars - note.Length);
        return head + note + tail;
    }

    /// <summary>글자 수로 자르되 이모지(서로게이트 쌍) 가운데는 자르지 않는다.</summary>
    private static string Cut(string text, int max)
    {
        if (text.Length <= max) return text;
        if (max > 0 && char.IsHighSurrogate(text[max - 1])) max--;
        return text[..Math.Max(0, max)];
    }
}
