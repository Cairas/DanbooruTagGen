using System.ComponentModel;
using System.Diagnostics;

namespace DanbooruTagGen.Llm;

/// <summary>비어 있는 VRAM(MB). NVIDIA 드라이버의 nvidia-smi로 본다. 없거나(다른 GPU) 실패하면 null — 그때는 확인을 건너뛴다.</summary>
public static class GpuMemory
{
    public static int? FreeMb()
    {
        try
        {
            using var process = Process.Start(new ProcessStartInfo("nvidia-smi", "--query-gpu=memory.free --format=csv,noheader,nounits")
            {
                RedirectStandardOutput = true,
                UseShellExecute = false,
                CreateNoWindow = true,
            });
            if (process is null) return null;
            var output = process.StandardOutput.ReadToEnd();
            if (!process.WaitForExit(5000)) { process.Kill(); return null; }
            return process.ExitCode == 0 ? Parse(output) : null;
        }
        catch (Exception ex) when (ex is Win32Exception or InvalidOperationException or IOException)
        {
            return null;
        }
    }

    /// <summary>첫 줄의 숫자(GPU가 여럿이면 첫 GPU — llama.cpp도 기본으로 첫 GPU부터 쓴다).</summary>
    internal static int? Parse(string stdout)
    {
        var first = stdout.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).FirstOrDefault();
        return int.TryParse(first, out int mb) ? mb : null;
    }
}
