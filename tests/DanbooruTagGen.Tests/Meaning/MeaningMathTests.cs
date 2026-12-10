using DanbooruTagGen.Core.Meaning;

namespace DanbooruTagGen.Tests.Meaning;

public class MeaningMathTests
{
    private static double Length(float[] v) => Math.Sqrt(v.Sum(x => (double)x * x));

    [Fact]
    public void Normalize_makes_unit_length()
    {
        var v = MeaningMath.Normalize(new[] { 3f, 4f });
        Assert.Equal(1.0, Length(v), 6);
        Assert.Equal(0.6, v[0], 6);
        Assert.Equal(0.8, v[1], 6);
    }

    [Fact]
    public void Normalize_leaves_a_zero_vector_alone()
    {
        Assert.Equal(new[] { 0f, 0f }, MeaningMath.Normalize(new[] { 0f, 0f }));
    }

    [Fact]
    public void Cosine_of_same_is_one_and_opposite_is_minus_one()
    {
        var a = MeaningMath.Normalize(new[] { 1f, 2f, 3f });
        var b = a.Select(x => -x).ToArray();
        Assert.Equal(1.0, MeaningMath.Cosine(a, a), 6);
        Assert.Equal(-1.0, MeaningMath.Cosine(a, b), 6);
        Assert.Equal(0.0, MeaningMath.Cosine(new[] { 1f, 0f }, new[] { 0f, 1f }), 6);
    }

    [Fact]
    public void Truncate_keeps_first_dims_and_renormalizes()
    {
        var v = MeaningMath.Truncate(MeaningMath.Normalize(new[] { 3f, 4f, 12f }), 2);
        Assert.Equal(2, v.Length);
        Assert.Equal(1.0, Length(v), 6);
        Assert.Equal(0.6, v[0], 5);
    }

    [Fact]
    public void For_adds_prefix_only_to_compare_and_query()
    {
        Assert.Equal(MeaningText.ComparePrefix + "a smile", MeaningText.For(MeaningKind.Compare, "a smile"));
        Assert.Equal(MeaningText.QueryPrefix + "미소", MeaningText.For(MeaningKind.Query, "미소"));
        Assert.Equal("smile | 미소", MeaningText.For(MeaningKind.Document, "smile | 미소"));
        Assert.Equal("Instruct: Retrieve text with the same meaning\nQuery:", MeaningText.ComparePrefix);
        Assert.Equal("Instruct: Given a Korean description of an anime picture, retrieve the matching Danbooru tag\nQuery:", MeaningText.QueryPrefix);
    }
}
