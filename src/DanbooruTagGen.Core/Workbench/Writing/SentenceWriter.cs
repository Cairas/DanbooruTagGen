using System.Globalization;
using DanbooruTagGen.Core.Meaning;
using DanbooruTagGen.Core.Workbench.Reading;

namespace DanbooruTagGen.Core.Workbench.Writing;

/// <summary>모델에게 줄 맥락. <see cref="Existing"/>은 레시피에 든 모든 문장(가중치 없이) — 겹치는 후보를 거르고, 피하라고 알린다.
/// <see cref="ShowConcept"/>가 false면 모델에게 컨셉 이름·전제·자리 내용·피할 문장을 보이지 않는다(요청한 표현만 쓰게).
/// 그래도 <see cref="Existing"/>과 겹치는 후보는 앱이 받은 뒤 거른다. <see cref="Subject"/>는 주인공("the woman")—
/// 컨셉을 숨겨도 이것만은 알린다(실측: 숨기자 주인공을 남자로 썼다). <see cref="Focus"/>: 후보끼리 무엇으로 다르게 할지(<see cref="WriterFocus"/>).</summary>
public sealed record WriterContext(string RecipeName, IReadOnlyList<string> Premises, string TargetDescription,
    IReadOnlyList<string> TargetContent, IReadOnlyList<string> Existing, bool ShowConcept = true, string? Subject = null,
    IReadOnlyList<string>? Scene = null, WriterFocus Focus = WriterFocus.Request)
{
    /// <summary>전제를 쓴다 — 자세 · 장소는 장면에 맡기는 지시를 쓴다.</summary>
    public bool IsPremise => Focus == WriterFocus.Premise;

    /// <summary>컨셉 바탕(설계 2026-12-29 AG): 맡은 칸은 요청이 묻지 않으면 쓰지 않고, 그림 바탕의 축은 장면이 비워 둔 것만 더한다.</summary>
    public ConceptBase Base { get; init; } = ConceptBase.None;

    /// <summary>축 자리(변주 축 · 새 축 · 공용 풀) — 어느 장면에나 붙는다. 아니면 카드 자리 또는 전제(<see cref="IsPremise"/>).</summary>
    public bool ForAxis { get; init; }
}

/// <summary>후보끼리 다르게 할 범위(설계 2026-12-09). Request: 요청한 것 안에서만(변주 축 · 카드에 더하기),
/// Scenes: 요청이 열어 둔 부분에서(새 장면 카드), Premise: 인물 · 관계 · 상황(전제).</summary>
public enum WriterFocus { Request, Scenes, Premise }

public enum WriterFailure { None, Refused, Unreadable }

/// <summary>후보 한 묶음. 하나도 못 남겼을 때만 <see cref="Failure"/>가 None이 아닐 수 있다. <see cref="Dropped"/>는 뺀 까닭별 개수.
/// <see cref="Understood"/>는 모델이 요청을 어떻게 읽었는지(영어 한 줄) — 창에 보여 오해를 바로 알아채게 한다.
/// <see cref="DroppedDirections"/>: 퍼뜨리기에서 빠진 방향(마지막으로 읽은 답 기준) — 보고가 방향 이름으로 말한다.
/// <see cref="Repeats"/>: 묶음 후보 대부분에 되풀이된 낱말(<see cref="WriterRepeats"/>) — 창이 [다른 말로]를 보인다.</summary>
public sealed record WriterBatch(IReadOnlyList<WriterCandidate> Candidates, IReadOnlyDictionary<DropReason, int> Dropped, WriterFailure Failure,
    string? Understood = null, IReadOnlyList<DroppedDirection>? DroppedDirections = null)
{
    public IReadOnlyList<WriterRepeat> Repeats { get; init; } = Array.Empty<WriterRepeat>();
}

/// <summary>퍼뜨리기에서 빠진 방향 하나와 그 까닭.</summary>
public sealed record DroppedDirection(string Label, DropReason Reason);

