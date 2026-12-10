namespace DanbooruTagGen.Core.Logging;

/// <summary>느린 작업을 로그에 남길지 정한다: 기준보다 느리고, 지금까지 남긴 것보다 더 느릴 때만.
/// 자주 되풀이되는 작업(작업대 다시 그리기 등)이 느려도 로그가 같은 종류로 뒤덮이지 않고, 가장 나쁜 경우는 남는다.
/// 한 스레드(화면 스레드)에서만 부른다.</summary>
public sealed class SlowRecord(long thresholdMs)
{
    private long _worst;

    /// <summary>기준 이상이고 지금까지 가장 느린 것보다 느리면 true(그 값을 기억한다).</summary>
    public bool IsNewWorst(long ms)
    {
        if (ms < thresholdMs || ms <= _worst) return false;
        _worst = ms;
        return true;
    }
}
