using System.Diagnostics;
using System.Text.RegularExpressions;

namespace DanbooruTagGen.Mcp.Tests;

/// <summary>"MCP를 어떻게 쓰든 git이 달라지지 않는다"를 실제 git으로 확인한다.</summary>
public class TraceTests
{
    private static string Git(string dir, params string[] args)
    {
        var info = new ProcessStartInfo("git") { WorkingDirectory = dir, RedirectStandardOutput = true, RedirectStandardError = true, CreateNoWindow = true };
        foreach (var a in args) info.ArgumentList.Add(a);
        using var p = Process.Start(info)!;
        var text = p.StandardOutput.ReadToEnd();
        var error = p.StandardError.ReadToEnd();
        p.WaitForExit();
        return p.ExitCode == 0 ? text : throw new InvalidOperationException(error);
    }

    private static string RepoFile(string name)
    {
        for (var d = new DirectoryInfo(AppContext.BaseDirectory); d != null; d = d.Parent)
            if (File.Exists(Path.Combine(d.FullName, "DanbooruTagGen.slnx"))) return Path.Combine(d.FullName, name);
        throw new InvalidOperationException("저장소를 찾을 수 없음");
    }

    private static string TokenOf(string text) => Regex.Match(text, "확인 번호: ([0-9a-f]+)").Groups[1].Value;

    [Fact]
    public void AllWriteTools_LeaveGitClean()
    {
        using var t = new TestRepo();
        File.Copy(RepoFile(".gitignore"), Path.Combine(t.Repo, ".gitignore"));
        Git(t.Repo, "init", "-q");
        Git(t.Repo, "-c", "core.autocrlf=false", "add", "-A");
        Git(t.Repo, "-c", "user.name=t", "-c", "user.email=t@t", "commit", "-q", "-m", "x");
        var tracked = Git(t.Repo, "ls-files");
        Assert.Contains("data/requires.csv", tracked);
        Assert.DoesNotContain("presets", tracked);
        Assert.DoesNotContain("conflicts.csv", tracked);

        var used = new HashSet<string>();
        using var c = new StdioClient(t);
        string Call(string tool, object args)
        {
            used.Add(tool);
            var (isError, text) = c.Call(tool, args);
            Assert.False(isError, $"{tool}: {text}");
            return text;
        }

        Call("work_start", new { title = "흔적 시험" });
        Call("work_update", new { agreed = new[] { "하나" } });
        var rule = Regex.Match(Call("rule_add", new { title = "시험 룰", stage = "design", text = "본문", reason = "이유" }), @"rule-[0-9a-f-]+").Value;
        Call("rule_edit", new { id = rule, reason = "이유", text = "고친 본문" });
        Call("rule_archive", new { id = rule, reason = "이유" });
        Call("rule_restore", new { id = rule });
        Call("proposal_add", new { file = "requires.csv", change = "x", reason = "y" });
        var draft = Call("draft_new", new { name = "새 것", category = "야외", slots = new object[] { new { type = "fixed", label = "기본", tags = new[] { "1girl", "smile" } } } }).Split('\n')[0].Split(' ')[1];
        Call("draft_edit", new { draft, ops = new object[] { new { op = "pool_new", name = "[축] 소품", tags = new[] { "umbrella", "book" } }, new { op = "pool_add", poolId = "장소", tags = new[] { "bench" } } } });
        Call("draft_check", new { draft });
        Call("draft_sample", new { draft });
        Call("draft_commit", new { draft, approval = "그래" });
        var other = Call("draft_from", new { id = "n1" }).Split('\n')[0].Split(' ')[1];
        Call("draft_discard", new { draft = other });
        Call("delete_apply", new { token = TokenOf(Call("delete_preview", new { recipeIds = new[] { "n2" } })), recipeIds = new[] { "n2" } });
        Call("restore", new { id = "n2" });
        Call("undo", new { });
        var edits = new object[] { new { op = "add", text = "표정|smile,smirk" } };
        Call("conflict_edit", new { edits, token = TokenOf(Call("conflict_edit", new { edits })) });
        var op = new { op = "replace_tag", from = "walking", to = "reading" };
        Call("bulk_apply", new { op, token = TokenOf(Call("bulk_preview", new { op, includePools = true })), includePools = true });
        Call("recipe_get", new { ids = new[] { "n1", "n3" } });
        Call("check", new { ids = new[] { "n1" } });
        Call("sample", new { id = "n1", lines = 100 });
        Call("work_close", new { result = "끝" });

        Assert.Equal("", Git(t.Repo, "-c", "core.autocrlf=false", "status", "--porcelain", "--untracked-files=all"));
        // 쓰는 도구를 새로 만들고 이 시험에 안 넣는 일을 막는다.
        var writers = typeof(Services.McpPaths).Assembly.GetTypes().SelectMany(x => x.GetMethods())
            .Select(m => (ModelContextProtocol.Server.McpServerToolAttribute?)Attribute.GetCustomAttribute(m, typeof(ModelContextProtocol.Server.McpServerToolAttribute)))
            .Where(a => a is { ReadOnly: false }).Select(a => a!.Name!).ToHashSet();
        Assert.Empty(writers.Except(used));
    }

    [Fact]
    public void NoDirectFileWrites()
    {
        var bad = new Regex(@"\b(File\.(Write|Append|Move|Delete|Copy|Replace|Create|OpenWrite|SetAttributes)|Directory\.(Delete|Move)|Process\.Start|StreamWriter|FileMode\.(Create|Append|Truncate|OpenOrCreate)|SaveAtomic|\w+Store\.Save|JsonStore\.LoadOrDefault|RecipeLibraryStore\.Load\(|HookStore\.Load|PoolStore\.Load\()");
        var hits = Directory.EnumerateFiles(RepoFile("mcp"), "*.cs", SearchOption.AllDirectories)
            .Where(f => !f.Contains(Path.DirectorySeparatorChar + "obj" + Path.DirectorySeparatorChar) && !f.Contains(Path.DirectorySeparatorChar + "bin" + Path.DirectorySeparatorChar))
            .Where(f => Path.GetFileName(f) != "WriteGate.cs")
            .SelectMany(f => File.ReadAllLines(f).Select((l, i) => (File: Path.GetFileName(f), Line: i + 1, Text: l)))
            .Where(l => !l.Text.TrimStart().StartsWith("//") && bad.IsMatch(l.Text))
            .Select(l => $"{l.File}:{l.Line} {l.Text.Trim()}").ToList();
        Assert.Empty(hits);
    }

    [Fact]
    public void SolutionAndApp_DoNotReferenceServer()
    {
        Assert.DoesNotContain("Mcp", File.ReadAllText(RepoFile("DanbooruTagGen.slnx")));
        Assert.DoesNotContain("tools", File.ReadAllText(RepoFile(Path.Combine("mcp", "DanbooruTagGen.Mcp.csproj"))).Replace("tools/는", ""));
    }
}