public enum RefineOutcome { Changed, Unchanged, Refused, Unreadable, Dropped }

public sealed record RefineResult(WriterCandidate? Candidate, RefineOutcome Outcome, DropReason? Reason = null);

/// <summary>말로 문장 만들기(설계: 후보 여러 개 + 한 줄 다듬기). 한 묶음은 모델을 최대 세 번 부른다:
/// 처음 → (못 읽으면 차게 한 번 / 다 거절이면 성인 도구 지시를 붙여 한 번) → 걸러져 모자라면 한 번 채우기.
/// 모든 질문·답·뺀 까닭은 <paramref name="log"/>로 내보낸다(앱이 파일에 적는다).
/// <paramref name="meaning"/>이 있으면 남은 후보 중 이미 있는 문장 · 다른 후보와 뜻이 거의 같은 것에 표시를 단다(<see cref="WriterMeaning"/>, 빼지 않음).</summary>
public sealed partial class SentenceWriter(ILlmChat chat, Action<string>? log = null, IMeaning? meaning = null)
{
    /// <summary>호출 하나에 맡기는 후보 개수. 답 한도는 개수에 맞춰 늘린다(<see cref="TokensFor"/>). 더 많이는 <see cref="WriterBulk"/>가 나눠 받는다.</summary>
    public const int DefaultCount = 5;
    public const int MaxCount = 20;
    private const int MaxCalls = 3;
    private const double BatchTemp = 0.8, BatchFormatRetryTemp = 0.4, BatchRefusalRetryTemp = 1.0;
    private const double RefineTemp = 0.4, RefineFormatRetryTemp = 0.2, RefineRefusalRetryTemp = 0.8, RefineUnchangedRetryTemp = 0.8;
    // 다듬기 답은 바꿀 점 · 영어 · 한국어 — 장면 문장(2~3문장)이면 200토큰에서 잘렸다(2026-12-24).
    private const int BatchTokens = 900, TokensPerCandidate = 180, RefineTokens = 600;
    /// <summary>퍼뜨리기 답 한도: 6방향 × (영어 + 한국어)라 묶음 답보다 길다.</summary>
    public const int SpreadTokens = 1500;

    private static int TokensFor(int count) => Math.Max(BatchTokens, TokensPerCandidate * count);

    /// <param name="banned">[다른 말로]: 쓰지 말라고 할 낱말(앞 묶음에서 되풀이된 것).</param>
    /// <param name="overused">많이 받기: 앞 묶음들에 너무 자주 나온 낱말. 권하기만 하고 거르지 않는다.</param>
    public async Task<WriterBatch> CandidatesAsync(string request, WriterContext ctx, IReadOnlyList<string> shown, CancellationToken ct,
        int count = DefaultCount, IReadOnlyList<string>? banned = null, IReadOnlyList<string>? overused = null)
    {
        int size = Math.Clamp(count, 1, MaxCount);
        var kept = new List<WriterCandidate>();
        var dropped = new Dictionary<DropReason, int>();
        var failure = WriterFailure.None;
        string? system = null;
        double temp = BatchTemp;
        bool formatRetried = false, refusalRetried = false, toppedUp = false;
        string? understood = null;

        for (int calls = 0; calls < MaxCalls && kept.Count < size; calls++)
        {
            int want = size - kept.Count;
            var avoid = ctx.Existing.Concat(shown).Concat(kept.Select(k => k.En)).ToList();
            var reply = await AskAsync(system, WriterPrompts.Batch(request, ctx, avoid, want, banned, overused), temp, TokensFor(want), WriterPrompts.BatchSchema(want), ct);

            understood ??= WriterParser.Understood(reply.Content);
            var items = WriterParser.Candidates(reply.Content);
            if (items is null || items.Count == 0)
            {
                failure = WriterFailure.Unreadable;
                Log("unreadable");
                if (formatRetried) break;
                formatRetried = true;
                temp = BatchFormatRetryTemp;
                continue;
            }

            int refusals = 0;
            foreach (var item in items)
            {
                if (kept.Count >= size) break;
                var (ok, reason) = WriterFilter.Check(item, ctx.Existing.Concat(shown).Concat(kept.Select(k => k.En)).ToList());
                if (ok is not null && banned is { Count: > 0 } && WriterRepeats.Uses(ok.En, banned)) (ok, reason) = (null, DropReason.Avoided);
                if (ok is not null) { kept.Add(ok); continue; }
                dropped[reason!.Value] = dropped.GetValueOrDefault(reason.Value) + 1;
                if (reason == DropReason.Refusal) refusals++;
                Log($"drop {reason}: {item.En}");
            }

            if (refusals == items.Count)
            {
                failure = WriterFailure.Refused;
                if (refusalRetried) break;
                refusalRetried = true;
                system = WriterPrompts.System;
                temp = BatchRefusalRetryTemp;
                continue;
            }

            failure = WriterFailure.None;
            if (kept.Count >= size || toppedUp) break;
            toppedUp = true;
            temp = BatchTemp;
        }
        // 이해한 요청 · 요청의 낱말은 표시만, 전제 · 주인공 낱말은 아예 뺀다
        var asked = new[] { understood, request };
        var context = ctx.Premises.Append(ctx.Subject);
        kept = await MarkAsync(kept, ctx.Existing, shown, ct);
        return new WriterBatch(kept, dropped, kept.Count > 0 ? WriterFailure.None : failure, understood)
        {
            Repeats = WriterRepeats.Find(kept.Select(k => k.En).ToList(), asked, banned, context),
        };
    }

