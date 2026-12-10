using System.ComponentModel;
using System.Diagnostics;
using System.Globalization;
using System.Net;
using System.Net.Sockets;
using System.Text.Json;
using DanbooruTagGen.Core.Workbench.Reading;

namespace DanbooruTagGen.Llm;

/// <summary>서버를 켜는 데 필요한 것. <paramref name="TextOnly"/>면 그림 투영(mmproj)을 싣지 않고 KV를 8비트로 줄여
/// 긴 글(모든 쪽의 대사)을 적은 VRAM으로 담는다.</summary>
public sealed record LlamaServerOptions(string ServerExe, string ModelPath, string? ProjectorPath, int ContextSize, bool TextOnly, string LogPath);

/// <summary>서버를 켜지 못했다(파일 없음 · CUDA 오류 · 시간 초과 등). 메시지에 서버 로그 끝 몇 줄이 붙는다.</summary>
public sealed class LlamaServerException(string message, Exception? inner = null) : Exception(message, inner);

/// <summary>llama.cpp 서버(<c>llama-server.exe</c>)를 자식 프로세스로 켜고 끈다. 127.0.0.1의 빈 포트에만 열고,
/// 앱이 죽어도 같이 꺼지게 작업 개체에 넣는다(<see cref="JobObject"/>). 출력은 로그 파일에 남긴다(켤 때마다 덮어씀).</summary>
public sealed class LlamaServer : IAsyncDisposable
{
    private const int TailLines = 8;
    private static readonly HttpClient HealthHttp = new() { Timeout = TimeSpan.FromSeconds(2) };
    private static readonly TimeSpan HealthPoll = TimeSpan.FromMilliseconds(100);   // 모델은 3초 안팎에 오른다 — 촘촘히 물어 바로 넘어간다

    private readonly Process _process;
    private readonly StreamWriter _log;
    private readonly Queue<string> _tail = new();
    private readonly object _gate = new();
    private bool _disposed;

    public Uri BaseUri { get; }

    private LlamaServer(Process process, StreamWriter log, Uri baseUri)
    {
        _process = process;
        _log = log;
        BaseUri = baseUri;
    }

