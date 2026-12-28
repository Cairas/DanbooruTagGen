namespace DanbooruTagGen.Core.Output;

/// <summary>화면 목록을 새 목록에 맞춘다: 같은 자리의 같은 것은 두고 다른 자리만 바꾼 뒤, 끝을 더하거나 뺀다.
/// 통째로 비우고 다시 채우면 수천 개만큼 알림이 가서 줄 하나를 고칠 때마다 0.1~0.2초 멎고 스크롤이 맨 위로 튀었다(2026-12-28 Y 실측, 레시피 504개).</summary>
public static class ListSync
{
    public static void Apply<T>(IList<T> target, IReadOnlyList<T> next)
    {
        if (next.Count == 0)
        {
            if (target.Count > 0) target.Clear();   // 알림 한 번
            return;
        }
        var same = EqualityComparer<T>.Default;
        int common = Math.Min(target.Count, next.Count);
        for (int i = 0; i < common; i++)
            if (!same.Equals(target[i], next[i])) target[i] = next[i];
        for (int i = target.Count - 1; i >= next.Count; i--) target.RemoveAt(i);
        for (int i = common; i < next.Count; i++) target.Add(next[i]);
    }
}
