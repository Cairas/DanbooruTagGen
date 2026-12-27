using System.IO.Compression;
using System.Text.Json;
using System.Text.Json.Serialization.Metadata;
using DanbooruTagGen.Core.Models;
using DanbooruTagGen.Core.Persistence;

namespace DanbooruTagGen.Core.Workbench;

/// <summary>작업대에서 고치고 있는 레시피 하나와 그 부가 정보. 저장본의 깊은 복사본을 고치므로 저장 전에는 원본이 그대로다.
/// 되돌리기는 편집 하나마다 (레시피, meta)를 통째로 찍어 쌓는 방식이다 — 단순하고 빠지는 상태가 없다. 찍은 것은 압축해 두고,
/// 분석한 이미지(점수 · 읽은 결과)는 찍지 않고 같은 객체를 함께 쓴다: 이미지 300장 컨셉에서 통째로 찍으면 100번에 370 MB였다.
/// 그래서 그림을 읽은 결과(<see cref="AnalyzedImage.Reading"/>)는 되돌려도 사라지지 않는다.</summary>
public sealed class WorkbenchDocument
{
    public const int HistoryLimit = 100;

    private readonly LinkedList<Snapshot> _undo = new();
    private readonly Stack<Snapshot> _redo = new();
    private Snapshot _current;

    /// <summary>지금까지 붙인 단계 번호. 되돌려도 다시 쓰지 않는다.</summary>
    private int _lastStep;

    /// <summary>되돌리기·다시 하기·편집으로 움직이는 위치. 저장한 위치와의 거리가 "저장 안 된 변경" 수다.</summary>
    private int _position;

    /// <summary>저장한 상태의 위치. 저장한 상태가 버려진 다시 하기 쪽에 있었으면 null(다시 갈 수 없으니 계속 변경 있음).</summary>
    private int? _savedPosition = 0;

