namespace DanbooruTagGen.Core.Fixing;

/// <summary>한 판이 어디서 왔는지: 처음 받은 것, 다시 받은 것, 말로 고친 것, 손으로 고친 것, 앱이 고친 것(자동 다듬기).</summary>
public enum FixSource { First, Retry, Refine, Hand, Auto }

/// <summary>고치기 도구의 한 판. <see cref="Ko"/>가 비면 뜻을 아직 받지 않았다(손으로 고친 판).
/// <see cref="Payload"/>는 부르는 쪽이 판에 함께 둘 것(다시 읽은 그림 설명 등).</summary>
public sealed record FixVersion(string En, string Ko, FixSource Source, object? Payload = null);

/// <summary>고친 판을 차례로 쌓고 하나씩 되돌린다(설계 2026-12-22). 손으로 친 글자마다 쌓이지 않게 손 고침은 바로 앞 손 판을 덮는다.
/// 같은 문장(대소문자 무시)은 새 판이 아니다. <c>auto</c>: 앱이 고친 판(설계 2026-12-24) — 있으면 그 판으로 시작하고, 바뀌었는지는 그 판과 견준다
/// (앱이 고친 것은 사람이 고친 것이 아니다). ↶로 처음 판을 고르면 사람이 고른 것이다.</summary>
public sealed class FixHistory
{
    private readonly List<FixVersion> _versions;
    private readonly string _startEn;

    public FixHistory(FixVersion first, FixVersion? auto = null)
    {
        _versions = auto is null || Same(auto.En, first.En) ? [first] : [first, auto];
        _startEn = _versions[^1].En;
    }

    public FixVersion Current => _versions[^1];

    public IReadOnlyList<FixVersion> Versions => _versions;

    public bool CanUndo => _versions.Count > 1;

    /// <summary>시작한 판(앱이 고친 판이 있으면 그것)과 문장이 다르다 — 사람이 바꿨다.</summary>
    public bool IsChanged => !Same(Current.En, _startEn);

    /// <summary>새 판을 쌓는다. 지금 판과 문장이 같으면 쌓지 않고 false.</summary>
    public bool Push(FixVersion version)
    {
        if (Same(version.En, Current.En)) return false;
        _versions.Add(version);
        return true;
    }

    /// <summary>손으로 고친 글. 지금 판이 손 판이면 덮고, 아니면 뜻 없는 손 판을 쌓는다. 지금 판과 글자까지 같으면 그대로.</summary>
    public void SetHand(string en)
    {
        if (string.Equals(en, Current.En, StringComparison.Ordinal)) return;
        if (Current.Source == FixSource.Hand && _versions.Count > 1) _versions[^1] = Current with { En = en, Ko = "" };   // 받아 둔 뜻은 이제 맞지 않는다
        else _versions.Add(new FixVersion(en, "", FixSource.Hand));
    }

    /// <summary>지금 판의 뜻을 채운다(손으로 고친 판에 [뜻 받기]).</summary>
    public void SetKo(string ko) => _versions[^1] = Current with { Ko = ko };

    /// <summary>한 판 되돌린다. 처음 판이면 그대로. 되돌린 뒤의 지금 판.</summary>
    public FixVersion Undo()
    {
        if (CanUndo) _versions.RemoveAt(_versions.Count - 1);
        return Current;
    }

    /// <summary>지금 때(여러 줄 되돌리기가 일 앞뒤로 기억한다, 설계 2026-12-26 I).</summary>
    public FixMark Mark() => new(Current, _versions.Count);

    /// <summary><paramref name="before"/> 뒤에 그 일이 쌓은 판(<paramref name="after"/>까지)이 그대로다 — 그 뒤로 손으로 고쳤거나 다른 판이 쌓였거나 ↶했으면 아니다.
    /// 뜻만 채운 것([뜻 받기])은 그대로로 친다.</summary>
    public bool CanUndoTo(FixMark before, FixMark after) =>
        before.Count >= 1 && after.Count > before.Count && _versions.Count == after.Count
        && string.Equals(Current.En, after.Version.En, StringComparison.Ordinal) && Current.Source == after.Version.Source
        && ReferenceEquals(_versions[before.Count - 1], before.Version);

    /// <summary>그 일이 쌓은 판을 한 번에 걷어 <paramref name="before"/>로(<see cref="CanUndoTo"/>일 때만). 걷었으면 true.</summary>
    public bool UndoTo(FixMark before, FixMark after)
    {
        if (!CanUndoTo(before, after)) return false;
        _versions.RemoveRange(before.Count, _versions.Count - before.Count);
        return true;
    }

    private static bool Same(string a, string b) => string.Equals(a.Trim(), b.Trim(), StringComparison.OrdinalIgnoreCase);
}

/// <summary>줄의 한 때: 그때의 판과 쌓인 판 수(<see cref="FixHistory.Mark"/>).</summary>
public readonly record struct FixMark(FixVersion Version, int Count);
