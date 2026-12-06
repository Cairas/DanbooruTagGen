using System.IO;
using System.Text;

namespace DanbooruTagGen.App.Services;

/// <summary>문장 만들기의 모든 질문·원문 답·뺀 까닭을 이 PC의 로그 폴더(sentence-writer.log)에 남긴다 — 문제가 생기면 이 기록이 근거다.
/// 5 MB를 넘으면 처음부터 다시 쓴다. 쓰기 실패는 삼킨다(기록 때문에 창이 멈추면 안 된다). 모델 답을 받는 쪽(스레드 풀)에서도 부른다.</summary>
public static class WriterLog
{
    private const long MaxBytes = 5L * 1024 * 1024;
    private static readonly object Gate = new();

    public static string FilePath => Path.Combine(AppPaths.LogsDir, "sentence-writer.log");

    public static void Append(string line)
    {
        try
        {
            lock (Gate)
            {
                Directory.CreateDirectory(AppPaths.LogsDir);
                var info = new FileInfo(FilePath);
                if (info.Exists && info.Length > MaxBytes) info.Delete();
                File.AppendAllText(FilePath, $"[{DateTime.Now:yyyy-MM-dd HH:mm:ss}] {line}{Environment.NewLine}", Encoding.UTF8);
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { /* 기록 실패는 넘긴다 */ }
    }
}