    private WorkbenchDocument(Recipe recipe, WorkbenchMeta meta, string? originalJson)
    {
        Recipe = recipe;
        Meta = meta;
        OriginalJson = originalJson;
        _current = Take("", 0);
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
    public void Commit(string description) => Push(Take(description, ++_lastStep));

    /// <summary>[비우기](사용자 요청 2026-12-27 O): 내용을 새 컨셉(<see cref="CreateNew"/>)과 같게 비우고 한 단계로 찍는다 — 되돌리기 한 번으로 모두 돌아온다.
    /// 같은 레시피로 남는 것(Id · 이름 · 분류 · 라벨 · 줄 수)은 그대로다. 되돌리기에 찍지 않는 것(지난 문장 분석 · 읽은 자세 · 장소)은 지우지 않는다 —
    /// 지우면 되돌려도 돌아오지 않는다(지난 문장 분석의 줄은 그림이 없어 저절로 빠진다). 썸네일 파일도 그대로(되돌리면 다시 쓴다).</summary>
    public void Empty(string description)
    {
        var empty = new Recipe { Id = Recipe.Id, Name = Recipe.Name, Category = Recipe.Category, Labels = [.. Recipe.Labels], DefaultLineCount = Recipe.DefaultLineCount };
        var meta = new WorkbenchMeta { AnalysisBorn = true };
        Carry(Meta, meta);
        (Recipe, Meta) = (empty, meta);
        Commit(description);
    }

    private void Push(Snapshot next)
    {
        _undo.AddLast(_current);
        if (_undo.Count > HistoryLimit) _undo.RemoveFirst();
        DropRedo();
        _position++;
        _current = next;
    }

    private void DropRedo()
    {
        _redo.Clear();
        if (_savedPosition > _position) _savedPosition = null;
    }

    /// <summary>그 단계가 지금 내용에 들어 있는가. 되돌렸으면 false.</summary>
    public bool Has(int step) => _current.Step == step || _undo.Any(s => s.Step == step);

    /// <summary>방금 한 단계가 <paramref name="step"/>이라 다른 것으로 갈아 끼울 수 있는가. 그 상태로 저장했으면 못 한다(저장한 상태로 돌아갈 길이 없어진다).</summary>
    public bool CanReplace(int step) => step != 0 && _current.Step == step && _undo.Count > 0 && _savedPosition != _position;

    /// <summary>오래 걸리는 편집 하나를 다른 스레드에서 만든다. 지금 상태를 찍어 두고, 그 사본에 <paramref name="edit"/>을 한 결과를 만드는 일을 돌려준다.
    /// 만든 것은 <see cref="Apply"/>로 넣는다. <paramref name="replace"/>가 방금 한 단계면 그 앞 상태에서 시작하고, 넣을 때 그 단계를 갈아 끼운다 —
    /// 끝나는 대로 조금씩 넣는 일이 되돌리기 한 번으로 남고, 마지막 모습이 한꺼번에 넣은 것과 같다.</summary>
    public Func<PreparedStep> Prepare(string description, Action<Recipe, WorkbenchMeta> edit, int replace = 0)
    {
        var from = _current;
        bool swap = CanReplace(replace);
        var start = swap ? _undo.Last!.Value : from;
        int step = ++_lastStep;
        return () =>
        {
            var (recipe, meta) = start.Read();
            edit(recipe, meta);
            return new PreparedStep(from, Snapshot.Of(recipe, meta, description, step), recipe, meta, swap);
        };
    }

    /// <summary>만들어 둔 단계를 넣고 그 번호를 돌려준다. 만드는 사이 다른 편집 · 되돌리기 · 저장이 있었으면 넣지 않고 null(다시 만들어야 한다).
    /// <see cref="Recipe"/>·<see cref="Meta"/>는 새 인스턴스가 된다.</summary>
    public int? Apply(PreparedStep made)
    {
        if (!ReferenceEquals(_current, made.From) || (made.Swap && !CanReplace(_current.Step))) return null;
        if (made.Swap)
        {
            DropRedo();
            _current = made.State;
        }
        else Push(made.State);
        Carry(Meta, made.Meta);   // 찍은 것에는 없다 — 지금 것을 이어 간다
        (Recipe, Meta) = (made.Recipe, made.Meta);
        return made.State.Step;
    }

    /// <summary><see cref="Prepare"/>가 만든 다음 상태.</summary>
    public sealed class PreparedStep
    {
        internal PreparedStep(Snapshot from, Snapshot state, Recipe recipe, WorkbenchMeta meta, bool swap) =>
            (From, State, Recipe, Meta, Swap) = (from, state, recipe, meta, swap);

        internal Snapshot From { get; }
        internal Snapshot State { get; }
        internal Recipe Recipe { get; }
        internal WorkbenchMeta Meta { get; }
        internal bool Swap { get; }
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

    /// <summary>지금 내용을 찍고, 그것으로 임시 저장본을 만드는 일을 돌려준다. 찍는 것은 짧아서 바로 하고, 만들고 파일에 쓰는 것은
    /// 다른 스레드에서 해도 된다(찍은 뒤의 편집은 섞이지 않는다).</summary>
    public Func<WorkbenchDraft> CaptureDraft()
    {
        var (now, original) = (Take("", 0), OriginalJson);
        var kept = new WorkbenchMeta { LastAnalysis = Meta.LastAnalysis, SceneLabels = new(Meta.SceneLabels, StringComparer.Ordinal) };
        return () =>
        {
            var state = now.Read();
            Carry(kept, state.Meta);
            return new WorkbenchDraft(state.Recipe, state.Meta, original);
        };
    }

    /// <summary>되돌리기 단계에 찍지 않고 문서가 지금 것을 이어 가는 것: 지난 문장 분석, 카드마다 읽은 자세 · 장소(카드 글로 기억한다).</summary>
    private static void Carry(WorkbenchMeta from, WorkbenchMeta to)
    {
        to.LastAnalysis = from.LastAnalysis;
        to.SceneLabels = from.SceneLabels;
    }

    private static WorkbenchMeta CloneMeta(WorkbenchMeta meta) =>
        JsonSerializer.Deserialize<WorkbenchMeta>(JsonSerializer.Serialize(meta, JsonStore.Options), JsonStore.Options)!;

    private Snapshot Take(string description, int step) => Snapshot.Of(Recipe, Meta, description, step);

    private void Restore(Snapshot s)
    {
        _current = s;
        var now = Meta;
        (Recipe, Meta) = s.Read();
        Carry(now, Meta);   // 지난 문장 분석 · 읽은 자세 · 장소는 되돌리지 않는다
    }

    /// <summary>찍어 둔 상태 하나: 레시피와 이미지를 뺀 meta는 압축한 JSON으로, 이미지는 그때의 목록만(이미지 객체는 함께 쓴다).
    /// 지난 문장 분석(<see cref="WorkbenchMeta.LastAnalysis"/>)과 읽은 자세 · 장소(<see cref="WorkbenchMeta.SceneLabels"/>)는 찍지 않는다 — 문서가 지금 것을 이어 간다.</summary>
    internal sealed record Snapshot(byte[] Packed, AnalyzedImage[] Images, string Description, int Step)
    {
        /// <summary>저장 파일과 같은 형식에서 들여쓰기와 이미지 목록만 뺀다.</summary>
        private static readonly JsonSerializerOptions Compact = new(JsonStore.Options)
        {
            WriteIndented = false,
            TypeInfoResolver = new DefaultJsonTypeInfoResolver { Modifiers = { DropImages } },
        };

        private sealed record State(Recipe Recipe, WorkbenchMeta Meta);

        private static void DropImages(JsonTypeInfo type)
        {
            if (type.Type != typeof(WorkbenchMeta)) return;
            for (int i = type.Properties.Count - 1; i >= 0; i--)
                if (type.Properties[i].PropertyType == typeof(List<AnalyzedImage>) || type.Properties[i].PropertyType == typeof(Reading.SavedAnalysis)
                    || type.Properties[i].PropertyType == typeof(Dictionary<string, SceneLabel>))
                    type.Properties.RemoveAt(i);
        }

        public static Snapshot Of(Recipe recipe, WorkbenchMeta meta, string description, int step)
        {
            using var buffer = new MemoryStream();
            using (var packer = new DeflateStream(buffer, CompressionLevel.Fastest, leaveOpen: true))
                JsonSerializer.Serialize(packer, new State(recipe, meta), Compact);
            return new Snapshot(buffer.ToArray(), meta.Images.ToArray(), description, step);
        }

        public (Recipe Recipe, WorkbenchMeta Meta) Read()
        {
            using var unpacker = new DeflateStream(new MemoryStream(Packed), CompressionMode.Decompress);
            var state = JsonSerializer.Deserialize<State>(unpacker, Compact)!;
            state.Meta.Images = Images.ToList();
            return (state.Recipe, state.Meta);
        }
    }
}
