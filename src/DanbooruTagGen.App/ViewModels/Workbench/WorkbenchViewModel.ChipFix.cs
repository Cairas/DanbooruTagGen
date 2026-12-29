using DanbooruTagGen.App.Services;
using DanbooruTagGen.App.ViewModels.Fixing;
using DanbooruTagGen.App.Views.Fixing;
using DanbooruTagGen.Core.Fixing;
using DanbooruTagGen.Core.Models;
using DanbooruTagGen.Core.Workbench;
using DanbooruTagGen.Core.Workbench.Reading;
using DanbooruTagGen.Core.Workbench.Writing;

namespace DanbooruTagGen.App.ViewModels.Workbench;

/// <summary>넣은 뒤 카드 · 축 · 고정 줄 안의 문장을 그 자리에서 고친다(칩 메뉴 [고치기…], 설계 2026-12-22). 세기 · 자주도는 그대로,
/// 되돌리기 한 번. 사람이 고친 문장으로 표시해 다시 분석해도 덮지 않는다.</summary>
public sealed partial class WorkbenchViewModel
{
    /// <summary>칩 문장의 고치기 줄이 맡기는 일: 다시 받기는 그림이 이어진 카드일 때 첫 창의 방식대로(설계 2026-12-25) — JoyCaption만이면 원본이 있을 때
    /// JoyCaption이 다시 보고, 아니면 읽은 내용이 있을 때 글 모델이(그림도 보기면 그 그림도 함께). 말로 고치기는 그 자리의 맥락으로.
    /// 생김새는 그림이 이어진 카드의 문장에서만 뺀다(사람이 쓴 전제 · 축 문장은 일부러 쓴 것일 수 있다).</summary>
    /// 두 모델을 받아 두었으면 창의 "다시 받을 모델" 칸으로 고른다(<see cref="ChipRetryChoice"/>, 2026-12-29 AF) — 고르지 않으면 첫 창의 방식대로.</summary>
    private sealed class ChipFixHost(WorkbenchViewModel owner, FixSession session, WriterTarget target, string request, int maxWords,
        PageNote? page, bool linked, bool story, string premise, RewriteWay way, string? imageId, bool hasFile, PartsNow? now = null) : IBatchFixHost, IRetryModelHost
    {
        /// <summary>글 모델로 받을 때의 방식 — 첫 창이 JoyCaption만이면 그림도 보기 설정대로.</summary>
        private readonly RewriteWay _writerWay = way == RewriteWay.Direct ? owner.QwenWay : way;

        public RetryModel Model { get; set; } = way == RewriteWay.Direct ? RetryModel.Caption : RetryModel.Writer;

        public bool Direct => way == RewriteWay.Direct;

        public bool Seen => _writerWay == RewriteWay.Seen;

        public string NameOf(RetryModel model) => model == RetryModel.Caption ? CaptionName : owner._llm.Writer.Name;

        public bool CanRetry(FixRowViewModel row) => CanRetryWith(row, Model);

        /// <summary>JoyCaption: 그림이 이어진 카드이고 원본이 있다. 글 모델: 읽은 내용이 있다.</summary>
        public bool CanRetryWith(FixRowViewModel row, RetryModel model) => model switch
        {
            RetryModel.Caption => linked && hasFile && imageId is not null,
            RetryModel.Writer => page is not null,
            _ => CanRetryWith(row, RetryModel.Caption) || CanRetryWith(row, RetryModel.Writer),
        };

        public bool CanRefine(FixRowViewModel row) => true;

        public Task<FixReply> RetryAsync(FixRowViewModel row, CancellationToken ct) =>
            RetryWithAsync(row, Model == RetryModel.Caption ? RetryModel.Caption : RetryModel.Writer, ct);

        public Task<FixReply> RetryWithAsync(FixRowViewModel row, RetryModel model, CancellationToken ct)
        {
            if (model == RetryModel.Caption)
                return linked && hasFile && imageId is not null ? owner.DirectRetryAsync(session, imageId, row.En, ct)
                    : Task.FromResult(FixReply.Failed("이 문장은 이어진 원본 그림이 없어 다시 받을 수 없습니다 — 말로 고치거나 손으로 고치세요."));
            if (page is null) return Task.FromResult(FixReply.Failed("이 문장은 읽은 그림이 없어 다시 받을 수 없습니다 — 말로 고치거나 손으로 고치세요."));
            // 글 모델로 받은 줄은 처음 분석처럼 고른 종류를 앱이 고친다(설계 2026-12-26 F)
            return _writerWay == RewriteWay.Seen ? owner.SeenRetryAsync(session, page, story, premise, row.En, ct, mend: true)
                : RetryLineAsync(session, owner.Reader, page, story, premise, row.En, ct, mend: true);
        }

        public Task<FixReply> KoreanOfAsync(string en, CancellationToken ct) => owner.KoreanOf(session, en, ct);

        public Task<FixReply> RefineAsync(FixRowViewModel row, string instruction, CancellationToken ct) =>
            owner.RefineLineAsync(session, target, row, instruction, request, stripLooks: linked, maxWords, ct, now);

        public PreparedFix PrepareRefine(FixRowViewModel row, string instruction) =>
            owner.PrepareRefineLine(target, row, instruction, request, stripLooks: linked, maxWords, now);

        public Task<FixReply> KoreanAsync(FixRowViewModel row, CancellationToken ct) => owner.KoreanOf(session, row.En, ct);
    }

