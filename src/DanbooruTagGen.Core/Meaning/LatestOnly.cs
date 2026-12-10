namespace DanbooruTagGen.Core.Meaning;

/// <summary>입력이 바뀔 때마다 번호표를 새로 뗀다. 늦게 끝난 옛 요청은 <see cref="IsLatest"/>가 false라 결과를 버린다.</summary>
public sealed class LatestOnly
{
    private int _current;

    public int Next() => Interlocked.Increment(ref _current);

    public bool IsLatest(int ticket) => Volatile.Read(ref _current) == ticket;
}
