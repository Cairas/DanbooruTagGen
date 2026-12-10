namespace DanbooruTagGen.Core.Meaning;

/// <summary>글들을 넣어 벡터를 받는 일(앱의 뜻 비교 서비스). <paramref name="gpu"/>면 GPU로 해 보고 못 쓰면 false,
/// CPU에서 실패하면 예외. 묶음마다 <paramref name="onChunk"/>(texts 안의 시작 번호, 정규화 벡터).</summary>
public delegate Task<bool> EmbedDocs(IReadOnlyList<string> texts, bool gpu, Func<int, IReadOnlyList<float[]>, Task> onChunk, CancellationToken ct);

/// <summary>색인 만들기(설계 2026-12-11). GPU로 먼저 하고, 못 쓰면(처음부터든 도중이든) 거기서부터 CPU로 잇는다.
/// 만드는 동안 <see cref="SaveEvery"/>개마다 <c>.part</c>에 저장하고, 멈추거나 실패해도 만든 데까지 저장한다 — 다음에 지문이 같으면 이어 만든다.
/// 다 되면 제 이름으로 저장하고 <c>.part</c>를 지운다.</summary>
public static class MeaningIndexBuild
{
    public const int SaveEvery = 1000;

    public static async Task<MeaningIndex> RunAsync(IReadOnlyList<(string Name, string Text)> docs, string fingerprint, string path, int dims,
        EmbedDocs embed, IProgress<double>? progress, CancellationToken ct)
    {
        var part = path + ".part";
        var keys = new List<string>(docs.Count);
        var vectors = new List<float[]>(docs.Count);
        if (MeaningIndexFile.Load(part) is { } old && old.Fingerprint == fingerprint && old.Total == docs.Count
            && old.Keys.Select((k, i) => k == docs[i].Name).All(same => same))
        {
            keys.AddRange(old.Keys);
            vectors.AddRange(old.Vectors);
        }
        int saved = keys.Count;
        progress?.Report(docs.Count == 0 ? 1 : (double)keys.Count / docs.Count);

        bool gpu = true;
        try
        {
            while (keys.Count < docs.Count)
            {
                int from = keys.Count;
                var texts = docs.Skip(from).Select(d => d.Text).ToList();
                bool finished = await embed(texts, gpu, (start, chunk) =>
                {
                    if (from + start != keys.Count) throw new InvalidOperationException("색인 묶음 순서가 어긋났습니다.");
                    for (int i = 0; i < chunk.Count; i++)
                    {
                        keys.Add(docs[from + start + i].Name);
                        vectors.Add(MeaningMath.Truncate(chunk[i], dims));
                    }
                    progress?.Report((double)keys.Count / docs.Count);
                    if (keys.Count - saved >= SaveEvery && keys.Count < docs.Count)
                    {
                        MeaningIndexFile.Save(part, fingerprint, docs.Count, keys, vectors);
                        saved = keys.Count;
                    }
                    return Task.CompletedTask;
                }, ct).ConfigureAwait(false);
                if (finished) continue;
                if (!gpu) throw new IOException("뜻 비교 모델이 색인을 끝내지 못했습니다.");
                gpu = false;
            }
        }
        finally
        {
            if (keys.Count < docs.Count && keys.Count > saved)
            {
                try { MeaningIndexFile.Save(part, fingerprint, docs.Count, keys, vectors); }
                catch (IOException) { /* 다음에 마지막 저장부터 잇는다 */ }
            }
        }
        MeaningIndexFile.Save(path, fingerprint, docs.Count, keys, vectors);
        File.Delete(part);
        return new MeaningIndex(fingerprint, docs.Count, keys, vectors.ToArray());
    }
}
