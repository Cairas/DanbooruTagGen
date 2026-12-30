namespace DanbooruTagGen.Core.Workbench.Reading;

/// <summary>장면 문장을 줄마다 받은 것. 도중에 멈춰도 그때까지 받은 것이 남는다. 질문이 오류로 끝난 줄(서버 오류 · 제한 시간)은 비워 두고
/// 다른 줄은 계속 묻는다 — 연달아 <see cref="SentenceReading.ErrorStreak"/>번 오류면(서버가 멎은 것) 나머지는 묻지 않는다(<see cref="GaveUp"/>).</summary>
public sealed class LineAnswers(int count)
{
    internal readonly object Gate = new();
    private int _streak;
    private volatile bool _gaveUp;

    /// <summary>줄마다 받은 문장. 못 읽었거나 오류 · 묻지 않은 줄은 null.</summary>
    public SceneLine?[] Lines { get; } = new SceneLine?[count];

    /// <summary>물어서 끝났다(답 · 못 읽음 · 오류). 거짓이면 묻기 전에 멈췄다.</summary>
    public bool[] Asked { get; } = new bool[count];

    public int Errors { get; private set; }
    public Exception? LastError { get; private set; }
    public bool GaveUp => _gaveUp;
    public int Unasked => Asked.Count(a => !a);

    internal void Answer(int index, SceneLine? line)
    {
        Lines[index] = line;
        Asked[index] = true;
        _streak = 0;
    }

    internal void Fail(int index, Exception error)
    {
        Asked[index] = true;
        Errors++;
        LastError = error;
        if (++_streak >= SentenceReading.ErrorStreak) _gaveUp = true;
    }
}

/// <summary>그림 묘사 모델이 준 묘사 한 장. <see cref="AdultFixed"/>: 금지어를 고치거나 그 문장을 뺐다.</summary>
public sealed record CaptionResult(string Scene, bool AdultFixed);

/// <summary>문장 분석의 질문 순서: 쪽 읽기(그림) → 사실 묻기(글) → 전제 후보 → 장면 문장. 서로 다른 그림이면 쪽 읽기 → 그림마다 한 문장.
/// 한 번에 전제를 물으면 흔들려서(실험) 작게 나눠 묻는다. 모델은 <see cref="ILlmChat"/> 뒤에 있어 가짜로 시험한다.
/// 금지어는 지시로 막고, 나오면 한 번 다시 묻고, 그래도 있으면 고치거나(<see cref="SentenceGuard.Repair"/>) 그 문장을 버린다.</summary>
public sealed partial class SentenceReading(ILlmChat chat)
{
    private const string LengthFinish = "length";

    /// <summary>연달아 이만큼 오류면 나머지 장면 문장은 묻지 않는다.</summary>
    public const int ErrorStreak = 3;

    /// <summary>답을 읽지 못했을 때 남길 곳(끝난 이유와 길이만 — 문장 내용은 넘기지 않는다).</summary>
    public Action<string>? Log { get; init; }

    /// <summary>레시피의 켜진 축이 고르는 시각 칸(<see cref="WorkbenchWarnings.VisualElsewhere"/>) — 문장에 쓰지 말라고 한다(한 줄에서 부딪힌다).</summary>
    public Elsewhere Elsewhere { get; init; }

    /// <summary>가슴 컨셉이 아니다(<see cref="BreastRule.IsConcept"/>가 거짓) — 가슴 크기도 캐릭터 쪽 몸이라 문장에서 뺀다(설계 2026-12-28 R).</summary>
    public bool StripBreastSize { get; init; }

    /// <summary>옷을 빼기로 골랐다 — 문장에 남은 옷 이름을 덜어 낸다. 켜진 칸(<see cref="Elsewhere"/>) 없이 만드는 쪽(맞대보기 · 점검 뒤 고치기 · 남자 덜기)도 같게.</summary>
    public bool StripClothing { get; init; }

    /// <summary>문장에서 캐릭터 몫으로 덜 것: <see cref="StripClothing"/>이거나 <see cref="Elsewhere"/>에 <see cref="Reading.Elsewhere.Clothing"/>가 있으면 옷,
    /// <see cref="StripBreastSize"/>면 가슴 크기. 받은 줄 다듬기 · 문제 재기 · 고치기 · 묻기 전 장면 묘사 덜기에 쓴다.</summary>
    public CharacterOwned Owned => new(StripClothing || Elsewhere.HasFlag(Elsewhere.Clothing), StripBreastSize) { Keep = KeepWorn };

    /// <summary>옷을 덜어도 남길 걸친 것(<see cref="ClothingWords.KeepOf"/>) — 컨셉 태그에 가면 · 헤드폰이 있다.</summary>
    public WornKeep KeepWorn { get; init; }

    /// <summary>컨셉 것으로 고른 옷 · 부가 요소의 고정 태그 낱말(<see cref="ConceptParts.WordsOf"/>) — 장면 문장 · 전제 · JoyCaption이 같은 말로 부르게(설계 2026-12-28 Q).
    /// 빼기는 <see cref="Elsewhere"/>의 <see cref="Reading.Elsewhere.Clothing"/> · <see cref="Reading.Elsewhere.Props"/>로 온다.</summary>
    public ConceptWords Concept { get; init; } = ConceptWords.None;

    /// <summary>그림 Id → 그 그림의 카드 · 고정 태그 낱말(<see cref="TagHints.Words"/>). 장면 문장은 이 태그에 맞춰 쓰게 한다. 없거나 비면 넣지 않는다.</summary>
    public Func<string, string>? TagsOf { get; init; }

    /// <summary>그림 Id → 그 그림 속 사람(태거, <see cref="PictureCast.Of"/>). 장면 문장 · 다듬기 질문에 싣는다(설계 2026-12-25 D). 없으면 모른다고 본다.</summary>
    public Func<string, PictureCast>? CastOf { get; init; }

    /// <summary>그림 Id → JoyCaption에 줄 그 그림의 태거 태그 낱말(<see cref="TagHints.ForCaption"/>, 설계 2026-12-26 E). 없거나 비면 태그 줄을 싣지 않는다.</summary>
    public Func<string, string>? CaptionTagsOf { get; init; }

    /// <summary>그 그림의 JoyCaption 태그(<see cref="CaptionTagsOf"/>, 없으면 빈 글).</summary>
    public string CaptionTagsFor(string imageId) => CaptionTagsOf?.Invoke(imageId) ?? "";

    /// <summary>그림대로 보강(설계 2026-12-25): 켜면 Qwen 질문(JoyCaption 글 질문은 빼고)에 그림 먼저 · 후보 폭(<see cref="FaithfulTopP"/> · <see cref="FaithfulTopK"/>)을 싣고,
    /// 쪽 읽기 · JoyCaption 긴 묘사 요청 글에 "확실히 보이는 것만" 문장을 더한다. 끄면(처음 값) 질문은 지금과 같다.</summary>
    public bool Faithful { get; init; }

    /// <summary>자동 다듬기가 고칠 문제 종류(자율 정책 C, 설계 2026-12-25). 고르지 않은 종류는 묻지 않는다 — 확인 창의 문제 표시로만 남는다.</summary>
    public IssueKinds Mend { get; init; } = IssueKinds.All;

    /// <summary>장면 문장 길이(설계 2026-12-27 N) — 묘사 · 문장 · 고치기 질문과 "너무 김"의 기준, 답의 토큰 한도가 따른다.</summary>
    public SceneLength Size { get; init; } = SceneLengths.Default;

    /// <summary>그림 묘사(<see cref="DescribeAsync"/>)를 맡은 모델(<see cref="ReadMode.CaptionModel"/>, 설계 2026-12-30 AO): JoyCaption(처음 값)이면 앱이 정한 묘사 질문,
    /// ToriiGate면 만든 이가 정한 틀 그대로(<see cref="ReadingPrompts.ToriiCaption"/>).</summary>
    public string Describer { get; init; } = ReadMode.CaptionId;

    /// <summary>그림대로 보강의 후보 폭 — Qwen3-VL 설명서의 그림 작업 권장값(top_p 0.8 · top_k 20). 온도는 질문마다 정한 그대로, 반복 벌점은 넣지 않는다.</summary>
    public const double FaithfulTopP = 0.8;

    /// <inheritdoc cref="FaithfulTopP"/>
    public const int FaithfulTopK = 20;

    /// <summary>모든 질문이 지나는 통로. 그림대로 보강이면 Qwen 질문에만 그림 먼저 · 후보 폭을 싣는다(JoyCaption은 그림 순서 · 후보 폭 그대로).</summary>
    private Task<ChatReply> AskAsync(ChatAsk ask, CancellationToken ct) =>
        chat.AskAsync(Faithful && !ask.Plain ? ask with { TopP = FaithfulTopP, TopK = FaithfulTopK, ImageFirst = true } : ask, ct);

    /// <summary>그림 한 장을 읽는다. 잘리거나 JSON이 아니거나 금지어가 있으면 조금 더 따뜻하게 한 번 다시 묻는다(못 쓰는 낱말이면 그 낱말을 짚어 — <see cref="ReadingPrompts.Avoid"/>).
    /// 두 번 다 못 읽으면 null. <paramref name="note"/>: 다시 읽을 때 사람이 적은 메모(한국어일 수 있다) — 태그보다 믿으라고 한다.
    /// <paramref name="again"/>: [다시 읽기] — 처음 온도로 물으면 같은 답이 나오니 더 뜨겁게 묻는다.
    /// <paramref name="textOnly"/>: 대사 · 쪽 종류 · 줄거리만 묻는다(그림 묘사는 <see cref="DescribeAsync"/>가 한다) — 돌려주는 <see cref="ImageReading.Scene"/>은 비어 있다.</summary>
    public async Task<ImageReading?> ReadPageAsync(byte[] jpeg, TagHintGroups? hints, CancellationToken ct, string? note = null, bool again = false, bool textOnly = false)
    {
        var prompt = ReadingPrompts.Page(hints, note, textOnly, Faithful, Size);
        ImageReading? best = null;
        IReadOnlyList<string> blocked = [];
        foreach (var temperature in again ? AgainTemperatures : FirstTemperatures)
        {
            var reply = await AskAsync(new ChatAsk(ReadingPrompts.System, prompt + ReadingPrompts.Avoid(blocked), jpeg, temperature, PageTokens), ct).ConfigureAwait(false);
            var page = ReadingParser.Page(reply.Content);
            if (page is null) { Unreadable("그림 읽기", reply); continue; }
            bool complete = reply.FinishReason != LengthFinish;
            if (complete && !HasBanned(page.Scene)) return page;
            if (best is null || complete) best = page;
            blocked = Join(blocked, BlockedIn(page.Scene));
        }
        if (best is null) return null;
        if (HasBanned(best.Scene, best.SceneKo, best.StoryKo))
        {
            best.Scene = SentenceGuard.RepairLong(best.Scene);
            best.SceneKo = SentenceGuard.Repair(best.SceneKo) ?? "";
            best.StoryKo = SentenceGuard.Repair(best.StoryKo) ?? best.StoryKo;   // 보기용 — 문장에는 들어가지 않는다
            best.AdultFixed = true;
        }
        return best;
    }

