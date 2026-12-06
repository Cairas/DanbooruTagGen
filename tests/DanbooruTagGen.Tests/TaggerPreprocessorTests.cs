using DanbooruTagGen.Tagging;

namespace DanbooruTagGen.Tests;

public class TaggerPreprocessorTests
{
    private static PixelBuffer Solid(int w, int h, byte b, byte g, byte r, byte a = 255)
    {
        var px = new byte[w * h * 4];
        for (int i = 0; i < w * h; i++)
        {
            px[i * 4] = b; px[i * 4 + 1] = g; px[i * 4 + 2] = r; px[i * 4 + 3] = a;
        }
        return new PixelBuffer(w, h, px);
    }

    private static (byte B, byte G, byte R, byte A) At(PixelBuffer p, int x, int y)
    {
        int i = (y * p.Width + x) * 4;
        return (p.Bgra[i], p.Bgra[i + 1], p.Bgra[i + 2], p.Bgra[i + 3]);
    }

    [Fact]
    public void CompositeOnWhite_TransparentPixelBecomesWhite()
    {
        var result = TaggerPreprocessor.CompositeOnWhite(Solid(1, 1, 0, 0, 0, 0));
        Assert.Equal(((byte)255, (byte)255, (byte)255, (byte)255), At(result, 0, 0));
    }

    [Fact]
    public void CompositeOnWhite_HalfAlphaBlendsTowardWhite()
    {
        var (b, g, r, a) = At(TaggerPreprocessor.CompositeOnWhite(Solid(1, 1, 0, 0, 255, 128)), 0, 0);
        Assert.Equal(255, r);
        Assert.InRange(g, 126, 128);
        Assert.InRange(b, 126, 128);
        Assert.Equal(255, a);
    }

    [Fact]
    public void PadToSquare_WideImage_PadsTopAndBottom()
    {
        var result = TaggerPreprocessor.PadToSquare(Solid(4, 2, 0, 0, 0));
        Assert.Equal(4, result.Width);
        Assert.Equal(4, result.Height);
        for (int x = 0; x < 4; x++)
        {
            Assert.Equal(((byte)255, (byte)255, (byte)255, (byte)255), At(result, x, 0));
            Assert.Equal(((byte)0, (byte)0, (byte)0, (byte)255), At(result, x, 1));
            Assert.Equal(((byte)0, (byte)0, (byte)0, (byte)255), At(result, x, 2));
            Assert.Equal(((byte)255, (byte)255, (byte)255, (byte)255), At(result, x, 3));
        }
    }

    [Fact]
    public void PadToSquare_OddDifference_LeadingPadUsesFloor()
    {
        var result = TaggerPreprocessor.PadToSquare(Solid(2, 5, 0, 0, 0));
        Assert.Equal(5, result.Width);
        Assert.Equal(5, result.Height);
        Assert.Equal((byte)255, At(result, 0, 2).R);
        Assert.Equal((byte)0, At(result, 1, 2).R);
        Assert.Equal((byte)0, At(result, 2, 2).R);
        Assert.Equal((byte)255, At(result, 3, 2).R);
        Assert.Equal((byte)255, At(result, 4, 2).R);
    }

    [Fact]
    public void ResizeBicubic_UniformColorStaysUniform()
    {
        var result = TaggerPreprocessor.ResizeBicubic(Solid(10, 10, 10, 20, 30), 4);
        Assert.Equal(4, result.Width);
        Assert.Equal(4, result.Height);
        for (int y = 0; y < 4; y++)
            for (int x = 0; x < 4; x++)
            {
                var (b, g, r, _) = At(result, x, y);
                Assert.InRange(b, 9, 11);
                Assert.InRange(g, 19, 21);
                Assert.InRange(r, 29, 31);
            }
    }

    [Fact]
    public void ResizeBicubic_SameSize_ReturnsSameBuffer()
    {
        var src = Solid(4, 4, 1, 2, 3);
        Assert.Same(src, TaggerPreprocessor.ResizeBicubic(src, 4));
    }

    [Fact]
    public void ToNhwcBgr_OrdersBlueGreenRed()
    {
        Assert.Equal(new[] { 1f, 2f, 3f }, TaggerPreprocessor.ToNhwcBgr(Solid(1, 1, 1, 2, 3)));
    }

    [Fact]
    public void Prepare_ReturnsTargetSquaredTimesThree()
    {
        Assert.Equal(192, TaggerPreprocessor.Prepare(Solid(7, 3, 5, 5, 5), 8).Length);
    }

    [Fact]
    public void Prepare_ExtremeAspectRatio_Works()
    {
        Assert.Equal(16 * 16 * 3, TaggerPreprocessor.Prepare(Solid(1, 1000, 5, 5, 5), 16).Length);
    }

    [Fact]
    public void PixelBuffer_WrongLength_Throws()
    {
        Assert.Throws<ArgumentException>(() => new PixelBuffer(2, 2, new byte[15]));
    }
}
