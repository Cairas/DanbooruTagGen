namespace DanbooruTagGen.Tagging;

/// <summary>이미지 한 장의 태거 점수를 분류별로 나눈 것. 일반·캐릭터는 아주 낮은 점수를 버려 저장 크기를 줄이고,
/// 등급은 네 개뿐이라 전부 둔다.</summary>
public sealed record ImageTagScores(
    IReadOnlyDictionary<string, float> General,
    IReadOnlyDictionary<string, float> Character,
    IReadOnlyDictionary<string, float> Rating)
{
    /// <summary>모델 출력(라벨과 같은 순서)을 분류별로 나눈다. 일반·캐릭터는 keepAbove를 넘는 것만(엄격한 &gt;).
    /// 라벨 수와 출력 길이가 다르면 다른 모델의 라벨을 쓴 것이므로 점수를 엉뚱한 태그에 붙이기 전에 멈춘다.</summary>
    public static ImageTagScores FromProbabilities(IReadOnlyList<TagLabel> labels, ReadOnlySpan<float> probs, float keepAbove)
    {
        if (labels.Count != probs.Length)
            throw new InvalidDataException($"라벨 {labels.Count}개와 모델 출력 {probs.Length}개가 다릅니다. 모델과 selected_tags.csv가 짝이 맞는지 확인하세요.");

        var general = new Dictionary<string, float>(StringComparer.Ordinal);
        var character = new Dictionary<string, float>(StringComparer.Ordinal);
        var rating = new Dictionary<string, float>(StringComparer.Ordinal);
        for (int i = 0; i < labels.Count; i++)
        {
            var (name, category) = labels[i];
            float p = probs[i];
            switch (category)
            {
                case TagLabels.RatingCategory: rating[name] = p; break;
                case TagLabels.GeneralCategory when p > keepAbove: general[name] = p; break;
                case TagLabels.CharacterCategory when p > keepAbove: character[name] = p; break;
            }
        }
        return new ImageTagScores(general, character, rating);
    }
}
