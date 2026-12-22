using System.IO.Compression;
using DanbooruTagGen.Tagging;

namespace DanbooruTagGen.Llm;

/// <summary>언어 모델과 서버 실행 파일을 받는다. 폴더 구성: <c>{models}/{모델 폴더}/{모델}.gguf</c>, <c>{models}/{모델 폴더}/{mmproj}.gguf</c>,
/// 서버는 모든 모델이 함께 쓴다 — 처음 모델(Qwen3-VL 8B) 폴더의 <c>llama.cpp/llama-server.exe</c>(+ CUDA 런타임 DLL, 예전 설치와 같은 자리).
/// 이미 받은 파일은 건너뛴다 — 5 GB 모델을 받다 끊겼을 때 처음부터 다시 받지 않게(받는 중인 파일은 <c>.part</c>라 완성본과 섞이지 않는다).</summary>
public static class LlmInstaller
{
    private const string CudartMarker = "cudart64_13.dll";
    private const double ServerWeight = 0.25, CudartWeight = 0.35;

    private static string ServerDir(string modelsDir) => Path.Combine(modelsDir, LlmModels.Qwen3Vl8B.Folder, LlmModel.ServerFolder);

    public static string ServerPath(string modelsDir) => Path.Combine(ServerDir(modelsDir), LlmModel.ServerExe);
    public static string ModelPath(string modelsDir, LlmModelSpec spec) => Path.Combine(modelsDir, spec.Folder, spec.ModelFile);
    public static string ProjectorPath(string modelsDir, LlmModelSpec spec) => Path.Combine(modelsDir, spec.Folder, spec.ProjectorFile);

    public static bool IsServerInstalled(string modelsDir) =>
        File.Exists(ServerPath(modelsDir)) && File.Exists(Path.Combine(ServerDir(modelsDir), CudartMarker));

    public static bool IsInstalled(string modelsDir, LlmModelSpec spec) =>
        IsServerInstalled(modelsDir) && File.Exists(ModelPath(modelsDir, spec)) && File.Exists(ProjectorPath(modelsDir, spec));

    /// <summary>받아 둔 그 모델의 크기(모델 + 그림 투영, 있는 것만 — 받다 만 것은 세지 않는다).</summary>
    public static long InstalledBytes(string modelsDir, LlmModelSpec spec) =>
        new[] { ModelPath(modelsDir, spec), ProjectorPath(modelsDir, spec) }.Where(File.Exists).Sum(p => new FileInfo(p).Length);

    /// <summary>그 모델의 모델 · 그림 투영 파일과 받다 만 파일(.part)을 지우고 지운 크기를 돌려준다. 폴더가 비면 폴더도.
    /// 서버(Qwen3-VL 8B 폴더 안의 llama.cpp)는 건드리지 않는다 — 모델 셋과 뜻 비교가 같이 쓴다.</summary>
    public static long Remove(string modelsDir, LlmModelSpec spec)
    {
        long freed = 0;
        foreach (var path in new[] { ModelPath(modelsDir, spec), ProjectorPath(modelsDir, spec) }.SelectMany(p => new[] { p, p + ".part" }))
        {
            if (!File.Exists(path)) continue;
            freed += new FileInfo(path).Length;
            File.Delete(path);
        }
        var dir = Path.Combine(modelsDir, spec.Folder);
        if (Directory.Exists(dir) && !Directory.EnumerateFileSystemEntries(dir).Any()) Directory.Delete(dir);
        return freed;
    }

    /// <summary>서버 실행 파일과 CUDA 런타임만 받는다(뜻 비교 모델만 쓰려는데 언어 모델을 받지 않았을 때). 진행률 0~1.</summary>
    public static Task InstallServerAsync(string modelsDir, IProgress<double>? progress, CancellationToken ct) =>
        InstallCoreAsync(modelsDir, null, progress, ct);

    /// <summary>서버(없으면)와 그 모델을 받는다. 진행률은 받을 양 기준(0~1).</summary>
    public static Task InstallAsync(string modelsDir, LlmModelSpec spec, IProgress<double>? progress, CancellationToken ct) =>
        InstallCoreAsync(modelsDir, spec, progress, ct);

    private static async Task InstallCoreAsync(string modelsDir, LlmModelSpec? spec, IProgress<double>? progress, CancellationToken ct)
    {
        using var http = new HttpClient { Timeout = Timeout.InfiniteTimeSpan };   // 수 GB — 기본 100초 제한이면 끊긴다
        var downloader = new ModelDownloader(http);
        var serverDir = ServerDir(modelsDir);
        double total = ServerWeight + CudartWeight + (spec is null ? 0 : spec.ModelGb + spec.ProjectorGb), done = 0;

        IProgress<double> Part(double weight)
        {
            double start = done;
            return new SyncProgress(p => progress?.Report((start + p * weight) / total));
        }

        async Task Zip(Uri url, string marker, double weight)
        {
            if (!File.Exists(Path.Combine(serverDir, marker)))
            {
                var zip = Path.Combine(Path.GetDirectoryName(serverDir)!, Path.GetFileName(url.AbsolutePath));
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
        await Zip(LlmModel.ServerZipUrl, LlmModel.ServerExe, ServerWeight).ConfigureAwait(false);
        await Zip(LlmModel.CudartZipUrl, CudartMarker, CudartWeight).ConfigureAwait(false);
        if (spec is null) { progress?.Report(1); return; }
        Directory.CreateDirectory(Path.Combine(modelsDir, spec.Folder));
        await DownloadFile(spec.FileUrl(spec.ModelFile), ModelPath(modelsDir, spec), spec.ModelGb).ConfigureAwait(false);
        await DownloadFile(spec.FileUrl(spec.ProjectorFile), ProjectorPath(modelsDir, spec), spec.ProjectorGb).ConfigureAwait(false);
        progress?.Report(1);
    }

    private sealed class SyncProgress(Action<double> report) : IProgress<double>
    {
        public void Report(double value) => report(value);
    }
}
