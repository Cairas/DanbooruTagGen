using System.Globalization;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace DanbooruTagGen.Mcp.Services;

public enum WorkStage { 상의 = 1, 피치, 승인, 초안, 샘플, 반영 }

public sealed record Rejection(string What, string Why);
public sealed record Quote(DateTime At, string Text);

/// <summary>컨셉 작업 하나의 기록. 대화가 압축돼도 이 파일이 남는다.</summary>
public sealed class WorkItem
{
    public string Id { get; set; } = "";
    public string Title { get; set; } = "";
    public WorkStage Stage { get; set; } = WorkStage.상의;
    public string Goal { get; set; } = "";
    public List<string> Agreed { get; set; } = [];
    public List<Rejection> Rejected { get; set; } = [];
    public List<string> Open { get; set; } = [];
    public string Next { get; set; } = "";
    public List<string> Touched { get; set; } = [];
    public List<Quote> UserQuotes { get; set; } = [];
    public DateTime CreatedAt { get; set; }
    public DateTime UpdatedAt { get; set; }
    public DateTime? ClosedAt { get; set; }
    public string Result { get; set; } = "";
}

/// <summary>작업 기록에 더할 것. 목록은 덧붙고(중복 제외), 나머지는 값이 있을 때만 바뀐다.</summary>
public sealed class WorkUpdate
{
    public WorkStage? Stage { get; init; }
    public string? Goal { get; init; }
    public IReadOnlyList<string> Agreed { get; init; } = [];
    public IReadOnlyList<Rejection> Rejected { get; init; } = [];
    public IReadOnlyList<string> Open { get; init; } = [];
    public IReadOnlyList<string> Resolved { get; init; } = [];
    public string? Next { get; init; }
    public string? Quote { get; init; }
}

/// <summary>작업 기록(work/{id}.json)과 도구 결과 꼬리말.
/// <para>"지금 작업"은 세션(프로세스)마다 따로다. 세션이 아직 고르지 않았으면 마지막으로 갱신된 열린 작업을 쓴다 —
/// 압축이나 재시작 뒤에 이어 가기 위해서다.</para></summary>
public sealed class WorkLog(McpPaths paths, WriteGate gate) : IFooter
{
    public const int BriefLimit = 1500;
    private static readonly JsonSerializerOptions Json = new()
    {
        WriteIndented = true,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
        Converters = { new JsonStringEnumConverter() },
    };
    private string? _currentId;

    public WorkItem? Current => _currentId != null
        ? Load(_currentId) is { ClosedAt: null } w ? w : null
        : List(includeClosed: false).FirstOrDefault();

    /// <summary>최근에 갱신된 순.</summary>
    public IReadOnlyList<WorkItem> List(bool includeClosed)
    {
        var dir = paths.Sub("work");
        if (!Directory.Exists(dir)) return [];
        return Directory.EnumerateFiles(dir, "*.json").Select(f => Load(Path.GetFileNameWithoutExtension(f))).OfType<WorkItem>()
            .Where(w => includeClosed || w.ClosedAt == null)
            .OrderByDescending(w => w.UpdatedAt).ThenByDescending(w => w.Id, StringComparer.Ordinal).ToList();
    }

    public WorkItem Start(string title, string? goal)
    {
        if (string.IsNullOrWhiteSpace(title)) throw new ToolError("작업 제목이 비었습니다.");
        var now = DateTime.Now;
        var item = new WorkItem
        {
            Id = now.ToString("yyyyMMdd-HHmmss", CultureInfo.InvariantCulture) + "-" + Guid.NewGuid().ToString("N")[..4],
            Title = title.Trim(), Goal = goal?.Trim() ?? "", CreatedAt = now, UpdatedAt = now,
        };
        Save(item);
        _currentId = item.Id;
        return item;
    }

    public WorkItem Resume(string id)
    {
        var item = Load(id) ?? throw new ToolError($"작업 '{id}'가 없습니다. work_list로 확인하세요.");
        if (item.ClosedAt != null)
        {
            item.ClosedAt = null;
            item.Result = "";
            Save(item);
        }
        _currentId = item.Id;
        return item;
    }

    public WorkItem Update(WorkUpdate u) => Change(w =>
    {
        if (u.Stage is { } stage) w.Stage = stage;
        if (u.Goal is { } goal) w.Goal = goal;
        if (u.Next is { } next) w.Next = next;
        AddNew(w.Agreed, u.Agreed);
        AddNew(w.Rejected, u.Rejected);
        AddNew(w.Open, u.Open);
        foreach (var r in u.Resolved)
            if (!w.Open.Remove(r)) throw new ToolError($"열린 질문에 '{r}'가 없습니다. 적힌 그대로 주세요: {string.Join(" / ", w.Open)}");
        if (!string.IsNullOrWhiteSpace(u.Quote)) w.UserQuotes.Add(new Quote(DateTime.Now, u.Quote.Trim()));
    });

