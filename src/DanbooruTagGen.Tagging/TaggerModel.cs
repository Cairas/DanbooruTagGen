namespace DanbooruTagGen.Tagging;

/// <summary>쓰는 태거 모델과 그 기본값. 애니메이션 그림 태깅의 사실상 기본값이고 Apache-2.0이라 앱이 받아 쓸 수 있다.
/// 문턱값은 공식 wd-tagger Space의 기본값(일반 0.35, 캐릭터 0.85)이다.</summary>
public static class TaggerModel
{
    public const string RepoId = "SmilingWolf/wd-eva02-large-tagger-v3";
    public const string FolderName = "wd-eva02-large-tagger-v3";
    public const string ModelFileName = "model.onnx";
    public const string LabelsFileName = "selected_tags.csv";

    public const float DefaultGeneralThreshold = 0.35f;
    public const float CharacterThreshold = 0.85f;

    /// <summary>이보다 낮은 점수는 저장하지 않는다. 문턱을 낮춰 볼 여지(0.25까지)는 남기면서 저장 크기를 줄인다.</summary>
    public const float StoredScoreFloor = 0.10f;

    /// <summary>받기 전에 보여 줄 크기(model.onnx 1.26 GB + 라벨 308 kB).</summary>
    public const string ApproxDownloadText = "약 1.3 GB";

    public static Uri FileUrl(string fileName) => new($"https://huggingface.co/{RepoId}/resolve/main/{fileName}");
}