    /// <summary>그림 묘사 모델(JoyCaption)에게 그림 한 장의 긴 묘사를 받는다. JSON이 아니라 글 그대로 받는다(그 모델은 JSON 틀을 배우지 않았다).
    /// 비었거나 금지어가 있으면 조금 더 뜨겁게 한 번 더(못 쓰는 낱말이면 그 낱말을 짚어 — <see cref="ReadingPrompts.CaptionAvoid"/>). 끝까지 금지어가 남으면 문장마다 고쳐 쓰고(못 고친 문장만 뺀다) 표시한다.
    /// 두 번 다 비었거나 고친 결과가 비면 null — 부르는 쪽이 그 그림을 실패로 적는다.</summary>
    /// <param name="cast">그 그림 속 사람(태거) — 사람 줄을 맞춘다(설계 2026-12-25 D). 없으면 모른다고 본다.</param>
    /// <param name="tags">그 그림의 태그 낱말(<see cref="CaptionTagsFor"/>) — 비면 싣지 않는다.</param>
    public async Task<CaptionResult?> DescribeAsync(byte[] jpeg, CancellationToken ct, PictureCast? cast = null, string tags = "")
    {
        if (Describer == ReadMode.ToriiId) return await DescribeToriiAsync(jpeg, tags, ct).ConfigureAwait(false);
        string? banned = null;
        IReadOnlyList<string> blocked = [];
        foreach (var temperature in CaptionTemperatures)
        {
            var ask = ReadingPrompts.Caption(Faithful, cast, tags, Size, Concept.Core) + ReadingPrompts.CaptionAvoid(blocked);
            var reply = await AskAsync(new ChatAsk(ReadingPrompts.CaptionSystem, ask, jpeg, temperature, CaptionTokens, Plain: true) { TopP = CaptionTopP }, ct).ConfigureAwait(false);
            var text = OneLine(reply.Content);
            if (text.Length == 0) { Unreadable("그림 묘사", reply); continue; }
            if (!HasBanned(text)) return new CaptionResult(text, false);
            banned = text;
            blocked = Join(blocked, BlockedIn(text));
        }
        if (banned is null) return null;
        var repaired = SentenceGuard.RepairLong(banned);
        return repaired.Length == 0 ? null : new CaptionResult(repaired, true);
    }

    /// <summary>ToriiGate의 묘사(설계 2026-12-30 AO): 만든 이의 틀 그대로(<see cref="ReadingPrompts.ToriiCaption"/> · <see cref="ReadingPrompts.ToriiSystem"/>,
    /// 예시의 온도 0.5) — 컨셉 핵심 · 사람 줄 · 생김새 빼기는 싣지 않는다(벗어나면 나빠진다고 한다. 생김새 · 옷은 문장을 쓸 때 앱이 덜어 낸다).
    /// 애니 그림 묘사라 girl/boy가 흔하다 — 바꿔 쓰면 되는 것만 있으면 다시 묻지 않고 고친다(표시한다). 그 밖의 못 쓰는 낱말이면 그 낱말을 짚어 조금 더 뜨겁게 한 번 더,
    /// 끝까지 남으면 문장마다 고치고 못 고친 문장만 뺀다. 한도에서 잘렸으면 마지막 문장 끝까지만 둔다. 두 번 다 비었거나 남는 것이 없으면 null.</summary>
    private async Task<CaptionResult?> DescribeToriiAsync(byte[] jpeg, string tags, CancellationToken ct)
    {
        string? banned = null;
        IReadOnlyList<string> blocked = [];
        foreach (var temperature in ToriiTemperatures)
        {
            var ask = ReadingPrompts.ToriiCaption(tags, Size) + ReadingPrompts.CaptionAvoid(blocked);
            var reply = await AskAsync(new ChatAsk(ReadingPrompts.ToriiSystem, ask, jpeg, temperature, ToriiTokens, Plain: true), ct).ConfigureAwait(false);
            var text = OneLine(reply.FinishReason == LengthFinish ? WholeSentences(reply.Content) : reply.Content);
            if (text.Length == 0) { Unreadable("ToriiGate 묘사", reply); continue; }
            if (SentenceGuard.Repair(text) is { } swapped) return new CaptionResult(swapped, swapped != text);
            banned = text;
            blocked = Join(blocked, BlockedIn(text));
        }
        if (banned is null) return null;
        var repaired = SentenceGuard.RepairLong(banned);
        return repaired.Length == 0 ? null : new CaptionResult(repaired, true);
    }

    /// <summary>잘린 답의 마지막 문장 끝(. ! ?)까지. 문장 끝이 없으면 그대로.</summary>
    internal static string WholeSentences(string text)
    {
        int end = text.TrimEnd().LastIndexOfAny(['.', '!', '?']);
        return end < 0 ? text : text[..(end + 1)];
    }

    /// <summary>JoyCaption만: 그림 한 장을 보고 카드 문장(고른 길이 — <see cref="Size"/>)을 받는다. 글 그대로 받는다(JSON 아님).
    /// 비었거나 금지어가 있으면 조금 더 뜨겁게 한 번 더(못 쓰는 낱말이면 그 낱말을 짚어 — <see cref="ReadingPrompts.CaptionAvoid"/>). 끝까지 금지어면 문장마다 고치고
    /// 못 고친 문장만 뺀다 — 남는 것이 없으면 빈 문장과 그 낱말(<see cref="SceneLine.Blocked"/>). 넣기 전 다듬기는 Qwen 문장과 같다.
    /// 답이 하나도 없으면 null. <paramref name="again"/>: [다시 받기] — 더 뜨겁게, 앞 문장(<paramref name="previousEn"/>)과 같거나 많이 짧으면
    /// 한 번 더, 두 번 다 못 쓰는 낱말로 버렸으면 한 번 더(0.8 — <see cref="RetryAsync"/>와 같은 규칙, 사용자가 본 "문장을 받지 못했습니다" 2026-12-27).</summary>
    public async Task<SceneLine?> CaptionLineAsync(byte[] jpeg, bool again, CancellationToken ct, string previousEn = "", PictureCast? cast = null, string tags = "")
    {
        string? banned = null;
        SceneLine? first = null, fuller = null;
        IReadOnlyList<string> blocked = [];
        var temperatures = again ? RetryTemperatures : CaptionTemperatures;
        bool OnceMore() => again && fuller is null && blocked.Count > 0;
        for (int i = 0; i < temperatures.Length || i == temperatures.Length && OnceMore(); i++)
        {
            var ask = ReadingPrompts.CaptionLine(cast, tags, Size, Elsewhere, Concept) + ReadingPrompts.CaptionAvoid(blocked);
            var reply = await AskAsync(new ChatAsk(ReadingPrompts.CaptionSystem, ask, jpeg, temperatures[i % temperatures.Length], CaptionLineTokens, Plain: true) { TopP = CaptionTopP }, ct)
                .ConfigureAwait(false);
            var text = OneLine(reply.Content);
            if (text.Length == 0) { Unreadable("JoyCaption 문장", reply); continue; }
            if (LineFinish.HasBanned(text, "", Owned)) { banned = text; blocked = Join(blocked, BlockedIn(text)); continue; }
            var line = Finished(new SceneLine(true, text, ""));
            if (!again) return line;
            if (line.En.Length > 0 && !Same(line.En, previousEn))
            {
                if (FullAgainst(line.En, previousEn)) return line;
                fuller = Fuller(fuller, line);
            }
            first ??= line;
        }
        if ((fuller ?? first) is { } got) return got;
        if (banned is null) return null;
        // 덜어 낼 옷 이름 안의 못 쓰는 낱말로 그 문장까지 빼지 않게 옷부터 던다(2026-12-28 T)
        var repaired = SentenceGuard.RepairLong(Owned.Clothing ? ClothingWords.Strip(banned, Owned.Keep) : banned);
        return repaired.Length == 0 ? new SceneLine(true, "", "") { Blocked = blocked } : Finished(new SceneLine(true, repaired, ""));
    }

    /// <summary>JoyCaption만: 그림마다 차례로 카드 문장(모델은 그림 하나씩). <paramref name="jpegOf"/>가 null이면 그 줄은 받지 못한 것으로(부르는 쪽이 까닭을 적는다).
    /// 오류는 그 줄만 실패로, 연달아면 남은 것은 묻지 않는다(<see cref="LineAnswers.GaveUp"/>). 멈춘 것(취소)은 그대로 올린다.</summary>
    public async Task CaptionLinesAsync(IReadOnlyList<PageNote> pages, Func<PageNote, CancellationToken, Task<byte[]?>> jpegOf, LineAnswers into,
        IProgress<int>? done, CancellationToken ct)
    {
        for (int i = 0; i < pages.Count && !into.GaveUp; i++)
        {
            try
            {
                var jpeg = await jpegOf(pages[i], ct).ConfigureAwait(false);
                var line = jpeg is null ? null : await CaptionLineAsync(jpeg, again: false, ct, cast: Cast(pages[i]), tags: CaptionTagsFor(pages[i].ImageId)).ConfigureAwait(false);
                lock (into.Gate) into.Answer(i, line);
            }
            catch (Exception ex) when (!ct.IsCancellationRequested)
            {
                lock (into.Gate) into.Fail(i, ex);
            }
            done?.Report(i + 1);
        }
    }

