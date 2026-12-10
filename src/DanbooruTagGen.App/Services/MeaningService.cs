using System.Collections.Concurrent;
using System.ComponentModel;
using System.IO;
using System.Net.Http;
using DanbooruTagGen.Core.Meaning;
using DanbooruTagGen.Llm;

namespace DanbooruTagGen.App.Services;

/// <summary>뜻 비교 모델(설계 2026-12-11). 평소에는 CPU에서 돈다(VRAM 0, 메모리 약 0.9GB): 처음 쓸 때 켜고, 마지막 요청 뒤
/// <see cref="IdleStop"/>이 지나면 끈다. 같은 글은 앱이 켜져 있는 동안 다시 묻지 않는다.
/// 모델이 없거나 서버가 실패하면 null을 돌려준다 — 부르는 쪽은 그 기능만 예전 방식으로 한다. 실패는 한 번만 로그에 남긴다.
/// 태그 색인처럼 한꺼번에 많이 넣을 때만 <see cref="EmbedDocsAsync"/>가 GPU를 잠깐 쓴다(언어 모델과 같은 문지기).</summary>
public sealed class MeaningService : IMeaning, IDisposable
{
    private static readonly TimeSpan IdleStop = TimeSpan.FromMinutes(3);
    private static readonly TimeSpan StartTimeout = TimeSpan.FromSeconds(30);
    private const int RequestSize = 64;
    private const int GpuRequestSize = 100;
    private const int MaxCache = 20_000;

    private readonly string _modelsDir;
    private readonly LlmService _llm;
    private readonly HttpClient _http = new() { Timeout = TimeSpan.FromSeconds(120) };
    private readonly SemaphoreSlim _lock = new(1, 1);
    private readonly ConcurrentDictionary<string, float[]> _cache = new(StringComparer.Ordinal);
    private readonly Timer _idle;
    private LlamaServer? _server;
    private EmbeddingClient? _client;
    private bool _loggedFailure;
    private MeaningIndex? _tagIndex;

    public MeaningService(string modelsDir, LlmService llm)
    {
        _modelsDir = modelsDir;
        _llm = llm;
        _idle = new Timer(_ => _ = StopWhenIdleAsync(), null, Timeout.Infinite, Timeout.Infinite);
    }

    public string ModelPath => MeaningInstaller.ModelPath(_modelsDir);

    /// <summary>모델 파일과 서버 실행 파일(언어 모델 것)이 다 있다.</summary>
    public bool IsReady => MeaningInstaller.IsInstalled(_modelsDir) && _llm.ServerReady;

    /// <summary>이번 실행에서 받기를 이미 물었다(<see cref="Views.MeaningSetupDialog.OfferOnce"/>).</summary>
    public bool Offered { get; set; }

    /// <summary>서버 실행 파일도 받아야 한다(언어 모델을 받지 않았다).</summary>
    public bool NeedsServer => !_llm.ServerReady;

    /// <summary>없는 것만 받는다: 서버 실행 파일(언어 모델을 받지 않았을 때) → 모델. 진행률 0~1.</summary>
    public async Task DownloadAsync(IProgress<double> progress, CancellationToken ct)
    {
        bool needServer = !_llm.ServerReady;
        if (needServer) await _llm.DownloadServerAsync(new Progress<double>(p => progress.Report(p * 0.5)), ct);
        await MeaningInstaller.InstallAsync(_modelsDir, new Progress<double>(p => progress.Report(needServer ? 0.5 + p * 0.5 : p)), ct);
    }

    public async Task<IReadOnlyList<float[]>?> EmbedAsync(IReadOnlyList<string> texts, MeaningKind kind, CancellationToken ct)
    {
        if (!IsReady) return null;
        var keys = texts.Select(t => Key(kind, t)).ToList();
        var missing = texts.Where((t, i) => !_cache.ContainsKey(keys[i])).Distinct(StringComparer.Ordinal).ToList();
        for (int start = 0; start < missing.Count; start += RequestSize)
        {
            var chunk = missing.Skip(start).Take(RequestSize).ToList();
            var vectors = await EmbedOnCpuAsync(chunk, kind, ct);
            if (vectors is null) return null;
            if (_cache.Count + chunk.Count > MaxCache) _cache.Clear();
            for (int i = 0; i < chunk.Count; i++) _cache[Key(kind, chunk[i])] = vectors[i];
        }
        var result = new List<float[]>(keys.Count);
        foreach (var key in keys)
        {
            if (!_cache.TryGetValue(key, out var v)) return null;   // 그 사이 캐시를 비웠다(아주 드묾) — 이번만 못 한 것으로
            result.Add(v);
        }
        return result;
    }