    /// <summary>방향마다 하나씩 받는다(설계 2026-12-08). 채워 넣기 호출은 없다 — 빠진 방향은 이름과 까닭으로 보고한다.
    /// 형식 오류와 "읽은 방향 전부 거절"은 묶음과 같은 규칙으로 한 번씩 다시 묻는다.</summary>
    public async Task<WriterBatch> SpreadAsync(string request, WriterContext ctx, IReadOnlyList<string> shown,
        IReadOnlyList<WriterDirection> directions, CancellationToken ct)
    {
        var dropped = new Dictionary<DropReason, int>();
        var failure = WriterFailure.None;
        string? system = null;
        double temp = BatchTemp;
        bool formatRetried = false, refusalRetried = false;
        string? understood = null;
        var avoid = ctx.Existing.Concat(shown).ToList();

        for (int calls = 0; calls < MaxCalls; calls++)
        {
            var reply = await AskAsync(system, WriterPrompts.Spread(request, ctx, avoid, directions), temp, SpreadTokens,
                WriterPrompts.SpreadSchema(directions), ct);
            understood ??= WriterParser.Understood(reply.Content);
            var items = WriterParser.Spread(reply.Content, directions);
            if (items is null || items.All(i => i.En.Trim().Length == 0))
            {
                failure = WriterFailure.Unreadable;
                Log("unreadable");
                if (formatRetried) break;
                formatRetried = true;
                temp = BatchFormatRetryTemp;
                continue;
            }

            var kept = new List<WriterCandidate>();
            var lost = new List<DroppedDirection>();
            foreach (var item in items)
            {
                var (ok, reason) = WriterFilter.Check(item, avoid.Concat(kept.Select(k => k.En)).ToList());
                if (ok is not null) { kept.Add(ok); continue; }
                dropped[reason!.Value] = dropped.GetValueOrDefault(reason.Value) + 1;
                lost.Add(new DroppedDirection(item.Direction ?? "", reason.Value));
                Log($"drop {item.Direction} {reason}: {item.En}");
            }

            var answered = lost.Where(l => l.Reason != DropReason.Empty).ToList();
            if (kept.Count == 0 && answered.Count > 0 && answered.All(l => l.Reason == DropReason.Refusal))
            {
                failure = WriterFailure.Refused;
                if (refusalRetried) break;
                refusalRetried = true;
                system = WriterPrompts.System;
                temp = BatchRefusalRetryTemp;
                continue;
            }
            kept = await MarkAsync(kept, ctx.Existing, shown, ct);
            return new WriterBatch(kept, dropped, WriterFailure.None, understood, lost);
        }
        return new WriterBatch(Array.Empty<WriterCandidate>(), dropped, failure, understood, Array.Empty<DroppedDirection>());
    }

