using DanbooruTagGen.Core.Workbench;

namespace DanbooruTagGen.Tests;

/// <summary>거의 같은 그림 찾기. 그림은 지어낸 것: 칸마다 색이 다른 바둑판(진짜 그림처럼 밝기 방향이 곳곳에 있다).</summary>
public class SimilarPicturesTests
{
    private static readonly IReadOnlyDictionary<string, int> None = new Dictionary<string, int>();

    /// <summary><paramref name="seed"/>가 같으면 같은 그림. <paramref name="noise"/>는 압축 잡티, <paramref name="patch"/>는 고쳐 그린 네모의 변(전체의 1/8 단위).</summary>
    private static PictureLook Picture(int seed, int width = 256, int height = 256, int noise = 0, int patch = 0, int tint = 0)
    {
        const int blocks = 16;
        var random = new Random(seed);
        var colors = new byte[blocks * blocks * 3];
        random.NextBytes(colors);
        var grain = new Random(seed + 1000);
        var px = new byte[width * height * 4];
        for (int y = 0; y < height; y++)
            for (int x = 0; x < width; x++)
            {
                int block = (y * blocks / height * blocks + x * blocks / width) * 3;
                bool changed = x * 8 < width * patch && y * 8 < height * patch;
                for (int c = 0; c < 3; c++)
                    px[(y * width + x) * 4 + c] = (byte)Math.Clamp((changed ? 255 - colors[block + c] : colors[block + c]) + grain.Next(-noise, noise + 1) + tint, 0, 255);
                px[(y * width + x) * 4 + 3] = 255;
            }
        return PictureLook.Of(width, height, px);
    }

    private static string Show(IReadOnlyList<SimilarGroup> groups) =>
        string.Join(" | ", groups.Select(g => string.Join(" ", g.Pictures.Select(p => p.ImageId + (p.Same ? "=" : "~")))));

    [Fact]
    public void SamePictureInAnotherSizeAndQuality_IsSame() =>
        Assert.Equal("a~ b= c=", Show(SimilarPictures.Find([("a", Picture(1)), ("x", Picture(2)), ("b", Picture(1, 192, 192, noise: 6)), ("c", Picture(1, 512, 512, noise: 3))], None)));

    [Fact]
    public void PartlyRedrawnPicture_IsNearNotSame() =>
        Assert.Equal("a~ b~", Show(SimilarPictures.Find([("a", Picture(1)), ("b", Picture(1, patch: 2))], None)));

    /// <summary>기준과는 조금 다르지만 저희끼리는 같은 두 장: 하나는 빼도 된다.</summary>
    [Fact]
    public void TwoCopiesOfTheRedrawnPicture_SecondIsSame() =>
        Assert.Equal("a~ b~ c=", Show(SimilarPictures.Find([("a", Picture(1)), ("b", Picture(1, patch: 2)), ("c", Picture(1, noise: 5, patch: 2))], None)));

    [Fact]
    public void Fingerprint_IsTheSameOnlyForTheSamePixelsInTheSameShape()
    {
        var px = new byte[16 * 4];
        new Random(1).NextBytes(px);
        var other = px.ToArray();
        other[5]++;
        Assert.Equal(SimilarPictures.Fingerprint(4, 4, px), SimilarPictures.Fingerprint(4, 4, px.ToArray()));
        Assert.NotEqual(SimilarPictures.Fingerprint(4, 4, px), SimilarPictures.Fingerprint(4, 4, other));
        Assert.NotEqual(SimilarPictures.Fingerprint(4, 4, px), SimilarPictures.Fingerprint(8, 2, px));
    }

    [Fact]
    public void DifferentPictures_AreNotGrouped() =>
        Assert.Empty(SimilarPictures.Find(Enumerable.Range(0, 60).Select(i => ($"p{i}", Picture(i))).ToList(), None));

