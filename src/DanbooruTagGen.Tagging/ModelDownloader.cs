namespace DanbooruTagGen.Tagging;

/// <summary>모델 파일 받기. 1 GB가 넘는 파일이라 중간에 끊기기 쉽고, 반쪽 파일을 모델로 읽으면 ONNX 로드가 이상하게 실패하거나
/// 엉뚱한 점수를 낸다. 그래서 <c>.part</c>에 받고, 받은 크기가 Content-Length와 같을 때만 제자리로 옮긴다.</summary>
public sealed class ModelDownloader(HttpClient http)
{
    private const int BufferSize = 1 << 16;

    public async Task DownloadAsync(Uri url, string destinationPath, IProgress<double>? progress, CancellationToken ct)
    {
        var part = destinationPath + ".part";
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(destinationPath))!);
            using var response = await http.GetAsync(url, HttpCompletionOption.ResponseHeadersRead, ct).ConfigureAwait(false);
            response.EnsureSuccessStatusCode();
            var expected = response.Content.Headers.ContentLength
                ?? throw new InvalidDataException($"{url}의 크기를 알 수 없어 받은 파일이 온전한지 확인할 수 없습니다.");

            long written = 0;
            await using (var source = await response.Content.ReadAsStreamAsync(ct).ConfigureAwait(false))
            await using (var target = new FileStream(part, FileMode.Create, FileAccess.Write, FileShare.None, BufferSize, useAsync: true))
            {
                var buffer = new byte[BufferSize];
                int read;
                while ((read = await source.ReadAsync(buffer, ct).ConfigureAwait(false)) > 0)
                {
                    await target.WriteAsync(buffer.AsMemory(0, read), ct).ConfigureAwait(false);
                    written += read;
                    if (expected > 0) progress?.Report((double)written / expected);
                }
            }

            if (written != expected)
                throw new InvalidDataException($"{Path.GetFileName(destinationPath)}: 받은 크기 {written:N0}바이트가 예상 {expected:N0}바이트와 다릅니다(전송이 끊겼을 수 있습니다).");
            File.Move(part, destinationPath, overwrite: true);
        }
        catch
        {
            TryDelete(part);
            throw;
        }
    }

    private static void TryDelete(string path)
    {
        try { if (File.Exists(path)) File.Delete(path); }
        catch (IOException) { /* 지우기 실패는 다음 받기가 덮어쓴다 */ }
        catch (UnauthorizedAccessException) { }
    }
}
