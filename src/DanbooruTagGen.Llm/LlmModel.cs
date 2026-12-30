namespace DanbooruTagGen.Llm;

/// <summary>쓰는 llama.cpp 서버 판과 단계마다의 문맥 크기. 빌드는 실험한 판으로 고정한다 —
/// 서버 옵션 이름과 응답 형식이 판마다 바뀐 적이 있어서. llama.cpp(MIT)는 앱이 받아 쓸 수 있다. 모델은 <see cref="LlmModels"/>.</summary>
public static class LlmModel
{
    public const string Build = "b13030";
    public const string ServerZipName = "llama-" + Build + "-bin-win-cuda-13.5-x64.zip";
    public const string CudartZipName = "cudart-llama-bin-win-cuda-13.5-x64.zip";
    public static readonly Uri ServerZipUrl = new($"https://github.com/ggml-org/llama.cpp/releases/download/{Build}/{ServerZipName}");
    public static readonly Uri CudartZipUrl = new($"https://github.com/ggml-org/llama.cpp/releases/download/{Build}/{CudartZipName}");

    public const string ServerFolder = "llama.cpp";
    public const string ServerExe = "llama-server.exe";

    /// <summary>그림 읽기는 쪽 하나(그림 약 2,000토큰 + 답)만 담으면 되고, 종합은 모든 쪽의 대사를 한 번에 담는다.</summary>
    public const int PageContextSize = 4096;
    public const int TextContextSize = 16384;
}

/// <summary>받아 쓰는 모델 하나: Hugging Face 저장소와 파일, 받을 크기(GB), 켜기 전에 비어 있어야 하는 VRAM(MB, 그림 · 글 단계), 서버에 더 줄 옵션.</summary>
public sealed record LlmModelSpec(string Id, string Name, string Repo, string Folder, string ModelFile, string ProjectorFile,
    double ModelGb, double ProjectorGb, int PageNeedMb, int TextNeedMb, IReadOnlyList<string> Extra)
{
    public Uri FileUrl(string file) => new($"https://huggingface.co/{Repo}/resolve/main/{file}");

    /// <summary>받기 전에 보여 줄 크기(모델 + 그림 투영, 서버 실행 파일은 처음 한 번만 약 0.6 GB 더).</summary>
    public string ApproxDownloadText => $"약 {ModelGb + ProjectorGb:0.0} GB";
}

/// <summary>고를 수 있는 모델들. 글을 쓰는 모델(<see cref="Writers"/>)은 앱 전체가 하나를 같이 쓰고, JoyCaption은 문장 분석의 그림 묘사에만 쓴다.
/// 두 모델을 동시에 올리지 않는다(VRAM 한도 약 10 GB, 게임과 함께면 약 7.5 GB).</summary>
public static class LlmModels
{
    /// <summary>2026-12-06~07 실험으로 고른 조합(33쪽을 쪽당 약 9초, VRAM 그림 6.9 GB · 글 6.1~6.4 GB 측정). Apache-2.0.</summary>
    public static readonly LlmModelSpec Qwen3Vl8B = new("qwen3-vl-8b", "Qwen3-VL 8B", "Qwen/Qwen3-VL-8B-Instruct-GGUF", "qwen3-vl-8b",
        "Qwen3VL-8B-Instruct-Q4_K_M.gguf", "mmproj-Qwen3VL-8B-Instruct-F16.gguf", 5.03, 1.16, 7200, 6600, []);

    /// <summary>같은 집안의 다음 세대(그림을 처음부터 함께 배움). Apache-2.0. 답 전에 생각하는 기능은 끈다 — 켜 두면 느리고 잘린다.
    /// 필요량은 측정하지 않은 어림값이다(파일 크기 차이 + 작은 KV) — 사용자가 써 보고 고친다(2026-12-22).</summary>
    public static readonly LlmModelSpec Qwen35_9B = new("qwen3.5-9b", "Qwen3.5 9B", "unsloth/Qwen3.5-9B-GGUF", "qwen3.5-9b",
        "Qwen3.5-9B-Q4_K_M.gguf", "mmproj-F16.gguf", 5.7, 0.92, 7300, 6700, ["--reasoning", "off"]);

    /// <summary>그림 생성 학습용으로 길고 자세한 설명을 쓰도록 만든 모델(Llama 3.1 8B + SigLIP2, Llama 3.1 라이선스). 대사는 잘 못 읽어
    /// 그림 묘사만 맡긴다. 답은 그냥 글이다(JSON 아님). 필요량은 어림값이다.</summary>
    public static readonly LlmModelSpec JoyCaption = new("joycaption", "JoyCaption Beta One", "concedo/llama-joycaption-beta-one-hf-llava-mmproj-gguf",
        "joycaption-beta-one", "Llama-Joycaption-Beta-One-Hf-Llava-Q4_K.gguf", "llama-joycaption-beta-one-llava-mmproj-model-f16.gguf",
        4.9, 0.88, 6800, 6800, []);

    /// <summary>8B와 같은 집안의 작은 판(사용자 요청 2026-12-23): 파일이 절반쯤이라 게임과 함께 써도 여유가 있고 빠르다. 대신 덜 자세하고 틀리기 쉽다.
    /// Apache-2.0. 필요량은 측정하지 않은 어림값이다 — 8B 측정값에서 파일 크기 차이(약 2.9 GB)를 뺐다(층 · KV 머리 수가 같아 문맥 몫은 같다).</summary>
    public static readonly LlmModelSpec Qwen3Vl4B = new("qwen3-vl-4b", "Qwen3-VL 4B", "Qwen/Qwen3-VL-4B-Instruct-GGUF", "qwen3-vl-4b",
        "Qwen3VL-4B-Instruct-Q4_K_M.gguf", "mmproj-Qwen3VL-4B-Instruct-F16.gguf", 2.50, 0.84, 4400, 4000, []);

