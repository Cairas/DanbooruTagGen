using System.Net;
using System.Net.Http.Headers;
using DanbooruTagGen.Tagging;

namespace DanbooruTagGen.Tests;

public class ModelDownloaderTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "dtg-dl-" + Guid.NewGuid().ToString("N"));
    private string Dest => Path.Combine(_dir, "model.onnx");

    public ModelDownloaderTests() => Directory.CreateDirectory(_dir);
    public void Dispose() { try { Directory.Delete(_dir, true); } catch (IOException) { } }

    /// <summary>본문과 Content-Length를 따로 정할 수 있는 가짜 응답(길이가 어긋난 전송을 흉내 낸다).</summary>
    private sealed class FakeHandler(byte[] body, long? contentLength, Func<CancellationToken, Task>? beforeBody = null) : HttpMessageHandler
    {
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            if (beforeBody != null) await beforeBody(ct);
            var content = new ByteArrayContent(body);
            content.Headers.ContentLength = contentLength;
            return new HttpResponseMessage(HttpStatusCode.OK) { Content = content };
        }
    }

    private static ModelDownloader Downloader(byte[] body, long? len, Func<CancellationToken, Task>? before = null) =>
        new(new HttpClient(new FakeHandler(body, len, before)));

    private static readonly Uri Url = new("https://example.invalid/model.onnx");

    [Fact]
    public async Task Download_Success_WritesFile_NoPartLeft()
    {
        var body = new byte[] { 1, 2, 3, 4, 5 };
        await Downloader(body, 5).DownloadAsync(Url, Dest, null, CancellationToken.None);
        Assert.Equal(body, File.ReadAllBytes(Dest));
        Assert.False(File.Exists(Dest + ".part"));
    }

    [Fact]
    public async Task Download_ShortBody_ThrowsAndLeavesNoFiles()
    {
        await Assert.ThrowsAsync<InvalidDataException>(() =>
            Downloader(new byte[5], 10).DownloadAsync(Url, Dest, null, CancellationToken.None));
        Assert.Empty(Directory.GetFiles(_dir));
    }

    [Fact]
    public async Task Download_Cancelled_LeavesNoFiles()
    {
        using var cts = new CancellationTokenSource();
        cts.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            Downloader(new byte[5], 5).DownloadAsync(Url, Dest, null, cts.Token));
        Assert.Empty(Directory.GetFiles(_dir));
    }

    [Fact]
    public async Task Download_MissingContentLength_Throws()
    {
        await Assert.ThrowsAsync<InvalidDataException>(() =>
            Downloader(new byte[5], null).DownloadAsync(Url, Dest, null, CancellationToken.None));
        Assert.Empty(Directory.GetFiles(_dir));
    }

    [Fact]
    public async Task Download_ReplacesExistingFileOnlyOnSuccess()
    {
        File.WriteAllBytes(Dest, new byte[] { 9 });
        await Assert.ThrowsAsync<InvalidDataException>(() =>
            Downloader(new byte[5], 10).DownloadAsync(Url, Dest, null, CancellationToken.None));
        Assert.Equal(new byte[] { 9 }, File.ReadAllBytes(Dest));
    }
}
