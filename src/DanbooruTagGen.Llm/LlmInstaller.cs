using System.IO.Compression;
using DanbooruTagGen.Tagging;

namespace DanbooruTagGen.Llm;

/// <summary>언어 모델과 서버 실행 파일을 받는다. 폴더 구성: <c>{folder}/{모델}.gguf</c>, <c>{folder}/{mmproj}.gguf</c>,
/// <c>{folder}/llama.cpp/llama-server.exe</c>(+ CUDA 런타임 DLL). 이미 받은 파일은 건너뛴다 —
/// 5 GB 모델을 받다 끊겼을 때 처음부터 다시 받지 않게(받는 중인 파일은 <c>.part</c>라 완성본과 섞이지 않는다).</summary>
public static class LlmInstaller
{
    private const string CudartMarker = "cudart64_13.dll";

    private static readonly (string Name, double Weight)[] Steps =
    {
        ("server", 0.25), ("cudart", 0.35), ("model", 5.03), ("projector", 1.16),
    };

    public static string ServerPath(string folder) => Path.Combine(folder, LlmModel.ServerFolder, LlmModel.ServerExe);
    public static string ModelPath(string folder) => Path.Combine(folder, LlmModel.ModelFileName);
    public static string ProjectorPath(string folder) => Path.Combine(folder, LlmModel.ProjectorFileName);

    public static bool IsServerInstalled(string folder) =>
        File.Exists(ServerPath(folder)) && File.Exists(Path.Combine(folder, LlmModel.ServerFolder, CudartMarker));

    /// <summary>서버 실행 파일과 CUDA 런타임만 받는다(뜻 비교 모델만 쓰려는데 언어 모델을 받지 않았을 때). 진행률 0~1.</summary>
    public static Task InstallServerAsync(string folder, IProgress<double>? progress, CancellationToken ct) =>
        InstallAsync(folder, progress, ct, serverOnly: true);

    public static bool IsInstalled(string folder) =>
        File.Exists(ServerPath(folder)) && File.Exists(Path.Combine(folder, LlmModel.ServerFolder, CudartMarker))
        && File.Exists(ModelPath(folder)) && File.Exists(ProjectorPath(folder));

    /// <summary>진행률은 받을 양 기준(0~1).</summary>
    public static Task InstallAsync(string folder, IProgress<double>? progress, CancellationToken ct) =>
        InstallAsync(folder, progress, ct, serverOnly: false);

    private static async Task InstallAsync(string folder, IProgress<double>? progress, CancellationToken ct, bool serverOnly)
    {
        using var http = new HttpClient { Timeout = Timeout.InfiniteTimeSpan };   // 수 GB — 기본 100초 제한이면 끊긴다
        var downloader = new ModelDownloader(http);
        var serverDir = Path.Combine(folder, LlmModel.ServerFolder);
        double total = Steps.Take(serverOnly ? 2 : Steps.Length).Sum(s => s.Weight), done = 0;

        IProgress<double> Part(double weight)
        {
            double start = done;
            return new SyncProgress(p => progress?.Report((start + p * weight) / total));
        }

        async Task Zip(Uri url, string marker, double weight)
        {
            if (!File.Exists(Path.Combine(serverDir, marker)))
            {
                var zip = Path.Combine(folder, Path.GetFileName(url.AbsolutePath));
                await downloader.DownloadAsync(url, zip, Part(weight), ct).ConfigureAwait(false);
                ct.ThrowIfCancellationRequested();
                await Task.Run(() => ZipFile.ExtractToDirectory(zip, serverDir, overwriteFiles: true), ct).ConfigureAwait(false);
                File.Delete(zip);
            }
            done += weight;
        }

        async Task DownloadFile(Uri url, string path, double weight)
        {
            if (!File.Exists(path)) await downloader.DownloadAsync(url, path, Part(weight), ct).ConfigureAwait(false);
            done += weight;
        }

        Directory.CreateDirectory(serverDir);
        await Zip(LlmModel.ServerZipUrl, LlmModel.ServerExe, Steps[0].Weight).ConfigureAwait(false);
        await Zip(LlmModel.CudartZipUrl, CudartMarker, Steps[1].Weight).ConfigureAwait(false);
        if (serverOnly) { progress?.Report(1); return; }
        await DownloadFile(LlmModel.FileUrl(LlmModel.ModelFileName), ModelPath(folder), Steps[2].Weight).ConfigureAwait(false);
        await DownloadFile(LlmModel.FileUrl(LlmModel.ProjectorFileName), ProjectorPath(folder), Steps[3].Weight).ConfigureAwait(false);
        progress?.Report(1);
    }

    private sealed class SyncProgress(Action<double> report) : IProgress<double>
    {
        public void Report(double value) => report(value);
    }
}
