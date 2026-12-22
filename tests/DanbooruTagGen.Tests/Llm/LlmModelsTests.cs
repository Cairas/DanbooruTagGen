using DanbooruTagGen.Llm;

namespace DanbooruTagGen.Tests.Llm;

public sealed class LlmModelsTests
{
    [Fact]
    public void WriterOf_UnknownId_FallsBackToQwen3Vl()
    {
        Assert.Same(LlmModels.Qwen3Vl8B, LlmModels.WriterOf("x"));
        Assert.Same(LlmModels.Qwen3Vl8B, LlmModels.WriterOf(null));
        Assert.Same(LlmModels.Qwen35_9B, LlmModels.WriterOf("qwen3.5-9b"));
        Assert.DoesNotContain(LlmModels.JoyCaption, LlmModels.Writers);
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
