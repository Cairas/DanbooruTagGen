using System.Security.Cryptography;

namespace DanbooruTagGen.Core.Workbench;

/// <summary>그림 한 장의 생김새: 32×32칸의 평균 색과, 16×16칸에서 옆 · 아래 칸으로 갈 때 밝아지는가 어두워지는가.
/// 크기와 압축이 달라도 거의 그대로여서 같은 그림인지 견줄 수 있다. 썸네일로 만든다(원본을 다시 읽지 않는다).</summary>
public sealed class PictureLook
{
    internal const int Grid = 32;
    private const int Half = Grid / 2;
    internal const int Steps = 2 * Half * (Half - 1);
    /// <summary>이보다 작은 밝기 차이는 압축 잡티로 보고 평평한 것으로 친다.</summary>
    private const float Flat = 2f;

    /// <summary>칸마다 B · G · R 평균(0~255).</summary>
    internal readonly float[] Colors = new float[Grid * Grid * 3];
    /// <summary>칸 사이 밝기 방향: 1 밝아짐, -1 어두워짐, 0 평평함.</summary>
    internal readonly sbyte[] Slopes = new sbyte[Steps];

    private PictureLook() { }

    /// <param name="bgra">픽셀마다 B, G, R, A. 투명은 보지 않는다(썸네일은 JPEG라 없다).</param>
    public static PictureLook Of(int width, int height, ReadOnlySpan<byte> bgra)
    {
        if (width <= 0 || height <= 0 || bgra.Length != (long)width * height * 4)
            throw new ArgumentException($"픽셀 {bgra.Length}바이트가 {width}×{height}와 맞지 않습니다.");
        var look = new PictureLook();
        Span<float> light = stackalloc float[Half * Half];
        light.Clear();
        for (int cy = 0; cy < Grid; cy++)
        {
            var (top, bottom) = Cell(cy, height);
            for (int cx = 0; cx < Grid; cx++)
            {
                var (left, right) = Cell(cx, width);
                long b = 0, g = 0, r = 0;
                for (int y = top; y < bottom; y++)
                {
                    var row = bgra.Slice((y * width + left) * 4, (right - left) * 4);
                    for (int i = 0; i < row.Length; i += 4) { b += row[i]; g += row[i + 1]; r += row[i + 2]; }
                }
                float count = (bottom - top) * (right - left);
                int at = (cy * Grid + cx) * 3;
                (look.Colors[at], look.Colors[at + 1], look.Colors[at + 2]) = (b / count, g / count, r / count);
                light[cy / 2 * Half + cx / 2] += (0.114f * b + 0.587f * g + 0.299f * r) / count / 4;
            }
        }
        int n = 0;
        for (int y = 0; y < Half; y++)
            for (int x = 0; x < Half - 1; x++) look.Slopes[n++] = Slope(light[y * Half + x + 1] - light[y * Half + x]);
        for (int y = 0; y < Half - 1; y++)
            for (int x = 0; x < Half; x++) look.Slopes[n++] = Slope(light[(y + 1) * Half + x] - light[y * Half + x]);
        return look;
    }

    /// <summary>칸이 덮는 픽셀 범위. 그림이 32칸보다 작아도 한 픽셀은 본다.</summary>
    private static (int From, int To) Cell(int cell, int length)
    {
        int from = (int)((long)cell * length / Grid);
        return (from, Math.Max(from + 1, (int)((long)(cell + 1) * length / Grid)));
    }

    private static sbyte Slope(float change) => change >= Flat ? (sbyte)1 : change <= -Flat ? (sbyte)-1 : (sbyte)0;
}

/// <summary>묶음 속 그림. <see cref="Same"/>: 묶음에서 앞에 나온 그림 하나와 크기나 화질만 다르다(빼도 잃는 것이 없다).
/// false면 표정 · 손 · 글자처럼 어딘가 조금 다르다. 첫 그림도 false.</summary>
public sealed record SimilarPicture(string ImageId, bool Same);

/// <summary>거의 같은 그림 두 장 이상. 첫 그림이 견준 기준이다.</summary>
public sealed record SimilarGroup(IReadOnlyList<SimilarPicture> Pictures)
{
    /// <summary>첫 그림 말고는 모두 크기 · 화질만 다르다.</summary>
    public bool AllSame => Pictures.Skip(1).All(p => p.Same);
}

/// <summary>거의 같은 그림 찾기. 뺄지는 사용자가 정한다 — 표정만 다른 그림은 일부러 넣은 것일 수 있다.
/// <para>기준값은 잰 것이다(2026-12-21, 사진 135장 · 그린 인물 120장 · 만화 쪽 60장, 썸네일 256px). 크기 · 화질만 바꾼 그림은 가장 다른 칸이
/// 최대 8.3, 눈을 감기거나 입을 벌리면 최소 32.7. 밝기 방향이 어긋난 비율은 손 · 말풍선 · 2% 자르기가 대부분 0.15 이하, 서로 다른 그림
/// 약 15,000쌍은 두 쌍만 그 아래였다.</para></summary>
public static class SimilarPictures
{
    /// <summary>가장 다른 칸의 색 차이가 이보다 작으면 크기나 화질만 다른 것.</summary>
    private const float SameCellAtMost = 10f;
    /// <summary>밝기 방향이 어긋난 칸의 비율이 이보다 작으면 거의 같은 그림.</summary>
    private const float NearSlopesAtMost = 0.15f;
    /// <summary>방향이 비슷해도 색이 이만큼 다르면 다른 그림(흰 배경에 비슷하게 선 다른 인물).</summary>
    private const float NearColorAtMost = 24f;

