namespace DanbooruTagGen.Tagging;

/// <summary>WD 태거 입력 만들기. 순서와 값은 SmilingWolf의 공식 wd-tagger Space(app.py)를 따른다:
/// 알파를 흰 바탕에 합성 → 긴 변 기준 정사각형으로 흰색 가운데 패딩 → 모델 입력 크기로 바이큐빅 → BGR, float32 0~255, NHWC.
/// 모델이 이 방식으로 학습됐으므로 정규화나 채널 순서가 다르면 점수가 조용히 틀어진다.</summary>
public static class TaggerPreprocessor
{
    private const byte White = 255;

    /// <summary>알파를 흰 바탕에 합성한다(결과 알파 255). 투명 PNG의 투명 부분이 검게 읽히는 것을 막는다.</summary>
    public static PixelBuffer CompositeOnWhite(PixelBuffer src)
    {
        var dst = new byte[src.Bgra.Length];
        var s = src.Bgra;
        for (int i = 0; i < s.Length; i += 4)
        {
            int a = s[i + 3];
            int inv = 255 - a;
            dst[i] = (byte)((s[i] * a + White * inv + 127) / 255);
            dst[i + 1] = (byte)((s[i + 1] * a + White * inv + 127) / 255);
            dst[i + 2] = (byte)((s[i + 2] * a + White * inv + 127) / 255);
            dst[i + 3] = 255;
        }
        return new PixelBuffer(src.Width, src.Height, dst);
    }

    /// <summary>긴 변 기준 정사각형으로 흰색 패딩. 앞쪽 여백은 (긴 변 − 짧은 변) / 2의 정수 나눗셈(app.py와 같음).</summary>
    public static PixelBuffer PadToSquare(PixelBuffer src)
    {
        int size = Math.Max(src.Width, src.Height);
        if (src.Width == size && src.Height == size) return src;
        var dst = new byte[size * size * 4];
        Array.Fill(dst, White);
        int left = (size - src.Width) / 2;
        int top = (size - src.Height) / 2;
        int rowBytes = src.Width * 4;
        for (int y = 0; y < src.Height; y++)
            Buffer.BlockCopy(src.Bgra, y * rowBytes, dst, ((y + top) * size + left) * 4, rowBytes);
        return new PixelBuffer(size, size, dst);
    }

    /// <summary>정사각형 이미지를 size×size로 바이큐빅 리사이즈. 이미 그 크기면 그대로 돌려준다.
    /// PIL의 Image.BICUBIC처럼 축소할 때 커널 폭을 배율만큼 넓혀(안티에일리어싱) 큰 원본을 448로 줄여도 계단이 생기지 않게 한다.
    /// 가로·세로를 나눠 두 번 돌리므로 O(W·H·커널 폭).</summary>
    public static PixelBuffer ResizeBicubic(PixelBuffer src, int size)
    {
        if (size <= 0) throw new ArgumentOutOfRangeException(nameof(size));
        if (src.Width == size && src.Height == size) return src;

        // 1단계: 가로만 바꾼다(src.Height × size, 채널 3개 float).
        var horizontal = new float[src.Height * size * 3];
        var (hIdx, hW) = Weights(src.Width, size);
        for (int y = 0; y < src.Height; y++)
            for (int x = 0; x < size; x++)
            {
                float b = 0, g = 0, r = 0;
                var idx = hIdx[x]; var w = hW[x];
                for (int k = 0; k < idx.Length; k++)
                {
                    int p = (y * src.Width + idx[k]) * 4;
                    b += src.Bgra[p] * w[k]; g += src.Bgra[p + 1] * w[k]; r += src.Bgra[p + 2] * w[k];
                }
                int o = (y * size + x) * 3;
                horizontal[o] = b; horizontal[o + 1] = g; horizontal[o + 2] = r;
            }

        // 2단계: 세로를 바꾼다.
        var dst = new byte[size * size * 4];
        var (vIdx, vW) = Weights(src.Height, size);
        for (int y = 0; y < size; y++)
        {
            var idx = vIdx[y]; var w = vW[y];
            for (int x = 0; x < size; x++)
            {
                float b = 0, g = 0, r = 0;
                for (int k = 0; k < idx.Length; k++)
                {
                    int p = (idx[k] * size + x) * 3;
                    b += horizontal[p] * w[k]; g += horizontal[p + 1] * w[k]; r += horizontal[p + 2] * w[k];
                }
                int o = (y * size + x) * 4;
                dst[o] = ClampByte(b); dst[o + 1] = ClampByte(g); dst[o + 2] = ClampByte(r); dst[o + 3] = 255;
            }
        }
        return new PixelBuffer(size, size, dst);
    }

    /// <summary>NHWC(1,H,W,3) 순서의 BGR float 0~255. 정규화하지 않는다(모델이 원값으로 학습됨).</summary>
    public static float[] ToNhwcBgr(PixelBuffer square)
    {
        var dst = new float[square.Width * square.Height * 3];
        var s = square.Bgra;
        for (int i = 0, o = 0; i < s.Length; i += 4, o += 3)
        {
            dst[o] = s[i];
            dst[o + 1] = s[i + 1];
            dst[o + 2] = s[i + 2];
        }
        return dst;
    }

    /// <summary>합성 → 패딩 → 리사이즈 → NHWC BGR. 길이는 targetSize² × 3.</summary>
    public static float[] Prepare(PixelBuffer src, int targetSize) =>
        ToNhwcBgr(ResizeBicubic(PadToSquare(CompositeOnWhite(src)), targetSize));

    private static byte ClampByte(float v) => v <= 0 ? (byte)0 : v >= 255 ? (byte)255 : (byte)(v + 0.5f);

    /// <summary>Keys 바이큐빅 커널(a = −0.5, PIL과 같은 값).</summary>
    private static float Cubic(float x)
    {
        const float a = -0.5f;
        x = Math.Abs(x);
        if (x < 1) return ((a + 2) * x - (a + 3)) * x * x + 1;
        if (x < 2) return (((x - 5) * x + 8) * x - 4) * a;
        return 0;
    }

    /// <summary>출력 칸마다 읽을 원본 인덱스와 정규화된 가중치(PIL ImagingResample과 같은 방식).</summary>
    private static (int[][] Index, float[][] Weight) Weights(int inSize, int outSize)
    {
        float scale = (float)inSize / outSize;
        float filterScale = Math.Max(scale, 1f);
        float support = 2f * filterScale;
        var index = new int[outSize][];
        var weight = new float[outSize][];
        for (int i = 0; i < outSize; i++)
        {
            float center = (i + 0.5f) * scale;
            int min = Math.Max((int)(center - support + 0.5f), 0);
            int max = Math.Min((int)(center + support + 0.5f), inSize);
            int count = Math.Max(max - min, 1);
            var idx = new int[count];
            var w = new float[count];
            float total = 0;
            for (int k = 0; k < count; k++)
            {
                int x = Math.Min(min + k, inSize - 1);
                idx[k] = x;
                w[k] = Cubic((x - center + 0.5f) / filterScale);
                total += w[k];
            }
            if (total != 0)
                for (int k = 0; k < count; k++) w[k] /= total;
            else
                w[0] = 1;
            index[i] = idx;
            weight[i] = w;
        }
        return (index, weight);
    }
}
