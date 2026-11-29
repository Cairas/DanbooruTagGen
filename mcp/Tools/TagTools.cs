using System.ComponentModel;
using System.Globalization;
using DanbooruTagGen.Core.Generation;
using DanbooruTagGen.Core.Models;
using DanbooruTagGen.Mcp.Services;
using ModelContextProtocol.Server;

namespace DanbooruTagGen.Mcp.Tools;

[McpServerToolType]
public sealed class TagTools(Library library, McpPaths paths, Reply reply)
{
    [McpServerTool(Name = "tag_check", ReadOnly = true), Description("태그가 사전에 실제로 있는지 여러 개를 한 번에 확인(빈도·한국어 뜻·오탈자 후보). 태그를 쓰기 전에 반드시 부른다. 가중치·문장 묶음·implies도 그대로 넣는다.")]
    public string TagCheck(string[] tags)
    {
        if (tags.Length == 0) throw new ToolError("확인할 태그를 주세요.");
        var advisor = new TagAdvisor(library.Tags);
        var missing = new List<string>();
        var lines = new List<string>();
        foreach (var raw in tags)
        {
            var parts = advisor.Judge(raw).Select(v =>
            {
                if (v.State == TagState.Unknown) missing.Add(v.Fragment.Key);
                return Describe(advisor, v, single: TagKey.Split(raw).Count == 1);
            });
            lines.Add($"{raw}: {string.Join(" · ", parts)}");
        }
        var head = missing.Count == 0 ? "모두 있음(자연어·표식 제외)" : $"없음 {missing.Count}개: {string.Join(", ", missing)}";
        return reply.Build("tag_check", head + "\n" + string.Join("\n", lines), detail: true);
    }

    [McpServerTool(Name = "tag_search", ReadOnly = true), Description("태그 찾기. 한국어나 영어로 이름·별칭·설명을 검색한다.")]
    public string TagSearch(string query, int limit = 20, [Description("true 성인만, false 일반만")] bool? nsfw = null)
    {
        var found = library.Tags.SearchRanked(query, int.MaxValue).Concat(library.Tags.SearchTheme(query)).Distinct()
            .Where(t => nsfw is null || t.IsNsfw == nsfw).Take(limit).ToList();
        return reply.Build("tag_search", found.Count == 0 ? $"'{query}'에 맞는 태그가 없습니다." : string.Join("\n", found.Select(Line)));
    }

    [McpServerTool(Name = "tag_suggest", ReadOnly = true), Description("없는 태그 대신 쓸 비슷한 실존 태그(오탈자·별칭·낱말 겹침).")]
    public string TagSuggest(string[] tags, int limit = 5)
    {
        if (tags.Length == 0) throw new ToolError("태그를 주세요.");
        var advisor = new TagAdvisor(library.Tags);
        return reply.Build("tag_suggest", string.Join("\n", tags.Select(t =>
        {
            var s = advisor.Suggest(t, limit);
            return $"{t}: {(s.Count == 0 ? "비슷한 태그 없음" : string.Join(", ", s))}";
        })));
    }

    [McpServerTool(Name = "tag_pair", ReadOnly = true), Description("태그들을 한 줄에 같이 쓰면 모순인지, 어느 규칙 때문인지.")]
    public string TagPair(string[] tags)
    {
        if (tags.Length < 2) throw new ToolError("태그를 두 개 이상 주세요.");
        var hits = library.Get().Conflicts.Detect(tags);
        if (hits.Count == 0) return reply.Build("tag_pair", "모순 없음");
        var lines = hits.SelectMany(h => ConflictRuleSource.FindLines(paths.ConflictsFile, [h.Label])
            .Where(l => h.Tags.All(t => l.Text.Contains(t, StringComparison.OrdinalIgnoreCase)))
            .Select(l => $"{l.Line}번째 줄: {TextCut.Cut(l.Text, 160)}").DefaultIfEmpty("규칙 줄을 찾지 못함")
            .Prepend($"모순 '{h.Label}': {string.Join(" ↔ ", h.Tags)}"));
        return reply.Build("tag_pair", string.Join("\n", lines));
    }

    private static string Describe(TagAdvisor advisor, TagVerdict v, bool single)
    {
        var name = single ? "" : v.Fragment.Key + " ";
        return v.State switch
        {
            TagState.Known => $"{name}있음 {Info(v.Tag!)}",
            TagState.SpacedTag => $"띄어쓴 태그 — {v.Tag!.Name}로 쓰세요 {Info(v.Tag)}",
            TagState.Phrase => single ? "자연어(태그 아님)" : $"자연어 '{TextCut.Cut(v.Fragment.Text, 40)}'",
            TagState.Marker => $"{name}표식(출력 안 됨)",
            _ => $"{name}없음{(advisor.Suggest(v.Fragment.Key, 4) is { Count: > 0 } s ? " — 혹시 " + string.Join(", ", s) : "")}",
        };
    }

    private static string Info(Tag t) =>
        t.PostCount.ToString("N0", CultureInfo.InvariantCulture) + (t.PostCount < TagAdvisor.LowCount ? " ⚠저빈도" : "")
        + (Korean(t) is { Length: > 0 } k ? $" ({k})" : "");

    private static string Line(Tag t) => $"{t.Name}  {Info(t)}{(t.IsNsfw ? " 🔞" : "")}{(t.Description.Length > 0 ? " — " + t.Description : "")}";

    private static string Korean(Tag t) => string.Join(", ", t.Aliases.Where(a => a.Any(c => c is >= '가' and <= '힣')).Take(3));
}
