using System.Text.Json;
using DanbooruTagGen.Core.Models;
using DanbooruTagGen.Core.Persistence;

namespace DanbooruTagGen.Core.Workbench;

/// <summary>작업대에서 고치고 있는 레시피 하나와 그 부가 정보. 저장본의 깊은 복사본을 고치므로 저장 전에는 원본이 그대로다.
/// 되돌리기는 편집 하나마다 (레시피, meta) JSON 스냅숏을 쌓는 방식이다 — 레시피가 작아(수 KB) 단순하고 빠지는 상태가 없다.</summary>
public sealed class WorkbenchDocument
{
    public const int HistoryLimit = 100;

    private readonly LinkedList<Snapshot> _undo = new();
    private readonly Stack<Snapshot> _redo = new();
    private Snapshot _current;

    /// <summary>되돌리기·다시 하기·편집으로 움직이는 위치. 저장한 위치와의 거리가 "저장 안 된 변경" 수다.</summary>
    private int _position;

    /// <summary>저장한 상태의 위치. 저장한 상태가 버려진 다시 하기 쪽에 있었으면 null(다시 갈 수 없으니 계속 변경 있음).</summary>
    private int? _savedPosition = 0;

    private WorkbenchDocument(Recipe recipe, WorkbenchMeta meta, string? originalJson)
    {
        Recipe = recipe;
        Meta = meta;
        OriginalJson = originalJson;
        _current = Take();
    }

    public Recipe Recipe { get; private set; }
    public WorkbenchMeta Meta { get; private set; }

    /// <summary>열 때(또는 마지막 저장 때) 저장본의 직렬화. 새 컨셉이면 null. 저장할 때 저장본이 이것과 다르면 다른 곳에서 고친 것이다.</summary>
    public string? OriginalJson { get; private set; }

    public int ChangeCount => _savedPosition is { } saved ? Math.Abs(_position - saved) : Math.Max(1, _undo.Count);

    public bool CanUndo => _undo.Count > 0;
    public bool CanRedo => _redo.Count > 0;

    public static WorkbenchDocument CreateNew(string name) =>
        new(new Recipe { Name = name }, new WorkbenchMeta { AnalysisBorn = true }, null);

    public static WorkbenchDocument Open(Recipe stored, WorkbenchMeta? meta) =>
        new(Clone(stored), meta is null ? new WorkbenchMeta { AnalysisBorn = false } : CloneMeta(meta), Serialize(stored));

    /// <summary>임시 저장본에서 되살린다. 열 때의 저장본(<see cref="OriginalJson"/>)을 그대로 이어받아 덮어쓰기 확인이 계속 동작하고,
    /// 저장한 상태로 돌아갈 길이 없으니 저장 안 된 변경으로 센다. 되돌리기 기록은 없다.</summary>
    public static WorkbenchDocument FromDraft(WorkbenchDraft draft) =>
        new(Clone(draft.Recipe), CloneMeta(draft.Meta), draft.OriginalJson) { _savedPosition = null };

    /// <summary>편집 하나가 끝나면 부른다.</summary>
    public void Commit(string description)
    {
        _undo.AddLast(_current);
        if (_undo.Count > HistoryLimit) _undo.RemoveFirst();
        _redo.Clear();
        if (_savedPosition > _position) _savedPosition = null;
        _position++;
        _current = Take(description);
    }

    /// <summary>되돌린다. <see cref="Recipe"/>·<see cref="Meta"/>는 새 인스턴스가 되므로 화면은 다시 묶어야 한다.</summary>
    public bool Undo()
    {
        if (_undo.Last is not { } last) return false;
        _undo.RemoveLast();
        _redo.Push(_current);
        _position--;
        Restore(last.Value);
        return true;
    }

    public bool Redo()
    {
        if (!_redo.TryPop(out var next)) return false;
        _undo.AddLast(_current);
        if (_undo.Count > HistoryLimit) _undo.RemoveFirst();
        _position++;
        Restore(next);
        return true;
    }

    public bool StoredChanged(Recipe? storedNow) =>
        OriginalJson != null && (storedNow == null || Serialize(storedNow) != OriginalJson);

    public void MarkSaved()
    {
        OriginalJson = Serialize(Recipe);
        _savedPosition = _position;
    }

    public static string Serialize(Recipe recipe) => JsonSerializer.Serialize(recipe, JsonStore.Options);

    public static Recipe Clone(Recipe recipe) => JsonSerializer.Deserialize<Recipe>(Serialize(recipe), JsonStore.Options)!;

    private static WorkbenchMeta CloneMeta(WorkbenchMeta meta) =>
        JsonSerializer.Deserialize<WorkbenchMeta>(JsonSerializer.Serialize(meta, JsonStore.Options), JsonStore.Options)!;

    private Snapshot Take(string description = "") =>
        new(Serialize(Recipe), JsonSerializer.Serialize(Meta, JsonStore.Options), description);

    private void Restore(Snapshot s)
    {
        _current = s;
        Recipe = JsonSerializer.Deserialize<Recipe>(s.RecipeJson, JsonStore.Options)!;
        Meta = JsonSerializer.Deserialize<WorkbenchMeta>(s.MetaJson, JsonStore.Options)!;
    }

    private sealed record Snapshot(string RecipeJson, string MetaJson, string Description);
}