    /// <summary>다듬기 첫 질문이 문맥에서 차지할 어림 토큰(<see cref="ChatParallel.Cost"/>) — 여러 줄을 동시에 보낼 때 개수를 정한다.
    /// 다시 묻는 질문도 길이가 거의 같다(한 줄이 더 붙을 뿐).</summary>
    /// <param name="maxWords">부르는 쪽 낱말 한도 — 카드 한도보다 크면 긴 줄로 묻는다(<see cref="KeepsLength"/>).</param>
    public static int RefineCost(WriterCandidate original, string instruction, string request, WriterContext ctx, int maxWords = WriterFilter.MaxWords) =>
        ChatParallel.Cost(new ChatAsk(null, WriterPrompts.Refine(original, instruction, request, ctx, keepLength: KeepsLength(maxWords)), null, RefineTemp,
            RefineTokensFor(maxWords), WriterPrompts.RefineSchemaFor(maxWords)));

    /// <summary>긴 줄(설계 2026-12-30 AK): 부르는 쪽 한도가 카드 한도보다 크면 문장 분석의 장면 · 전제다 — 지금 길이를 지키게 묻는다.</summary>
    private static bool KeepsLength(int maxWords) => maxWords > WriterFilter.MaxWords;

    /// <summary>답 토큰: 긴 줄은 한도×8(바꿀 점 · 영어 · 한국어가 다 들어가게 — 600에서 잘렸다).</summary>
    private static int RefineTokensFor(int maxWords) => KeepsLength(maxWords) ? Math.Max(RefineTokens, maxWords * 8) : RefineTokens;

    /// <summary>많이 짧아짐: 원문이 <see cref="ShrinkFloor"/>낱말 이상인데 답이 그 60% 밑.</summary>
    private static bool Shrank(int originalWords, string en) => originalWords >= ShrinkFloor && WriterPrompts.WordCount(en) < originalWords * 0.6;

    private const int ShrinkFloor = 30;

    /// <summary>고칠 말이 줄이거나 빼라고 하는가 — 그러면 짧은 답이 맞다.</summary>
    [System.Text.RegularExpressions.GeneratedRegex(@"짧|줄여|줄이|간단|간결|빼|지워|지우|없애|생략|덜어|short|brief|trim|remov|cut|drop|delet",
        System.Text.RegularExpressions.RegexOptions.IgnoreCase)]
    private static partial System.Text.RegularExpressions.Regex AsksShorter();

    /// <summary>한 줄 지시로 후보 하나를 다시 쓴다. 원문 그대로 돌아오면 그 사실을 알리고 조금 더 뜨겁게 한 번 더 묻는다(실측: 8B가 베끼곤 했다).</summary>
    public Task<RefineResult> RefineAsync(WriterCandidate original, string instruction, string request, WriterContext ctx, CancellationToken ct) =>
        RefineAsync(original, instruction, request, ctx, WriterFilter.MaxWords, ct);

