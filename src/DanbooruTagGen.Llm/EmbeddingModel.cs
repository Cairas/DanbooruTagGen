namespace DanbooruTagGen.Llm;

/// <summary>뜻 비교 모델(설계 2026-12-11). Qwen3-Embedding-0.6B(Apache-2.0)를 언어 모델과 같은 llama-server로 띄운다.
/// 실측(2026-12-11, 게임을 켠 평소 환경): CPU에서 VRAM 0 · 메모리 약 0.9GB · 켜기 약 1초 · 초당 약 400토큰,
/// GPU(배치 8192)에서 VRAM 약 2.1GB · 태그 설명 600개 4.8초.</summary>
public static class EmbeddingModel
{
    public const string Repo = "Qwen/Qwen3-Embedding-0.6B-GGUF";
    public const string FileName = "Qwen3-Embedding-0.6B-Q8_0.gguf";
    public const string FolderName = "qwen3-embedding-0.6b";
    public const long Bytes = 639_150_592;
    /// <summary>허브 기록(X-Linked-ETag)과 같은 값을 확인했다(2026-12-11).</summary>
    public const string Sha256 = "06507c7b42688469c4e7298b0a1e16deff06caf291cf0a5b278c308249c3e439";
    public static readonly Uri Url = new($"https://huggingface.co/{Repo}/resolve/main/{FileName}");
    public const string ApproxDownloadText = "약 640MB";

    /// <summary>CPU: 짧은 글(문장 · 카드 · 검색어)만 넣는다. 한 입력이 한 배치에 다 들어가야 해서 배치 = 문맥.</summary>
    public const int CpuContext = 2048;
    public const int CpuBatch = 2048;
    /// <summary>GPU: 태그 색인을 한 번에 많이 넣을 때만.</summary>
    public const int GpuContext = 8192;
    public const int GpuBatch = 2048;
    /// <summary>GPU로 색인을 만들기 전에 비어 있어야 하는 VRAM(MB). 실측 약 2.1GB(배치 8192)에 여유를 더했다.</summary>
    public const int GpuNeedMb = 2500;
    /// <summary>태그 색인에 남기는 앞 차원 수(모델 출력 1024).</summary>
    public const int IndexDims = 512;
}