    /// <summary>켜고 <c>/health</c>가 준비됐다고 할 때까지 기다린다. 도중에 프로세스가 끝나면 바로, <paramref name="healthTimeout"/>이 지나면 끄고 실패한다.</summary>
    public static async Task<LlamaServer> StartAsync(LlamaServerOptions options, TimeSpan healthTimeout, CancellationToken ct)
    {
        if (!File.Exists(options.ServerExe))
            throw new LlamaServerException($"언어 모델 서버 실행 파일이 없습니다: {options.ServerExe}");
        int port = FreePort();
        Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(options.LogPath))!);
        var log = new StreamWriter(options.LogPath, append: false) { AutoFlush = true };
        var process = new Process
        {
            StartInfo = new ProcessStartInfo(options.ServerExe, BuildArguments(options, port))
            {
                UseShellExecute = false,
                CreateNoWindow = true,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                WorkingDirectory = Path.GetDirectoryName(Path.GetFullPath(options.ServerExe))!,
            },
            EnableRaisingEvents = true,
        };
        var server = new LlamaServer(process, log, new Uri($"http://127.0.0.1:{port}/"));
        process.OutputDataReceived += (_, e) => server.Append(e.Data);
        process.ErrorDataReceived += (_, e) => server.Append(e.Data);
        try
        {
            process.Start();
        }
        catch (Win32Exception ex)
        {
            log.Dispose();
            process.Dispose();
            throw new LlamaServerException($"언어 모델 서버를 켜지 못했습니다: {ex.Message}", ex);
        }
        try
        {
            try { JobObject.Assign(process); }
            catch (Win32Exception ex)
            {
                // 벌써 끝난 프로세스(바로 실패)는 넣을 수 없다 — 아래에서 종료로 잡힌다. 그 밖의 실패도 분석을 막지는 않는다
                // (앱이 정상으로 끝나면 DisposeAsync가 끈다). 로그에만 남긴다.
                server.Append($"[DanbooruTagGen] 작업 개체에 넣지 못함: {ex.Message}");
            }
            process.BeginOutputReadLine();
            process.BeginErrorReadLine();
            await server.WaitHealthyAsync(healthTimeout, ct).ConfigureAwait(false);
            return server;
        }
        catch
        {
            await server.DisposeAsync().ConfigureAwait(false);
            throw;
        }
    }

    internal static string BuildArguments(LlamaServerOptions o, int port)
    {
        var args = new List<string> { "-m", Quote(o.ModelPath) };
        if (!o.TextOnly && o.ProjectorPath is not null) args.AddRange(new[] { "--mmproj", Quote(o.ProjectorPath) });
        args.AddRange(new[] { "-ngl", "99", "-c", o.ContextSize.ToString(CultureInfo.InvariantCulture) });
        if (o.TextOnly) args.AddRange(new[] { "-fa", "on", "-ctk", "q8_0", "-ctv", "q8_0" });
        // 글만 단계는 요청을 동시에 보낸다(ChatParallel) — 처리 칸 수를 못 박고, 칸들이 문맥 하나를 함께 쓰게 한다
        // (-np를 직접 주면 공유가 꺼져 칸마다 문맥의 4분의 1만 쓴다).
        if (o.TextOnly) args.AddRange(new[] { "-np", ChatParallel.MaxParallel.ToString(CultureInfo.InvariantCulture), "-kvu" });
        args.AddRange(new[] { "--host", "127.0.0.1", "--port", port.ToString(CultureInfo.InvariantCulture), "--no-webui" });
        return string.Join(' ', args);
    }

    private static string Quote(string path) => "\"" + path + "\"";

    private static int FreePort()
    {
        var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        try { return ((IPEndPoint)listener.LocalEndpoint).Port; }
        finally { listener.Stop(); }
    }

    private async Task WaitHealthyAsync(TimeSpan timeout, CancellationToken ct)
    {
        var deadline = DateTime.UtcNow + timeout;
        while (true)
        {
            ct.ThrowIfCancellationRequested();
            if (_process.HasExited)
            {
                _process.WaitForExit();   // 남은 출력이 로그에 다 들어올 때까지
                throw new LlamaServerException($"언어 모델 서버가 켜지다가 끝났습니다(종료 코드 {_process.ExitCode}).\n{Tail()}");
            }
            if (await IsHealthyAsync(ct).ConfigureAwait(false)) return;
            if (DateTime.UtcNow > deadline)
                throw new LlamaServerException($"언어 모델 서버가 {timeout.TotalSeconds:0}초 안에 준비되지 않았습니다.\n{Tail()}");
            await Task.Delay(HealthPoll, ct).ConfigureAwait(false);
        }
    }

    private async Task<bool> IsHealthyAsync(CancellationToken ct)
    {
        try
        {
            using var response = await HealthHttp.GetAsync(new Uri(BaseUri, "health"), ct).ConfigureAwait(false);
            if (!response.IsSuccessStatusCode) return false;   // 503 = 아직 모델을 싣는 중
            using var doc = JsonDocument.Parse(await response.Content.ReadAsStringAsync(ct).ConfigureAwait(false));
            return doc.RootElement.TryGetProperty("status", out var s) && s.GetString() == "ok";
        }
        catch (HttpRequestException) { return false; }
        catch (JsonException) { return false; }
        catch (TaskCanceledException) when (!ct.IsCancellationRequested) { return false; }   // 요청 하나의 제한 시간
    }

    private void Append(string? line)
    {
        if (line is null) return;
        lock (_gate)
        {
            if (_disposed) return;
            _log.WriteLine(line);
            _tail.Enqueue(line);
            while (_tail.Count > TailLines) _tail.Dequeue();
        }
    }

    private string Tail()
    {
        lock (_gate) return string.Join('\n', _tail);
    }

    public async ValueTask DisposeAsync()
    {
        try
        {
            if (!_process.HasExited)
            {
                _process.Kill(entireProcessTree: true);
                using var wait = new CancellationTokenSource(TimeSpan.FromSeconds(10));
                await _process.WaitForExitAsync(wait.Token).ConfigureAwait(false);
            }
        }
        catch (Exception ex) when (ex is InvalidOperationException or Win32Exception or OperationCanceledException) { }
        lock (_gate)
        {
            _disposed = true;
            _log.Dispose();
        }
        _process.Dispose();
    }
}
