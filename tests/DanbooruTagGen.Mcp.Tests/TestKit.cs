using DanbooruTagGen.Mcp.Services;

namespace DanbooruTagGen.Mcp.Tests;

/// <summary>서버와 같은 방식으로 엮은 서비스 한 벌(프로세스 하나에 해당).</summary>
public sealed class TestKit
{
    public TestKit(TestRepo t)
    {
        Gate = new WriteGate(t.Paths);
        Lib = new Library(t.Paths);
        Work = new WorkLog(t.Paths, Gate);
        Drafts = new DraftStore(t.Paths, Gate, Lib);
        Editor = new DraftEditor(Lib, Drafts, Gate);
        Checks = new CheckRunner(Lib);
        Ready = new DraftGate(Lib, Checks);
        History = new HistoryLog(t.Paths, Gate);
        Trash = new Trash(t.Paths, Gate);
        Publisher = new Publisher(t.Paths, Gate, History, Trash);
        Committer = new DraftCommitter(t.Paths, Lib, Drafts, Ready, Publisher, Work);
    }

    public WriteGate Gate { get; }
    public Library Lib { get; }
    public WorkLog Work { get; }
    public DraftStore Drafts { get; }
    public DraftEditor Editor { get; }
    public CheckRunner Checks { get; }
    public DraftGate Ready { get; }
    public HistoryLog History { get; }
    public Trash Trash { get; }
    public Publisher Publisher { get; }
    public DraftCommitter Committer { get; }

    public static DraftOp AddTags(params string[] tags) => new() { Op = "add_tags", Slot = 0, Tags = tags };

    /// <summary>초안을 떠서 고치고 점검·샘플을 마친 상태로 만든다.</summary>
    public Draft Prepared(string id, params DraftOp[] ops)
    {
        var d = Drafts.From(Lib.Find(id));
        Editor.Apply(d.Id, ops, []);
        return MarkReady(d.Id);
    }

    public Draft MarkReady(string draftId)
    {
        Drafts.Update(draftId, x => x.CheckedHash = x.SampledHash = x.ContentHash);
        return Drafts.Get(draftId);
    }
}