    internal FixSession ChipSession() => new(_llm, () => System.Windows.Application.Current?.Windows.OfType<FixDialog>().FirstOrDefault() ?? OwnerWindow, "문장 고치기");

    /// <summary>칩 메뉴 [고치기…]: 작은 창에서 고치고 [넣기]면 그 자리에. 분석이 도는 동안에는 열지 않는다(그 분석이 같은 자리를 바꿀 수 있다).</summary>
    internal async Task FixChipAsync(ChipViewModel chip)
    {
        if (IsAnalyzing) { StatusText = AlreadyAnalyzing; return; }
        await using var session = ChipSession();
        if (ChipFixRow(chip, session) is not { } row)
        {
            StatusText = "이 문장은 고치기 도구로 고칠 수 없습니다 — [원문 고치기…]를 쓰세요.";
            return;
        }
        var retry = ChipRetryChoice(row);
        var where = WhereOf(chip.Location!.Value);
        var note = $"{where} · 세기 {chip.StrengthText}는 그대로 둡니다." + (row.CanRetry ? ""
            : CurrentRewriteWay == RewriteWay.Direct ? " 이어진 원본 그림이 없어 [다시 받기]는 없습니다." : " 이어진 그림의 읽은 내용이 없어 [다시 받기]는 없습니다.");
        if (FixDialog.Ask(OwnerWindow, "문장 고치기", row, "넣기", session, note, retry: retry) is not { } picked || _closed) return;
        ApplyChipFix(chip, picked);
    }

    /// <summary>칩 [고치기…]의 "다시 받을 모델" 칸(2026-12-29 AF): 두 모델을 받아 두었고 그 문장을 두 모델로 다 받을 수 있을 때만(아니면 null — 첫 창의 방식대로).
    /// 고르기는 글 모델 · JoyCaption 둘(한 문장이라 둘 다는 없다), 처음 값은 기억한 것(둘 다였으면 글 모델). 고르면 기억한다(확인 창과 같은 값).</summary>
    internal RetryChoice? ChipRetryChoice(FixRowViewModel row)
    {
        if (row.Host is not ChipFixHost host || !RetryModelsReady || !host.CanRetryWith(row, RetryModel.Writer) || !host.CanRetryWith(row, RetryModel.Caption)) return null;
        var first = FirstRetryModel(_llm.RetryModel, host.Direct);
        if (first == RetryModel.Both) first = RetryModel.Writer;
        host.Model = first;
        row.Refresh();
        return new RetryChoice(
            [
                new(RetryModel.Writer, _llm.Writer.Name, host.Seen ? "읽은 내용과 그림으로" : "읽은 내용으로"),
                new(RetryModel.Caption, CaptionName, "원본 그림을 다시 봄"),
            ],
            first,
            model =>
            {
                host.Model = model;
                _llm.RetryModel = Remembered(model);
            });
    }

