using System.IO;
using System.Net.Http;
using DanbooruTagGen.Core.Workbench;
using DanbooruTagGen.Tagging;
using Microsoft.ML.OnnxRuntime;

namespace DanbooruTagGen.App.Services;

/// <summary>작업대의 태그 분석. 모델 받기·지정. 세션(로드에 수 초, 메모리·VRAM 1~2 GB)은 분석할 때 읽고,
/// 한 번의 분석(여러 장)이 끝나면 작업대가 <see cref="ReleaseSession"/>으로 바로 내려놓는다.
/// 이미지는 한 번에 하나씩 분석한다(세션을 여러 스레드가 같이 부르지 않게). virtual은 화면 점검이 모델 없이 돌려 보려는 것이다.</summary>
public class TaggerService : IDisposable
{
    private readonly string _modelsDir;
    private readonly Settings _settings;
    private readonly SemaphoreSlim _gate = new(1, 1);
    private WdTagger? _tagger;
    private string? _lastExecutionProvider;
    private bool _disposed;

    public TaggerService(string modelsDir, Settings settings)
    {
        _modelsDir = modelsDir;
        _settings = settings;
    }

    private string DownloadFolder => Path.Combine(_modelsDir, TaggerModel.FolderName);

    public string ModelPath => NonEmpty(_settings.TaggerModelPath) ?? Path.Combine(DownloadFolder, TaggerModel.ModelFileName);
    public string LabelsPath => NonEmpty(_settings.TaggerLabelsPath) ?? Path.Combine(DownloadFolder, TaggerModel.LabelsFileName);

    public virtual bool ModelReady => File.Exists(ModelPath) && File.Exists(LabelsPath);

    /// <summary>"DirectML" 또는 "CPU"(세션을 내려놓은 뒤에도 마지막 값). 아직 한 번도 분석하지 않았으면 null.</summary>
    public string? ExecutionProvider => _tagger?.ExecutionProvider ?? _lastExecutionProvider;

    /// <summary>라벨(작음)을 먼저, 모델을 다음에 받는다. 진행률은 모델 기준(0~1).</summary>
    public async Task DownloadModelAsync(IProgress<double> progress, CancellationToken ct)
    {
        using var http = new HttpClient { Timeout = Timeout.InfiniteTimeSpan };   // 1 GB 넘는 파일 — 기본 100초 제한이면 끊긴다
        var downloader = new ModelDownloader(http);
        var folder = DownloadFolder;
        await downloader.DownloadAsync(TaggerModel.FileUrl(TaggerModel.LabelsFileName), Path.Combine(folder, TaggerModel.LabelsFileName), null, ct);
        await downloader.DownloadAsync(TaggerModel.FileUrl(TaggerModel.ModelFileName), Path.Combine(folder, TaggerModel.ModelFileName), progress, ct);
        _settings.TaggerModelPath = null;
        _settings.TaggerLabelsPath = null;
        SettingsStore.Save(_settings);
        await ResetSessionAsync();
    }

    /// <summary>이미 가진 파일을 복사 없이 그 자리에서 쓴다(경로만 기억).</summary>
    public void UseExistingFiles(string onnxPath, string csvPath)
    {
        _settings.TaggerModelPath = onnxPath;
        _settings.TaggerLabelsPath = csvPath;
        SettingsStore.Save(_settings);
        _ = ResetSessionAsync();
    }

    /// <summary>읽어 둔 그림(<see cref="ImageLoader.Decode"/>) 한 장을 분석한다.</summary>
    public virtual async Task<AnalyzedImage> AnalyzeAsync(string imagePath, PixelBuffer pixels, CancellationToken ct)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        await _gate.WaitAsync(ct);
        try
        {
            return await Task.Run(() =>
            {
                ct.ThrowIfCancellationRequested();
                ImageTagScores scores;
                try
                {
                    _tagger ??= WdTagger.Load(ModelPath, LabelsPath, preferGpu: true);
                    _lastExecutionProvider = _tagger.ExecutionProvider;
                    scores = _tagger.Tag(pixels);
                }
                catch (Exception ex) when (ex is OnnxRuntimeException or InvalidDataException or IOException or UnauthorizedAccessException)
                {
                    // 이미지가 아니라 모델 쪽 문제(잘못 지정한 파일 · 짝이 안 맞는 csv · 손상된 모델): 세션을 버리고 따로 알린다.
                    _tagger?.Dispose();
                    _tagger = null;
                    throw new TaggerModelException(ex.Message, ex);
                }
                return new AnalyzedImage
                {
                    DisplayName = Path.GetFileNameWithoutExtension(imagePath),
                    Model = TaggerModel.FolderName,
                    AnalyzedAt = DateTime.Now,
                    General = new Dictionary<string, float>(scores.General, StringComparer.Ordinal),
                    Character = new Dictionary<string, float>(scores.Character, StringComparer.Ordinal),
                    Rating = new Dictionary<string, float>(scores.Rating, StringComparer.Ordinal),
                };
            }, ct);
        }
        finally { _gate.Release(); }
    }

    /// <summary>분석 세션을 내려놓는다(분석 중이면 끝난 뒤). 다음 분석 때 다시 읽는다.</summary>
    public void ReleaseSession()
    {
        if (_disposed || _tagger is null) return;
        _ = ResetSessionAsync();
    }

    /// <summary>모델 파일이 바뀌었으면 세션을 다시 만들게 내려놓는다(분석 중이면 끝난 뒤).</summary>
    private async Task ResetSessionAsync()
    {
        await _gate.WaitAsync();
        try { _tagger?.Dispose(); _tagger = null; }
        finally { _gate.Release(); }
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        // 분석이 돌고 있으면 그 작업이 끝난 뒤에 내려놓는다(세션을 쓰는 중에 Dispose하면 네이티브 쪽이 죽는다).
        _ = Task.Run(async () =>
        {
            await _gate.WaitAsync();
            try { _tagger?.Dispose(); _tagger = null; }
            finally { _gate.Release(); }
        });
    }

    private static string? NonEmpty(string? s) => string.IsNullOrWhiteSpace(s) ? null : s;
}

/// <summary>태그 분석 모델을 쓸 수 없다(로드 실패 · 라벨 수 불일치 등). 이미지 하나의 문제가 아니라 다음 이미지도 같이 실패한다.</summary>
public sealed class TaggerModelException(string message, Exception inner) : Exception(message, inner);