    /// <summary><see cref="RefineAsync(WriterCandidate, string, string, WriterContext, CancellationToken)"/>와 같되 고친 글의 낱말 한도를 준다
    /// (문장 분석의 장면 문장 · 전제는 카드 문장보다 길다 — 30낱말 한도에 걸려 고친 것이 버려졌다).</summary>
    public async Task<RefineResult> RefineAsync(WriterCandidate original, string instruction, string request, WriterContext ctx, int maxWords, CancellationToken ct)
    {
        string? system = null;
        double temp = RefineTemp;
        bool formatRetried = false, refusalRetried = false, repeated = false, shrank = false;
        bool keepLength = KeepsLength(maxWords);
        RefineResult? unchanged = null;
        var originalEn = SentenceGuard.Clean(original.En);
        bool keepLooks = LookWords.Has(originalEn);   // 원문의 생김새는 사람이 쓴 것 — 모델이 새로 넣은 것만 덜어 낸다
        var against = ctx.Existing.Where(e => !string.Equals(SentenceGuard.Clean(e), originalEn, StringComparison.OrdinalIgnoreCase)).ToList();

        for (int calls = 0; calls < MaxCalls; calls++)
        {
            var reply = await AskAsync(system, WriterPrompts.Refine(original, instruction, request, ctx, repeated, keepLength, shrank), temp,
                RefineTokensFor(maxWords), WriterPrompts.RefineSchemaFor(maxWords), ct);
            var candidate = WriterParser.Single(reply.Content);
            if (candidate is null)
            {
                Log("unreadable");
                if (formatRetried) return unchanged ?? new RefineResult(null, RefineOutcome.Unreadable);
                formatRetried = true;
                temp = RefineFormatRetryTemp;
                continue;
            }
            if (WriterFilter.IsRefusal(candidate.En) || WriterFilter.IsRefusal(candidate.Ko))
            {
                Log("drop Refusal: " + candidate.En);
                if (refusalRetried) return new RefineResult(null, RefineOutcome.Refused);
                refusalRetried = true;
                system = WriterPrompts.System;
                temp = RefineRefusalRetryTemp;
                continue;
            }
            var (ok, reason) = WriterFilter.Check(candidate, against, maxWords, keepLooks);
            if (ok is null)
            {
                Log($"drop {reason}: {candidate.En}");
                return new RefineResult(null, RefineOutcome.Dropped, reason);
            }
            if (!string.Equals(ok.En, originalEn, StringComparison.OrdinalIgnoreCase))
            {
                // 긴 줄이 많이 짧게 왔고 줄이라고 하지 않았다 — 그 사실을 알리고 한 번 더, 또 짧으면 원문을 둔다(설계 2026-12-30 AK)
                if (keepLength && Shrank(WriterPrompts.WordCount(originalEn), ok.En) && !AsksShorter().IsMatch(instruction))
                {
                    Log($"shrank {WriterPrompts.WordCount(ok.En)}/{WriterPrompts.WordCount(originalEn)}: {ok.En}");
                    if (shrank) return new RefineResult(null, RefineOutcome.Dropped, DropReason.TooShort);
                    shrank = true;
                    continue;
                }
                return new RefineResult((await MarkAsync(new List<WriterCandidate> { ok }, against, Array.Empty<string>(), ct))[0], RefineOutcome.Changed);
            }

            unchanged = new RefineResult(ok, RefineOutcome.Unchanged);
            Log("unchanged");
            if (repeated) return unchanged;
            repeated = true;
            temp = RefineUnchangedRetryTemp;
        }
        return unchanged ?? new RefineResult(null, RefineOutcome.Unreadable);
    }

