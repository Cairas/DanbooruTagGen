namespace DanbooruTagGen.Llm;

/// <summary>쓰는 로컬 언어 모델과 실행 파일. 2026-12-06~07 실험으로 고른 조합이다(33쪽을 쪽당 약 9초, VRAM 6.9 GB).
/// llama.cpp(MIT)와 Qwen3-VL(Apache-2.0)은 앱이 받아 쓸 수 있다. 빌드는 실험한 판으로 고정한다 —
/// 서버 옵션 이름과 응답 형식이 판마다 바뀐 적이 있어서.</summary>
public static class LlmModel
{
    public const string Build = "b13030";
    public const string ServerZipName = "llama-" + Build + "-bin-win-cuda-13.5-x64.zip";
    public const string CudartZipName = "cudart-llama-bin-win-cuda-13.5-x64.zip";
    public static readonly Uri ServerZipUrl = new($"https://github.com/ggml-org/llama.cpp/releases/download/{Build}/{ServerZipName}");
    public static readonly Uri CudartZipUrl = new($"https://github.com/ggml-org/llama.cpp/releases/download/{Build}/{CudartZipName}");

    public const string ModelRepo = "Qwen/Qwen3-VL-8B-Instruct-GGUF";
    public const string ModelFileName = "Qwen3VL-8B-Instruct-Q4_K_M.gguf";
    public const string ProjectorFileName = "mmproj-Qwen3VL-8B-Instruct-F16.gguf";

    /// <summary>모델 폴더(AppPaths.ModelsDir 아래)와 그 안의 실행 파일 폴더.</summary>
    public const string FolderName = "qwen3-vl-8b";
    public const string ServerFolder = "llama.cpp";
    public const string ServerExe = "llama-server.exe";

    /// <summary>받기 전에 보여 줄 크기(모델 5.03 GB + mmproj 1.16 GB + 실행 파일 압축 약 0.6 GB).</summary>
    public const string ApproxDownloadText = "약 6.8 GB";

    /// <summary>시작 전에 비어 있어야 하는 VRAM(MB). 측정값(그림 읽기 6.9 GB, 글만 6.1~6.4 GB)에 여유를 더했다.</summary>
    public const int PageNeedMb = 7200;
    public const int TextNeedMb = 6600;

    /// <summary>그림 읽기는 쪽 하나(그림 약 2,000토큰 + 답)만 담으면 되고, 종합은 모든 쪽의 대사를 한 번에 담는다.</summary>
    public const int PageContextSize = 4096;
    public const int TextContextSize = 16384;

    public static Uri FileUrl(string fileName) => new($"https://huggingface.co/{ModelRepo}/resolve/main/{fileName}");
}
