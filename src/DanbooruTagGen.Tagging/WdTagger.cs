using Microsoft.ML.OnnxRuntime;
using Microsoft.ML.OnnxRuntime.Tensors;

namespace DanbooruTagGen.Tagging;

/// <summary>WD 태거 실행. 세션 하나로 여러 장을 차례로 분석한다(로드에 수 초, 메모리 1~2 GB — GPU면 VRAM).
/// 다 쓰면 Dispose로 세션과 옵션을 함께 내려놓는다.
/// 세션 하나를 여러 스레드가 동시에 부르지 않는다는 전제로 만든다 — 호출하는 쪽(App의 TaggerService)이 이미지를 차례로 넘긴다.</summary>
public sealed class WdTagger : IDisposable
{
    private readonly InferenceSession _session;
    private readonly SessionOptions _options;
    private readonly IReadOnlyList<TagLabel> _labels;
    private readonly string _inputName;

    private WdTagger(InferenceSession session, SessionOptions options, IReadOnlyList<TagLabel> labels, string provider)
    {
        _session = session;
        _options = options;
        _labels = labels;
        ExecutionProvider = provider;
        var input = session.InputMetadata.First();
        _inputName = input.Key;
        // 입력 모양은 (1,H,W,3). 크기를 하드코딩하지 않고 모델에서 읽는다(다른 WD v3 모델로 바꿔도 그대로 동작).
        var dims = input.Value.Dimensions;
        if (dims.Length != 4 || dims[1] <= 0 || dims[1] != dims[2] || dims[3] != 3)
            throw new InvalidDataException($"예상과 다른 모델 입력 모양입니다: ({string.Join(",", dims)})");
        InputSize = dims[1];
    }

    /// <summary>"DirectML" 또는 "CPU".</summary>
    public string ExecutionProvider { get; }

    public int InputSize { get; }

    /// <summary>GPU(DirectML)를 먼저 시도하고, 세션을 못 만들면 CPU로 다시 만든다.
    /// DirectML은 DX12 GPU면 제조사와 무관하게 돌지만 드라이버·장치 상태에 따라 실패할 수 있어 대체 경로가 꼭 필요하다.</summary>
    public static WdTagger Load(string modelPath, string labelsPath, bool preferGpu)
    {
        if (!File.Exists(modelPath)) throw new FileNotFoundException("태거 모델 파일이 없습니다.", modelPath);
        if (!File.Exists(labelsPath)) throw new FileNotFoundException("태거 라벨 파일이 없습니다.", labelsPath);
        var labels = TagLabels.Load(labelsPath);

        if (preferGpu)
        {
            SessionOptions? gpuOptions = new SessionOptions();
            try { gpuOptions.AppendExecutionProvider_DML(0); }
            catch (Exception ex) when (IsGpuUnavailable(ex)) { gpuOptions.Dispose(); gpuOptions = null; }
            if (gpuOptions is not null)
            {
                // Create가 실패하면 옵션까지 내려놓는다. GPU를 못 쓰면 아래에서 CPU로.
                try { return Create(modelPath, gpuOptions, labels, "DirectML"); }
                catch (Exception ex) when (IsGpuUnavailable(ex)) { }
            }
        }
        return Create(modelPath, new SessionOptions(), labels, "CPU");
    }

    private static WdTagger Create(string modelPath, SessionOptions options, IReadOnlyList<TagLabel> labels, string provider)
    {
        InferenceSession? session = null;
        try
        {
            session = new InferenceSession(modelPath, options);
            return new WdTagger(session, options, labels, provider);
        }
        catch
        {
            session?.Dispose();
            options.Dispose();
            throw;
        }
    }

    private static bool IsGpuUnavailable(Exception ex) =>
        ex is OnnxRuntimeException or EntryPointNotFoundException or DllNotFoundException;

    /// <summary>이미지 한 장을 태깅한다. 출력이 이미 확률(시그모이드 포함)이라 그대로 쓴다(공식 Space와 같음).</summary>
    public ImageTagScores Tag(PixelBuffer image)
    {
        var data = TaggerPreprocessor.Prepare(image, InputSize);
        var tensor = new DenseTensor<float>(data, new[] { 1, InputSize, InputSize, 3 });
        using var results = _session.Run(new[] { NamedOnnxValue.CreateFromTensor(_inputName, tensor) });
        var output = results.First().AsTensor<float>().ToArray();
        return ImageTagScores.FromProbabilities(_labels, output, TaggerModel.StoredScoreFloor);
    }

    public void Dispose()
    {
        _session.Dispose();
        _options.Dispose();
    }
}
