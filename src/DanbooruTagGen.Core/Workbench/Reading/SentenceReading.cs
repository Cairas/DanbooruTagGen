namespace DanbooruTagGen.Core.Workbench.Reading;

/// <summary>문장 분석의 질문 순서: 쪽 읽기(그림) → 사실 묻기(글) → 전제 후보 → 장면 문장.
/// 한 번에 전제를 물으면 흔들려서(실험) 작게 나눠 묻는다. 모델은 <see cref="ILlmChat"/> 뒤에 있어 가짜로 시험한다.
/// 금지어는 지시로 막고, 나오면 한 번 다시 묻고, 그래도 있으면 고치거나(<see cref="SentenceGuard.Repair"/>) 그 문장을 버린다.</summary>
public sealed class SentenceReading(ILlmChat chat)
{
    private const string LengthFinish = "length";

    /// <summary>그림 한 장을 읽는다. 잘리거나 JSON이 아니거나 금지어가 있으면 조금 더 따뜻하게 한 번 다시 묻는다.
    /// 두 번 다 못 읽으면 null.</summary>
    public async Task<ImageReading?> ReadPageAsync(byte[] jpeg, TagHintGroups? hints, CancellationToken ct)
    {
        var prompt = ReadingPrompts.Page(hints);
        ImageReading? best = null;
        foreach (var temperature in new[] { 0.3, 0.6 })
        {
            var reply = await chat.AskAsync(new ChatAsk(ReadingPrompts.System, prompt, jpeg, temperature, 1200), ct).ConfigureAwait(false);
            var page = ReadingParser.Page(reply.Content);
            if (page is null) continue;
            bool complete = reply.FinishReason != LengthFinish;
            if (complete && !HasBanned(page.Scene, page.SceneKo)) return page;
            if (best is null || complete) best = page;
        }
        if (best is null) return null;
        if (HasBanned(best.Scene, best.SceneKo, best.StoryKo))
        {
            best.Scene = SentenceGuard.Repair(best.Scene) ?? "";
            best.SceneKo = SentenceGuard.Repair(best.SceneKo) ?? "";
            best.StoryKo = SentenceGuard.Repair(best.StoryKo) ?? best.StoryKo;   // 보기용 — 문장에는 들어가지 않는다
            best.AdultFixed = true;
        }
        return best;
    }

    /// <summary>작품 전체에 대해 묻는다. 길면 덩어리마다 요약을 먼저 받아 그 요약들로 묻는다. 물을 것이 없거나 못 읽으면 null.</summary>
    public async Task<StoryFacts?> FactsAsync(IReadOnlyList<PageNote> pages, CancellationToken ct)
    {
        var chunks = ReadingNotes.ForFacts(pages, out bool pictureMode);
        if (chunks.All(string.IsNullOrWhiteSpace)) return null;
        string notes;
        if (chunks.Count == 1) notes = chunks[0];
        else
        {
            var parts = new List<string>();
            for (int i = 0; i < chunks.Count; i++)
            {
                var reply = await chat.AskAsync(new ChatAsk(null, ReadingPrompts.ChunkSummary(chunks[i]), null, 0.2, 600), ct).ConfigureAwait(false);
                if (ReadingParser.Summary(reply.Content) is { Length: > 0 } summary) parts.Add($"[part {i + 1}] {summary}");
            }
            if (parts.Count == 0) return null;
            notes = string.Join('\n', parts);
        }

        var prompt = ReadingPrompts.Facts(notes, pictureMode);
        StoryFacts? best = null;
        foreach (var temperature in new[] { 0.2, 0.5 })   // 목록을 되풀이하다 잘리는 일이 있어 한 번 더
        {
            var reply = await chat.AskAsync(new ChatAsk(null, prompt, null, temperature, 1500), ct).ConfigureAwait(false);
            var facts = ReadingParser.Facts(reply.Content);
            if (facts is not null && reply.FinishReason != LengthFinish) { best = facts; break; }
            best ??= facts;
        }
        return best is null ? null : await KoreanStoryAsync(best, ct).ConfigureAwait(false);
    }

    /// <summary>확인 창에 보일 줄거리는 한국어여야 한다. 영어로 왔으면 옮겨 달라고 한 번 묻고, 그래도 아니면 영어 그대로 둔다.</summary>
    private async Task<StoryFacts> KoreanStoryAsync(StoryFacts facts, CancellationToken ct)
    {
        if (facts.StoryKo.Length == 0 || ReadingParser.HasHangul(facts.StoryKo)) return facts;
        var reply = await chat.AskAsync(new ChatAsk(null, ReadingPrompts.ToKorean(facts.StoryKo), null, 0.2, 800), ct).ConfigureAwait(false);
        return ReadingParser.Korean(reply.Content) is { } ko && ReadingParser.HasHangul(ko) ? facts with { StoryKo = ko } : facts;
    }

    /// <summary>전제 후보를 세 온도로 받는다. 같은 문장은 하나로, 고칠 수 없는 금지어가 있는 것은 버린다.</summary>
    public async Task<IReadOnlyList<PremiseCandidate>> PremisesAsync(StoryFacts facts, CancellationToken ct)
    {
        var prompt = ReadingPrompts.Premise(facts.Json);
        var result = new List<PremiseCandidate>();
        foreach (var temperature in new[] { 0.3, 0.6, 0.9 })
        {
            var reply = await chat.AskAsync(new ChatAsk(null, prompt, null, temperature, 400), ct).ConfigureAwait(false);
            if (ReadingParser.Premise(reply.Content) is not { } raw) continue;
            var en = SentenceGuard.Repair(SentenceGuard.Clean(raw.En));
            if (string.IsNullOrEmpty(en) || result.Any(c => c.En.Equals(en, StringComparison.OrdinalIgnoreCase))) continue;
            result.Add(new PremiseCandidate(en, SentenceGuard.Repair(SentenceGuard.Clean(raw.Ko)) ?? ""));
        }
        return result;
    }

    /// <summary>쪽 하나의 장면 문장. 이야기 쪽(<see cref="SceneLine.NudeOrSex"/> 거짓)이면 문장은 비운다.
    /// 성행위 쪽인데 문장을 버려야 하면 참 + 빈 문장 — 카드를 끄지도, 문장을 넣지도 않는다. 두 번 다 못 읽으면 null.</summary>
    public async Task<SceneLine?> LineAsync(string premise, PageNote page, CancellationToken ct)
    {
        var prompt = ReadingPrompts.Line(premise, string.Join(" / ", page.Reading.Text), page.Reading.Scene);
        SceneLine? line = null;
        foreach (var temperature in new[] { 0.3, 0.6 })
        {
            var reply = await chat.AskAsync(new ChatAsk(null, prompt, null, temperature, 200), ct).ConfigureAwait(false);
            if (ReadingParser.Line(reply.Content) is not { } parsed) continue;
            line = parsed;
            if (!parsed.NudeOrSex || !HasBanned(parsed.En, parsed.Ko)) break;
        }
        if (line is null) return null;
        if (!line.NudeOrSex) return new SceneLine(false, "", "");
        var en = SentenceGuard.Repair(SentenceGuard.Clean(line.En));
        return en is null ? new SceneLine(true, "", "") : new SceneLine(true, en, SentenceGuard.Repair(SentenceGuard.Clean(line.Ko)) ?? "");
    }

    private static bool HasBanned(params string[] texts) => texts.Any(t => SentenceGuard.FindBanned(t).Count > 0);
}
