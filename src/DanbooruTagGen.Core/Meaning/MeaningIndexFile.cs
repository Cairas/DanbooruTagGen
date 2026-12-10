using System.Text;

namespace DanbooruTagGen.Core.Meaning;

/// <summary>뜻 색인: 열쇠(태그 이름)마다 정규화한 벡터. <see cref="Total"/>은 다 만들면 될 개수 — 모자라면 만드는 중(.part)이다.</summary>
public sealed record MeaningIndex(string Fingerprint, int Total, IReadOnlyList<string> Keys, float[][] Vectors)
{
    public bool Complete => Keys.Count == Total;
}

/// <summary>색인 파일(float16, 3만 개 × 512차원 ≈ 30MB). 머리말: "DTGMI" · 판 · 지문 · 전체 수 · 든 수 · 차원, 그다음 열쇠들, 벡터들.
/// 임시 파일에 쓴 뒤 바꿔 넣는다 — 쓰다 끊겨도 앞 파일이 남는다. 읽다 어긋나면 null(다시 만든다).</summary>
public static class MeaningIndexFile
{
    private static readonly byte[] Magic = "DTGMI"u8.ToArray();
    private const int Version = 1;

    public static void Save(string path, string fingerprint, int total, IReadOnlyList<string> keys, IReadOnlyList<float[]> vectors)
    {
        if (keys.Count != vectors.Count) throw new ArgumentException("열쇠와 벡터 수가 다릅니다.", nameof(vectors));
        int dims = vectors.Count > 0 ? vectors[0].Length : 0;
        var tmp = path + ".tmp";
        using (var stream = new FileStream(tmp, FileMode.Create, FileAccess.Write, FileShare.None, 1 << 16))
        using (var w = new BinaryWriter(stream, Encoding.UTF8))
        {
            w.Write(Magic);
            w.Write(Version);
            w.Write(fingerprint);
            w.Write(total);
            w.Write(keys.Count);
            w.Write(dims);
            foreach (var key in keys) w.Write(key);
            foreach (var v in vectors)
            {
                if (v.Length != dims) throw new ArgumentException("벡터 차원이 섞였습니다.", nameof(vectors));
                foreach (var x in v) w.Write((Half)x);
            }
        }
        File.Move(tmp, path, overwrite: true);
    }

    public static MeaningIndex? Load(string path)
    {
        if (!File.Exists(path)) return null;
        try
        {
            using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read, 1 << 16);
            using var r = new BinaryReader(stream, Encoding.UTF8);
            if (!r.ReadBytes(Magic.Length).AsSpan().SequenceEqual(Magic) || r.ReadInt32() != Version) return null;
            var fingerprint = r.ReadString();
            int total = r.ReadInt32(), count = r.ReadInt32(), dims = r.ReadInt32();
            if (total < 0 || count < 0 || count > total || dims < 0 || (count > 0 && dims == 0)) return null;
            if (stream.Length - stream.Position < (long)count * dims * 2) return null;   // 열쇠만으로도 모자람
            var keys = new string[count];
            for (int i = 0; i < count; i++) keys[i] = r.ReadString();
            if (stream.Length - stream.Position != (long)count * dims * 2) return null;
            var vectors = new float[count][];
            for (int i = 0; i < count; i++)
            {
                var v = new float[dims];
                for (int d = 0; d < dims; d++) v[d] = (float)r.ReadHalf();
                vectors[i] = v;
            }
            return new MeaningIndex(fingerprint, total, keys, vectors);
        }
        catch (Exception ex) when (ex is IOException or EndOfStreamException or UnauthorizedAccessException or FormatException)
        {
            return null;
        }
    }
}
