namespace DanbooruTagGen.Tagging;

/// <summary>디코딩된 이미지 한 장. WIC의 Bgra32와 같은 배치(픽셀마다 B,G,R,A)라 App이 복사 없이 넘길 수 있다.
/// 길이가 맞지 않는 버퍼는 전처리 중간에 엉뚱한 픽셀을 읽게 되므로 만들 때 바로 막는다.</summary>
public sealed record PixelBuffer
{
    public PixelBuffer(int width, int height, byte[] bgra)
    {
        if (width <= 0 || height <= 0)
            throw new ArgumentException($"이미지 크기가 잘못되었습니다: {width}×{height}");
        ArgumentNullException.ThrowIfNull(bgra);
        if (bgra.Length != (long)width * height * 4)
            throw new ArgumentException($"픽셀 버퍼 길이 {bgra.Length}가 {width}×{height}×4와 다릅니다.");
        Width = width;
        Height = height;
        Bgra = bgra;
    }

    public int Width { get; }
    public int Height { get; }
    public byte[] Bgra { get; }
}
