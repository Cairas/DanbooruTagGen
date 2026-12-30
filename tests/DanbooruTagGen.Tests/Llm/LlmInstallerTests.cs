using DanbooruTagGen.Llm;

namespace DanbooruTagGen.Tests.Llm;

/// <summary>받은 모델 지우기(설계 2026-12-22): 그 모델의 파일만 지우고, 모델 셋과 뜻 비교가 같이 쓰는 서버는 남긴다.</summary>
public sealed class LlmInstallerTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "dtg-llm-" + Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        if (Directory.Exists(_dir)) Directory.Delete(_dir, recursive: true);
    }

    private void Put(string path, int bytes)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllBytes(path, new byte[bytes]);
    }

    [Fact]
    public void Remove_KeepsServer_DeletesOnlyThatModel()
    {
        Put(LlmInstaller.ModelPath(_dir, LlmModels.Qwen3Vl8B), 10);
        Put(LlmInstaller.ProjectorPath(_dir, LlmModels.Qwen3Vl8B), 5);
        Put(LlmInstaller.ServerPath(_dir), 3);
        Put(LlmInstaller.ModelPath(_dir, LlmModels.Qwen35_9B), 20);
        Put(LlmInstaller.ProjectorPath(_dir, LlmModels.Qwen35_9B), 7);
        Put(LlmInstaller.ModelPath(_dir, LlmModels.Qwen35_9B) + ".part", 4);   // 받다 만 것

        Assert.Equal(27, LlmInstaller.InstalledBytes(_dir, LlmModels.Qwen35_9B));
        Assert.Equal(31, LlmInstaller.Remove(_dir, LlmModels.Qwen35_9B));
        Assert.False(Directory.Exists(Path.Combine(_dir, LlmModels.Qwen35_9B.Folder)));   // 빈 폴더도
        Assert.Equal(0, LlmInstaller.InstalledBytes(_dir, LlmModels.Qwen35_9B));

        Assert.Equal(15, LlmInstaller.Remove(_dir, LlmModels.Qwen3Vl8B));
        Assert.False(File.Exists(LlmInstaller.ModelPath(_dir, LlmModels.Qwen3Vl8B)));
        Assert.False(File.Exists(LlmInstaller.ProjectorPath(_dir, LlmModels.Qwen3Vl8B)));
        Assert.True(File.Exists(LlmInstaller.ServerPath(_dir)));   // 서버는 남는다 — 그 폴더도
        Assert.Equal(0, LlmInstaller.Remove(_dir, LlmModels.JoyCaption));   // 받지 않은 것은 아무것도 안 한다
        Assert.Equal([LlmModels.Qwen3Vl8B, LlmModels.Qwen35_9B, LlmModels.Qwen3Vl4B, LlmModels.Qwen35_9BUncensored, LlmModels.Qwen3Vl8BUncensored, LlmModels.JoyCaption,
            LlmModels.ToriiGate], LlmModels.All);
    }
}