    /// <summary>그림 내용의 지문. 파일 이름이나 형식이 달라도 픽셀이 똑같으면 같다.</summary>
    public static string Fingerprint(int width, int height, ReadOnlySpan<byte> bgra)
    {
        using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        hash.AppendData(BitConverter.GetBytes(width));
        hash.AppendData(BitConverter.GetBytes(height));
        hash.AppendData(bgra);
        return Convert.ToHexString(hash.GetHashAndReset());
    }

    /// <summary>같거나 거의 같은 그림끼리 묶는다. 앞의 그림이 기준이 되고, 뒤의 그림은 기준과 바로 견준다 —
    /// 이웃끼리 이어 붙이면 조금씩 다른 그림이 줄줄이 엮여 끝과 끝이 전혀 다른 묶음이 된다. 비교는 많아야 n²/2번.</summary>
    /// <param name="keptTogether">사용자가 함께 남기기로 한 그림(<see cref="WorkbenchMeta.KeptTogether"/>). 번호가 같은 짝은 묶지 않는다.</param>
    public static IReadOnlyList<SimilarGroup> Find(IReadOnlyList<(string ImageId, PictureLook Look)> pictures,
        IReadOnlyDictionary<string, int> keptTogether, CancellationToken ct = default)
    {
        var groups = new List<SimilarGroup>();
        var taken = new bool[pictures.Count];
        for (int i = 0; i < pictures.Count; i++)
        {
            if (taken[i]) continue;
            ct.ThrowIfCancellationRequested();
            List<SimilarPicture>? members = null;
            var distinct = new List<PictureLook> { pictures[i].Look };   // 크기 · 화질만 다른 것을 뺀 나머지 — 뒤의 그림이 이 가운데 하나와 같으면 그것도 뺄 수 있다
            for (int j = i + 1; j < pictures.Count; j++)
            {
                if (taken[j] || AreKept(pictures[i].ImageId, pictures[j].ImageId, keptTogether)) continue;
                if (Compare(pictures[i].Look, pictures[j].Look) is not { } same) continue;
                taken[j] = true;
                same = same || distinct.Skip(1).Any(d => Compare(d, pictures[j].Look) == true);
                if (!same) distinct.Add(pictures[j].Look);
                (members ??= new List<SimilarPicture> { new(pictures[i].ImageId, false) }).Add(new SimilarPicture(pictures[j].ImageId, same));
            }
            if (members is not null) groups.Add(new SimilarGroup(members));
        }
        return groups;
    }

    /// <summary>true 크기 · 화질만 다름, false 조금 다름, null 다른 그림.</summary>
    internal static bool? Compare(PictureLook a, PictureLook b)
    {
        int apart = 0, sloped = 0;
        for (int i = 0; i < PictureLook.Steps; i++)
        {
            int x = a.Slopes[i], y = b.Slopes[i];
            if (x != 0 || y != 0) sloped++;
            apart += Math.Abs(x - y);   // 뒤집히면 2, 한쪽만 평평하면 1
        }
        if (sloped > 0 && apart / 2f / sloped > NearSlopesAtMost) return null;

        float worst = 0, sum = 0;
        for (int i = 0; i < a.Colors.Length; i += 3)
        {
            float cell = Math.Max(Math.Abs(a.Colors[i] - b.Colors[i]),
                Math.Max(Math.Abs(a.Colors[i + 1] - b.Colors[i + 1]), Math.Abs(a.Colors[i + 2] - b.Colors[i + 2])));
            worst = Math.Max(worst, cell);
            sum += cell;
        }
        if (worst <= SameCellAtMost) return true;
        return sum / (a.Colors.Length / 3) <= NearColorAtMost ? false : null;
    }

    private static bool AreKept(string a, string b, IReadOnlyDictionary<string, int> keptTogether) =>
        keptTogether.TryGetValue(a, out int x) && keptTogether.TryGetValue(b, out int y) && x == y;

    /// <summary>이 그림들은 비슷해도 함께 남긴다고 적어 둔다. 전에 다른 그림과 함께 남긴 것이 섞여 있으면 한 번호로 합친다.</summary>
    public static void KeepTogether(WorkbenchMeta meta, IReadOnlyCollection<string> imageIds)
    {
        if (imageIds.Count < 2) return;
        var old = imageIds.Where(meta.KeptTogether.ContainsKey).Select(id => meta.KeptTogether[id]).ToHashSet();
        int number = old.Count > 0 ? old.Min() : meta.KeptTogether.Values.DefaultIfEmpty(0).Max() + 1;
        foreach (var id in meta.KeptTogether.Where(k => old.Contains(k.Value)).Select(k => k.Key).ToList()) meta.KeptTogether[id] = number;
        foreach (var id in imageIds) meta.KeptTogether[id] = number;
    }
}
