using System.Security.Cryptography;
using DanbooruTagGen.Tagging;

namespace DanbooruTagGen.Llm;

/// <summary>뜻 비교 모델 파일을 받는다: <c>{modelsDir}/qwen3-embedding-0.6b/{파일}</c>. 받은 뒤 SHA-256을 확인하고,
/// 다르면 지우고 실패한다(손상 · 바뀐 파일로 엉뚱한 뜻 점수를 내지 않게). 서버 실행 파일은 언어 모델 것을 쓴다.</summary>
public static class MeaningInstaller
{
    public static string ModelPath(string modelsDir) => Path.Combine(modelsDir, EmbeddingModel.FolderName, EmbeddingModel.FileName);

    public static bool IsInstalled(string modelsDir) => File.Exists(ModelPath(modelsDir));

    /// <summary>진행률은 0~1. 이미 받았으면 바로 끝난다.</summary>
    public static async Task InstallAsync(string modelsDir, IProgress<double>? progress, CancellationToken ct)
    {
        using var http = new HttpClient { Timeout = Timeout.InfiniteTimeSpan };   // 640MB — 기본 100초 제한이면 끊긴다
        await InstallAsync(modelsDir, http, EmbeddingModel.Url, EmbeddingModel.Sha256, progress, ct).ConfigureAwait(false);
    }

    internal static async Task InstallAsync(string modelsDir, HttpClient http, Uri url, string sha256, IProgress<double>? progress, CancellationToken ct)
    {
        var path = ModelPath(modelsDir);
        if (!File.Exists(path))
        {
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            await new ModelDownloader(http).DownloadAsync(url, path, progress, ct).ConfigureAwait(false);
            if (!await MatchesAsync(path, sha256, ct).ConfigureAwait(false))
            {
                File.Delete(path);
                throw new InvalidDataException("받은 뜻 비교 모델이 원본과 다릅니다(해시 불일치). 다시 받아 주세요.");
            }
        }
        progress?.Report(1);
    }

    internal static async Task<bool> MatchesAsync(string path, string sha256, CancellationToken ct)
    {
        await using var stream = File.OpenRead(path);
        var hash = await SHA256.HashDataAsync(stream, ct).ConfigureAwait(false);
        return string.Equals(Convert.ToHexString(hash), sha256, StringComparison.OrdinalIgnoreCase);
    }
}
