namespace DanbooruTagGen.Core.Generation;

/// <summary>한꺼번에 돌리는 작업(일괄 생성·전체 점검·배지 계산)의 스레드 예산.
/// <para>왜 다 안 쓰나: 제한 없는 <see cref="Parallel"/>은 논리 코어를 전부 100%로 올려, 몇 초짜리 작업에도 CPU 온도가
/// 튀어 팬이 크게 돌았다. 조용함을 택해 논리 코어의 1/4만 쓴다. 느려지는 정도(2026-11-30 실측, 8코어 16스레드, 가짜 데이터
/// 44레시피 × 200줄): 로컬 필터를 켜면 16스레드 5.2초·4스레드 5.7초로 거의 같고, 끄면 2.1초·5.6초다.</para></summary>
public static class WorkBudget
{
    private const int LogicalCoresPerThread = 4;

    /// <summary>이 PC에서 쓸 스레드 수.</summary>
    public static int Threads { get; } = ThreadsFor(Environment.ProcessorCount);

    internal static int ThreadsFor(int logicalCores) => Math.Max(1, logicalCores / LogicalCoresPerThread);

    /// <summary>예산을 지키는 병렬 실행 옵션.</summary>
    public static ParallelOptions Options(CancellationToken token = default) =>
        new() { MaxDegreeOfParallelism = Threads, CancellationToken = token };
}
