using DanbooruTagGen.Tagging;

namespace DanbooruTagGen.Tests;

/// <summary>실제 모델(1.26 GB)이 있어야 도는 확인. 저장소와 CI에는 모델이 없으므로 환경변수
/// <c>DTG_TAGGER_MODEL_DIR</c>(model.onnx와 selected_tags.csv가 든 폴더)가 있을 때만 검사하고, 없으면 그냥 통과한다.</summary>
public class WdTaggerIntegrationTests
{
    [Fact]
    public void Tag_WhiteImage_ReturnsFourRatings_RunsOnlyWithModel()
    {
        var dir = Environment.GetEnvironmentVariable("DTG_TAGGER_MODEL_DIR");
        if (string.IsNullOrEmpty(dir)) return;

        using var tagger = WdTagger.Load(
            Path.Combine(dir, TaggerModel.ModelFileName), Path.Combine(dir, TaggerModel.LabelsFileName), preferGpu: false);
        Assert.True(tagger.InputSize > 0);
        var white = new byte[64 * 64 * 4];
        Array.Fill(white, (byte)255);
        var scores = tagger.Tag(new PixelBuffer(64, 64, white));
        Assert.Equal(4, scores.Rating.Count);
    }
}
