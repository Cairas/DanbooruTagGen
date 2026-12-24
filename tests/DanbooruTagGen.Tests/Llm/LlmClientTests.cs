using System.Net;
using System.Text;
using System.Text.Json;
using DanbooruTagGen.Core.Workbench.Reading;
using DanbooruTagGen.Llm;

namespace DanbooruTagGen.Tests.Llm;

/// <summary>요청을 기록하고 정해 둔 답을 돌려주는 가짜 HTTP. 답 함수가 던지면 그 예외가 그대로 나간다(연결 실패 흉내).</summary>
internal sealed class ScriptedHandler(Func<HttpRequestMessage, HttpResponseMessage> respond) : HttpMessageHandler
{
    public List<(HttpMethod Method, string Path, string Body)> Requests { get; } = new();

    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
    {
        var body = request.Content is null ? "" : await request.Content.ReadAsStringAsync(ct);
        Requests.Add((request.Method, request.RequestUri!.AbsolutePath, body));
        return respond(request);
    }

    public static HttpResponseMessage Json(string json, HttpStatusCode code = HttpStatusCode.OK) =>
        new(code) { Content = new StringContent(json, Encoding.UTF8, "application/json") };
}

public class LlmClientTests
{
    private static readonly Uri Base = new("http://127.0.0.1:5123/");

    [Fact]
    public void BuildBody_HasJsonModeDryAndNoLastN()
    {
        using var doc = JsonDocument.Parse(LlmClient.BuildBody(new ChatAsk("sys", "hello", null, 0.3, 1200)));
        var root = doc.RootElement;
        Assert.Equal("json_object", root.GetProperty("response_format").GetProperty("type").GetString());
        Assert.Equal(0.8, root.GetProperty("dry_multiplier").GetDouble());
        Assert.Equal(1.75, root.GetProperty("dry_base").GetDouble());
        Assert.Equal(3, root.GetProperty("dry_allowed_length").GetInt32());
        Assert.False(root.TryGetProperty("dry_penalty_last_n", out _));
        Assert.Equal(0.3, root.GetProperty("temperature").GetDouble());
        Assert.Equal(1200, root.GetProperty("max_tokens").GetInt32());
        var messages = root.GetProperty("messages");
        Assert.Equal("system", messages[0].GetProperty("role").GetString());
        Assert.Equal("user", messages[1].GetProperty("role").GetString());
        Assert.Equal("hello", messages[1].GetProperty("content").GetString());
    }

    [Fact]
    public void BuildBody_WithImage_SendsDataUrlAfterText()
    {
        using var doc = JsonDocument.Parse(LlmClient.BuildBody(new ChatAsk(null, "look", new byte[] { 1, 2, 3 }, 0.6, 50)));
        var messages = doc.RootElement.GetProperty("messages");
        Assert.Equal(1, messages.GetArrayLength());
        var content = messages[0].GetProperty("content");
        Assert.Equal("text", content[0].GetProperty("type").GetString());
        Assert.Equal("look", content[0].GetProperty("text").GetString());
        Assert.Equal("image_url", content[1].GetProperty("type").GetString());
        var url = content[1].GetProperty("image_url").GetProperty("url").GetString()!;
        Assert.Equal("data:image/jpeg;base64," + Convert.ToBase64String(new byte[] { 1, 2, 3 }), url);
    }

    [Fact]
    public void BuildBody_Plain_NoJsonMode_ImageFirst()
    {
        using var doc = JsonDocument.Parse(LlmClient.BuildBody(new ChatAsk("sys", "describe", new byte[] { 1 }, 0.6, 700, Plain: true)));
        var root = doc.RootElement;
        Assert.False(root.TryGetProperty("response_format", out _));
        var content = root.GetProperty("messages")[1].GetProperty("content");
        Assert.Equal("image_url", content[0].GetProperty("type").GetString());
        Assert.Equal("describe", content[1].GetProperty("text").GetString());
    }

    // 그림대로 보강(설계 2026-12-25): 글 모델 질문도 그림을 앞에 둘 수 있다 — 답은 그대로 JSON
    [Fact]
    public void BuildBody_ImageFirst_PutsPictureBeforeText()
    {
        using var doc = JsonDocument.Parse(LlmClient.BuildBody(new ChatAsk(null, "look", new byte[] { 1 }, 0.3, 50) { ImageFirst = true }));
        var content = doc.RootElement.GetProperty("messages")[0].GetProperty("content");
        Assert.Equal("image_url", content[0].GetProperty("type").GetString());
        Assert.Equal("look", content[1].GetProperty("text").GetString());
        Assert.Equal("json_object", doc.RootElement.GetProperty("response_format").GetProperty("type").GetString());
    }

