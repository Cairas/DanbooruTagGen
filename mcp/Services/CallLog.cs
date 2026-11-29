using System.Globalization;

namespace DanbooruTagGen.Mcp.Services;

/// <summary>도구 호출 기록(하루 한 파일, 30일). 무엇을 언제 시켰는지 나중에 확인하는 용도라 실패해도 본 작업을 막지 않는다.</summary>
public sealed class CallLog(WriteGate gate, McpPaths paths)
{
    private const int KeepDays = 30;
    private const int MaxField = 300;
    private const string DayFormat = "yyyy-MM-dd";

    public void Add(string tool, string args, string outcome)
    {
        var now = DateTime.Now;
        var file = Path.Combine(paths.Sub("logs"), now.ToString(DayFormat, CultureInfo.InvariantCulture) + ".log");
        try { gate.AppendLine(file, $"{now:HH:mm:ss}\t{tool}\t{OneLine(outcome)}\t{OneLine(args)}"); }
        catch (ToolError) { /* 기록 실패는 무시 */ }
    }

    public void Prune(DateTime now)
    {
        var dir = paths.Sub("logs");
        if (!Directory.Exists(dir)) return;
        foreach (var file in Directory.EnumerateFiles(dir, "*.log").ToList())
            if (DateTime.TryParseExact(Path.GetFileNameWithoutExtension(file), DayFormat, CultureInfo.InvariantCulture, DateTimeStyles.None, out var day)
                && (now.Date - day).TotalDays > KeepDays)
            {
                try { gate.Delete(file); }
                catch (ToolError) { /* 다른 세션이 쓰는 중 */ }
            }
    }

    private static string OneLine(string s)
    {
        s = s.ReplaceLineEndings(" ").Replace('\t', ' ');
        return s.Length <= MaxField ? s : s[..MaxField] + "…";
    }
}
