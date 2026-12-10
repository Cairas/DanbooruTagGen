using DanbooruTagGen.Core.Meaning;
using DanbooruTagGen.Core.Models;

namespace DanbooruTagGen.Tests.Meaning;

public sealed class MeaningIndexTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "dtg-mi-" + Guid.NewGuid().ToString("N"));

    public MeaningIndexTests() => Directory.CreateDirectory(_dir);

    public void Dispose()
    {
        if (Directory.Exists(_dir)) Directory.Delete(_dir, recursive: true);
    }

    private static Tag T(string name, string description = "", params string[] aliases) =>
        new(name, TagCategory.General, 10, aliases, description);

    private static float[] Unit(params float[] v) => MeaningMath.Normalize(v);

    // ── 문서 ──

    [Fact]
    public void Docs_only_tags_with_hangul()
    {
        var docs = TagMeaningDocs.From(new[] { T("smile", "", "미소"), T("frown", "찌푸린 얼굴"), T("absurdres", "", "absurd_res") });
        Assert.Equal(new[] { "frown", "smile" }, docs.Select(d => d.Name));
    }

    [Fact]
    public void Docs_text_format()
    {
        var docs = TagMeaningDocs.From(new[] { T("crossed_legs", "다리를 꼬고 있는 모습", "다리 꼬기", "legs_crossed", "꼰 다리"), T("smile", "", "미소") });
        Assert.Equal("crossed legs | 다리 꼬기, 꼰 다리 | 다리를 꼬고 있는 모습", docs[0].Text);
        Assert.Equal("smile | 미소", docs[1].Text);
    }

    [Fact]
    public void Fingerprint_changes_when_docs_change()
    {
        var a = TagMeaningDocs.From(new[] { T("smile", "", "미소") });
        var b = TagMeaningDocs.From(new[] { T("smile", "", "웃음") });
        var fa = TagMeaningDocs.Fingerprint(a, "model.gguf", 512);
        Assert.Equal(16, fa.Length);
        Assert.Equal(fa, TagMeaningDocs.Fingerprint(a, "model.gguf", 512));
        Assert.NotEqual(fa, TagMeaningDocs.Fingerprint(b, "model.gguf", 512));
        Assert.NotEqual(fa, TagMeaningDocs.Fingerprint(a, "other.gguf", 512));
        Assert.NotEqual(fa, TagMeaningDocs.Fingerprint(a, "model.gguf", 256));
    }

    // ── 파일 ──

    [Fact]
    public void Save_and_load_round_trip()
    {
        var path = Path.Combine(_dir, "i.bin");
        var vectors = new[] { Unit(0.3f, -0.5f, 0.8f, 0.1f), Unit(-0.9f, 0.2f, 0.05f, 0.4f) };
        MeaningIndexFile.Save(path, "abcd", 2, new[] { "smile", "frown" }, vectors);

        var back = MeaningIndexFile.Load(path);
        Assert.NotNull(back);
        Assert.Equal("abcd", back!.Fingerprint);
        Assert.Equal(new[] { "smile", "frown" }, back.Keys);
        Assert.True(back.Complete);
        for (int i = 0; i < 2; i++)
            for (int d = 0; d < 4; d++) Assert.True(Math.Abs(vectors[i][d] - back.Vectors[i][d]) < 1e-3);
    }

    [Fact]
    public void Partial_file_is_not_complete()
    {
        var path = Path.Combine(_dir, "i.bin.part");
        MeaningIndexFile.Save(path, "abcd", 5, new[] { "smile" }, new[] { Unit(1, 0) });
        var back = MeaningIndexFile.Load(path);
        Assert.False(back!.Complete);
        Assert.Equal(5, back.Total);
    }

    [Fact]
    public void Load_rejects_bad_header()
    {
        var path = Path.Combine(_dir, "bad.bin");
        File.WriteAllBytes(path, new byte[] { 1, 2, 3, 4, 5, 6, 7, 8, 9 });
        Assert.Null(MeaningIndexFile.Load(path));
        Assert.Null(MeaningIndexFile.Load(Path.Combine(_dir, "missing.bin")));

        var cut = Path.Combine(_dir, "cut.bin");
        MeaningIndexFile.Save(cut, "abcd", 2, new[] { "a", "b" }, new[] { Unit(1, 0), Unit(0, 1) });
        var bytes = File.ReadAllBytes(cut);
        File.WriteAllBytes(cut, bytes[..^3]);   // 쓰다 잘린 파일
        Assert.Null(MeaningIndexFile.Load(cut));
    }

    // ── 찾기 ──

    [Fact]
    public void Top_orders_by_score_and_respects_keep()
    {
        var index = new MeaningIndex("f", 3, new[] { "a", "b", "c" }, new[] { Unit(1, 0), Unit(0.6f, 0.8f), Unit(0.8f, 0.6f) });
        var top = MeaningSearch.Top(Unit(1, 0), index, 2);
        Assert.Equal(new[] { "a", "c" }, top.Select(t => t.Key));
        Assert.Equal(1.0, top[0].Score, 3);

        var kept = MeaningSearch.Top(Unit(1, 0), index, 5, key => key != "a");
        Assert.Equal(new[] { "c", "b" }, kept.Select(t => t.Key));
    }

    [Fact]
    public void LatestOnly_drops_stale_ticket()
    {
        var latest = new LatestOnly();
        int first = latest.Next();
        Assert.True(latest.IsLatest(first));
        int second = latest.Next();
        Assert.False(latest.IsLatest(first));
        Assert.True(latest.IsLatest(second));
    }

    // ── 만들기 ──

    private static readonly IReadOnlyList<(string Name, string Text)> Docs =
        Enumerable.Range(0, 25).Select(i => ($"t{i:00}", $"태그 {i}")).ToList();

    /// <summary>글마다 다른 벡터를 4개씩 돌려주는 가짜 넣기. <paramref name="gpuWorks"/>가 false면 GPU는 <paramref name="gpuFailAfter"/>개 뒤 실패.</summary>
    private sealed class FakeEmbed(bool gpuWorks = true, int gpuFailAfter = 0, int cancelAfter = -1, CancellationTokenSource? cts = null)
    {
        public List<(int Count, bool Gpu)> Calls { get; } = new();

        public async Task<bool> Run(IReadOnlyList<string> texts, bool gpu, Func<int, IReadOnlyList<float[]>, Task> onChunk, CancellationToken ct)
        {
            Calls.Add((texts.Count, gpu));
            int limit = gpu && !gpuWorks ? gpuFailAfter : texts.Count;
            for (int start = 0; start < Math.Min(limit, texts.Count); start += 4)
            {
                ct.ThrowIfCancellationRequested();
                var chunk = texts.Skip(start).Take(Math.Min(4, limit - start)).Select(t => Vec(t)).ToList();
                await onChunk(start, chunk);
                if (cancelAfter >= 0 && start + chunk.Count >= cancelAfter) cts!.Cancel();
            }
            return !(gpu && !gpuWorks);
        }

        public static float[] Vec(string text) => MeaningMath.Normalize(new[] { 1f, text.Length, text.GetHashCode() % 7, 3f });
    }

    [Fact]
    public async Task Build_saves_complete_index_and_removes_part()
    {
        var path = Path.Combine(_dir, "tags.bin");
        var embed = new FakeEmbed();
        var index = await MeaningIndexBuild.RunAsync(Docs, "fp", path, 2, embed.Run, null, CancellationToken.None);

        Assert.True(index.Complete);
        Assert.Equal(Docs.Select(d => d.Name), index.Keys);
        Assert.Equal(2, index.Vectors[0].Length);   // 앞 차원만
        Assert.True(MeaningIndexFile.Load(path)!.Complete);
        Assert.False(File.Exists(path + ".part"));
        Assert.Equal(new[] { (25, true) }, embed.Calls);
    }

    [Fact]
    public async Task Build_falls_back_to_cpu_from_where_gpu_stopped()
    {
        var path = Path.Combine(_dir, "tags.bin");
        var embed = new FakeEmbed(gpuWorks: false, gpuFailAfter: 8);
        var index = await MeaningIndexBuild.RunAsync(Docs, "fp", path, 4, embed.Run, null, CancellationToken.None);

        Assert.Equal(new[] { (25, true), (17, false) }, embed.Calls);
        Assert.Equal(Docs.Select(d => d.Name), index.Keys);
        Assert.Equal(MeaningMath.Truncate(FakeEmbed.Vec(Docs[20].Text), 4), index.Vectors[20]);
    }

    [Fact]
    public async Task Build_stopped_keeps_part_and_resumes()
    {
        var path = Path.Combine(_dir, "tags.bin");
        using var cts = new CancellationTokenSource();
        var first = new FakeEmbed(cancelAfter: 12, cts: cts);
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => MeaningIndexBuild.RunAsync(Docs, "fp", path, 4, first.Run, null, cts.Token));

        var part = MeaningIndexFile.Load(path + ".part");
        Assert.Equal(12, part!.Keys.Count);
        Assert.False(File.Exists(path));

        var second = new FakeEmbed();
        var index = await MeaningIndexBuild.RunAsync(Docs, "fp", path, 4, second.Run, null, CancellationToken.None);
        Assert.Equal(new[] { (13, true) }, second.Calls);
        Assert.Equal(Docs.Select(d => d.Name), index.Keys);
    }

    [Fact]
    public async Task Build_ignores_part_with_other_fingerprint()
    {
        var path = Path.Combine(_dir, "tags.bin");
        MeaningIndexFile.Save(path + ".part", "old", 25, new[] { "t00" }, new[] { Unit(1, 0, 0, 0) });
        var embed = new FakeEmbed();
        await MeaningIndexBuild.RunAsync(Docs, "fp", path, 4, embed.Run, null, CancellationToken.None);
        Assert.Equal(new[] { (25, true) }, embed.Calls);
    }
}
