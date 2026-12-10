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

    /// <summary>다른 프로그램(ComfyUI)에 메모리를 놓으라고 한 뒤, <paramref name="needMb"/>만큼 빌 때까지 기다린다.
    /// 이미 비어 있으면 바로 넘어가고, <paramref name="max"/>가 지나면 마지막으로 본 값으로 넘어간다(부족하면 부르는 쪽이 알린다).
    /// 빈 메모리를 알 수 없으면(<paramref name="read"/>가 null) <paramref name="max"/>만큼 기다리고 null.
    /// 반환: 마지막으로 본 빈 메모리(MB).</summary>
    public static async Task<int?> WaitFreeAsync(Func<int?> read, int needMb, TimeSpan max, TimeSpan poll, CancellationToken ct)
    {
        var watch = Stopwatch.StartNew();
        while (true)
        {
            int? free = await Task.Run(read, ct).ConfigureAwait(false);
            if (free is null)
            {
                while (watch.Elapsed < max) await Task.Delay(max - watch.Elapsed, ct).ConfigureAwait(false);
                return null;
            }
            if (free >= needMb || watch.Elapsed >= max) return free;
            await Task.Delay(poll, ct).ConfigureAwait(false);
        }
    }

    /// <summary>첫 줄의 숫자(GPU가 여럿이면 첫 GPU — llama.cpp도 기본으로 첫 GPU부터 쓴다).</summary>
    internal static int? Parse(string stdout)
    {
        var first = stdout.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).FirstOrDefault();
        return int.TryParse(first, out int mb) ? mb : null;
    }
}