    private static string OneLine(string text) => string.Join(' ', text.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));

    /// <summary>작품 전체에 대해 묻는다. 길면 덩어리마다 요약을 먼저 받아 그 요약들로 묻는다. 물을 것이 없거나 못 읽으면 null.</summary>
    public async Task<StoryFacts?> FactsAsync(IReadOnlyList<PageNote> pages, CancellationToken ct)
    {
        var chunks = ReadingNotes.ForFacts(pages, out bool pictureMode);
        if (chunks.All(string.IsNullOrWhiteSpace)) return null;
        string notes;
        if (chunks.Count == 1) notes = chunks[0];
        else
        {
            // 덩어리끼리는 기대지 않아 문맥이 허락하는 만큼 한꺼번에 묻는다(덩어리가 크면 하나씩). 잇는 것은 순서대로.
            var asks = chunks.Select(c => new ChatAsk(null, ReadingPrompts.ChunkSummary(c), null, 0.2, 600)).ToList();
            var replies = await ChatParallel.MapAsync(asks, ChatParallel.Degree(asks), (ask, _, token) => AskAsync(ask, token), ct)
                .ConfigureAwait(false);
            var parts = new List<string>();
            for (int i = 0; i < replies.Length; i++)
                if (ReadingParser.Summary(replies[i].Content) is { Length: > 0 } summary) parts.Add($"[part {i + 1}] {summary}");
            if (parts.Count == 0) return null;
            notes = string.Join('\n', parts);
        }

        var prompt = ReadingPrompts.Facts(notes, pictureMode);
        StoryFacts? best = null;
        foreach (var temperature in new[] { 0.2, 0.5 })   // 목록을 되풀이하다 잘리는 일이 있어 한 번 더
        {
            var reply = await AskAsync(new ChatAsk(null, prompt, null, temperature, 1500), ct).ConfigureAwait(false);
            var facts = ReadingParser.Facts(reply.Content);
            if (facts is not null && reply.FinishReason != LengthFinish) { best = facts; break; }
            best ??= facts;
        }
        return best is null ? null : await KoreanStoryAsync(best, ct).ConfigureAwait(false);
    }

    /// <summary>확인 창에 보일 줄거리는 한국어여야 한다. 영어로 왔으면 옮겨 달라고 한 번 묻고, 그래도 아니면 영어 그대로 둔다.</summary>
    private async Task<StoryFacts> KoreanStoryAsync(StoryFacts facts, CancellationToken ct)
    {
        if (facts.StoryKo.Length == 0 || ReadingParser.IsKorean(facts.StoryKo)) return facts;
        var reply = await AskAsync(new ChatAsk(null, ReadingPrompts.ToKorean(facts.StoryKo), null, 0.2, 800), ct).ConfigureAwait(false);
        return ReadingParser.Korean(reply.Content) is { } ko && ReadingParser.IsKorean(ko) ? facts with { StoryKo = ko } : facts;
    }

    /// <summary>전제 후보를 세 온도로 받는다. 같은 문장은 하나로, 고칠 수 없는 금지어가 있는 것은 버린다.</summary>
    public async Task<IReadOnlyList<PremiseCandidate>> PremisesAsync(StoryFacts facts, CancellationToken ct)
    {
        var prompt = ReadingPrompts.Premise(facts.Json, Elsewhere, Concept);
        var result = new List<PremiseCandidate>();
        foreach (var temperature in new[] { 0.3, 0.6, 0.9 })
        {
            var reply = await AskAsync(new ChatAsk(null, prompt, null, temperature, 400), ct).ConfigureAwait(false);
            if (ReadingParser.Premise(reply.Content) is not { } raw) continue;
            // 캐릭터 몫을 덜었으면 뜻은 비운다 — 지운 옷이 든 뜻을 보이지 않고 [뜻 받기]로(받은 줄과 같게)
            var (en, ko) = LineFinish.Line(raw.En, raw.Ko, Owned);
            if (string.IsNullOrEmpty(en) || result.Any(c => c.En.Equals(en, StringComparison.OrdinalIgnoreCase))) continue;
            result.Add(new PremiseCandidate(en, ko));
        }
        return result;
    }

    /// <summary>쪽 하나의 장면 문장. 이야기 쪽(<see cref="SceneLine.NudeOrSex"/> 거짓)이면 문장은 비운다.
    /// 성행위 쪽인데 문장을 버려야 하면 참 + 빈 문장 — 카드를 끄지도, 문장을 넣지도 않는다. 두 번 다 못 읽으면 null.</summary>
    public Task<SceneLine?> LineAsync(string premise, PageNote page, CancellationToken ct) => LineAsync(premise, page, null, ct);

    /// <summary><paramref name="jpeg"/>: 그 그림(문장 쓸 때 그림도 보기) — 있으면 질문에 싣고 그림을 따르라고 한다.</summary>
    private async Task<SceneLine?> LineAsync(string premise, PageNote page, byte[]? jpeg, CancellationToken ct)
    {
        var prompt = LinePrompt(premise, page, seen: jpeg is not null);
        SceneLine? line = null;
        IReadOnlyList<string> blocked = [];
        int tokens = LineTokens;
        foreach (var temperature in new[] { 0.3, 0.6 })
        {
            var reply = await AskAsync(new ChatAsk(null, prompt + ReadingPrompts.Avoid(blocked), jpeg, temperature, tokens), ct).ConfigureAwait(false);
            tokens = More(reply, LineTokens);
            if (ReadingParser.Line(reply.Content) is not { } parsed) { Unreadable("장면 문장", reply); continue; }
            if (line is null || !Usable(line) || Usable(parsed)) line = parsed;   // 쓸 수 있던 답(뜻만 못 쓰는 낱말)을 못 쓰는 답으로 바꾸지 않는다
            if (!parsed.NudeOrSex || !LineFinish.HasBanned(parsed.En, parsed.Ko, Owned)) break;
            blocked = Join(blocked, BlockedIn(parsed.En));
        }
        return line is null ? null : WithBlocked(Finished(line), blocked);
    }

    /// <summary>쪽마다 장면 문장(<see cref="LineAsync(string, PageNote, CancellationToken)"/>)을 한꺼번에 묻는다 — 쪽끼리는 기대지 않는다. 결과는 <paramref name="pages"/> 순서,
    /// <paramref name="done"/>에는 끝난 수를 알린다(끝나는 순서는 섞인다).
    /// <paramref name="pictureOf"/>: 문장 쓸 때 그림도 보기 — 쪽마다 그 그림을 실어 하나씩 묻는다(그림을 싣는 서버는 처리 칸이 하나다).
    /// 그림이 null인 쪽(원본이 없음)은 묘사만으로 쓴다.</summary>
    public Task<IReadOnlyList<SceneLine?>> LinesAsync(string premise, IReadOnlyList<PageNote> pages, IProgress<int>? done, CancellationToken ct,
        Func<PageNote, CancellationToken, Task<byte[]?>>? pictureOf = null) =>
        AllAsync(pages.Count, into => LinesAsync(premise, pages, into, done, ct, pictureOf));

    /// <summary><see cref="LinesAsync(string, IReadOnlyList{PageNote}, IProgress{int}?, CancellationToken)"/>와 같되 받는 대로 <paramref name="into"/>에 —
    /// 한 줄의 오류는 그 줄만 비우고, 멈추면(취소) 예외를 올려도 받은 것은 <paramref name="into"/>에 남는다.</summary>
    public Task LinesAsync(string premise, IReadOnlyList<PageNote> pages, LineAnswers into, IProgress<int>? done, CancellationToken ct,
        Func<PageNote, CancellationToken, Task<byte[]?>>? pictureOf = null) =>
        EachAsync(pages, p => LinePrompt(premise, p), LineTokens,
            async (p, token) => await LineAsync(premise, p, pictureOf is null ? null : await pictureOf(p, token).ConfigureAwait(false), token).ConfigureAwait(false),
            into, done, ct, oneAtATime: pictureOf is not null);

    /// <summary>서로 다른 그림: 줄거리도 전제도 묻지 않고 그림마다 혼자서 온전한 문장 하나. 순서와 <paramref name="done"/>은 <see cref="LinesAsync"/>와 같다.
    /// 쓸 문장을 못 받은 그림은 빈 문장(답을 아예 못 읽었으면 null). <paramref name="pictureOf"/>는 <see cref="LinesAsync(string, IReadOnlyList{PageNote}, IProgress{int}?, CancellationToken, Func{PageNote, CancellationToken, Task{byte[]}}?)"/>와 같다.</summary>
    public Task<IReadOnlyList<SceneLine?>> PictureLinesAsync(IReadOnlyList<PageNote> pages, IProgress<int>? done, CancellationToken ct,
        Func<PageNote, CancellationToken, Task<byte[]?>>? pictureOf = null) =>
        AllAsync(pages.Count, into => PictureLinesAsync(pages, into, done, ct, pictureOf));

    /// <summary>받는 대로 <paramref name="into"/>에(<see cref="LinesAsync(string, IReadOnlyList{PageNote}, LineAnswers, IProgress{int}?, CancellationToken)"/>와 같은 규칙).</summary>
    public Task PictureLinesAsync(IReadOnlyList<PageNote> pages, LineAnswers into, IProgress<int>? done, CancellationToken ct,
        Func<PageNote, CancellationToken, Task<byte[]?>>? pictureOf = null) =>
        EachAsync(pages, p => PicturePrompt(p), PictureTokens, (p, token) => PictureLineAsync(p, pictureOf, token), into, done, ct, oneAtATime: pictureOf is not null);

    /// <summary>결과만 받는 쪽: 서버가 멎어 그만 물었으면 그 오류를 올린다(받은 것을 보일 곳이 없다).</summary>
    private static async Task<IReadOnlyList<SceneLine?>> AllAsync(int count, Func<LineAnswers, Task> run)
    {
        var into = new LineAnswers(count);
        await run(into).ConfigureAwait(false);
        if (into is { GaveUp: true, LastError: { } error }) System.Runtime.ExceptionServices.ExceptionDispatchInfo.Throw(error);
        return into.Lines;
    }

    private async Task<SceneLine?> PictureLineAsync(PageNote page, Func<PageNote, CancellationToken, Task<byte[]?>>? pictureOf, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(page.Reading.Scene)) return new SceneLine(true, "", "");   // 설명이 없으면 지어낼 뿐이다
        var jpeg = pictureOf is null ? null : await pictureOf(page, ct).ConfigureAwait(false);
        var prompt = PicturePrompt(page, seen: jpeg is not null);
        SceneLine? line = null;
        IReadOnlyList<string> blocked = [];
        int tokens = PictureTokens;
        foreach (var temperature in new[] { 0.3, 0.6 })
        {
            var reply = await AskAsync(new ChatAsk(null, prompt + ReadingPrompts.Avoid(blocked), jpeg, temperature, tokens), ct).ConfigureAwait(false);
            tokens = More(reply, PictureTokens);
            if (ReadingParser.Picture(reply.Content) is not { } parsed) { Unreadable("장면 문장", reply); continue; }
            if (line is null || parsed.En.Length > 0 && (Usable(parsed) || !Usable(line))) line = parsed;   // 쓸 수 있던 답을 못 쓰는 답으로 바꾸지 않는다
            if (parsed.En.Length > 0 && !LineFinish.HasBanned(parsed.En, parsed.Ko, Owned)) break;
            blocked = Join(blocked, BlockedIn(parsed.En));
        }
        return line is null ? null : WithBlocked(Finished(line), blocked);
    }

    /// <summary>고치기 도구의 "다시 받기": 그 그림의 문장을 같은 질문으로 더 뜨겁게(0.8) 받는다. 앞 문장(<paramref name="previousEn"/>)은
    /// 질문에 넣지 않는다 — 넣으면 따라 쓴다. 같은 문장이거나 쓸 수 없거나 앞 문장보다 많이 짧으면(<see cref="FullShare"/>) 한 번 더(1.0).
    /// 두 번 다 짧으면 더 긴 쪽, 쓸 것이 없으면 첫 답을 돌려준다(부르는 쪽이 알린다). 두 번 다 못 읽으면 null.
    /// <paramref name="jpeg"/>: 그 그림 — 문장 쓸 때 그림도 보고 쓴 분석이면 처음처럼 싣고 그림을 따르라고 한다.</summary>
    public Task<SceneLine?> RetryPictureLineAsync(PageNote page, string previousEn, CancellationToken ct, byte[]? jpeg = null) =>
        string.IsNullOrWhiteSpace(page.Reading.Scene)
            ? Task.FromResult<SceneLine?>(new SceneLine(true, "", ""))
            : RetryAsync(PicturePrompt(page, seen: jpeg is not null), jpeg, PictureTokens, ReadingParser.Picture, previousEn, ct);

    /// <summary>이어지는 작품의 장면 문장을 다시 받는다. 규칙은 <see cref="RetryPictureLineAsync"/>와 같다 — 이야기 쪽이라는 답도 쓸 수 없는 답이다.</summary>
    public Task<SceneLine?> RetryLineAsync(string premise, PageNote page, string previousEn, CancellationToken ct, byte[]? jpeg = null) =>
        RetryAsync(LinePrompt(premise, page, seen: jpeg is not null), jpeg, LineTokens, ReadingParser.Line, previousEn, ct);

    /// <remarks>못 쓰는 낱말로 버린 답이 있으면 다음 질문에 그 낱말을 짚고(<see cref="ReadingPrompts.Avoid"/>), 두 번 다 쓸 답이 없었으면 한 번 더(0.8) 묻는다 —
    /// 사용자가 본 "문장을 받지 못했습니다"(2026-12-27). 못 쓰는 답(빈 문장) 뒤에 앞 문장과 같은 답이 오면 같은 답을 돌려준다(알림이 그쪽이 맞다).
    /// 끝내 쓸 답이 없으면 빈 문장에 그 낱말(<see cref="SceneLine.Blocked"/>) — 알림이 그 낱말을 말한다.</remarks>
    private async Task<SceneLine?> RetryAsync(string prompt, byte[]? jpeg, int tokens, Func<string, SceneLine?> parse, string previousEn, CancellationToken ct)
    {
        SceneLine? first = null, fuller = null;
        IReadOnlyList<string> blocked = [];
        int room = tokens;
        bool OnceMore() => fuller is null && blocked.Count > 0;
        for (int i = 0; i < RetryTemperatures.Length || i == RetryTemperatures.Length && OnceMore(); i++)
        {
            var reply = await AskAsync(new ChatAsk(null, prompt + ReadingPrompts.Avoid(blocked), jpeg, RetryTemperatures[i % RetryTemperatures.Length], room), ct).ConfigureAwait(false);
            room = More(reply, tokens);
            if (parse(reply.Content) is not { } parsed) { Unreadable("장면 문장 다시 받기", reply); continue; }
            var line = Finished(parsed);
            if (line.NudeOrSex && line.En.Length > 0 && !Same(line.En, previousEn))
            {
                if (FullAgainst(line.En, previousEn)) return line;
                fuller = Fuller(fuller, line);
            }
            if (line is { NudeOrSex: true, En.Length: 0 }) blocked = Join(blocked, BlockedIn(parsed.En));
            if (first is null || first is { NudeOrSex: true, En.Length: 0 } && line.En.Length > 0) first = line;
        }
        return WithBlocked(fuller ?? first, blocked);
    }

    /// <summary>다시 받은 문장은 앞 문장 낱말 수의 이만큼은 되어야 바로 받는다. 처음 받기는 차가운 온도(0.3)의 꼼꼼한 답인데 다시 받기는 더 뜨겁고,
    /// 질문은 길이의 위만 정해(최대 몇 낱말) 뜨거운 답이 짧게 끝나곤 했다 — 사용자가 본 "다시 받으면 문장이 짧아짐"(2026-12-22).</summary>
    private const double FullShare = 0.8;

    private static int Words(string text) => text.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries).Length;

    private static bool FullAgainst(string en, string previousEn) => Words(en) >= Math.Ceiling(Words(previousEn) * FullShare);

    private static SceneLine Fuller(SceneLine? kept, SceneLine line) => kept is not null && Words(kept.En) >= Words(line.En) ? kept : line;

    private static bool Same(string a, string b) => a.Trim().Equals(b.Trim(), StringComparison.OrdinalIgnoreCase);

    private static readonly double[] RetryTemperatures = [0.8, 1.0];
    private static readonly double[] FirstTemperatures = [0.3, 0.6];
    private static readonly double[] AgainTemperatures = [0.7, 0.9];
    private static readonly double[] CaptionTemperatures = [0.6, 0.8];

    /// <summary>ToriiGate 만든 이의 예시 온도(0.5) → 다시 물을 때 조금 더 뜨겁게.</summary>
    private static readonly double[] ToriiTemperatures = [0.5, 0.7];

    /// <summary>JoyCaption 권장 샘플링(모델 카드: temperature 0.6, top_p 0.9) — 묘사 질문에만(설계 2026-12-25).</summary>
    public const double CaptionTopP = 0.9;

    /// <summary>자동 다듬기(설계 2026-12-24 · 문장마다 2026-12-27 P): 문장에 남은 문제 낱말(<see cref="LineIssues"/>)이 든 문장만 고치게 한다 — 영어만, 문장마다 0.3 → 0.6.
    /// 고친 문장은 다듬기 거름(<see cref="LineFinish"/>)을 지나고, 다르고, 그 문장의 문제가 줄고 다른 종류가 늘지 않고, 글이 많이 짧아지지 않았을 때만(<see cref="Least"/>) 받는다 —
    /// 짧으면 그 수를 짚어 다시 묻는다. 끝내 못 고친 곳은 빼지 않는다(사람이 누른 고치기가 아니다 — 문제 표시로 남는다).
    /// 고칠 것이 없으면 묻지 않는다. 받은 문장이 없으면 null — 처음 문장 그대로 둔다.</summary>
    public async Task<string?> FixLineAsync(PageNote page, string en, bool story, CancellationToken ct)
    {
        var start = Mended(en);
        if (!start.Any) return null;
        var done = await PatchAsync(page, en, start, new PatchPlan(Mended, FirstTemperatures, MendRounds, Least(en, story, cuts: false), story, "문장 다듬기"), ct)
            .ConfigureAwait(false);
        return done.Took ? done.Text : null;
    }

    /// <summary>[남자 빼고 고치기](설계 2026-12-25 D): 그 그림의 설명(<paramref name="jpeg"/>가 있으면 그림도)과 함께 <paramref name="en"/>에서 남자만 빼게 한다 — 0.3 → 0.6.
    /// 남자 말(<see cref="PictureLineCheck.MentionsMan"/>)이 없고 처음 낱말 수의 <see cref="DropShare"/> 이상이면 바로 받는다. 둘 다 짧으면 남자 없는 더 긴 쪽.
    /// 남자가 남은 답만 왔으면 null(원래 문장 그대로). 받으면 뜻도 새로 받는다(못 받으면 빈 뜻). 남자는 글 전체에 걸쳐 있어 문장마다 고치지 않는다.</summary>
    public async Task<SceneLine?> DropManAsync(PageNote page, string en, bool story, CancellationToken ct, byte[]? jpeg = null)
    {
        var (kept, _, _, _) = await DropManTextAsync(page, en, story, jpeg, ct).ConfigureAwait(false);
        return kept is null ? null : new SceneLine(true, kept, await MeaningAsync(kept, ct).ConfigureAwait(false));
    }

    /// <summary>맞대볼 줄의 수(<see cref="CheckLinesAsync"/>가 묻는 줄: 넣을 줄이고 비지 않은 것) — 부르는 쪽이 진행 막대에 쓴다.</summary>
    public static int ToCheck(IReadOnlyList<SceneLine?> lines) => lines.Count(l => l is { NudeOrSex: true, En.Length: > 0 });

    /// <summary>그림과 맞대보기(설계 2026-12-26 E): 줄마다 그 그림을 실어(<paramref name="jpegOf"/>) 문장 가운데 그림에 없는 곳을 받는다 — 그림 단계는 처리 칸이 하나라 하나씩.
    /// 고칠 것으로 골랐으면(<see cref="Mend"/>에 <see cref="IssueKinds.Unseen"/>) 짚은 곳이 있는 줄을 같은 그림과 함께 고친다(<see cref="FixUnseenAsync"/>).
    /// 글에 빠진 것(<see cref="IssueKinds.LeftOut"/>, 설계 2026-12-30 AL)도 골랐으면 그 위에 더한다(<see cref="AddLeftOutAsync"/>).
    /// 결과는 <paramref name="lines"/> 순서. 넣지 않을 줄 · 빈 줄 · 그림을 못 실은 줄 · 두 번 다 못 읽은 줄 · 오류난 줄은 null(모른다 — 문장은 그대로).
    /// 연달아 <see cref="ErrorStreak"/>번 오류면 나머지는 묻지 않는다(서버가 멎었다). 멈추면(취소) 예외를 올린다. <paramref name="done"/>에는 끝난 수를 알린다.</summary>
    public async Task<LineCheck?[]> CheckLinesAsync(IReadOnlyList<PageNote> pages, IReadOnlyList<SceneLine?> lines, bool story,
        Func<PageNote, CancellationToken, Task<byte[]?>> jpegOf, IProgress<int>? done, CancellationToken ct)
    {
        var result = new LineCheck?[lines.Count];
        int finished = 0, streak = 0;
        for (int i = 0; i < Math.Min(pages.Count, lines.Count) && streak < ErrorStreak; i++)
        {
            if (lines[i] is not { NudeOrSex: true, En.Length: > 0 } line) continue;
            byte[]? jpeg = null;
            PictureFinding? found = null;
            try
            {
                jpeg = await jpegOf(pages[i], ct).ConfigureAwait(false);
                if (jpeg is not null) found = await CheckLineAsync(pages[i], line.En, jpeg, ct).ConfigureAwait(false);
                streak = 0;
            }
            catch (Exception ex) when (!ct.IsCancellationRequested)   // 서버 오류 · 제한 시간 — 그 줄만. 멈춘 것(취소)은 그대로 올린다
            {
                Log?.Invoke($"문장 분석 · 그림과 맞대보기: 한 줄을 건너뜀 — {ex.GetType().Name}");
                streak++;
            }
            if (found is not null)
            {
                SceneLine? mended = null, added = null;
                if (found.Unseen.Count > 0 && Mend.HasFlag(IssueKinds.Unseen) && jpeg is not null)
                    try { mended = await FixUnseenAsync(pages[i], line.En, found.Unseen, story, jpeg, ct).ConfigureAwait(false); }
                    catch (Exception ex) when (!ct.IsCancellationRequested)   // 고치기만 못 했다 — 짚은 곳은 남긴다
                    {
                        Log?.Invoke($"문장 분석 · 그림에 없는 것 고치기: 한 줄을 건너뜀 — {ex.GetType().Name}");
                        streak++;
                    }
                if (found.LeftOut.Count > 0 && Mend.HasFlag(IssueKinds.LeftOut) && jpeg is not null)
                    try { added = await AddLeftOutAsync(pages[i], mended?.En ?? line.En, found.LeftOut, story, jpeg, ct).ConfigureAwait(false); }
                    catch (Exception ex) when (!ct.IsCancellationRequested)   // 더하기만 못 했다 — 빠진 것은 확인 창에 남는다
                    {
                        Log?.Invoke($"문장 분석 · 글에 빠진 것 더하기: 한 줄을 건너뜀 — {ex.GetType().Name}");
                        streak++;
                    }
                result[i] = new LineCheck(found.Unseen, mended is null ? null : line with { En = mended.En, Ko = mended.Ko })
                {
                    LeftOut = found.LeftOut,
                    Added = added is null ? null : line with { En = added.En, Ko = added.Ko },
                };
            }
            done?.Report(++finished);
        }
        return result;
    }

    /// <summary>한 줄을 그림과 맞대본다 — 0.2, 못 읽으면 0.4로 한 번 더. 짚은 곳(문장에 있는 것만)과 글에 빠진 것(켜진 축이 고르는 칸은 묻지 않는다 — <see cref="Elsewhere"/>),
    /// 없으면 빈 목록. 두 번 다 못 읽으면 null.</summary>
    public async Task<PictureFinding?> CheckLineAsync(PageNote page, string en, byte[] jpeg, CancellationToken ct)
    {
        var prompt = PictureCheck.Prompt(en, Cast(page), Elsewhere, Concept.Core);
        int tokens = CheckTokens;
        foreach (var temperature in CheckTemperatures)
        {
            var reply = await AskAsync(new ChatAsk(null, prompt, jpeg, temperature, tokens), ct).ConfigureAwait(false);
            tokens = More(reply, CheckTokens);
            if (PictureCheck.Read(reply.Content) is { } found)
                return new(PictureCheck.Phrases(found, en), PictureCheck.LeftOutPhrases(PictureCheck.ReadLeftOut(reply.Content), en, Owned));
            Unreadable("그림과 맞대보기", reply);
        }
        return null;
    }

    /// <summary>글에 빠진 것 더하기(설계 2026-12-30 AL): 맞대보기가 짚은 것(<paramref name="leftOut"/>) 가운데 글에 아직 없는 것을 더하게 한다(<see cref="AddLeftOutTextAsync"/>).
    /// 받으면 뜻도 새로 받는다(못 받으면 빈 뜻). 받을 답이 없으면 null — 처음 문장 그대로.</summary>
    public async Task<SceneLine?> AddLeftOutAsync(PageNote page, string en, IReadOnlyList<string> leftOut, bool story, byte[]? jpeg, CancellationToken ct)
    {
        var text = await AddLeftOutTextAsync(page, en, leftOut, story, jpeg, ct).ConfigureAwait(false);
        return text is null ? null : new SceneLine(true, text, await MeaningAsync(text, ct).ConfigureAwait(false));
    }

    /// <summary>더한 글이 지킬 낱말 수 — 처음 글의 이만큼. 빼라는 것이 없으니 거의 줄면 안 된다(줄었으면 다른 자세한 것을 잃었다).</summary>
    public const double AddShare = 0.9;

    /// <summary>[글에 빠진 것 더하기]의 글만(뜻은 받지 않는다): 그 그림의 설명과, <paramref name="jpeg"/>가 있으면 그림도(설명과 다르면 그림을 따르게) — 0.3 → 0.6.
    /// 받는 답: 다르고, 빠진 것이 하나라도 줄고(<see cref="PictureCheck.StillLeftOut"/>), 처음의 <see cref="AddShare"/>보다 짧지 않고, 길이 한도(고른 길이 — 처음 글이 이미 넘으면
    /// 그 길이)를 넘지 않고, 고칠 것(<see cref="Mend"/>)의 문제 낱말이 늘지 않고, 남자가 없는 그림에 남자를 들이지 않았다.
    /// 못 쓰는 낱말로 버린 답이 있으면 다음 질문에 그 낱말을 짚는다. 빠진 것이 이미 다 있거나 받을 답이 없으면 null.</summary>
    public async Task<string?> AddLeftOutTextAsync(PageNote page, string en, IReadOnlyList<string> leftOut, bool story, byte[]? jpeg, CancellationToken ct)
    {
        var missing = PictureCheck.StillLeftOut(en, leftOut);
        if (missing.Count == 0 || string.IsNullOrWhiteSpace(en)) return null;
        int most = Math.Max(Size.MostWords(), Words(en)), least = (int)Math.Ceiling(Words(en) * AddShare);
        var before = Mended(en);
        var cast = Cast(page);
        bool noMan = cast.NoMan && !PictureLineCheck.MentionsMan(en);
        var prompt = ReadingPrompts.AddLeftOut(SceneOf(page), en, missing, Size, story, cast, jpeg is not null, Elsewhere);
        IReadOnlyList<string> blocked = [];
        int tokens = FixTokens;
        foreach (var temperature in FirstTemperatures)
        {
            var reply = await AskAsync(new ChatAsk(null, prompt + ReadingPrompts.Avoid(blocked), jpeg, temperature, tokens), ct).ConfigureAwait(false);
            tokens = More(reply, FixTokens);
            if (ReadingParser.Fix(reply.Content) is not { } raw) { Unreadable("글에 빠진 것 더하기", reply); continue; }
            if (LineFinish.En(raw, Owned) is not { } finished) { blocked = Join(blocked, BlockedIn(raw)); continue; }
            if (finished.Length == 0 || Same(finished, en)) continue;
            int words = Words(finished);
            if (words < least || words > most) continue;
            if (noMan && PictureLineCheck.MentionsMan(finished)) continue;
            if (!Mended(finished).NoWorseThan(before)) continue;
            if (PictureCheck.StillLeftOut(finished, missing).Count >= missing.Count) continue;
            return finished;
        }
        return null;
    }

    /// <summary>그림 없이 묻는 [글에 빠진 것 더하기] 하나가 문맥에서 차지할 어림 토큰(여러 줄을 함께 보낼 때 — <see cref="FixProblemsCost"/>와 함께 쓴다).
    /// 못 쓰는 낱말을 짚는 줄 · 답이 잘려 늘려 묻는 때까지 덮는다.</summary>
    public static int AddLeftOutCost(PageNote page, string en, IReadOnlyList<string> leftOut, bool story, PictureCast cast, SceneLength size = SceneLengths.Default,
        CharacterOwned owned = default)
    {
        const Elsewhere all = Elsewhere.Expression | Elsewhere.Viewpoint | Elsewhere.Pose | Elsewhere.Position | Elsewhere.Clothing | Elsewhere.Props;
        var prompt = ReadingPrompts.AddLeftOut(SceneText(page.Reading.Scene, owned), en, leftOut, size, story, cast, seen: false, all);
        return ChatParallel.Cost(new ChatAsk(null, prompt + ReadingPrompts.AvoidReserve, null, 0, FixRoom(size) * 2));
    }

    /// <summary>그림에 없는 것 고치기(설계 2026-12-26 E · 문장마다 2026-12-27 P): 짚은 곳(<paramref name="unseen"/>)이 든 문장만, 그곳만 빼거나 그림대로 바꾸게 한다 —
    /// 그림을 싣고, 설명과 다르면 그림을 따르게. 문장마다 0.3 → 0.6. 받는 문장: 다르고, 짚은 곳이 줄고, 다른 고칠 것(<see cref="Mend"/>)이 늘지 않고,
    /// 글이 많이 짧아지지 않았다(<see cref="Least"/> — 빼라고 했으니 <see cref="CutShare"/>). 짧게 왔으면 그 수를 짚어 다시 묻는다. 끝내 못 고친 곳은 빼지 않는다(자동이다).
    /// 받으면 뜻도 새로 받는다(못 받으면 빈 뜻). 짚은 곳이 줄지 않았으면 null — 처음 문장 그대로 둔다.</summary>
    public async Task<SceneLine?> FixUnseenAsync(PageNote page, string en, IReadOnlyList<string> unseen, bool story, byte[] jpeg, CancellationToken ct)
    {
        if (unseen.Count == 0) return null;
        LineProblems Measure(string s) => new(LineIssues.Of(s, Owned).Only(Mend), PictureCheck.Remaining(s, unseen), false, 0, null, Words(s), int.MaxValue);
        var start = Measure(en);
        if (start.Unseen.Count == 0) return null;
        var plan = new PatchPlan(Measure, FirstTemperatures, MendRounds, Least(en, story, cuts: true), story, "그림에 없는 것 고치기") { Jpeg = jpeg, AskIssues = false };
        var done = await PatchAsync(page, en, start, plan, ct).ConfigureAwait(false);
        if (!done.Took || done.Left.Unseen.Count >= start.Unseen.Count) return null;
        return new SceneLine(true, done.Text, await MeaningAsync(done.Text, ct).ConfigureAwait(false));
    }

    private static readonly double[] CheckTemperatures = [0.2, 0.4];

    /// <summary>[문제 고치기](설계 2026-12-26 F · 문장마다 2026-12-27 P): 줄의 지금 문제(<paramref name="problems"/>)가 든 문장만 다시 쓰게 하고 나머지 문장은 글자 그대로 둔다 —
    /// 그 그림의 설명과, <paramref name="jpeg"/>가 있으면 그림도(설명과 다르면 그림을 따르게). 태거에 없는 남자는 글 전체에 걸쳐 있어 먼저 글째 뺀다(<see cref="DropManAsync"/>와 같은 질문).
    /// 문장마다 따로 받고 따로 버린다: 받는 문장은 다르고, 그 문장의 문제가 줄고, 어느 종류도 지금보다 늘지 않고(<see cref="LineProblems.NoWorseThan"/>), 글이 많이 짧아지지 않았다
    /// (<see cref="Least"/> — 짧으면 그 문장에 그 수를 짚어 다시 묻는다). 못 받은 문장은 0.3 → 0.6 → 0.9, 받으면 다시 0.3부터. <see cref="ProblemAsks"/>번 물으면 멈춘다.
    /// 못 쓰는 낱말로 버린 답이 있으면 다음 질문에 그 낱말을 짚는다(<see cref="ReadingPrompts.Avoid"/>).
    /// 문제는 줄였는데 글이 짧기만 한 답은 끝내 길게 못 받으면 그 가운데 가장 긴 것을 쓴다(<see cref="ProblemFix.Shrunk"/>).
    /// 그래도 못 고친 문제 낱말 · 그림에 없는 곳은 앱이 그 마디(주절이면 문장째)를 뺀다(<see cref="ProblemFix.Cut"/> — 글이 <see cref="ShrunkShare"/>보다 짧아지면 빼지 않는다, 알림에 밝힌다).
    /// <paramref name="image"/>: 남자 · 손을 다시 셀 태거 점수. 고칠 것이 없으면 묻지 않고 null. 받은 답이 없으면 <see cref="ProblemFix.Line"/>이 null(원래 문장 그대로) —
    /// 까닭은 <see cref="ProblemFix.Miss"/>. 받았으면 끝에 뜻을 한 번 새로 받는다(못 받으면 빈 뜻).</summary>
    public async Task<ProblemFix?> FixProblemsAsync(PageNote page, string en, LineProblems problems, AnalyzedImage? image, bool story, byte[]? jpeg,
        CancellationToken ct)
    {
        if (!problems.Any) return null;
        LineProblems Measure(string s) => LineProblems.Of(s, image, problems.Unseen, Size, Owned);
        int least = Least(en, story, cuts: problems.Man || problems.Unseen.Count > 0 || problems.HandsOver > 0);
        int floor = (int)Math.Ceiling(least * ShrunkShare);
        string current = en;
        var now = problems;
        bool took = false;
        int asks = 0;
        IReadOnlyList<string> blocked = [];
        var manMiss = FixMiss.None;
        if (problems.Man)
        {
            var (dropped, dropAsks, dropBlocked, dropMiss) = await DropManTextAsync(page, en, story, jpeg, ct).ConfigureAwait(false);
            asks += dropAsks;
            blocked = Join(blocked, dropBlocked);
            var after = dropped is null ? null : Measure(dropped);
            if (dropped is null) manMiss = dropMiss;
            else if (Words(dropped) < floor) manMiss = FixMiss.Short;   // 남자 없는 답이 반 가까이 짧다 — 남은 문장 고치기가 원래 글로 남자 말고 다른 것을 고친다
            else if (after!.Count >= now.Count || !after.NoWorseThan(now)) manMiss = FixMiss.NotFewer;
            else (current, now, took) = (dropped, after, true);
        }
        PatchDone? done = null;
        if (now.Any)
        {
            var plan = new PatchPlan(Measure, ProblemTemperatures, ProblemAsks, least, story, "문제 고치기") { Jpeg = jpeg, ShortFloor = floor, CutFloor = floor, Blocked = blocked };
            done = await PatchAsync(page, current, now, plan, ct).ConfigureAwait(false);
            asks += done.Asks;
            blocked = done.Blocked;   // 앞 단계 낱말을 받아 이어 모았다
            if (done.Took) (current, now, took) = (done.Text, done.Left, true);
        }
        // 더 고치지 못한 까닭: 못 쓰는 낱말이 섞였으면 그것(손쓸 수 있는 까닭), 아니면 문장 고치기의 것, 없으면 남자 빼기의 것. 다 고쳤으면 없음
        var why = !now.Any ? FixMiss.None
            : blocked.Count > 0 ? FixMiss.Blocked
            : done is { Miss: not FixMiss.None and var patchMiss } ? patchMiss
            : manMiss != FixMiss.None ? manMiss
            : FixMiss.NotFewer;
        var words = blocked.Count > 0 ? blocked : null;
        if (!took) return new ProblemFix(null, problems, asks, why, words);
        (int, int)? shrunk = Words(current) < least ? (Words(en), Words(current)) : null;
        return new ProblemFix(new SceneLine(true, current, await MeaningAsync(current, ct).ConfigureAwait(false)), now, asks, why, words)
        {
            Shrunk = shrunk,
            Cut = done?.Cut ?? 0,
        };
    }

    /// <summary>[문제 고치기]가 끝내 길게 못 받았을 때 쓰는 짧은 답의 하한 — 받는 하한(<see cref="Least"/>)의 이만큼(설계 2026-12-27 N).
    /// 그보다 짧으면 글이 반 가까이 줄어 그림을 덜 그린다 — 문제를 남기고 원래 문장을 둔다.</summary>
    public const double ShrunkShare = 0.6;

    /// <summary>[문제 고치기] 한 번에 묻는 가장 많은 수(남자 빼기는 빼고) — 문장마다 고친 뒤 남은 문장을 이어 고치는 것까지(설계 2026-12-27).</summary>
    public const int ProblemAsks = 6;

    /// <summary>[문제 고치기]의 온도: 문장마다, 받으면 처음부터, 연달아 못 받으면 다음 것 — 다 쓰면 그 문장은 더 묻지 않는다. 다시 눌러도 0.3이라 같은 답이 나오던 것에 0.9를 더했다.</summary>
    private static readonly double[] ProblemTemperatures = [0.3, 0.6, 0.9];

    /// <summary>그림 없이 묻는 [문제 고치기] 하나가 문맥에서 차지할 어림 토큰 — 여러 줄을 함께 보낼 때 동시 개수를 정한다(설계 2026-12-26 G).
    /// 문장마다 묻는 질문의 가장 큰 꼴(<see cref="PatchCost"/>)과 남자 빼기 질문 가운데 큰 쪽. 답이 잘려 늘려 묻는 때(<see cref="More"/>) · 못 쓰는 낱말이나 짧은 답을
    /// 짚어 다시 묻는 때까지 덮는다. 뜻 받기는 그 뒤에 따로 묻는다(더 작다).</summary>
    public static int FixProblemsCost(PageNote page, string en, LineProblems problems, bool story, PictureCast cast, SceneLength size = SceneLengths.Default,
        CharacterOwned owned = default)
    {
        var scene = SceneText(page.Reading.Scene, owned);
        int patch = PatchCost(scene, en, problems, size, story, cast, owned: owned);
        if (!problems.Man) return patch;
        int drop = ChatParallel.Cost(new ChatAsk(null, ReadingPrompts.DropMan(scene, en, size, story, cast) + ReadingPrompts.AvoidReserve + ReadingPrompts.LongerReserve, null,
            FirstTemperatures[0], FixRoom(size) * 2));
        return Math.Max(patch, drop);
    }

    /// <summary>그림 없이 묻는 [다시 받기] 하나(<see cref="RetryPictureLineAsync"/> · 이어지는 작품이면 <see cref="RetryLineAsync"/>)가 문맥에서 차지할 어림 토큰 —
    /// 여러 줄을 함께 보낼 때 동시 개수를 정한다(설계 2026-12-26 H). 답이 잘려 늘려 묻는 때(<see cref="More"/>)와, 받은 줄을 바로 고치는
    /// 자동 다듬기(<see cref="MendAsync"/> — 받을 줄은 앞 문장 <paramref name="previousEn"/>만 하다고 본다)까지 덮는다. 요청은 차례로라 둘 중 큰 쪽이다.</summary>
    public int RetryCost(PageNote page, bool story, string premise, string previousEn)
    {
        var (prompt, tokens) = story ? (LinePrompt(premise, page), LineTokens) : (PicturePrompt(page), PictureTokens);
        int retry = ChatParallel.Cost(new ChatAsk(null, prompt + ReadingPrompts.AvoidReserve, null, RetryTemperatures[0], tokens * 2));
        return Math.Max(retry, Math.Max(MendCost(page, previousEn, story), KoreanCost(previousEn)));
    }

    /// <summary>[뜻 받기] 하나(<see cref="KoreanAsync"/>)가 문맥에서 차지할 어림 토큰(설계 2026-12-26 H).</summary>
    public static int KoreanCost(string en) => ChatParallel.Cost(KoreanAsk(en));

    /// <summary>[다시 받기] 뒤의 자동 다듬기(설계 2026-12-26 F): 처음 분석과 같이 고른 종류(<see cref="Mend"/>)의 문제 낱말만 고친다(<see cref="FixLineAsync"/>).
    /// 고칠 것이 없거나 받을 답이 없으면 null. 고치면 뜻도 새로 받는다.</summary>
    public async Task<SceneLine?> MendAsync(PageNote page, SceneLine line, bool story, CancellationToken ct)
    {
        if (!NeedsFix(line, Mend, Owned)) return null;
        var mended = await FixLineAsync(page, line.En, story, ct).ConfigureAwait(false);
        return mended is null ? null : line with { En = mended, Ko = await MeaningAsync(mended, ct).ConfigureAwait(false) };
    }

    /// <summary>남자를 뺀 문장은 처음 낱말 수의 이만큼은 되어야 바로 받는다. 남자 몫이 빠지니 다시 받기(<see cref="FullShare"/>) · 다듬기(<see cref="FixShare"/>)보다 낮다
    /// (빼라고 한 것이 있는 고치기 <see cref="CutShare"/>와 같다).</summary>
    public const double DropShare = 0.7;

    /// <summary>고칠 것이 있는 줄의 수(<see cref="FixLinesAsync"/>가 묻는 줄) — 부르는 쪽이 진행 막대에 쓴다.</summary>
    public static int ToFix(IReadOnlyList<SceneLine?> lines, IssueKinds kinds = IssueKinds.All, CharacterOwned owned = default) =>
        lines.Count(l => NeedsFix(l, kinds, owned));

    /// <summary>여러 줄을 다듬는다(<see cref="FixLineAsync"/>). 결과는 <paramref name="lines"/> 순서로 고친 줄, 고치지 않았거나 못 고친 줄은 null.
    /// 고친 줄은 같은 모델에게 고친 영어의 한국어 뜻을 새로 받는다(<see cref="KoreanAsync"/> — 고치기는 영어만 묻고, 처음 뜻은 고친 문장과 어긋난다).
    /// 뜻을 못 받으면(한글이 아님 · 오류) 뜻만 비운다 — 고친 영어는 그대로.
    /// 이야기 쪽 · 못 받은 줄 · 빈 줄 · 고칠 것 없는 줄은 묻지 않는다. 한 줄의 오류는 그 줄만 null로 두고, 연달아 <see cref="ErrorStreak"/>번이면
    /// 나머지는 묻지 않는다(서버가 멎었다). 멈추면(취소) 예외를 올린다. <paramref name="done"/>에는 끝난 수를 알린다.
    /// <paramref name="oneAtATime"/>: 그림을 실은 단계처럼 문맥이 작아 한꺼번에 묻지 못할 때.</summary>
    public async Task<SceneLine?[]> FixLinesAsync(IReadOnlyList<PageNote> pages, IReadOnlyList<SceneLine?> lines, bool story, IProgress<int>? done,
        CancellationToken ct, bool oneAtATime = false)
    {
        var result = new SceneLine?[lines.Count];
        var todo = Enumerable.Range(0, Math.Min(pages.Count, lines.Count)).Where(i => NeedsFix(lines[i], Mend, Owned)).ToList();
        if (todo.Count == 0) return result;
        int degree = oneAtATime ? 1 : ChatParallel.Degree(todo.Select(i => MendCost(pages[i], lines[i]!.En, story)).Max());
        var gate = new object();
        int finished = 0, streak = 0;
        await ChatParallel.MapAsync(todo, degree, async (i, _, token) =>
        {
            lock (gate)
                if (streak >= ErrorStreak) return 0;   // 서버가 멎었다 — 기다리던 것은 묻지 않는다
            try
            {
                var mended = await FixLineAsync(pages[i], lines[i]!.En, story, token).ConfigureAwait(false);
                var ko = mended is null ? "" : await MeaningAsync(mended, token).ConfigureAwait(false);
                lock (gate)
                {
                    result[i] = mended is null ? null : lines[i]! with { En = mended, Ko = ko };
                    streak = 0;
                    done?.Report(++finished);
                }
            }
            catch (Exception ex) when (!token.IsCancellationRequested)   // 서버 오류 · 제한 시간 — 그 줄만. 멈춘 것(취소)은 그대로 올린다
            {
                Log?.Invoke($"문장 분석 · 문장 다듬기: 한 줄을 건너뜀 — {ex.GetType().Name}");
                lock (gate)
                {
                    streak++;
                    done?.Report(++finished);
                }
            }
            return 0;
        }, ct).ConfigureAwait(false);
        return result;
    }

    /// <summary>고친 줄의 뜻. 오류면 빈 글(고친 영어는 받는다 — 서버가 멎었으면 다음 줄의 고치기가 알린다). 멈춘 것(취소)은 그대로 올린다.</summary>
    private async Task<string> MeaningAsync(string en, CancellationToken ct)
    {
        try { return await KoreanAsync(en, ct).ConfigureAwait(false); }
        catch (Exception ex) when (!ct.IsCancellationRequested)
        {
            Log?.Invoke($"문장 분석 · 고친 문장의 뜻: 받지 못함 — {ex.GetType().Name}");
            return "";
        }
    }

    private static bool NeedsFix(SceneLine? line, IssueKinds kinds, CharacterOwned owned) =>
        line is { NudeOrSex: true, En.Length: > 0 } && LineIssues.Of(line.En, owned).Only(kinds).Any;

    /// <summary>고친 문장은 처음 낱말 수의 이만큼은 되어야 받는다 — 문제 낱말만 고치라고 했는데 많이 짧으면 자세한 것을 버린 것이다.
    /// 예전 0.6은 사용자가 본 "고치면 글이 너무 짧다"(2026-12-27)를 막지 못했다.</summary>
    public const double FixShare = 0.85;

    /// <summary>남자 · 그림에 없는 곳 · 넘는 손처럼 빼라고 한 것이 있을 때의 몫 — 뺀 만큼 짧아질 수 있다(남자 빼기 <see cref="DropShare"/>와 같다).</summary>
    public const double CutShare = 0.7;

    /// <summary>너무 길어 줄이라고 했을 때: 고른 길이 한도(<see cref="SceneLengths.Words"/>)의 이만큼은 남긴다.</summary>
    public const double TrimShare = 0.8;

    /// <summary>고친 답이 지켜야 할 낱말 수.</summary>
    private int Least(string en, bool story, bool cuts) => Words(en) > Size.MostWords()
        ? (int)Math.Ceiling(Size.Words(story) * TrimShare)
        : (int)Math.Ceiling(Words(en) * (cuts ? CutShare : FixShare));

    /// <summary>자동 다듬기 하나(<see cref="FixLineAsync"/>)가 문맥에서 차지할 어림 토큰 — 문장마다 묻는 질문의 가장 큰 꼴(<see cref="PatchCost"/>).</summary>
    private int MendCost(PageNote page, string en, bool story) => PatchCost(SceneOf(page), en, Mended(en), Size, story, Cast(page), owned: Owned);

    /// <summary>문장 하나의 한국어 뜻(손으로 고친 문장 · 앱이 고친 문장 · JoyCaption이 쓴 글에 쓴다). 한글로 안 오면 빈 글.
    /// 답 길이는 글 길이에 맞춘다(<see cref="KoreanTokens"/> — 긴 장면 설명은 짧은 한도면 잘려 못 받았다).</summary>
    public async Task<string> KoreanAsync(string en, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(en)) return "";
        var reply = await AskAsync(KoreanAsk(en), ct).ConfigureAwait(false);
        return ReadingParser.Korean(reply.Content) is { } ko && ReadingParser.IsKorean(ko) ? LineFinish.Ko(ko) : "";
    }

    private static ChatAsk KoreanAsk(string en) => new(null, ReadingPrompts.ToKorean(en.Trim()), null, 0.2, KoreanTokens(en));

    /// <summary>뜻 답의 길이: 영어 낱말마다 3토큰(한국어는 토큰을 더 쓴다) + JSON 틀, <see cref="KoreanTokensMin"/>~<see cref="KoreanTokensMax"/>.
    /// 그림을 싣는 서버(문맥 4,096)에서도 긴 묘사 질문과 함께 들어간다.</summary>
    private static int KoreanTokens(string en) => Math.Clamp(Words(en) * 3 + 64, KoreanTokensMin, KoreanTokensMax);

    public const int KoreanTokensMin = 400;
    public const int KoreanTokensMax = 2000;

    /// <summary>글 여러 개의 한국어 뜻(<see cref="KoreanAsync"/>) — JoyCaption이 쓴 장면 설명 · 문장처럼 영어만 받은 것(설계 2026-12-24).
    /// 결과는 넣은 순서, 빈 글 · 한글이 아닌 답 · 오류는 빈 뜻(그것만 — [뜻 받기]로 받는다). 빈 글은 묻지 않고 진행에도 세지 않는다.
    /// 연달아 <see cref="ErrorStreak"/>번 오류면 나머지는 묻지 않는다(서버가 멎었다). 멈추면(취소) 예외를 올린다.
    /// <paramref name="oneAtATime"/>: 그림을 싣는 서버처럼 처리 칸이 하나일 때.</summary>
    public async Task<string[]> MeaningsAsync(IReadOnlyList<string> texts, IProgress<int>? done, CancellationToken ct, bool oneAtATime = false)
    {
        var result = texts.Select(_ => "").ToArray();
        var todo = Enumerable.Range(0, texts.Count).Where(i => !string.IsNullOrWhiteSpace(texts[i])).ToList();
        if (todo.Count == 0) return result;
        int degree = oneAtATime ? 1 : ChatParallel.Degree(todo.Select(i => KoreanAsk(texts[i])));
        var gate = new object();
        int finished = 0, streak = 0;
        await ChatParallel.MapAsync(todo, degree, async (i, _, token) =>
        {
            lock (gate)
                if (streak >= ErrorStreak) return 0;   // 서버가 멎었다 — 기다리던 것은 묻지 않는다
            try
            {
                var ko = await KoreanAsync(texts[i], token).ConfigureAwait(false);
                lock (gate)
                {
                    result[i] = ko;
                    streak = 0;
                    done?.Report(++finished);
                }
            }
            catch (Exception ex) when (!token.IsCancellationRequested)   // 서버 오류 · 제한 시간 — 그것만. 멈춘 것(취소)은 그대로 올린다
            {
                Log?.Invoke($"문장 분석 · 뜻 받기: 하나를 건너뜀 — {ex.GetType().Name}");
                lock (gate)
                {
                    streak++;
                    done?.Report(++finished);
                }
            }
            return 0;
        }, ct).ConfigureAwait(false);
        return result;
    }

    /// <summary>뜻을 채울 장면 설명: 그림 설명 모델(JoyCaption · ToriiGate)이 쓰고(<see cref="ImageReading.DescribedBy"/>) 설명이 있고 뜻이 빈 읽기. 같은 읽기는 한 번.</summary>
    public static List<ImageReading> UnmeantScenes(IEnumerable<PageNote> pages) =>
        pages.Select(p => p.Reading)
            .Where(r => ReadMode.IsCaptionModel(r.DescribedBy) && !string.IsNullOrWhiteSpace(r.Scene) && r.SceneKo.Length == 0)
            .Distinct(ReferenceEqualityComparer.Instance).Cast<ImageReading>().ToList();

    /// <summary>장면 설명의 뜻(<see cref="MeaningsAsync"/>)을 그 읽기에 제자리로 채운다 — 보기용이라 영어 · 문장에는 손대지 않는다
    /// (설명이 바뀌면 늘 새 읽기라 뜻이 어긋나지 않는다). 받은 수.</summary>
    public async Task<int> MeanScenesAsync(IReadOnlyList<ImageReading> readings, IProgress<int>? done, CancellationToken ct, bool oneAtATime = false)
    {
        var got = await MeaningsAsync(readings.Select(r => r.Scene).ToList(), done, ct, oneAtATime).ConfigureAwait(false);
        int meant = 0;
        for (int i = 0; i < readings.Count; i++)
            if (got[i].Length > 0)
            {
                readings[i].SceneKo = got[i];
                meant++;
            }
        return meant;
    }

    /// <summary>뜻이 빈 장면 줄(영어가 있는 것)의 수 — JoyCaption만으로 받은 줄.</summary>
    public static int Unmeant(IReadOnlyList<SceneLine?> lines) => lines.Count(Unmeant);

    private static bool Unmeant(SceneLine? line) => line is { NudeOrSex: true, En.Length: > 0, Ko.Length: 0 };

    /// <summary>뜻이 빈 장면 줄(<see cref="Unmeant(IReadOnlyList{SceneLine?})"/>)의 뜻을 채운다(<see cref="MeaningsAsync"/>). 받은 수.</summary>
    public async Task<int> MeanLinesAsync(LineAnswers into, IProgress<int>? done, CancellationToken ct)
    {
        var todo = Enumerable.Range(0, into.Lines.Length).Where(i => Unmeant(into.Lines[i])).ToList();
        var got = await MeaningsAsync(todo.Select(i => into.Lines[i]!.En).ToList(), done, ct).ConfigureAwait(false);
        int meant = 0;
        lock (into.Gate)
            for (int k = 0; k < todo.Count; k++)
                if (got[k].Length > 0)
                {
                    into.Lines[todo[k]] = into.Lines[todo[k]]! with { Ko = got[k] };
                    meant++;
                }
        return meant;
    }

    /// <summary>넣을 수 있는 답인가(<see cref="Finished"/> 뒤에 영어가 남는다).</summary>
    private bool Usable(SceneLine line) => Finished(line).En.Length > 0;

    /// <summary>답의 영어를 버리게 한 못 쓰는 낱말(<see cref="SentenceGuard.Blocking"/>) — 다음 질문에 짚어 준다(설계 2026-12-27). 없으면 빈 목록.</summary>
    private static IReadOnlyList<string> BlockedIn(string en) => SentenceGuard.Blocking(SentenceGuard.Clean(en));

    private static IReadOnlyList<string> Join(IReadOnlyList<string> kept, IReadOnlyList<string> found) =>
        found.Count == 0 ? kept : kept.Concat(found).Distinct(StringComparer.OrdinalIgnoreCase).ToList();

    /// <summary>쓸 문장이 없는 줄(참 + 빈 문장)에 버린 답의 못 쓰는 낱말을 붙인다 — 알림이 그 낱말을 말한다(<see cref="SceneLine.Blocked"/>). 다른 줄은 그대로.</summary>
    [return: System.Diagnostics.CodeAnalysis.NotNullIfNotNull(nameof(line))]
    private static SceneLine? WithBlocked(SceneLine? line, IReadOnlyList<string> blocked) =>
        line is { NudeOrSex: true, En.Length: 0 } && blocked.Count > 0 ? line with { Blocked = blocked } : line;

    /// <summary>받은 답을 넣을 꼴로: 이야기 쪽이면 빈 문장, 금지어를 못 고치면 참 + 빈 문장.</summary>
    private SceneLine Finished(SceneLine line)
    {
        if (!line.NudeOrSex) return new SceneLine(false, "", "");
        var (en, ko) = LineFinish.Line(line.En, line.Ko, Owned);
        return string.IsNullOrEmpty(en) ? new SceneLine(true, "", "") : new SceneLine(true, en, ko);
    }

    /// <param name="oneAtATime">그림을 싣는 단계처럼 서버의 처리 칸이 하나일 때.</param>
    private static async Task EachAsync(IReadOnlyList<PageNote> pages, Func<PageNote, string> prompt, int tokens,
        Func<PageNote, CancellationToken, Task<SceneLine?>> ask, LineAnswers into, IProgress<int>? done, CancellationToken ct, bool oneAtATime = false)
    {
        // 가장 큰 쪽의 질문으로 동시 개수를 정한다(재시도는 그 요청 안에서 차례로).
        int degree = oneAtATime ? 1
            : ChatParallel.Degree(pages.Select(p => ChatParallel.Cost(new ChatAsk(null, prompt(p) + ReadingPrompts.AvoidReserve, null, 0, tokens))).DefaultIfEmpty(0).Max());
        int finished = 0;
        await ChatParallel.MapAsync(pages, degree, async (page, index, token) =>
        {
            if (into.GaveUp) return 0;   // 서버가 멎었다 — 기다리던 것은 묻지 않는다
            try
            {
                var line = await ask(page, token).ConfigureAwait(false);
                lock (into.Gate)
                {
                    into.Answer(index, line);
                    done?.Report(++finished);
                }
            }
            catch (Exception ex) when (!token.IsCancellationRequested)   // 서버 오류 · 제한 시간 — 그 줄만. 멈춘 것(취소)은 그대로 올린다
            {
                lock (into.Gate)
                {
                    into.Fail(index, ex);
                    done?.Report(++finished);
                }
            }
            return 0;
        }, ct).ConfigureAwait(false);
    }

    /// <summary>답이 최대 길이에서 잘렸으면 다음 물음은 두 배로 — 같은 길이면 또 잘린다.</summary>
    private static int More(ChatReply reply, int tokens) => reply.FinishReason == LengthFinish ? tokens * 2 : tokens;

    private void Unreadable(string what, ChatReply reply) =>
        Log?.Invoke($"문장 분석 · {what}: 답을 읽지 못함 — 끝난 이유 {reply.FinishReason ?? "없음"}, {reply.Content.Length}자");

    private const int PageTokens = 1400;      // 80~250낱말 묘사 + 대사
    // JoyCaption 긴 묘사: 자세히부터는 자세를 부위마다 더 물어 길다(O) — 짧게는 예전 700 그대로
    private int CaptionTokens => SceneLengths.Known(Size) == SceneLength.Short ? 700 : 900;
    // ToriiGate: 짧게는 짧은 틀, 그 밖에는 2~5단락의 긴 틀 — 그림(약 2,000토큰)과 함께 4,096칸 문맥에 들어가게 1,200에서 멈추고 문장 끝까지 자른다
    private int ToriiTokens => SceneLengths.Known(Size) == SceneLength.Short ? 600 : 1200;
    private const int CheckTokens = 400;      // 짚은 곳 몇 개(문장에서 베낀 말)와 글에 빠진 것 셋까지

    // 답의 토큰 한도는 고른 길이를 따른다(설계 2026-12-27 N) — 짧게는 예전 값 그대로(60낱말: JoyCaption 400 · 그림 520 · 작품 50낱말 400 · 고치기 300).
    private int CaptionLineTokens => Size.Words(story: false) * 5 + 100;   // 글 그대로 + 여유
    private int LineTokens => Size.Words(story: true) * 6 + 100;           // 한국어 뜻까지
    private int PictureTokens => Size.Words(story: false) * 6 + 160;       // 한국어 뜻까지, 전제 몫까지 담아 길다
    private int FixTokens => FixRoom(Size);

    /// <summary>고치기 답(영어만)의 토큰 한도.</summary>
    private static int FixRoom(SceneLength size) => size.Words(story: false) * 3 + 120;

    // 읽어 둔 설명에 생김새가 있으면 모델이 따라 쓴다 — 묻기 전에 덜어 낸다(이미 읽어 둔 그림에도 바로 듣는다). 캐릭터 몫(옷 · 가슴 크기)도 함께.
    private string SceneOf(PageNote page) => SceneText(page.Reading.Scene, Owned);

    private static string SceneText(string scene, CharacterOwned owned)
    {
        var looks = LookWords.Strip(scene, owned.BreastSize);
        return owned.Clothing ? ClothingWords.Strip(looks, owned.Keep) : looks;
    }

    private string LinePrompt(string premise, PageNote page, bool seen = false) =>
        ReadingPrompts.Line(premise, string.Join(" / ", page.Reading.Text), SceneOf(page), Tags(page), Elsewhere, seen, Cast(page), Size, Concept);

    private string PicturePrompt(PageNote page, bool seen = false) =>
        ReadingPrompts.Picture(SceneOf(page), Tags(page), Elsewhere, seen, Cast(page), Size, Concept);

    private string Tags(PageNote page) => TagsOf?.Invoke(page.ImageId) ?? "";

    private PictureCast Cast(PageNote page) => CastOf?.Invoke(page.ImageId) ?? PictureCast.Unknown;

    private static bool HasBanned(params string[] texts) => texts.Any(t => SentenceGuard.FindBanned(t).Count > 0);
}
