using System.Text;
using System.Text.Json;

namespace DanbooruTagGen.Llm;

/// <summary>ComfyUI 대기열: 지금 생성 중인 것과 기다리는 것의 개수.</summary>
public sealed record ComfyQueue(int Running, int Pending)
{
    public bool IsIdle => Running == 0 && Pending == 0;
}

/// <summary>언어 모델을 올리기 전에 ComfyUI와 VRAM을 다투지 않게 한다(사용자 규칙):
/// 생성 중이면 대기열이 빌 때까지 기다리고, 놀고 있으면 올려 둔 모델만 내린다. 응답이 없으면(안 켜짐) 아무것도 하지 않는다.</summary>
public sealed class ComfyGate(HttpClient http, Uri baseUri)
{
    private static readonly TimeSpan QueueTimeout = TimeSpan.FromSeconds(2);
    private static readonly TimeSpan FreeTimeout = TimeSpan.FromSeconds(10);

    /// <summary>대기열. ComfyUI가 응답하지 않으면 null.</summary>
    public async Task<ComfyQueue?> GetQueueAsync(CancellationToken ct)
    {
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
        timeout.CancelAfter(QueueTimeout);
        try
        {
            var text = await http.GetStringAsync(new Uri(baseUri, "queue"), timeout.Token).ConfigureAwait(false);
            return ParseQueue(text);
        }
        catch (HttpRequestException) { return null; }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested) { return null; }   // 제한 시간
    }

    /// <summary>생성 중이면 빌 때까지 <paramref name="poll"/>마다 다시 본다. 응답이 없어지면(꺼짐) 그만 기다린다.</summary>
    public async Task WaitIdleAsync(IProgress<string>? status, TimeSpan poll, CancellationToken ct)
    {
        while (await GetQueueAsync(ct).ConfigureAwait(false) is { IsIdle: false } q)
        {
            status?.Report($"ComfyUI 생성이 끝나길 기다리는 중({q.Running + q.Pending}개 남음)");
            await Task.Delay(poll, ct).ConfigureAwait(false);
        }
    }

    /// <summary>올려 둔 모델을 내리고 메모리를 비운다. ComfyUI는 빈 본문으로 답하므로 본문을 읽지 않는다.</summary>
    public async Task FreeModelsAsync(CancellationToken ct)
    {
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
        timeout.CancelAfter(FreeTimeout);
        using var content = new StringContent("""{"unload_models":true,"free_memory":true}""", Encoding.UTF8, "application/json");
        try
        {
            using var response = await http.PostAsync(new Uri(baseUri, "free"), content, timeout.Token).ConfigureAwait(false);
        }
        catch (HttpRequestException) { }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested) { }
    }

    internal static ComfyQueue? ParseQueue(string json)
    {
        try
        {
            using var doc = JsonDocument.Parse(json);
            var root = doc.RootElement;
            if (root.ValueKind != JsonValueKind.Object
                || !root.TryGetProperty("queue_running", out var running) || running.ValueKind != JsonValueKind.Array
                || !root.TryGetProperty("queue_pending", out var pending) || pending.ValueKind != JsonValueKind.Array)
                return null;
            return new ComfyQueue(running.GetArrayLength(), pending.GetArrayLength());
        }
        catch (JsonException) { return null; }
    }
}
