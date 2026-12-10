namespace DanbooruTagGen.Core.Meaning;

/// <summary>뜻 벡터 계산.</summary>
public static class MeaningMath
{
    /// <summary>길이 1로 맞춘 새 벡터. 영벡터는 그대로 돌려준다.</summary>
    public static float[] Normalize(float[] v)
    {
        double sum = 0;
        foreach (var x in v) sum += (double)x * x;
        if (sum == 0) return (float[])v.Clone();
        var scale = 1 / Math.Sqrt(sum);
        var result = new float[v.Length];
        for (int i = 0; i < v.Length; i++) result[i] = (float)(v[i] * scale);
        return result;
    }

    /// <summary>두 정규화 벡터의 코사인(= 내적). 길이가 다르면 짧은 쪽까지만 본다.</summary>
    public static double Cosine(float[] a, float[] b)
    {
        double dot = 0;
        int n = Math.Min(a.Length, b.Length);
        for (int i = 0; i < n; i++) dot += (double)a[i] * b[i];
        return dot;
    }

    /// <summary>앞 <paramref name="dims"/>차원만 남기고 다시 정규화한다. 이 모델(Qwen3-Embedding)은 앞 차원만 써도 되게 배웠다.</summary>
    public static float[] Truncate(float[] v, int dims) => Normalize(v.Length <= dims ? v : v[..dims]);
}