    /// <summary>칩 문장의 고치기 줄(세기를 뺀 본문에서 시작). 고칠 수 없는 칩이면 null.</summary>
    internal FixRowViewModel? ChipFixRow(ChipViewModel chip, FixSession session) =>
        chip.CanFix && chip.Location is { } at ? FixRowAt(chip.Raw, at, session) : null;

    /// <summary>그 자리 문장 <paramref name="raw"/>의 고치기 줄(세기를 뺀 본문에서 시작). 문장이 아니거나 자리가 없으면 null.
    /// <paramref name="now"/>: 여러 줄을 만들 때 한 번 잡아 둔 값([모두에 요청] — 말로 고치기의 컨셉 바탕이 줄마다 그림을 다시 훑지 않게).</summary>
    internal FixRowViewModel? FixRowAt(string raw, TagLocation at, FixSession session, PartsNow? now = null)
    {
        if (SentenceStrength.TextOf(raw) is not { } text) return null;
        if (at.SlotIndex < 0 || at.SlotIndex >= Document.Recipe.Slots.Count) return null;
        var slot = Document.Recipe.Slots[at.SlotIndex];
        var card = slot is AlternativeSlot alt && at.GroupIndex >= 0 && at.GroupIndex < alt.Groups.Count ? alt.Groups[at.GroupIndex] : null;
        WriterTarget target = card is not null ? new WriteToCard(card)
            : slot switch
            {
                RandomPoolSlot { Label: SentenceAssembler.PremiseLabel } => new WriteToPremise(),
                RandomPoolSlot axis => new WriteToAxis(axis),
                _ => new WriteToPremise(),
            };
        var link = card is null ? null : LinkOf(card);
        bool story = Document.Meta.ImagesKind == ImagesKind.Story;
        // 그림에 이어진 카드의 문장은 분석이 쓴 장면 문장 — 고른 길이(설계 2026-12-27 N)의 같은 꼴로 고친다
        var size = _llm.SceneLength;
        var (request, maxWords) = target switch
        {
            WriteToCard when link is not null => (ReadingPrompts.SceneRequest(story, size), size.MostWords()),
            WriteToCard => ("one sentence describing this scene", WriterFilter.MaxWords),
            WriteToAxis => ("one short sentence for this variation axis that fits any scene", WriterFilter.MaxWords),
            _ => ("the premise of the concept, one sentence", PremiseMostWords),
        };
        var image = link is null ? null : Document.Meta.Images.FirstOrDefault(i => i.Id == link.ImageId);
        PageNote? page = image?.Reading is { Scene.Length: > 0 } reading ? new PageNote(image.Id, image.DisplayName, reading) : null;
        bool hasFile = image?.SourcePath is { } path && System.IO.File.Exists(path);
        var host = new ChipFixHost(this, session, target, request, maxWords, page, link is not null, story, CurrentPremise(), CurrentRewriteWay, image?.Id, hasFile, now);
        var ko = Document.Meta.AutoSentences.FirstOrDefault(a => a.Text == raw)?.Ko ?? "";
        return new FixRowViewModel(new FixVersion(text, ko, FixSource.First), host, _main.FixInstructions, raw);
    }

    /// <summary>고친 문장을 그 칩 자리에 넣는다: 본문만 바꾸고 세기 · 자주도는 그대로, 사람이 고친 것으로 표시, 되돌리기 한 번. 넣었으면 true.</summary>
    internal bool ApplyChipFix(ChipViewModel chip, FixVersion picked) =>
        chip.Location is { } at && ApplyFixAt(chip.Raw, at, picked, chip.Column, "문장 고치기");