    /// <summary>[표현 제안…]: 컨셉에 더할 표현을 받는다(<see cref="ExpressionIdeas"/>). 못 읽으면(거절 글 포함) 성인 도구 지시를 붙이고
    /// 차게 한 번 더 묻는다. 그래도 못 읽으면 <see cref="WriterFailure.Unreadable"/>.</summary>
    /// <param name="existingLabels">이미 있는 축 · 카드 이름 — 같은 이름의 제안은 뺀다.</param>
    /// <param name="ask">보인 제안과 의견 칸 글(설계 2026-12-30 AI) — 프롬프트에 싣는다.</param>
    public async Task<IdeasResult> IdeasAsync(WriterContext ctx, IReadOnlyList<string> axisLabels, IReadOnlyCollection<string> existingLabels, int count,
        IdeaAsk ask, CancellationToken ct)
    {
        int size = Math.Clamp(count, 1, MaxCount);
        var prompt = ExpressionIdeas.Prompt(ctx, axisLabels, size, ask);
        var schema = ExpressionIdeas.Schema(size);
        string? system = null;
        double temp = IdeasTemp;
        for (int calls = 0; calls < 2; calls++)
        {
            var reply = await AskAsync(system, prompt, temp, TokensFor(size), schema, ct);
            if (ExpressionIdeas.Parse(reply.Content, existingLabels, out int dropped, out int notKorean) is { } ideas)
            {
                if (dropped > 0) Log($"ideas dropped {dropped} (not Korean {notKorean})");
                // 모두 한국어가 아니었으면(중국어로 답함) 한 번만 더 묻는다(설계 2026-12-29 AF)
                if (ideas.Count == 0 && notKorean > 0 && calls == 0)
                {
                    prompt += "\n" + ExpressionIdeas.NotKoreanAgain;
                    continue;
                }
                return new IdeasResult(ideas, dropped, WriterFailure.None) { NotKorean = notKorean };
            }
            Log("unreadable ideas");
            system = WriterPrompts.System;
            temp = IdeasRetryTemp;
        }
        return new IdeasResult(Array.Empty<ExpressionIdea>(), 0, WriterFailure.Unreadable);
    }

    private const double IdeasTemp = 0.9, IdeasRetryTemp = 0.5;

    /// <summary>[다른 말로]: 피할 낱말마다 같은 뜻의 다른 말(<see cref="WriterParser.Synonyms"/>). 못 읽으면 빈 목록 — 그 낱말만 피한다.</summary>
    public async Task<IReadOnlyList<string>> SynonymsAsync(IReadOnlyList<string> words, IReadOnlyList<string> sentences, CancellationToken ct)
    {
        var reply = await AskAsync(null, WriterPrompts.Synonyms(words, sentences), SynonymsTemp, SynonymsTokens, WriterPrompts.SynonymsSchema, ct);
        var found = WriterParser.Synonyms(reply.Content, words);
        if (found is null) Log("unreadable synonyms");
        return found ?? (IReadOnlyList<string>)Array.Empty<string>();
    }

    private const double SynonymsTemp = 0.2;
    private const int SynonymsTokens = 400;

    /// <summary>뜻이 거의 같은 후보에 <see cref="WriterCandidate.Close"/>를 단다. 뜻 비교가 없거나 못 쓰면 그대로 돌려준다.</summary>
    private async Task<List<WriterCandidate>> MarkAsync(List<WriterCandidate> kept, IReadOnlyList<string> existing, IReadOnlyList<string> shown,
        CancellationToken ct)
    {
        if (meaning is null || kept.Count == 0) return kept;
        var close = await WriterMeaning.CloseAsync(meaning, kept.Select(k => k.En).ToList(), existing, shown, ct).ConfigureAwait(false);
        if (close is null) { Log("meaning unavailable"); return kept; }
        var marked = new List<WriterCandidate>(kept.Count);
        for (int i = 0; i < kept.Count; i++)
        {
            if (close[i] is not { } c) { marked.Add(kept[i]); continue; }
            Log($"close {c.Score.ToString("0.00", CultureInfo.InvariantCulture)} {(c.Existing ? "recipe" : "candidate")}: {kept[i].En} ~ {c.Sentence}");
            marked.Add(kept[i] with { Close = c });
        }
        return marked;
    }

    private async Task<ChatReply> AskAsync(string? system, string prompt, double temp, int tokens, string schema, CancellationToken ct)
    {
        Log($"ask temp={temp} system={(system is null ? "no" : "yes")}\n{prompt}");
        var reply = await chat.AskAsync(new ChatAsk(system, prompt, null, temp, tokens, schema), ct).ConfigureAwait(false);
        Log($"reply finish={reply.FinishReason}\n{reply.Content}");
        return reply;
    }

    private void Log(string line) => log?.Invoke(line);
}
