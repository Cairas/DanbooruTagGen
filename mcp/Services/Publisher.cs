namespace DanbooruTagGen.Mcp.Services;

/// <summary>프리셋·규칙 파일을 실제로 바꾸는 유일한 곳. 저장소와 앱이 읽는 빌드 출력 양쪽에 쓴다.
/// <para>순서: 잠금 → 지금 내용이 예상과 같은지 확인 → 이전·이후 글 기록 → 쓰기 → 다시 읽어 확인. 실패하면 이미 쓴 것을 되돌린다.</para>
/// <para>앱은 파일 변경을 바로 읽으므로 참조되는 쪽을 먼저 쓴다: 지울 레시피 → 풀 → 규칙 → 쓸 레시피.</para></summary>
public sealed class Publisher(McpPaths paths, WriteGate gate, HistoryLog history, Trash trash)
{
    /// <summary>파일 하나를 쓰기 직전에 불린다(쓰기 순서 관찰용).</summary>
    public Action<string>? BeforeStep { get; set; }

    /// <summary>변경을 한 배치로 반영한다. 반환: 배치 id.</summary>
    public string Apply(string tool, IReadOnlyList<FileChange> changes, string? work = null)
    {
        if (changes.Count == 0) throw new ToolError("바뀐 것이 없습니다.");
        using (gate.Lock()) return ApplyLocked(tool, changes, work, undoOf: null);
    }

    /// <summary>배치 하나를 되돌린다(없으면 마지막 것). 그 뒤에 바뀐 파일이 있으면 아무것도 하지 않는다. 반환: 새 배치 id.</summary>
    public string Undo(string? batchId)
    {
        using (gate.Lock())
        {
            var batch = batchId != null ? history.Get(batchId)
                : history.List(null, int.MaxValue).FirstOrDefault(b => b is { Undone: false, UndoOf: null, Status: not BatchStatus.RolledBack })
                  ?? throw new ToolError("되돌릴 기록이 없습니다.");
            if (batch.Undone) throw new ToolError($"이미 되돌린 기록입니다: {batch.Id}");
            if (batch.Status == BatchStatus.RolledBack) throw new ToolError($"반영에 실패해 이미 원래대로인 기록입니다: {batch.Id}");

            var reversed = new List<FileChange>();
            foreach (var c in history.Changes(batch))
            {
                var current = ReadOrNull(SourceOf(c.RelPath));
                // 쓰는 도중 끊긴 배치는 아직 안 바뀐 파일이 섞여 있다.
                if (batch.Status == BatchStatus.Pending && Same(current, c.Before)) continue;
                if (!Same(current, c.After)) throw new ToolError($"{c.Id}가 그 뒤에 바뀌어 되돌릴 수 없습니다({c.RelPath}). 나중 것부터 되돌리거나 직접 고쳐 주세요.");
                reversed.Add(c with { Before = current, After = c.Before });
            }
            var id = reversed.Count > 0 ? ApplyLocked("undo", reversed, batch.Work, batch.Id) : batch.Id;
            batch.Undone = true;
            history.Save(batch);
            if (batch.UndoOf != null && history.Get(batch.UndoOf) is var original)
            {
                original.Undone = false;
                history.Save(original);
            }
            return id;
        }
    }

    private string ApplyLocked(string tool, IReadOnlyList<FileChange> changes, string? work, string? undoOf)
    {
        var ordered = changes.OrderBy(Order).ToList();
        foreach (var c in ordered) Verify(c);

        var batch = history.Begin(tool, work, ordered, undoOf);
        var done = new List<(string File, string? Previous)>();
        try
        {
            foreach (var c in ordered)
            {
                if (c is { Kind: FileChange.Recipe, After: null }) trash.Put(batch.Id, c);
                foreach (var file in Files(c.RelPath))
                {
                    BeforeStep?.Invoke(file);
                    var previous = ReadOrNull(file);
                    done.Add((file, previous));
                    Put(file, c.After);
                }
            }
            foreach (var c in ordered)
                foreach (var file in Files(c.RelPath))
                    if (ReadOrNull(file) != c.After) throw new ToolError($"쓴 뒤 다시 읽은 내용이 다릅니다: {file}");
        }
        catch (Exception ex)
        {
            var failed = Rollback(done);
            foreach (var c in ordered.Where(c => c is { Kind: FileChange.Recipe, After: null })) trash.Remove(batch.Id, c.RelPath);
            if (failed.Count == 0)
            {
                batch.Status = BatchStatus.RolledBack;
                history.Save(batch);
                throw new ToolError($"반영에 실패해 전부 되돌렸습니다 — {ex.Message}");
            }
            throw new ToolError($"반영에 실패했고 되돌리지 못한 파일이 있습니다 — {ex.Message}\n{string.Join("\n", failed)}\n앱을 닫고 undo(batch: \"{batch.Id}\")를 다시 시도하세요.");
        }
        batch.Status = BatchStatus.Done;
        history.Save(batch);
        return batch.Id;
    }

    /// <summary>지금 내용이 이 변경이 전제한 내용인지. 앱이 읽는 사본이 저장소보다 새것이면 앱에서 고친 것이 아직 안 옮겨진 것이다.</summary>
    private void Verify(FileChange c)
    {
        var source = SourceOf(c.RelPath);
        var current = ReadOrNull(source);
        if (!Same(current, c.Before)) throw new ToolError($"{c.Id}가 그 사이에 바뀌었습니다({c.RelPath}). 다시 읽고 그 위에서 고쳐 주세요.");
        if (current == null) return;
        foreach (var output in Files(c.RelPath).Skip(1))
        {
            var copy = ReadOrNull(output);
            if (copy != null && !Same(copy, current) && File.GetLastWriteTimeUtc(output) > File.GetLastWriteTimeUtc(source))
                throw new ToolError($"앱이 읽는 사본이 저장소보다 새롭고 내용이 다릅니다: {output} — 앱에서 고친 것일 수 있어 덮어쓰지 않았습니다. 어느 쪽이 맞는지 확인해 주세요.");
        }
    }

    private List<string> Rollback(List<(string File, string? Previous)> done)
    {
        var failed = new List<string>();
        foreach (var (file, previous) in Enumerable.Reverse(done))
        {
            try { Put(file, previous); }
            catch (Exception ex) when (ex is ToolError or IOException or UnauthorizedAccessException) { failed.Add($"{file}: {ex.Message}"); }
        }
        return failed;
    }

    private void Put(string file, string? text)
    {
        if (text != null)
        {
            if (ReadOrNull(file) != text) gate.WriteText(file, text);
        }
        else if (File.Exists(file)) gate.Delete(file);
    }

    private string SourceOf(string relPath) => Path.Combine(paths.DataDir, relPath.Replace('/', Path.DirectorySeparatorChar));

    /// <summary>저장소 파일이 먼저, 그 다음 빌드 출력들.</summary>
    private List<string> Files(string relPath) =>
        paths.OutputDataDirs.Select(d => Path.Combine(d, relPath.Replace('/', Path.DirectorySeparatorChar))).Prepend(SourceOf(relPath)).ToList();

    private static int Order(FileChange c) => c.Kind switch
    {
        FileChange.Recipe => c.After == null ? 0 : 3,
        FileChange.Pools => 1,
        _ => 2,
    };

    private static string? ReadOrNull(string file) => File.Exists(file) ? File.ReadAllText(file) : null;

    private static bool Same(string? a, string? b) => a is null || b is null ? a is null && b is null : RecipeDoc.HashOf(a) == RecipeDoc.HashOf(b);
}
