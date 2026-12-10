using System.Net;
using System.Security.Cryptography;
using System.Text;
using DanbooruTagGen.Llm;

namespace DanbooruTagGen.Tests.Llm;

public class EmbeddingArgumentTests
{
    [Fact]
    public void Embedding_cpu_arguments()
    {
        var args = LlamaServer.BuildArguments(new LlamaServerOptions("s.exe", "e.gguf", null, EmbeddingModel.CpuContext, TextOnly: false, "log.txt",
            Embedding: true, Cpu: true, Batch: EmbeddingModel.CpuBatch), 5125);
        Assert.Contains("--embedding --pooling last", args);
        Assert.Contains($"-dev none -ngl 0 -t {LlamaServer.CpuThreads}", args);
        Assert.Contains("-c 2048", args);
        Assert.Contains("-np 1 -b 2048 -ub 2048", args);
        Assert.DoesNotContain("-ngl 99", args);
        Assert.DoesNotContain("-fa", args);
        Assert.DoesNotContain("--mmproj", args);
        Assert.DoesNotContain("-kvu", args);
    }

    [Fact]
    public void Embedding_gpu_arguments()
    {
        var args = LlamaServer.BuildArguments(new LlamaServerOptions("s.exe", "e.gguf", null, EmbeddingModel.GpuContext, TextOnly: false, "log.txt",
            Embedding: true, Cpu: false, Batch: EmbeddingModel.GpuBatch), 5126);
        Assert.Contains("--embedding --pooling last", args);
        Assert.Contains("-ngl 99 -c 8192", args);
        Assert.DoesNotContain("-dev", args);
    }

    [Fact]
    public void Cpu_uses_half_the_logical_processors()
    {
        Assert.Equal(Math.Max(1, Environment.ProcessorCount / 2), LlamaServer.CpuThreads);
    }
}

public class EmbeddingClientTests
{
    private sealed class Handler(string reply) : HttpMessageHandler
    {
        public string? Body { get; private set; }
        public Uri? Uri { get; private set; }

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            Uri = request.RequestUri;
            Body = await request.Content!.ReadAsStringAsync(ct);
            return new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(reply, Encoding.UTF8, "application/json") };
        }
    }

    [Fact]
    public void Parse_orders_by_index()
    {
        var vectors = EmbeddingClient.Parse("""{"data":[{"index":1,"embedding":[0,1]},{"index":0,"embedding":[1,0.5]}]}""");
        Assert.NotNull(vectors);
        Assert.Equal(new[] { 1f, 0.5f }, vectors![0]);
        Assert.Equal(new[] { 0f, 1f }, vectors[1]);
    }

    [Theory]
    [InlineData("not json")]
    [InlineData("""{"other":1}""")]
    [InlineData("""{"data":[{"index":0}]}""")]
    public void Parse_returns_null_on_bad_json(string json) => Assert.Null(EmbeddingClient.Parse(json));

    [Fact]
    public async Task EmbedAsync_posts_inputs_and_reads_vectors()
    {
        var handler = new Handler("""{"data":[{"index":0,"embedding":[0.5,0.5]},{"index":1,"embedding":[1,0]}]}""");
        var client = new EmbeddingClient(new HttpClient(handler), new Uri("http://127.0.0.1:9/"));
        var vectors = await client.EmbedAsync(new[] { "a", "b \"q\"" }, CancellationToken.None);
        Assert.Equal("http://127.0.0.1:9/v1/embeddings", handler.Uri!.ToString());
        using var sent = System.Text.Json.JsonDocument.Parse(handler.Body!);
        Assert.Equal(new[] { "a", "b \"q\"" }, sent.RootElement.GetProperty("input").EnumerateArray().Select(e => e.GetString()).ToArray());
        Assert.Equal(2, vectors.Count);
        Assert.Equal(new[] { 1f, 0f }, vectors[1]);
    }

    [Fact]
    public async Task EmbedAsync_throws_on_unreadable_reply()
    {
        var client = new EmbeddingClient(new HttpClient(new Handler("oops")), new Uri("http://127.0.0.1:9/"));
        await Assert.ThrowsAsync<HttpRequestException>(() => client.EmbedAsync(new[] { "a" }, CancellationToken.None));
    }
}

public class MeaningInstallerTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "dtg-mi-" + Guid.NewGuid().ToString("N"));

    public MeaningInstallerTests() => Directory.CreateDirectory(_dir);
    public void Dispose() { try { Directory.Delete(_dir, true); } catch (IOException) { } }

    private static string Sha(byte[] bytes) => Convert.ToHexString(SHA256.HashData(bytes)).ToLowerInvariant();

    private sealed class Bytes(byte[] body) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            var content = new ByteArrayContent(body);
            content.Headers.ContentLength = body.Length;
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = content });
        }
    }

    [Fact]
    public async Task Hash_mismatch_is_detected()
    {
        var path = Path.Combine(_dir, "f.bin");
        var body = Encoding.UTF8.GetBytes("abc");
        await File.WriteAllBytesAsync(path, body);
        Assert.True(await MeaningInstaller.MatchesAsync(path, Sha(body), CancellationToken.None));
        Assert.True(await MeaningInstaller.MatchesAsync(path, Sha(body).ToUpperInvariant(), CancellationToken.None));
        Assert.False(await MeaningInstaller.MatchesAsync(path, Sha(Encoding.UTF8.GetBytes("abd")), CancellationToken.None));
    }

    [Fact]
    public async Task Install_keeps_the_file_when_the_hash_matches()
    {
        var body = Encoding.UTF8.GetBytes("model");
        await MeaningInstaller.InstallAsync(_dir, new HttpClient(new Bytes(body)), new Uri("https://example.invalid/e.gguf"), Sha(body), null, CancellationToken.None);
        Assert.True(MeaningInstaller.IsInstalled(_dir));
        Assert.Equal(body, await File.ReadAllBytesAsync(MeaningInstaller.ModelPath(_dir)));
    }

    [Fact]
    public async Task Install_deletes_the_file_when_the_hash_differs()
    {
        var body = Encoding.UTF8.GetBytes("tampered");
        await Assert.ThrowsAsync<InvalidDataException>(() =>
            MeaningInstaller.InstallAsync(_dir, new HttpClient(new Bytes(body)), new Uri("https://example.invalid/e.gguf"), Sha(Encoding.UTF8.GetBytes("model")), null, CancellationToken.None));
        Assert.False(File.Exists(MeaningInstaller.ModelPath(_dir)));
        Assert.False(MeaningInstaller.IsInstalled(_dir));
    }

    [Fact]
    public void Model_path_is_inside_its_own_folder()
    {
        Assert.Equal(Path.Combine(_dir, "qwen3-embedding-0.6b", "Qwen3-Embedding-0.6B-Q8_0.gguf"), MeaningInstaller.ModelPath(_dir));
    }
}
