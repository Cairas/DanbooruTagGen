using DanbooruTagGen.Llm;
using DanbooruTagGen.Core.Workbench.Reading;

namespace DanbooruTagGen.Tests.Llm;

public sealed class LlmModelsTests
{
    [Fact]
    public void WriterOf_UnknownId_FallsBackToQwen3Vl()
    {
        Assert.Same(LlmModels.Qwen3Vl8B, LlmModels.WriterOf("x"));
        Assert.Same(LlmModels.Qwen3Vl8B, LlmModels.WriterOf(null));
        Assert.Same(LlmModels.Qwen35_9B, LlmModels.WriterOf("qwen3.5-9b"));
        Assert.Same(LlmModels.Qwen3Vl4B, LlmModels.WriterOf("qwen3-vl-4b"));
        Assert.Same(LlmModels.Qwen35_9BUncensored, LlmModels.WriterOf("qwen3.5-9b-uncensored"));
        Assert.Same(LlmModels.Qwen3Vl8BUncensored, LlmModels.WriterOf("qwen3-vl-8b-uncensored"));
        Assert.DoesNotContain(LlmModels.JoyCaption, LlmModels.Writers);
    }

    /// <summary>가벼운 글 모델(2026-12-23): 8B와 같은 집안 · 같은 서버 옵션, Q4_K_M 2.50 GB + 그림 투영 F16 0.84 GB. 필요량은 어림값.</summary>
    [Fact]
    public void Qwen3Vl4B_Spec()
    {
        var spec = LlmModels.Qwen3Vl4B;
        Assert.Equal(["qwen3-vl-8b", "qwen3.5-9b", "qwen3-vl-4b", "qwen3.5-9b-uncensored", "qwen3-vl-8b-uncensored"], LlmModels.Writers.Select(w => w.Id));
        Assert.Equal("https://huggingface.co/Qwen/Qwen3-VL-4B-Instruct-GGUF/resolve/main/Qwen3VL-4B-Instruct-Q4_K_M.gguf", spec.FileUrl(spec.ModelFile).ToString());
        Assert.Equal("https://huggingface.co/Qwen/Qwen3-VL-4B-Instruct-GGUF/resolve/main/mmproj-Qwen3VL-4B-Instruct-F16.gguf", spec.FileUrl(spec.ProjectorFile).ToString());
        Assert.Equal("약 3.3 GB", spec.ApproxDownloadText);
        Assert.Empty(spec.Extra);
        Assert.True(spec.PageNeedMb < LlmModels.Qwen3Vl8B.PageNeedMb && spec.TextNeedMb < LlmModels.Qwen3Vl8B.TextNeedMb);
        Assert.Equal((4400, 4000), (spec.PageNeedMb, spec.TextNeedMb));
    }

    /// <summary>9B의 무검열판(사용자 요청 2026-12-30): HauhauCS 판 Q4_K_M 5.63 GB + 그림 투영 BF16 0.92 GB, 바탕(Qwen3.5 9B)과 같은 옵션 · 어림 필요량. 따로 받는다.</summary>
    [Fact]
    public void Qwen35_9BUncensored_Spec()
    {
        var spec = LlmModels.Qwen35_9BUncensored;
        Assert.Equal("https://huggingface.co/HauhauCS/Qwen3.5-9B-Uncensored-HauhauCS-Aggressive/resolve/main/Qwen3.5-9B-Uncensored-HauhauCS-Aggressive-Q4_K_M.gguf",
            spec.FileUrl(spec.ModelFile).ToString());
        Assert.Equal("https://huggingface.co/HauhauCS/Qwen3.5-9B-Uncensored-HauhauCS-Aggressive/resolve/main/mmproj-Qwen3.5-9B-Uncensored-HauhauCS-Aggressive-BF16.gguf",
            spec.FileUrl(spec.ProjectorFile).ToString());
        Assert.Equal(LlmModels.Qwen35_9B.Extra, spec.Extra);
        Assert.Equal((LlmModels.Qwen35_9B.PageNeedMb, LlmModels.Qwen35_9B.TextNeedMb), (spec.PageNeedMb, spec.TextNeedMb));
        Assert.Equal((5.63, 0.92), (spec.ModelGb, spec.ProjectorGb));
        Assert.NotEqual(LlmModels.Qwen35_9B.Folder, spec.Folder);
        Assert.Contains("무검열", spec.Name);
    }