    /// <summary>많은 글을 차례로 넣는다(태그 색인). <paramref name="gpu"/>면 GPU 서버를 한 번 켜서 다 넣고 끈다 —
    /// GPU를 못 쓰면(메모리 부족 · 서버 실패) false를 돌려주고, 부르는 쪽은 CPU로 다시 부른다. CPU면 공유 서버로 묶음마다 차례를 받아
    /// 다른 기능(문장 만들기 · 확인)이 사이사이 쓸 수 있다. 묶음마다 <paramref name="onChunk"/>(시작 번호, 정규화 벡터) — 중간 저장용.
    /// 캐시에는 넣지 않는다. CPU에서 서버가 실패하면 <see cref="IOException"/>.</summary>
    public async Task<bool> EmbedDocsAsync(IReadOnlyList<string> texts, bool gpu, Func<int, IReadOnlyList<float[]>, Task> onChunk,
        IProgress<string> status, CancellationToken ct)
    {
        if (!IsReady) throw new IOException("뜻 비교 모델이 없습니다.");
        if (!gpu)
        {
            for (int start = 0; start < texts.Count; start += RequestSize)
            {
                var chunk = texts.Skip(start).Take(RequestSize).ToList();
                var vectors = await EmbedOnCpuAsync(chunk, MeaningKind.Document, ct) ?? throw new IOException("뜻 비교 서버가 답하지 않았습니다.");
                await onChunk(start, vectors);
            }
            return true;
        }
        try
        {
            return await _llm.RunOnGpuAsync(EmbeddingModel.GpuNeedMb, async token =>
            {
                status.Report("뜻 비교 모델 올리는 중(GPU)");
                var options = new LlamaServerOptions(_llm.ServerPath, ModelPath, null, EmbeddingModel.GpuContext, TextOnly: false,
                    Path.Combine(AppPaths.LogsDir, "meaning-server.log"), Embedding: true, Cpu: false, Batch: EmbeddingModel.GpuBatch);
                await using var server = await LlamaServer.StartAsync(options, StartTimeout, token);
                var client = new EmbeddingClient(_http, server.BaseUri);
                for (int start = 0; start < texts.Count; start += GpuRequestSize)
                {
                    var chunk = texts.Skip(start).Take(GpuRequestSize).Select(t => MeaningText.For(MeaningKind.Document, t)).ToList();
                    var raw = await client.EmbedAsync(chunk, token);
                    await onChunk(start, raw.Select(MeaningMath.Normalize).ToList());
                }
                return true;
            }, status, ct);
        }
        catch (LlmMemoryException) { return false; }
        catch (Exception ex) when (ex is LlamaServerException or HttpRequestException || (ex is OperationCanceledException && !ct.IsCancellationRequested))
        {
            AppLog.Exception("뜻 비교 색인을 GPU로 만들지 못함(CPU로 넘어감)", ex);
            return false;
        }
    }

    /// <summary>태그 색인의 지문(사전 글 · 모델 · 차원). 파일 이름에 넣는다.</summary>
    public static string TagFingerprint(IReadOnlyList<(string Name, string Text)> docs) =>
        TagMeaningDocs.Fingerprint(docs, EmbeddingModel.FileName, EmbeddingModel.IndexDims);

    private static string TagIndexPath(string fingerprint) => Path.Combine(AppPaths.MeaningDir, $"tags-{fingerprint}.bin");

    /// <summary>다 만든 태그 색인(처음 부를 때 파일에서 읽어 둔다, 약 60MB). 없거나 아직 만드는 중이면 null.</summary>
    public async Task<MeaningIndex?> TagIndexAsync(string fingerprint)
    {
        if (_tagIndex?.Fingerprint == fingerprint) return _tagIndex;
        var loaded = await Task.Run(() => MeaningIndexFile.Load(TagIndexPath(fingerprint)));
        if (loaded is { Complete: true } && loaded.Fingerprint == fingerprint) _tagIndex = loaded;
        return _tagIndex?.Fingerprint == fingerprint ? _tagIndex : null;
    }

