using System.IO;
using System.Net.Http;
using DanbooruTagGen.Core.Workbench;
using DanbooruTagGen.Tagging;

namespace DanbooruTagGen.App.Services;

/// <summary>작업대의 태그 분석. 모델 받기·지정, 세션은 처음 분석할 때 한 번 만들어 재사용(로드에 수 초, 메모리 1~2 GB),
/// 작업대 창을 닫으면 내려놓는다. 이미지는 한 번에 하나씩 분석한다(세션을 여러 스레드가 같이 부르지 않게).</summary>
public sealed class TaggerService : IDisposable
{
    private readonly string _modelsDir;
    private readonly Settings _settings;
    private readonly SemaphoreSlim _gate = new(1, 1);
    private WdTagger? _tagger;
    private bool _disposed;

    public TaggerService(string modelsDir, Settings settings)
    {
        _modelsDir = modelsDir;
        _settings = settings;
    }

    private string DownloadFolder => Path.Combine(_modelsDir, TaggerModel.FolderName);

    public string ModelPath => NonEmpty(_settings.TaggerModelPath) ?? Path.Combine(DownloadFolder, TaggerModel.ModelFileName);
    public string LabelsPath => NonEmpty(_settings.TaggerLabelsPath) ?? Path.Combine(DownloadFolder, TaggerModel.LabelsFileName);

    public bool ModelReady => File.Exists(ModelPath) && File.Exists(LabelsPath);

    /// <summary>"DirectML" 또는 "CPU". 아직 세션을 만들지 않았으면 null.</summary>
    public string? ExecutionProvider => _tagger?.ExecutionProvider;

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

    public async Task<AnalyzedImage> AnalyzeAsync(string imagePath, CancellationToken ct)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        await _gate.WaitAsync(ct);
        try
        {
            return await Task.Run(() =>
            {
                ct.ThrowIfCancellationRequested();
                var pixels = ImageLoader.Decode(imagePath);
                ct.ThrowIfCancellationRequested();
                _tagger ??= WdTagger.Load(ModelPath, LabelsPath, preferGpu: true);
                var scores = _tagger.Tag(pixels);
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