    // 후보 폭은 실렸을 때만 보낸다 — 비면 서버 기본값(지금과 같은 몸통)
    [Fact]
    public void BuildBody_TopPTopK_SentOnlyWhenSet()
    {
        using var set = JsonDocument.Parse(LlmClient.BuildBody(new ChatAsk(null, "q", null, 0.3, 10) { TopP = 0.8, TopK = 20 }));
        Assert.Equal(0.8, set.RootElement.GetProperty("top_p").GetDouble());
        Assert.Equal(20, set.RootElement.GetProperty("top_k").GetInt32());
        using var unset = JsonDocument.Parse(LlmClient.BuildBody(new ChatAsk(null, "q", null, 0.3, 10)));
        Assert.False(unset.RootElement.TryGetProperty("top_p", out _));
        Assert.False(unset.RootElement.TryGetProperty("top_k", out _));
    }

    [Fact]
    public async Task AskAsync_ReadsContentAndFinishReason()
    {
        var handler = new ScriptedHandler(_ => ScriptedHandler.Json(
            """{"choices":[{"message":{"role":"assistant","content":"{\"a\":1}"},"finish_reason":"length"}]}"""));
        var client = new LlmClient(new HttpClient(handler), Base);
        var reply = await client.AskAsync(new ChatAsk(null, "q", null, 0.3, 10), CancellationToken.None);
        Assert.Equal("{\"a\":1}", reply.Content);
        Assert.Equal("length", reply.FinishReason);
        Assert.Equal("/v1/chat/completions", handler.Requests.Single().Path);
    }

    [Fact]
    public async Task AskAsync_ServerError_ThrowsWithMessage()
    {
        var handler = new ScriptedHandler(_ => ScriptedHandler.Json("""{"error":{"message":"bad field"}}""", HttpStatusCode.BadRequest));
        var client = new LlmClient(new HttpClient(handler), Base);
        var ex = await Assert.ThrowsAsync<HttpRequestException>(() => client.AskAsync(new ChatAsk(null, "q", null, 0.3, 10), CancellationToken.None));
        Assert.Contains("bad field", ex.Message);
    }

    private const string Schema = """{"type":"object","properties":{"en":{"type":"string"}},"required":["en"]}""";

    [Fact]
    public void BuildBody_WithSchema_SendsSchemaShape()
    {
        using var doc = JsonDocument.Parse(LlmClient.BuildBody(new ChatAsk(null, "q", null, 0.3, 10, Schema)));
        var format = doc.RootElement.GetProperty("response_format");
        Assert.Equal("json_schema", format.GetProperty("type").GetString());
        var schema = format.GetProperty("json_schema").GetProperty("schema");
        Assert.Equal("object", schema.GetProperty("type").GetString());
        Assert.Equal("en", schema.GetProperty("required")[0].GetString());
    }

    private static HttpResponseMessage OkReply() => ScriptedHandler.Json(
        """{"choices":[{"message":{"role":"assistant","content":"{\"en\":\"x\"}"},"finish_reason":"stop"}]}""");

    private static string FormatType(string body)
    {
        using var doc = JsonDocument.Parse(body);
        return doc.RootElement.GetProperty("response_format").GetProperty("type").GetString()!;
    }

    [Fact]
    public async Task AskAsync_SchemaRejected_RetriesAsJsonObjectOnce()
    {
        int n = 0;
        var handler = new ScriptedHandler(_ => n++ == 0
            ? ScriptedHandler.Json("""{"error":{"message":"json_schema not supported"}}""", HttpStatusCode.BadRequest)
            : OkReply());
        var client = new LlmClient(new HttpClient(handler), Base);
        var reply = await client.AskAsync(new ChatAsk(null, "q", null, 0.3, 10, Schema), CancellationToken.None);
        Assert.Equal("{\"en\":\"x\"}", reply.Content);
        Assert.Equal(2, handler.Requests.Count);
        Assert.Equal("json_schema", FormatType(handler.Requests[0].Body));
        Assert.Equal("json_object", FormatType(handler.Requests[1].Body));
        Assert.True(client.SchemaRejected);
    }

