namespace DanbooruTagGen.Core.Fixing;

/// <summary>"말로 고치기"에 자주 쓰는 말: 사람이 별표로 저장한 것과 최근에 쓴 것(설계 2026-12-22). 모든 창이 함께 쓴다.
/// 같은 말은 대소문자를 무시하고 하나로 본다. 저장한 말은 최근 목록에 넣지 않는다.</summary>
public sealed class FixInstructions
{
    public const int MaxRecent = 10;
    public const int MaxSaved = 30;

    private readonly List<string> _saved;
    private readonly List<string> _recent;

    public FixInstructions(IEnumerable<string> saved, IEnumerable<string> recent)
    {
        _saved = Distinct(saved).Take(MaxSaved).ToList();
        _recent = Distinct(recent).Where(r => !Has(_saved, r)).Take(MaxRecent).ToList();
    }

    public IReadOnlyList<string> Saved => _saved;

    public IReadOnlyList<string> Recent => _recent;

    /// <summary>쓴 말을 최근 목록 맨 앞으로. 빈 말과 저장한 말은 넣지 않는다.</summary>
    public void Used(string text)
    {
        var t = text.Trim();
        if (t.Length == 0 || Has(_saved, t)) return;
        _recent.RemoveAll(r => Same(r, t));
        _recent.Insert(0, t);
        if (_recent.Count > MaxRecent) _recent.RemoveRange(MaxRecent, _recent.Count - MaxRecent);
    }

    /// <summary>저장 목록 끝에 넣고 최근 목록에서 뺀다. 이미 있으면 그대로 true. 다 찼으면 넣지 않고 false —
    /// 저장해 둔 말을 몰래 지우지 않는다.</summary>
    public bool Save(string text)
    {
        var t = text.Trim();
        if (t.Length == 0) return false;
        if (Has(_saved, t)) return true;
        if (_saved.Count >= MaxSaved) return false;
        _saved.Add(t);
        _recent.RemoveAll(r => Same(r, t));
        return true;
    }

    /// <summary>두 목록 어디에 있든 뺀다.</summary>
    public void Remove(string text)
    {
        var t = text.Trim();
        _saved.RemoveAll(s => Same(s, t));
        _recent.RemoveAll(r => Same(r, t));
    }

    private static IEnumerable<string> Distinct(IEnumerable<string> items) =>
        items.Select(i => (i ?? "").Trim()).Where(i => i.Length > 0).Distinct(StringComparer.OrdinalIgnoreCase);

    private static bool Has(List<string> list, string text) => list.Any(i => Same(i, text));

    private static bool Same(string a, string b) => string.Equals(a, b, StringComparison.OrdinalIgnoreCase);
}