    /// <summary>기본 8B의 무검열판(설계 2026-12-30 AM): HauhauCS 판 Q4_K_M 5.03 GB + 그림 투영 F16 1.16 GB, 바탕(Qwen3-VL 8B)과 같은 옵션 · 필요량. 따로 받는다.</summary>
    [Fact]
    public void Qwen3Vl8BUncensored_Spec()
    {
        var spec = LlmModels.Qwen3Vl8BUncensored;
        Assert.Equal("https://huggingface.co/HauhauCS/Qwen3VL-8B-Uncensored-HauhauCS-Aggressive/resolve/main/Qwen3VL-8B-Uncensored-HauhauCS-Aggressive-Q4_K_M.gguf",
            spec.FileUrl(spec.ModelFile).ToString());
        Assert.Equal("https://huggingface.co/HauhauCS/Qwen3VL-8B-Uncensored-HauhauCS-Aggressive/resolve/main/Qwen3VL-8B-Uncensored-HauhauCS-Aggressive-mmproj-f16.gguf",
            spec.FileUrl(spec.ProjectorFile).ToString());
        Assert.Equal(LlmModels.Qwen3Vl8B.Extra, spec.Extra);
        Assert.Equal((LlmModels.Qwen3Vl8B.PageNeedMb, LlmModels.Qwen3Vl8B.TextNeedMb), (spec.PageNeedMb, spec.TextNeedMb));
        Assert.Equal((5.03, 1.16), (spec.ModelGb, spec.ProjectorGb));
        Assert.Equal("약 6.2 GB", spec.ApproxDownloadText);
        Assert.NotEqual(LlmModels.Qwen3Vl8B.Folder, spec.Folder);
        Assert.Contains("무검열", spec.Name);
    }

    /// <summary>ToriiGate(설계 2026-12-30 AO): 묘사 모델 고르기에만, 글 모델이 아니다. 파일 이름 · 크기는 HF 저장소 그대로(2026-12-30).</summary>
    [Fact]
    public void ToriiGate_Spec_IsADescriberNotAWriter()
    {
        var spec = LlmModels.ToriiGate;
        Assert.Equal("https://huggingface.co/DraconicDragon/ToriiGate-0.5-GGUF/resolve/main/ToriiGate-0.5-Q4_K_M.gguf", spec.FileUrl(spec.ModelFile).ToString());
        Assert.Equal("https://huggingface.co/DraconicDragon/ToriiGate-0.5-GGUF/resolve/main/ToriiGate-0.5-fp16.mmproj.gguf", spec.FileUrl(spec.ProjectorFile).ToString());
        Assert.Equal("약 3.7 GB", spec.ApproxDownloadText);
        Assert.Empty(spec.Extra);   // 고친 대화 틀이 생각 칸을 늘 닫는다
        Assert.Equal(ReadMode.ToriiId, spec.Id);
        Assert.Equal(ReadMode.CaptionId, LlmModels.JoyCaption.Id);
        Assert.Equal([LlmModels.JoyCaption, LlmModels.ToriiGate], LlmModels.Describers);
        Assert.DoesNotContain(spec, LlmModels.Writers);
        Assert.Same(spec, LlmModels.DescriberOf("toriigate-0.5"));
        Assert.Same(LlmModels.JoyCaption, LlmModels.DescriberOf("x"));
        Assert.Same(LlmModels.JoyCaption, LlmModels.DescriberOf(null));
        Assert.Same(LlmModels.Qwen3Vl8B, LlmModels.WriterOf("toriigate-0.5"));
    }

    [Fact]
    public void Specs_FileUrls()
    {
        Assert.Equal("https://huggingface.co/concedo/llama-joycaption-beta-one-hf-llava-mmproj-gguf/resolve/main/Llama-Joycaption-Beta-One-Hf-Llava-Q4_K.gguf",
            LlmModels.JoyCaption.FileUrl(LlmModels.JoyCaption.ModelFile).ToString());
        Assert.Equal("https://huggingface.co/unsloth/Qwen3.5-9B-GGUF/resolve/main/mmproj-F16.gguf",
            LlmModels.Qwen35_9B.FileUrl(LlmModels.Qwen35_9B.ProjectorFile).ToString());
        Assert.Equal(["--reasoning", "off"], LlmModels.Qwen35_9B.Extra);
        Assert.Empty(LlmModels.Qwen3Vl8B.Extra);
        Assert.Equal(7200, LlmModels.Qwen3Vl8B.PageNeedMb);
        Assert.Equal(6600, LlmModels.Qwen3Vl8B.TextNeedMb);
    }

    [Fact]
    public void Installer_SharesServer_SeparatesModels()
    {
        Assert.Equal(@"M\qwen3-vl-8b\llama.cpp\llama-server.exe", LlmInstaller.ServerPath("M"));
        Assert.Equal(@"M\qwen3.5-9b\Qwen3.5-9B-Q4_K_M.gguf", LlmInstaller.ModelPath("M", LlmModels.Qwen35_9B));
        Assert.Equal(@"M\joycaption-beta-one\llama-joycaption-beta-one-llava-mmproj-model-f16.gguf", LlmInstaller.ProjectorPath("M", LlmModels.JoyCaption));
        Assert.False(LlmInstaller.IsInstalled(Path.Combine(Path.GetTempPath(), "dtg-none-" + Guid.NewGuid().ToString("N")), LlmModels.JoyCaption));
    }
}