    public WorkItem Close(string result) => Change(w =>
    {
        w.ClosedAt = DateTime.Now;
        w.Result = result;
    });

    /// <summary>이 작업이 건드린 레시피·풀 id를 적는다. 진행 중인 작업이 없으면 아무것도 안 한다.</summary>
    public void Touch(string id)
    {
        if (Current is null) return;
        Change(w => AddNew(w.Touched, [id]));
    }

    public string Line(string tool) => Current is not { } w
        ? "작업 없음 — 컨셉 작업이면 work_start"
        : $"작업: {w.Title} · 단계 {(int)w.Stage}/6 {w.Stage} · 다음: {(w.Next.Length == 0 ? "미정" : w.Next)} · 룰: {RuleFor(w.Stage)}";

    public static string RuleFor(WorkStage stage) => stage switch
    {
        WorkStage.초안 => "format",
        WorkStage.샘플 => "verify",
        WorkStage.반영 => "safety",
        _ => "talk",
    };

    /// <summary>세션 시작·압축 뒤에 넣어 줄 요약. 최근 것부터 자리만큼 담고, 못 담은 수를 적는다.</summary>
    public string Brief() => Current is { } w ? Describe(w) : "";

    public static string Describe(WorkItem w)
    {
        var sb = new StringBuilder();
        sb.Append($"[진행 중인 작업] {TextCut.Cut(w.Title, 60)} · 단계 {(int)w.Stage}/6 {w.Stage} (id {w.Id})\n");
        if (w.Goal.Length > 0) sb.Append($"목표: {TextCut.Cut(w.Goal, 100)}\n");
        Section(sb, "합의", w.Agreed, 420, 10);
        Section(sb, "기각", w.Rejected.Select(r => $"{r.What} — {r.Why}").ToList(), 220, 4);
        Section(sb, "열린 질문", w.Open, 200, 4);
        Section(sb, "사용자 말", w.UserQuotes.Select(q => q.Text).ToList(), 180, 3);
        Section(sb, "건드린 것", w.Touched, 80, 5);
        sb.Append($"다음: {(w.Next.Length == 0 ? "미정" : TextCut.Cut(w.Next, 120))}\n");
        sb.Append("자세한 것은 status와 work_list.");
        return TextCut.Cut(sb.ToString(), BriefLimit);
    }

    private static void Section(StringBuilder sb, string title, IReadOnlyList<string> items, int budget, int max)
    {
        if (items.Count == 0) return;
        var picked = new List<string>();
        foreach (var item in items.Reverse())
        {
            var line = TextCut.Cut(item.ReplaceLineEndings(" "), Math.Min(budget, 120));
            if (picked.Count >= max || picked.Count > 0 && picked.Sum(p => p.Length) + line.Length > budget) break;
            picked.Insert(0, line);
        }
        int left = items.Count - picked.Count;
        sb.Append(title).Append(left > 0 ? $" (앞에 {left}개 더)" : "").Append(":\n");
        foreach (var p in picked) sb.Append("- ").Append(p).Append('\n');
    }

    private static void AddNew<T>(List<T> list, IEnumerable<T> items)
    {
        foreach (var i in items)
            if (!list.Contains(i)) list.Add(i);
    }

    /// <summary>잠근 뒤 파일을 다시 읽어 고친다 — 다른 세션이 같은 작업에 적은 것을 덮지 않게.</summary>
    private WorkItem Change(Action<WorkItem> edit)
    {
        var id = Current?.Id ?? throw new ToolError("진행 중인 작업이 없습니다. work_start로 먼저 여세요.");
        using (gate.Lock())
        {
            var item = Load(id) ?? throw new ToolError($"작업 '{id}' 파일을 읽을 수 없습니다.");
            edit(item);
            item.UpdatedAt = DateTime.Now;
            Save(item);
            _currentId = id;
            return item;
        }
    }

    private void Save(WorkItem item) => gate.WriteText(FileOf(item.Id), JsonSerializer.Serialize(item, Json));

    private WorkItem? Load(string id)
    {
        if (id.Length == 0 || id.Any(c => !char.IsAsciiLetterOrDigit(c) && c != '-')) return null;
        try { return File.Exists(FileOf(id)) ? JsonSerializer.Deserialize<WorkItem>(File.ReadAllText(FileOf(id)), Json) : null; }
        catch (Exception ex) when (ex is JsonException or IOException or UnauthorizedAccessException) { return null; }
    }

    private string FileOf(string id) => Path.Combine(paths.Sub("work"), id + ".json");
}
