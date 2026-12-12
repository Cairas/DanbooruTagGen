using System.Net;
using System.Security.Cryptography;
using System.Text;
using DanbooruTagGen.Core.Characters;
using DanbooruTagGen.Core.Generation;
using DanbooruTagGen.Core.Models;
using DanbooruTagGen.Core.Workbench.Writing;
using DanbooruTagGen.Llm;

namespace DanbooruTagGen.Tests.Characters;

public class CharacterDataInstallerTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "dtg-ci-" + Guid.NewGuid().ToString("N"));
    public void Dispose() { try { Directory.Delete(_dir, true); } catch (IOException) { } }

    private sealed class ByPath : HttpMessageHandler
    {
        public List<string> Asked { get; } = new();
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            Asked.Add(request.RequestUri!.AbsolutePath);
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = new ByteArrayContent(Encoding.UTF8.GetBytes(request.RequestUri.AbsolutePath)) });
        }
    }

    private static CharacterFile FileOf(string name, string? content = null)
    {
        var bytes = Encoding.UTF8.GetBytes(content ?? "/" + name);
        return new CharacterFile(name, new Uri("https://example.invalid/" + name), bytes.Length, Convert.ToHexString(SHA256.HashData(bytes)));
    }

    [Fact]
    public async Task Downloads_WhatIsMissing_AndChecksIt()
    {
        var web = new ByPath();
        var files = new[] { FileOf("a.csv"), FileOf("b.csv") };
        await CharacterDataInstaller.InstallAsync(_dir, new HttpClient(web), files, null, default);
        await CharacterDataInstaller.InstallAsync(_dir, new HttpClient(web), files, null, default);
        Assert.Equal(["/a.csv", "/b.csv"], web.Asked);
        Assert.Equal("/b.csv", await File.ReadAllTextAsync(Path.Combine(_dir, "b.csv")));

        await Assert.ThrowsAsync<InvalidDataException>(() =>
            CharacterDataInstaller.InstallAsync(_dir, new HttpClient(web), [FileOf("c.csv", "다른 내용")], null, default));
        Assert.Equal(2, Directory.GetFiles(_dir).Length);
    }

    [Fact]
    public void Files_AreWhatTheDataNeeds()
    {
        Assert.Equal(5, CharacterDataInstaller.Files.Count);
        Assert.All(CharacterDataInstaller.Files, f => Assert.Equal(64, f.Sha256.Length));
        Assert.False(CharacterData.IsInstalled(_dir));
    }

    private const string Line = "makima \\(chainsaw man\\), a woman with long red hair";

    [Fact]
    public void PoolLines_KeepEveryCharacter_AndCanBeTakenBack()
    {
        var pool = new Pool { Name = "p" };
        pool.Candidates.Add("makima \\(chainsaw man\\)");
        pool.Candidates.Add("bulma");
        Assert.Equal([Line], PoolAppend.AddLines(pool, [Line, Line]));
        Assert.Equal(Line, pool.Candidates[^1]);
        Assert.Equal(1, PoolAppend.Remove(pool, [Line]));

        var done = PoolAppend.Replace(pool, [("makima \\(chainsaw man\\)", Line), ("gone", "x"), ("bulma", Line)]);
        Assert.Equal([("makima \\(chainsaw man\\)", Line)], done);
        Assert.Equal([Line, "bulma"], pool.Candidates);
        PoolAppend.Replace(pool, done.Select(d => (d.New, d.Old)).ToList());
        Assert.Equal(["makima \\(chainsaw man\\)", "bulma"], pool.Candidates);
    }

    [Fact]
    public void Lines_ComeOutAsTyped_AndTakeAStrength()
    {
        Assert.Equal(Line, TagKey.EscapeLiteralParens(Line));
        Assert.Equal($"({Line}:1.2)", BulkStrength.With(Line, 1.2));
        Assert.Equal(Line, BulkStrength.With($"({Line}:1.2)", 1));
    }
}