    /// <summary>태그 색인을 만든다(<see cref="MeaningIndexBuild"/>: GPU 먼저, 못 쓰면 CPU · 멈추면 다음에 이어서). 다 되면 다른 지문의 옛 색인은 지운다.</summary>
    public async Task<MeaningIndex> BuildTagIndexAsync(IReadOnlyList<(string Name, string Text)> docs, string fingerprint,
        IProgress<double> progress, IProgress<string> status, CancellationToken ct)
    {
        Directory.CreateDirectory(AppPaths.MeaningDir);
        var path = TagIndexPath(fingerprint);
        var index = await MeaningIndexBuild.RunAsync(docs, fingerprint, path, EmbeddingModel.IndexDims, (texts, gpu, onChunk, token) =>
        {
            status.Report(gpu ? "그래픽 카드로 만드는 중" : "CPU로 만드는 중(그래픽 메모리를 쓰지 못해 오래 걸립니다)");
            return EmbedDocsAsync(texts, gpu, onChunk, status, token);
        }, progress, ct);
        _tagIndex = index;
        foreach (var old in Directory.EnumerateFiles(AppPaths.MeaningDir, "tags-*"))
        {
            if (old.StartsWith(path, StringComparison.OrdinalIgnoreCase)) continue;
            try { File.Delete(old); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { /* 다음에 */ }
        }
        return index;
    }

    /// <summary>CPU 서버로 한 묶음. 서버를 처음 쓸 때 켠다. 실패하면 서버를 내리고 null(다음 요청 때 다시 켠다).</summary>
    private async Task<IReadOnlyList<float[]>?> EmbedOnCpuAsync(IReadOnlyList<string> texts, MeaningKind kind, CancellationToken ct)
    {
        await _lock.WaitAsync(ct);
        try
        {
            _idle.Change(Timeout.Infinite, Timeout.Infinite);
            if (_client is null)
            {
                var options = new LlamaServerOptions(_llm.ServerPath, ModelPath, null, EmbeddingModel.CpuContext, TextOnly: false,
                    Path.Combine(AppPaths.LogsDir, "meaning-cpu-server.log"), Embedding: true, Cpu: true, Batch: EmbeddingModel.CpuBatch);
                _server = await LlamaServer.StartAsync(options, StartTimeout, ct);
                _client = new EmbeddingClient(_http, _server.BaseUri);
            }
            var raw = await _client.EmbedAsync(texts.Select(t => MeaningText.For(kind, t)).ToList(), ct);
            return raw.Select(MeaningMath.Normalize).ToList();
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested) { throw; }
        catch (Exception ex) when (ex is LlamaServerException or HttpRequestException or IOException or OperationCanceledException or Win32Exception)
        {
            if (!_loggedFailure) { _loggedFailure = true; AppLog.Exception("뜻 비교 모델을 쓰지 못함", ex); }
            await StopAsync();
            return null;
        }
        finally
        {
            if (_client is not null) _idle.Change(IdleStop, Timeout.InfiniteTimeSpan);
            _lock.Release();
        }
    }

    private async Task StopWhenIdleAsync()
    {
        if (!await _lock.WaitAsync(0)) return;   // 쓰는 중 — 그 요청이 끝나면 타이머를 다시 건다
        try { await StopAsync(); }
        finally { _lock.Release(); }
    }

    private async Task StopAsync()
    {
        var server = _server;
        _server = null;
        _client = null;
        if (server is not null)
        {
            try { await server.DisposeAsync().ConfigureAwait(false); }
            catch (Exception ex) when (ex is IOException or InvalidOperationException or Win32Exception) { /* 이미 끝났다 */ }
        }
    }

    private static string Key(MeaningKind kind, string text) => (int)kind + "\u001f" + text;

    /// <summary>앱을 닫을 때. 못 끄면 작업 개체가 앱과 같이 끈다.</summary>
    public void Dispose()
    {
        _idle.Dispose();
        try { Task.Run(StopAsync).Wait(TimeSpan.FromSeconds(3)); }   // 화면 스레드에서 기다리므로 이어지는 일을 화면 스레드에 두지 않는다
        catch (AggregateException) { /* 작업 개체가 끈다 */ }
        _http.Dispose();
    }
}
