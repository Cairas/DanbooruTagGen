using System.IO;
using System.Runtime.InteropServices;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using DanbooruTagGen.Tagging;

namespace DanbooruTagGen.App.Services;

/// <summary>이미지 한 장을 읽지 못했다. 작업대는 이 이미지만 실패로 알리고 나머지는 계속한다.</summary>
public sealed class ImageLoadException(string fileName, string reason, Exception? inner = null)
    : Exception($"{fileName}: {reason}", inner)
{
    public string FileName { get; } = fileName;
    public string Reason { get; } = reason;
}

/// <summary>이미지 읽기(WIC). 백그라운드 스레드에서 불러도 된다(만든 비트맵을 그 스레드 안에서만 쓴다).</summary>
public static class ImageLoader
{
    /// <summary>태거 입력은 448px라 이보다 큰 원본을 통째로 풀 필요가 없다. 8000px 그림도 메모리를 크게 쓰지 않게 디코딩 단계에서 줄인다.</summary>
    public const int MaxDecodeLongSide = 2048;

    private const int ThumbJpegQuality = 85;

    public static PixelBuffer Decode(string path) => Guard(path, () => ToBuffer(Open(path, MaxDecodeLongSide)));

    /// <summary>썸네일(JPEG). 태그 분석에 쓰려고 이미 읽은 그림을 줄여 쓴다 — 원본을 두 번 풀면 큰 그림 수백 장에서 그만큼 오래 걸린다.</summary>
    public static void SaveThumbnail(PixelBuffer picture, string sourcePath, string destJpg, int longSide = 256) => Guard(sourcePath, () =>
    {
        BitmapSource bitmap = OnWhite(picture);
        double scale = (double)longSide / Math.Max(picture.Width, picture.Height);
        if (scale < 1) bitmap = new TransformedBitmap(bitmap, new ScaleTransform(Math.Max(scale, 1.0 / picture.Width), Math.Max(scale, 1.0 / picture.Height)));
        var encoder = Encoder(bitmap, ThumbJpegQuality);
        Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(destJpg))!);
        var tmp = destJpg + ".tmp";
        using (var stream = File.Create(tmp)) encoder.Save(stream);
        File.Move(tmp, destJpg, overwrite: true);
        return 0;
    });

    /// <summary>언어 모델에 줄 그림(JPEG 바이트). 긴 변 1600px — 만화 대사를 읽을 만큼 크고, 모델 입력은 작게.</summary>
    public static byte[] EncodeJpeg(string path, int maxLongSide = 1600, int quality = 88) => Guard(path, () =>
    {
        var encoder = Encoder(OnWhite(ToBuffer(Open(path, maxLongSide))), quality);
        using var stream = new MemoryStream();
        encoder.Save(stream);
        return stream.ToArray();
    });

    /// <summary>투명한 부분을 흰색으로 채운다 — JPEG에는 알파가 없어 그대로 두면 검게 나온다.</summary>
    private static BitmapSource OnWhite(PixelBuffer picture)
    {
        var flat = TaggerPreprocessor.CompositeOnWhite(picture);
        return BitmapSource.Create(flat.Width, flat.Height, 96, 96, PixelFormats.Bgra32, null, flat.Bgra, flat.Width * 4);
    }

    private static JpegBitmapEncoder Encoder(BitmapSource bitmap, int quality)
    {
        var encoder = new JpegBitmapEncoder { QualityLevel = quality };
        encoder.Frames.Add(BitmapFrame.Create(new FormatConvertedBitmap(bitmap, PixelFormats.Bgr24, null, 0)));
        return encoder;
    }

    /// <summary>머리만 읽어 크기를 알고, 긴 변이 <paramref name="maxLongSide"/>를 넘으면 그 크기로 줄여 디코딩한다(비율 유지).</summary>
    private static BitmapSource Open(string path, int maxLongSide)
    {
        int width, height;
        using (var probe = File.OpenRead(path))
        {
            var frame = BitmapDecoder.Create(probe, BitmapCreateOptions.DelayCreation | BitmapCreateOptions.IgnoreColorProfile, BitmapCacheOption.None).Frames[0];
            (width, height) = (frame.PixelWidth, frame.PixelHeight);
        }
        if (width <= 0 || height <= 0) throw new FileFormatException("크기가 0인 이미지입니다.");

        var image = new BitmapImage();
        image.BeginInit();
        image.UriSource = new Uri(Path.GetFullPath(path));
        image.CacheOption = BitmapCacheOption.OnLoad;   // 파일을 바로 놓아준다(사용자가 원본을 옮기거나 지울 수 있게)
        image.CreateOptions = BitmapCreateOptions.IgnoreColorProfile | BitmapCreateOptions.IgnoreImageCache;
        if (Math.Max(width, height) > maxLongSide)
        {
            if (width >= height) image.DecodePixelWidth = maxLongSide;
            else image.DecodePixelHeight = maxLongSide;
        }
        image.EndInit();
        image.Freeze();
        return image;
    }

    private static PixelBuffer ToBuffer(BitmapSource source)
    {
        var bgra = source.Format == PixelFormats.Bgra32 ? source : new FormatConvertedBitmap(source, PixelFormats.Bgra32, null, 0);
        int stride = bgra.PixelWidth * 4;
        var pixels = new byte[stride * bgra.PixelHeight];
        bgra.CopyPixels(pixels, stride, 0);
        return new PixelBuffer(bgra.PixelWidth, bgra.PixelHeight, pixels);
    }

    /// <summary>WIC가 던지는 여러 예외(형식 미지원·손상·잠금)를 "이 파일만 실패"로 바꾼다.</summary>
    private static T Guard<T>(string path, Func<T> work)
    {
        var name = Path.GetFileName(path);
        try { return work(); }
        catch (FileNotFoundException ex) { throw new ImageLoadException(name, "파일이 없습니다.", ex); }
        catch (NotSupportedException ex) { throw new ImageLoadException(name, "지원하지 않는 이미지 형식입니다.", ex); }
        catch (FileFormatException ex) { throw new ImageLoadException(name, "이미지 파일이 손상되었습니다.", ex); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { throw new ImageLoadException(name, "파일을 읽을 수 없습니다 — " + ex.Message, ex); }
        catch (Exception ex) when (ex is COMException or ArgumentException or OverflowException or InvalidOperationException)
        { throw new ImageLoadException(name, "이미지를 해석하지 못했습니다 — " + ex.Message, ex); }
    }
}
