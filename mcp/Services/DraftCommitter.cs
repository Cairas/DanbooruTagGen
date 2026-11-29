namespace DanbooruTagGen.Mcp.Services;

/// <summary>초안을 반영한다: 조건 확인 → 초안을 뜬 뒤 바뀌지 않았는지 대조 → 파일 변경으로 바꿔 <see cref="Publisher"/>에 넘긴다.</summary>
public sealed class DraftCommitter(McpPaths paths, Library library, DraftStore drafts, DraftGate ready, Publisher publisher, WorkLog work)
{
    /// <summary>반환: 배치 id.</summary>
    public string Commit(string draftId, string? approval)
    {
        var draft = drafts.Get(draftId);
        if (draft.IsNew && string.IsNullOrWhiteSpace(approval))
            throw new ToolError("새 레시피는 approval에 사용자가 만들라고 한 말을 그대로 적어야 합니다.");
        ready.RequireReady(draft);

        var changes = new List<FileChange>();
        if (RecipeChange(draft) is { } recipe) changes.Add(recipe);
        if (PoolsChange(draft) is { } pools) changes.Add(pools);
        var batch = publisher.Apply("draft_commit", changes, work.Current?.Id);

        drafts.Archive(draftId);
        foreach (var id in draft.PoolChanges.Select(p => p.Id).Prepend(draft.TargetId)) work.Touch(id);
        if (!string.IsNullOrWhiteSpace(approval) && work.Current != null) work.Update(new WorkUpdate { Quote = $"(반영 승인) {approval.Trim()}" });
        return batch;
    }

    private FileChange? RecipeChange(Draft draft)
    {
        var entry = library.Get().Recipes.FirstOrDefault(r => r.Recipe.Id == draft.TargetId);
        if (draft.IsNew)
        {
            var rel = $"presets/recipes/{draft.TargetId}.json";
            if (entry?.Path != null || File.Exists(Path.Combine(paths.RecipesDir, draft.TargetId + ".json")))
                throw new ToolError($"{draft.TargetId}가 이미 있습니다. draft_new로 다시 만들어 주세요.");
            return new FileChange(FileChange.Recipe, draft.TargetId, rel, null, draft.DocText);
        }
        if (entry?.Path is null) throw new ToolError($"{draft.TargetId}가 프리셋에 없습니다. 그 사이에 지워졌습니다.");
        var current = File.ReadAllText(entry.Path);
        if (RecipeDoc.HashOf(current) != draft.BaseHash)
        {
            var diff = draft.BaseText is null ? [] : RecipeDiff.Slots(RecipeDoc.Load(draft.BaseText).ToRecipe(), RecipeDoc.Load(current).ToRecipe(), library.Get().Pools);
            throw new ToolError($"초안을 뜬 뒤 {draft.TargetId}가 바뀌었습니다(앱이나 다른 세션). 새로 떠서 다시 고쳐 주세요. 그 사이 바뀐 것:\n"
                                + (diff.Count == 0 ? "  슬롯 밖의 값" : string.Join("\n", diff.Select(l => "  " + l))));
        }
        if (RecipeDoc.HashOf(draft.DocText) == draft.BaseHash) return null;
        return new FileChange(FileChange.Recipe, draft.TargetId, Path.GetRelativePath(paths.DataDir, entry.Path).Replace('\\', '/'), current, draft.DocText);
    }

    private FileChange? PoolsChange(Draft draft)
    {
        if (draft.PoolChanges.Count == 0) return null;
        var current = File.ReadAllText(paths.PoolsFile);
        var doc = PoolsDoc.Load(current);
        foreach (var change in draft.PoolChanges)
        {
            if (change.BaseHash is null) doc.Add(change.Node);
            else if (doc.Pool(change.Id) is not { } node || PoolsDoc.HashOf(node) != change.BaseHash)
                throw new ToolError($"초안을 뜬 뒤 풀 {change.Pool.Name}({change.Id})이 바뀌었습니다. 새로 떠서 다시 고쳐 주세요.");
            else doc.Replace(change.Id, change.Node);
        }
        var after = doc.ToText();
        return RecipeDoc.HashOf(after) == RecipeDoc.HashOf(current) ? null : new FileChange(FileChange.Pools, "pools.json", FileChange.PoolsPath, current, after);
    }
}
