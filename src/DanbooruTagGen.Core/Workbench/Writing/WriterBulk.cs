namespace DanbooruTagGen.Core.Workbench.Writing;

/// <summary>묶음 하나의 답. 모델을 못 쓰면 <see cref="Batch"/>가 null이고 <see cref="Error"/>에 한국어 한 줄.</summary>
public sealed record WriterBulkReply(WriterBatch? Batch, string? Error);

/// <summary>Done: 부탁한 만큼 받았거나 한 묶음으로 끝났다, Exhausted: 새 후보가 더 나오지 않는다, Failed: 도중에 모델을 못 쓰게 됐다,
/// Stopped: 받던 중에 사용자가 멈췄다(하나도 받기 전이면 취소 예외 그대로).</summary>
public enum WriterBulkStop { Done, Exhausted, Failed, Stopped }

/// <summary><see cref="Batch"/>는 받은 묶음을 모두 합친 것.</summary>
public sealed record WriterBulkResult(WriterBatch Batch, WriterBulkStop Stop, string? Error);

/// <summary>후보 많이 받기(설계 2026-12-12). 한 번에 부탁하면 답이 길어 중간에 깨질 때 전부 잃고 뒤로 갈수록 비슷해지므로,
/// <see cref="ChunkSize"/>개씩 나눠 받아 받는 대로 넘긴다. 멈추거나 실패해도 이미 넘긴 묶음은 남는다.</summary>
public static class WriterBulk
{
    public const int ChunkSize = 10;
    public const int MaxCount = 100;
    /// <summary>새 후보가 하나도 없는 묶음이 이만큼 이어지면 그만둔다.</summary>
    private const int MaxEmptyInARow = 2;

    /// <summary>묶음 호출 상한. 한두 개씩만 새로 나오는 요청이 끝없이 이어지지 않게 — 꼭 필요한 횟수의 두 배에 둘을 더한다.</summary>
    public static int MaxCalls(int total) => total <= ChunkSize ? 1 : 2 * ((total + ChunkSize - 1) / ChunkSize) + 2;

    /// <param name="shown">이미 화면에 있는 후보(겹침 거르기용). 받은 후보가 뒤에 붙어 다음 묶음에 넘어간다.</param>
    /// <param name="ask">묶음 하나를 받는다: 몇 개, 지금까지의 후보, 이번에 너무 자주 나온 낱말(<see cref="WriterRepeats.Overused"/>).</param>
    /// <param name="onBatch">후보가 있는 묶음을 받을 때마다.</param>
    /// <param name="repeats">받은 후보 전체에서 되풀이된 낱말.</param>
    public static async Task<WriterBulkResult> RunAsync(int total, IReadOnlyList<string> shown,
        Func<int, IReadOnlyList<string>, IReadOnlyList<string>, CancellationToken, Task<WriterBulkReply>> ask, Action<WriterBatch> onBatch,
        Func<IReadOnlyList<string>, IReadOnlyList<WriterRepeat>> repeats, CancellationToken ct)
    {
        total = Math.Clamp(total, 1, MaxCount);
        var got = new List<WriterCandidate>();
        var dropped = new Dictionary<DropReason, int>();
        var sofar = shown.ToList();
        string? understood = null, error = null;
        var failure = WriterFailure.None;
        var stop = total <= ChunkSize ? WriterBulkStop.Done : WriterBulkStop.Exhausted;
        int empty = 0;

        for (int calls = 0; calls < MaxCalls(total); calls++)
        {
            WriterBulkReply reply;
            try
            {
                ct.ThrowIfCancellationRequested();
                reply = await ask(Math.Min(ChunkSize, total - got.Count), sofar.ToList(), WriterRepeats.Overused(got.Select(c => c.En).ToList()), ct);
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested && got.Count > 0)
            {
                stop = WriterBulkStop.Stopped;
                break;
            }
            if (reply.Batch is not { } batch)
            {
                (stop, error) = (WriterBulkStop.Failed, reply.Error);
                break;
            }
            understood ??= batch.Understood;
            failure = batch.Failure;
            foreach (var (reason, n) in batch.Dropped) dropped[reason] = dropped.GetValueOrDefault(reason) + n;
            if (batch.Candidates.Count == 0)
            {
                if (batch.Failure == WriterFailure.Refused && got.Count == 0) break;   // 처음부터 거절이면 더 물어도 같다
                if (++empty >= MaxEmptyInARow) break;
                continue;
            }
            empty = 0;
            got.AddRange(batch.Candidates);
            sofar.AddRange(batch.Candidates.Select(c => c.En));
            onBatch(batch);
            if (got.Count >= total) { stop = WriterBulkStop.Done; break; }
        }
        return new WriterBulkResult(new WriterBatch(got, dropped, got.Count > 0 ? WriterFailure.None : failure, understood)
        {
            Repeats = repeats(got.Select(c => c.En).ToList()),
        }, stop, error);
    }
}