    /// <summary>같은 모양에 색이 크게 다르면(색만 바꾼 그림이 아니라 흰 배경의 다른 인물에서 나온 경우) 묶지 않는다.</summary>
    [Fact]
    public void SameShapesInVeryDifferentColors_AreNotGrouped()
    {
        static PictureLook Flat(byte b, byte g, byte r)
        {
            var px = new byte[64 * 64 * 4];
            for (int i = 0; i < px.Length; i += 4) (px[i], px[i + 1], px[i + 2]) = (b, g, r);
            return PictureLook.Of(64, 64, px);
        }
        Assert.Empty(SimilarPictures.Find([("a", Flat(250, 250, 250)), ("b", Flat(200, 160, 120))], None));
        Assert.Equal("a~ b=", Show(SimilarPictures.Find([("a", Flat(250, 250, 250)), ("b", Flat(248, 251, 249))], None)));
    }

    /// <summary>조금씩 달라지는 그림을 이웃끼리 이으면 끝과 끝이 다른 묶음이 된다. 묶음의 첫 그림과 비슷한 것만 든다.</summary>
    [Fact]
    public void SlowlyChangingPictures_AreNotChained()
    {
        var row = Enumerable.Range(0, 6).Select(i => ($"p{i}", Picture(1, patch: i))).ToList();
        var groups = SimilarPictures.Find(row, None);
        Assert.NotEmpty(groups);
        Assert.All(groups, g => Assert.All(g.Pictures.Skip(1), p =>
            Assert.NotNull(SimilarPictures.Compare(row.Single(x => x.Item1 == g.Pictures[0].ImageId).Item2, row.Single(x => x.Item1 == p.ImageId).Item2))));
        Assert.DoesNotContain(groups, g => g.Pictures.Any(p => p.ImageId == "p0") && g.Pictures.Any(p => p.ImageId == "p5"));
    }

    [Fact]
    public void PicturesKeptTogether_AreNotReportedAgain_ButANewOneIs()
    {
        var meta = new WorkbenchMeta();
        SimilarPictures.KeepTogether(meta, ["a", "b"]);
        var pictures = new List<(string, PictureLook)> { ("a", Picture(1)), ("b", Picture(1, noise: 4)) };
        Assert.Empty(SimilarPictures.Find(pictures, meta.KeptTogether));

        pictures.Add(("c", Picture(1, noise: 5)));
        Assert.Equal("a~ c=", Show(SimilarPictures.Find(pictures, meta.KeptTogether)));
    }

    [Fact]
    public void KeepTogether_MergesEarlierDecisions()
    {
        var meta = new WorkbenchMeta();
        SimilarPictures.KeepTogether(meta, ["a", "b"]);
        SimilarPictures.KeepTogether(meta, ["c", "d"]);
        Assert.NotEqual(meta.KeptTogether["a"], meta.KeptTogether["c"]);

        SimilarPictures.KeepTogether(meta, ["b", "c"]);
        Assert.Single(meta.KeptTogether.Values.Distinct());
        Assert.Equal(["a", "b", "c", "d"], meta.KeptTogether.Keys.Order());

        SimilarPictures.KeepTogether(meta, ["z"]);   // 한 장은 견줄 상대가 없다
        Assert.DoesNotContain("z", meta.KeptTogether.Keys);
    }

    [Theory]
    [InlineData(1, 1)]
    [InlineData(5, 300)]
    [InlineData(31, 33)]
    public void TinyAndThinPictures_Work(int width, int height)
    {
        var look = Picture(3, width, height);
        Assert.Equal("a~ b=", Show(SimilarPictures.Find([("a", look), ("b", look)], None)));
    }

    [Fact]
    public void WrongPixelCount_Throws() => Assert.Throws<ArgumentException>(() => PictureLook.Of(4, 4, new byte[10]));

    [Fact]
    public void Cancelling_Stops() =>
        Assert.Throws<OperationCanceledException>(() => SimilarPictures.Find([("a", Picture(1)), ("b", Picture(1))], None, new CancellationToken(true)));
}