    [Fact]
    public async Task AskAsync_AfterSchemaRejected_SkipsSchema()
    {
        int n = 0;
        var handler = new ScriptedHandler(_ => n++ == 0
            ? ScriptedHandler.Json("""{"error":{"message":"bad schema"}}""", HttpStatusCode.BadRequest)
            : OkReply());
        var client = new LlmClient(new HttpClient(handler), Base);
        await client.AskAsync(new ChatAsk(null, "q", null, 0.3, 10, Schema), CancellationToken.None);
        await client.AskAsync(new ChatAsk(null, "q2", null, 0.3, 10, Schema), CancellationToken.None);
        Assert.Equal(3, handler.Requests.Count);
        Assert.Equal("json_object", FormatType(handler.Requests[2].Body));
    }

    [Fact]
    public async Task AskAsync_400WithoutSchema_StillThrows()
    {
        var handler = new ScriptedHandler(_ => ScriptedHandler.Json("""{"error":{"message":"nope"}}""", HttpStatusCode.BadRequest));
        var client = new LlmClient(new HttpClient(handler), Base);
        await Assert.ThrowsAsync<HttpRequestException>(() => client.AskAsync(new ChatAsk(null, "q", null, 0.3, 10), CancellationToken.None));
        Assert.Single(handler.Requests);
        Assert.False(client.SchemaRejected);
    }
}

public class ComfyGateTests
{
    private static readonly Uri Base = new("http://127.0.0.1:8188/");

    [Fact]
    public void ParseQueue_CountsRunningAndPending()
    {
        var q = ComfyGate.ParseQueue("""{"queue_running":[[1,"a"]],"queue_pending":[[2,"b"],[3,"c"]]}""");
        Assert.Equal(new ComfyQueue(1, 2), q);
    }

    [Fact]
    public void ParseQueue_Garbage_Null()
    {
        Assert.Null(ComfyGate.ParseQueue("not json"));
        Assert.Null(ComfyGate.ParseQueue("""{"other":1}"""));
    }

    [Fact]
    public async Task GetQueue_Unreachable_Null()
    {
        var gate = new ComfyGate(new HttpClient(new ScriptedHandler(_ => throw new HttpRequestException("refused"))), Base);
        Assert.Null(await gate.GetQueueAsync(CancellationToken.None));
    }

    [Fact]
    public async Task FreeModels_PostsUnloadBody_IgnoresEmptyResponse()
    {
        var handler = new ScriptedHandler(_ => new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent("") });
        var gate = new ComfyGate(new HttpClient(handler), Base);
        await gate.FreeModelsAsync(CancellationToken.None);
        var (method, path, body) = handler.Requests.Single();
        Assert.Equal(HttpMethod.Post, method);
        Assert.Equal("/free", path);
        using var doc = JsonDocument.Parse(body);
        Assert.True(doc.RootElement.GetProperty("unload_models").GetBoolean());
        Assert.True(doc.RootElement.GetProperty("free_memory").GetBoolean());
    }

    [Fact]
    public async Task WaitIdle_PollsUntilEmpty_ReportsRemaining()
    {
        int calls = 0;
        var handler = new ScriptedHandler(_ => ScriptedHandler.Json(++calls < 3
            ? """{"queue_running":[[1]],"queue_pending":[[2]]}"""
            : """{"queue_running":[],"queue_pending":[]}"""));
        var gate = new ComfyGate(new HttpClient(handler), Base);
        var reports = new List<string>();
        await gate.WaitIdleAsync(new SyncProgress(reports.Add), TimeSpan.FromMilliseconds(1), CancellationToken.None);
        Assert.Equal(3, calls);
        Assert.Equal(2, reports.Count);
        Assert.Contains("2개 남음", reports[0]);
    }

    /// <summary>Progress&lt;T&gt;는 스레드 풀에 보내 순서·시점이 흔들린다 — 시험에서는 바로 부른다.</summary>
    private sealed class SyncProgress(Action<string> report) : IProgress<string>
    {
        public void Report(string value) => report(value);
    }
}

public class GpuMemoryTests
{
    [Theory]
    [InlineData("8691\n", 8691)]
    [InlineData("  4096 \r\n1024\n", 4096)]
    [InlineData("", null)]
    [InlineData("N/A", null)]
    public void Parse_FirstLine(string stdout, int? expected) => Assert.Equal(expected, GpuMemory.Parse(stdout));
}