    /// <summary>고친 문장을 그 자리 문장 <paramref name="raw"/>에 넣는다(<see cref="ApplyChipFix"/>와 같다). <paramref name="column"/>이 있으면 넣은 칩을 고른다.
    /// <paramref name="what"/>은 되돌리기 기록의 이름. 넣지 않았으면 false — 까닭은 <see cref="StatusText"/>에.
    /// <paramref name="commit"/>이 false면 기록 · 상태 줄은 부르는 쪽이 한 번에(여러 자리를 되돌리기 한 번으로).</summary>
    internal bool ApplyFixAt(string raw, TagLocation at, FixVersion picked, WorkbenchColumn? column, string what, bool commit = true)
    {
        if (_closed || SentenceStrength.TextOf(raw) is not { } text) return false;
        var en = SentenceGuard.Clean(picked.En);
        if (en.Length == 0 || string.Equals(en, text, StringComparison.Ordinal)) { StatusText = "문장을 그대로 두었습니다."; return false; }
        var tags = RecipeEdits.TagsAt(Document.Recipe, at);
        int i = tags?.IndexOf(raw) ?? -1;
        if (tags is null || i < 0)
        {
            StatusText = "그사이 이 문장이 바뀌어 넣지 않았습니다.";
            return false;
        }
        if (SentenceStrength.WithText(raw, en) is not { } edited) return false;
        if (tags.Contains(edited)) { StatusText = "같은 문장이 이미 그 자리에 있습니다."; return false; }
        tags[i] = edited;
        if (!SentenceAssembler.MarkByUser(Document.Meta, raw, edited, picked.Ko))
        {
            // 세기를 바꾼 뒤라 기록 글이 칩과 다르면 그 그림의 기록을 본문으로 찾는다
            var card = Document.Recipe.Slots[at.SlotIndex] is AlternativeSlot alt && at.GroupIndex >= 0 && at.GroupIndex < alt.Groups.Count ? alt.Groups[at.GroupIndex] : null;
            if (card is not null && LinkOf(card) is { } link
                && Document.Meta.AutoSentences.FirstOrDefault(a => a.ImageId == link.ImageId && SentenceStrength.TextOf(a.Text) == text) is { } record)
                SentenceAssembler.MarkByUser(Document.Meta, record.Text, edited, picked.Ko);
        }
        Document.Meta.Pin(edited);
        Document.Meta.AutoPlaced.RemoveAll(a => a.Tag == raw);
        if (column is { } shown) _selected = (shown, at, edited);
        if (!commit) return true;
        Commit(what);
        StatusText = $"문장을 고쳤습니다(세기 {StrengthTextOf(raw)} 그대로 · 다시 분석해도 덮지 않습니다).";
        return true;
    }

    /// <summary>문장 세기를 칩과 같은 꼴로(<see cref="ChipViewModel.StrengthText"/>).</summary>
    private static string StrengthTextOf(string raw) =>
        SentenceStrength.Of(raw) is { } w ? w.ToString("0.0#", System.Globalization.CultureInfo.InvariantCulture) : "";

    /// <summary>안내에 쓰는 자리 이름.</summary>
    private string WhereOf(TagLocation at)
    {
        var slot = Document.Recipe.Slots[at.SlotIndex];
        return slot switch
        {
            AlternativeSlot alt when at.GroupIndex >= 0 && at.GroupIndex < alt.Groups.Count => $"장면 '{alt.Groups[at.GroupIndex].Label}'의 문장",
            RandomPoolSlot { Label: SentenceAssembler.PremiseLabel } => "전제",
            RandomPoolSlot axis => $"변주 축 '{axis.Label}'의 문장",
            _ => $"'{slot.Label}' 줄의 문장",
        };
    }
}