    /// <summary>Qwen3.5 9B의 무검열판(사용자 요청 2026-12-30): HauhauCS "Aggressive" — 거절을 없앤 개인 판(공식 아님). 바탕 Qwen/Qwen3.5-9B, Apache-2.0.
    /// 2026-12-30 기준 이 갈래에서 가장 많이 받은 판(약 120만 회)이고 그림 투영도 같은 저장소에 있다. 바탕과 같은 옵션(생각 끔)과
    /// 바탕의 어림 필요량을 쓴다(파일 크기가 거의 같다 — 측정하지 않음). 바탕과 따로 받는다(폴더가 다르다).</summary>
    public static readonly LlmModelSpec Qwen35_9BUncensored = new("qwen3.5-9b-uncensored", "Qwen3.5 9B 무검열", "HauhauCS/Qwen3.5-9B-Uncensored-HauhauCS-Aggressive",
        "qwen3.5-9b-uncensored", "Qwen3.5-9B-Uncensored-HauhauCS-Aggressive-Q4_K_M.gguf", "mmproj-Qwen3.5-9B-Uncensored-HauhauCS-Aggressive-BF16.gguf",
        5.63, 0.92, Qwen35_9B.PageNeedMb, Qwen35_9B.TextNeedMb, Qwen35_9B.Extra);

    /// <summary>기본 Qwen3-VL 8B의 무검열판(설계 2026-12-30 AM — 표현에 막힘이 없게): HauhauCS "Aggressive" — 거절을 없앤 개인 판(공식 아님).
    /// 바탕 Qwen/Qwen3-VL-8B, Apache-2.0. 2026-12-30 기준 약 7만 회 받음. 파일 크기가 바탕과 같아(Q4_K_M 5.03 GB · 그림 투영 F16 1.16 GB)
    /// 바탕의 측정 필요량 · 옵션을 쓴다(이 판은 측정하지 않음). 바탕과 따로 받는다(폴더가 다르다).</summary>
    public static readonly LlmModelSpec Qwen3Vl8BUncensored = new("qwen3-vl-8b-uncensored", "Qwen3-VL 8B 무검열", "HauhauCS/Qwen3VL-8B-Uncensored-HauhauCS-Aggressive",
        "qwen3-vl-8b-uncensored", "Qwen3VL-8B-Uncensored-HauhauCS-Aggressive-Q4_K_M.gguf", "Qwen3VL-8B-Uncensored-HauhauCS-Aggressive-mmproj-f16.gguf",
        5.03, 1.16, Qwen3Vl8B.PageNeedMb, Qwen3Vl8B.TextNeedMb, Qwen3Vl8B.Extra);

    /// <summary>애니 · 성인 그림 묘사용으로 다듬은 모델(설계 2026-12-30 AO, MIT): 바탕 Qwen3.5-4B-Base, 거절 없이 자세히 쓴다. 그림 묘사만 맡긴다 —
    /// 만든 이가 정한 질문 틀만 쓰라고 한다(질문 글은 Core의 ReadingPrompts.ToriiCaption). 답은 그냥 글이다.
    /// GGUF는 바른 대화 틀로 고친 판이라 생각 칸이 늘 비어 닫힌다(옵션 없이). 필요량은 측정하지 않은 어림값이다 — 4B 측정값에 파일 크기 차이를 더했다.</summary>
    public static readonly LlmModelSpec ToriiGate = new("toriigate-0.5", "ToriiGate 0.5", "DraconicDragon/ToriiGate-0.5-GGUF", "toriigate-0.5",
        "ToriiGate-0.5-Q4_K_M.gguf", "ToriiGate-0.5-fp16.mmproj.gguf", 3.07, 0.67, 4800, 4400, []);

    /// <summary>그림 묘사 모델들(문장 분석 창의 고르기 순서). 처음 값은 JoyCaption.</summary>
    public static IReadOnlyList<LlmModelSpec> Describers { get; } = [JoyCaption, ToriiGate];

    /// <summary>설정의 이름 → 그림 묘사 모델. 모르는 이름이면 JoyCaption.</summary>
    public static LlmModelSpec DescriberOf(string? id) => Describers.FirstOrDefault(d => d.Id == id) ?? JoyCaption;

    /// <summary>글 모델들(문장 분석 창 · 언어 모델 창의 순서). 새 것은 끝에 붙인다 — 앞 것의 차례가 바뀌지 않게.</summary>
    public static IReadOnlyList<LlmModelSpec> Writers { get; } = [Qwen3Vl8B, Qwen35_9B, Qwen3Vl4B, Qwen35_9BUncensored, Qwen3Vl8BUncensored];

    /// <summary>받을 수 있는 모델 모두(언어 모델 창의 순서).</summary>
    public static IReadOnlyList<LlmModelSpec> All { get; } = [Qwen3Vl8B, Qwen35_9B, Qwen3Vl4B, Qwen35_9BUncensored, Qwen3Vl8BUncensored, JoyCaption, ToriiGate];

    /// <summary>설정의 이름 → 글 모델. 모르는 이름(옛 판 · 손으로 고친 설정)이면 처음부터 쓰던 Qwen3-VL 8B.</summary>
    public static LlmModelSpec WriterOf(string? id) => Writers.FirstOrDefault(w => w.Id == id) ?? Qwen3Vl8B;
}
