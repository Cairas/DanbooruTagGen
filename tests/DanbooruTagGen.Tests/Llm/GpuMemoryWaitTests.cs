using System.Diagnostics;
using DanbooruTagGen.Llm;

namespace DanbooruTagGen.Tests.Llm;

public class GpuMemoryWaitTests
{
    private static readonly TimeSpan Poll = TimeSpan.FromMilliseconds(5);

    /// <summary>값을 차례로 돌려주고, 다 쓰면 마지막 값을 계속 돌려준다.</summary>
    private static Func<int?> Reads(params int?[] values)
    {
        int i = 0;
        return () => values[Math.Min(i++, values.Length - 1)];
    }

    [Fact]
    public async Task Goes_on_at_once_when_enough_is_free()
    {
        int calls = 0;
        var watch = Stopwatch.StartNew();
        int? free = await GpuMemory.WaitFreeAsync(() => { calls++; return 9000; }, 6600, TimeSpan.FromSeconds(3), Poll, CancellationToken.None);
        Assert.Equal(9000, free);
        Assert.Equal(1, calls);
        Assert.True(watch.ElapsedMilliseconds < 1000);
    }

    [Fact]
    public async Task Waits_until_the_memory_is_released()
    {
        int? free = await GpuMemory.WaitFreeAsync(Reads(1000, 3000, 8000, 500), 6600, TimeSpan.FromSeconds(3), Poll, CancellationToken.None);
        Assert.Equal(8000, free);
    }

    [Fact]
    public async Task Gives_up_after_the_limit_with_the_last_reading()
    {
        var watch = Stopwatch.StartNew();
        int? free = await GpuMemory.WaitFreeAsync(Reads(1000, 1200), 6600, TimeSpan.FromMilliseconds(80), Poll, CancellationToken.None);
        Assert.Equal(1200, free);
        Assert.True(watch.ElapsedMilliseconds >= 80);
    }

    [Fact]
    public async Task Without_a_reading_waits_the_whole_limit()
    {
        // nvidia-smi가 없으면 빈 메모리를 알 수 없다 — 예전처럼 정한 시간만큼 기다린다.
        var watch = Stopwatch.StartNew();
        int? free = await GpuMemory.WaitFreeAsync(() => null, 6600, TimeSpan.FromMilliseconds(80), Poll, CancellationToken.None);
        Assert.Null(free);
        Assert.True(watch.ElapsedMilliseconds >= 80);
    }

    [Fact]
    public async Task Stops_when_cancelled()
    {
        using var cts = new CancellationTokenSource(TimeSpan.FromMilliseconds(30));
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            GpuMemory.WaitFreeAsync(() => 1000, 6600, TimeSpan.FromSeconds(10), Poll, cts.Token));
    }
}
