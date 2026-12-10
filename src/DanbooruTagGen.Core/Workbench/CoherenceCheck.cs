using System.Text;
using System.Text.Json;
using DanbooruTagGen.Core.Generation;
using DanbooruTagGen.Core.Models;
using DanbooruTagGen.Core.Workbench.Reading;
using DanbooruTagGen.Core.Workbench.Writing;

namespace DanbooruTagGen.Core.Workbench;

/// <summary>한 줄을 이루는 조각: 어디서 왔나(<c>묶음 › 카드</c>, <c>축 이름 축</c>, <c>고정</c>)와 가중치 없는 글.
/// <paramref name="Slot"/> · <paramref name="Card"/>: 뽑은 레시피 안 자리(슬롯 순번, 장면 묶음이면 카드 순번 — 아니면 -1). 결과에서 그 자리로 간다.</summary>
public sealed record LinePart(string Where, string Text, int Slot = -1, int Card = -1);

/// <summary>모순을 물어볼 한 줄(조각들, 고정 조각 포함).</summary>
public sealed record SampledLine(IReadOnlyList<LinePart> Parts);

/// <summary>한 그림에 함께 있을 수 없는 두 조각. <see cref="Lines"/>: 이 짝이 걸린 줄 수.</summary>
public sealed record Clash(LinePart A, LinePart B, string Why, int Lines);

/// <summary><see cref="Checked"/>: 답을 읽은 줄 수. <see cref="Unread"/>: 읽지 못한 답 수(묶음 질문 · 짝 다시 보기).</summary>
public sealed record CoherenceResult(IReadOnlyList<Clash> Clashes, int Checked, int Unread);

/// <summary>어긋난 조합 찾기(사용자 승인 2026-12-09): 모순 규칙은 태그 이름으로만 맞춰서 문장끼리 부딪히는 것(누운 장면 카드 +
/// 뒤에서 받는 체위 축)은 못 잡는다. 지금 구성으로 줄을 뽑아 로컬 언어 모델에게 한 그림에 함께 있을 수 없는 조각 짝을 묻고,
/// 출처(카드 · 축)로 되짚어 모은다. 찾은 짝은 두 조각만 따로 한 번 더 물어 확인한다 — 실측에서 8B 모델이 부딪힐 것이 없는
/// 구성(장소 카드 + 체위 축)에도 없는 내용을 지어내 짝을 5개 냈다.</summary>
public static class CoherenceCheck
{
    /// <summary>물어볼 줄 수 상한. 묶음 셋(8줄씩)을 한꺼번에 물어 실측 11초(모델 켜는 시간 빼고, 2026-12-11 — 차례로 물을 때 40초).</summary>
    public const int MaxLines = 24;
    /// <summary>한 번에 묻는 줄 수 — 8B 모델이 번호를 헷갈리지 않는 크기.</summary>
    public const int BatchSize = 8;
    public const string FixedWhere = "고정";

    /// <summary>후보 줄을 고르려고 뽑는 줄 수(중복 회피 없이).</summary>
    private const int DrawLines = 400;
    private const double Temperature = 0.2;
    private const int ReplyTokens = 1200;
    private const int VerifyTokens = 300;

    /// <summary>지금 구성으로 줄을 뽑아, 아직 안 본 조각 짝(카드 × 축 후보, 축 후보끼리, 고정 문장과)을 가장 많이 새로 담은 줄부터
    /// <paramref name="max"/>줄까지 고른다. 더 담을 짝이 없으면 일찍 멈춘다. 고정 칸은 문장만 넣는다(태그끼리는 모순 규칙이 본다).
    /// 생성 검증에 걸리면 <see cref="GenerationValidationException"/>을 그대로 올린다.</summary>
    public static IReadOnlyList<SampledLine> Sample(Recipe recipe, IReadOnlyDictionary<string, Pool> pools, GenerationOptions options,
        ConflictRules? conflicts, ITagLookup? tagInfo, int max = MaxLines, CancellationToken ct = default)
    {
        var fixedParts = recipe.Slots.Select((slot, index) => (Fixed: slot as FixedSlot, Index: index))
            .Where(x => x.Fixed is { IsEnabled: true })
            .SelectMany(x => x.Fixed!.Tags.Where(BundleTags.IsSentence).Select(t => (Text: TextOf(t), Slot: x.Index)))
            .Where(x => x.Text.Length > 0).DistinctBy(x => x.Text, StringComparer.Ordinal)
            .Select(x => new LinePart(FixedWhere, x.Text, x.Slot)).ToList();
        var cardAt = new Dictionary<AlternativeGroup, (string Where, int Slot, int Card)>(ReferenceEqualityComparer.Instance);
        for (int s = 0; s < recipe.Slots.Count; s++)
            if (recipe.Slots[s] is AlternativeSlot bundle)
                for (int g = 0; g < bundle.Groups.Count; g++)
                    cardAt[bundle.Groups[g]] = (CardWhere(bundle, bundle.Groups[g]), s, g);

        var seen = new HashSet<string>(StringComparer.Ordinal);
        var drawn = new List<SampledLine>();
        void Observe(LineTrace trace)
        {
            var parts = new List<LinePart>(fixedParts);
            foreach (var pick in trace.Picks)
            {
                if (pick.Group is { } card)
                {
                    var text = string.Join("; ", card.Tags.Select(TextOf).Where(t => t.Length > 0));
                    if (text.Length > 0)
                        parts.Add(cardAt.TryGetValue(card, out var at) ? new LinePart(at.Where, text, at.Slot, at.Card) : new LinePart("장면", text));
                }
                else if (pick.Candidate is { } raw && TextOf(TagKey.ParsePickWeight(raw).Body) is { Length: > 0 } text)
                {
                    var label = pick.SlotIndex < recipe.Slots.Count ? recipe.Slots[pick.SlotIndex].Label : "";
                    parts.Add(new LinePart(AxisWhere(label), text, pick.SlotIndex));
                }
            }
            if (parts.Count >= 2 && seen.Add(KeyOf(parts))) drawn.Add(new SampledLine(parts));
        }
        new WildcardGenerator().GenerateCore(recipe, pools,
            options with { LineCount = DrawLines, AvoidDuplicateLines = false, CaptureOrigins = false, ReservedLineKeys = null, StopWhenExhausted = false },
            conflicts, tagInfo, progress: null, ct, Observe);
        return Choose(drawn, max);
    }

    /// <summary>안 본 조각 짝을 가장 많이 새로 담은 줄부터 고른다(같으면 앞의 줄). 새 짝을 하나도 못 더하는 줄은 고르지 않는다.</summary>
    public static IReadOnlyList<SampledLine> Choose(IReadOnlyList<SampledLine> drawn, int max)
    {
        var covered = new HashSet<string>(StringComparer.Ordinal);
        var chosen = new List<SampledLine>();
        var left = drawn.ToList();
        while (chosen.Count < max && left.Count > 0)
        {
            int best = -1, bestGain = 0;
            for (int i = 0; i < left.Count; i++)
            {
                int gain = PairsOf(left[i]).Count(p => !covered.Contains(p));
                if (gain > bestGain) (best, bestGain) = (i, gain);
            }
            if (best < 0) break;
            foreach (var p in PairsOf(left[best])) covered.Add(p);
            chosen.Add(left[best]);
            left.RemoveAt(best);
        }
        return chosen;
    }

    /// <summary>한 묶음의 질문. 고정 조각은 맨 위에 한 번(P1, P2…), 줄마다 나머지 조각에 A, B, C… 글자를 붙인다.</summary>
    public static string Prompt(IReadOnlyList<SampledLine> batch)
    {
        var fixedParts = FixedOf(batch);
        var sb = new StringBuilder();
        sb.AppendLine("You check image prompts for contradictions. Each prompt is made of parts that were picked at random from different places, " +
                      "so two parts can describe things that cannot both be true in one single picture.");
        if (fixedParts.Count > 0)
        {
            sb.AppendLine().AppendLine("Every prompt also contains these fixed parts:");
            for (int i = 0; i < fixedParts.Count; i++) sb.AppendLine($"[P{i + 1}] {fixedParts[i].Text}");
        }
        for (int n = 0; n < batch.Count; n++)
        {
            sb.AppendLine().AppendLine($"Prompt {n + 1}:");
            var own = OwnParts(batch[n]);
            for (int i = 0; i < own.Count; i++) sb.AppendLine($"[{Letter(i)}] {own[i].Text}");
        }
        sb.AppendLine();
        sb.AppendLine("Report only clear contradictions inside one prompt: two different body positions or poses at the same moment, two different places, " +
                      "someone said to be alone but also with someone, a body or clothing state that cannot both be true, an expression that cannot fit the action, " +
                      "or a view that cannot show the described action.");
        sb.AppendLine("Most prompts have no contradiction. Parts about different aspects do not contradict: a place and a pose, a mood or light and a pose, an expression and a place.");
        sb.AppendLine("Do not report parts that only talk about different things, or that could both be true in one picture. If nothing contradicts, return an empty list.");
        sb.AppendLine("For each problem give the prompt number, the two part labels (like A and C, or P1 and B), and a short reason written in Korean.");
        return sb.ToString();
    }

    public const string Schema =
        "{\"type\":\"object\",\"properties\":{\"problems\":{\"type\":\"array\",\"maxItems\":12,\"items\":{\"type\":\"object\",\"properties\":" +
        "{\"prompt\":{\"type\":\"integer\"},\"a\":{\"type\":\"string\",\"maxLength\":4},\"b\":{\"type\":\"string\",\"maxLength\":4}," +
        "\"why\":{\"type\":\"string\",\"maxLength\":160}},\"required\":[\"prompt\",\"a\",\"b\",\"why\"]}}},\"required\":[\"problems\"]}";

    /// <summary>짝 하나를 다시 보는 질문: 그 두 조각만. 먼저 조각마다 몸 자세와 장소를 짧게 적게 하고(스키마 순서) 그다음 판정 —
    /// 실측: 이유를 길게 먼저 쓰게 하면 글자 한도에서 잘린 채 판정했고, "장소와 자세는 함께 된다"는 안내에 "폭포 아래 서 있다"를
    /// 장소로만 보고 올라탄 체위와 함께 된다고 했다(진짜 모순 7개 중 5개를 놓침).</summary>
    public static string VerifyPrompt(LinePart a, LinePart b) =>
        "Two parts of one image prompt describe the same single picture of the same people:\n" +
        $"[1] {a.Text}\n[2] {b.Text}\n\n" +
        "First write, for each part, the main person's body position (like lying on back, lying on side, on all fours, kneeling, standing, sitting, " +
        "riding on top) or \"none\" if the part does not give one, and the place or \"none\".\n" +
        "Then answer whether both parts can be true in one picture at the same moment. If both parts give a body position and the positions differ, they cannot. " +
        "If both parts give a place and the places differ, they cannot. They also cannot if they state opposite facts about the same thing " +
        "(crying and smiling, naked and clothed, alone and with someone). A part that gives only a place, light, mood or expression fits any body position.\n" +
        "Last, give the reason as one short sentence in Korean.";

    public const string VerifySchema =
        "{\"type\":\"object\",\"properties\":{\"pose_1\":{\"type\":\"string\",\"maxLength\":60},\"pose_2\":{\"type\":\"string\",\"maxLength\":60}," +
        "\"place_1\":{\"type\":\"string\",\"maxLength\":60},\"place_2\":{\"type\":\"string\",\"maxLength\":60},\"both_possible\":{\"type\":\"boolean\"}," +
        "\"why\":{\"type\":\"string\",\"maxLength\":120}},\"required\":[\"pose_1\",\"pose_2\",\"place_1\",\"place_2\",\"both_possible\",\"why\"]}";

    /// <summary><see cref="BatchSize"/>줄씩 물어 짝을 모으고(같은 짝은 순서 무관 하나로, 줄 수를 센다), 짝마다 두 조각만 다시 물어
    /// 둘 다 될 수 있다는 짝과 답을 못 읽은 짝은 버린다. 이유는 다시 본 답의 것.
    /// 묶음끼리 · 짝끼리는 서로 기대지 않아 한꺼번에 묻는다(<see cref="ChatParallel"/>). 모으는 것은 줄 순서대로라 결과는 차례로 물을 때와 같다.</summary>
    public static async Task<CoherenceResult> CheckAsync(ILlmChat chat, IReadOnlyList<SampledLine> lines, IProgress<string>? status,
        CancellationToken ct, Action<string>? log = null)
    {
        var found = new Dictionary<string, (LinePart A, LinePart B, string Why, int Lines)>(StringComparer.Ordinal);
        var order = new List<string>();
        int checkedLines = 0, unread = 0;
        var batches = lines.Chunk(BatchSize).Select(c => (IReadOnlyList<SampledLine>)c).ToList();
        var asks = batches.Select(batch => new ChatAsk(null, Prompt(batch), null, Temperature, ReplyTokens, Schema)).ToList();
        var replies = await AskAllAsync(chat, asks, "조합 확인 중", "ask", status, log, ct).ConfigureAwait(false);
        for (int b = 0; b < batches.Count; b++)
        {
            var batch = batches[b];
            if (Problems(replies[b].Content) is not { } problems) { unread++; continue; }
            checkedLines += batch.Count;

            var fixedParts = FixedOf(batch);
            var counted = new HashSet<(int, string)>();
            foreach (var (prompt1, a, b2, why) in problems)
            {
                if (prompt1 < 1 || prompt1 > batch.Count) continue;
                var own = OwnParts(batch[prompt1 - 1]);
                if (PartOf(a, own, fixedParts) is not { } pa || PartOf(b2, own, fixedParts) is not { } pb || pa == pb) continue;
                var key = PairKey(pa, pb);
                if (!counted.Add((prompt1, key))) continue;   // 한 줄에서 같은 짝을 두 번 말해도 한 번
                if (found.TryGetValue(key, out var had)) found[key] = had with { Lines = had.Lines + 1 };
                else
                {
                    found[key] = (pa, pb, why.Length > 0 ? why : "함께 그릴 수 없는 내용", 1);
                    order.Add(key);
                }
            }
        }
        var clashes = new List<Clash>();
        var candidates = order.Select(key => found[key]).ToList();
        var verifyAsks = candidates.Select(c => new ChatAsk(null, VerifyPrompt(c.A, c.B), null, 0, VerifyTokens, VerifySchema)).ToList();
        var verdicts = await AskAllAsync(chat, verifyAsks, "찾은 조합 다시 보는 중", "verify", status, log, ct).ConfigureAwait(false);
        for (int i = 0; i < candidates.Count; i++)
        {
            var c = candidates[i];
            switch (Verdict(verdicts[i].Content))
            {
                case null: unread++; break;
                case { Possible: false } no: clashes.Add(new Clash(c.A, c.B, no.Why.Length > 0 ? no.Why : c.Why, c.Lines)); break;
            }
        }
        return new CoherenceResult(clashes.OrderByDescending(c => c.Lines).ToList(), checkedLines, unread);
    }

    /// <summary>요청들을 한꺼번에 묻고 답을 같은 순서로 돌려준다. 상태에는 끝난 수를, 기록에는 요청 번호를 붙여 남긴다(동시에 섞여 쓰이므로).</summary>
    private static async Task<ChatReply[]> AskAllAsync(ILlmChat chat, IReadOnlyList<ChatAsk> asks, string doing, string kind,
        IProgress<string>? status, Action<string>? log, CancellationToken ct)
    {
        var gate = new object();
        int done = 0;
        if (asks.Count > 0) status?.Report($"{doing} 0/{asks.Count}");
        return await ChatParallel.MapAsync(asks, ChatParallel.Degree(asks), async (ask, i, token) =>
        {
            log?.Invoke($"{kind} {i + 1}/{asks.Count}\n{ask.User}");
            var reply = await chat.AskAsync(ask, token).ConfigureAwait(false);
            log?.Invoke($"reply {kind} {i + 1}/{asks.Count} finish={reply.FinishReason}\n{reply.Content}");
            lock (gate) status?.Report($"{doing} {++done}/{asks.Count}");   // 잠가서 보고 순서가 숫자 순서와 같게
            return reply;
        }, ct).ConfigureAwait(false);
    }

    private static (bool Possible, string Why)? Verdict(string content)
    {
        int start = content.IndexOf('{'), end = content.LastIndexOf('}');
        if (start < 0 || end <= start) return null;
        try
        {
            using var doc = JsonDocument.Parse(content.AsMemory(start, end - start + 1));
            if (doc.RootElement.ValueKind != JsonValueKind.Object || !doc.RootElement.TryGetProperty("both_possible", out var v)) return null;
            bool? possible = v.ValueKind switch
            {
                JsonValueKind.True => true,
                JsonValueKind.False => false,
                JsonValueKind.String when bool.TryParse(v.GetString(), out var b) => b,
                _ => null,
            };
            return possible is { } p ? (p, Str(doc.RootElement, "why")) : null;
        }
        catch (JsonException) { return null; }
    }

    private static List<(int Prompt, string A, string B, string Why)>? Problems(string content)
    {
        int start = content.IndexOf('{'), end = content.LastIndexOf('}');
        if (start < 0 || end <= start) return null;
        try
        {
            using var doc = JsonDocument.Parse(content.AsMemory(start, end - start + 1));
            if (doc.RootElement.ValueKind != JsonValueKind.Object || !doc.RootElement.TryGetProperty("problems", out var list) ||
                list.ValueKind != JsonValueKind.Array) return null;
            var problems = new List<(int, string, string, string)>();
            foreach (var p in list.EnumerateArray().Where(p => p.ValueKind == JsonValueKind.Object))
            {
                int n = p.TryGetProperty("prompt", out var v) && v.ValueKind == JsonValueKind.Number && v.TryGetInt32(out var i) ? i
                      : v.ValueKind == JsonValueKind.String && int.TryParse(v.GetString(), out var j) ? j : 0;
                problems.Add((n, Str(p, "a"), Str(p, "b"), Str(p, "why")));
            }
            return problems;
        }
        catch (JsonException) { return null; }
    }

    private static string Str(JsonElement o, string key) =>
        o.TryGetProperty(key, out var v) && v.ValueKind == JsonValueKind.String ? (v.GetString() ?? "").Trim() : "";

    /// <summary>"A" → 그 줄의 A 조각, "P2" → 고정 두 번째. 대괄호를 붙여 답해도 읽는다.</summary>
    private static LinePart? PartOf(string label, IReadOnlyList<LinePart> own, IReadOnlyList<LinePart> fixedParts)
    {
        label = label.Trim().Trim('[', ']').ToUpperInvariant();
        if (label.Length >= 2 && label[0] == 'P' && int.TryParse(label[1..], out var n))
            return n >= 1 && n <= fixedParts.Count ? fixedParts[n - 1] : null;
        if (label.Length == 1 && label[0] is >= 'A' and <= 'Z')
        {
            int i = label[0] - 'A';
            return i < own.Count ? own[i] : null;
        }
        return null;
    }

    private static IReadOnlyList<LinePart> FixedOf(IReadOnlyList<SampledLine> batch) =>
        batch.SelectMany(l => l.Parts).Where(p => p.Where == FixedWhere).Distinct().ToList();

    private static IReadOnlyList<LinePart> OwnParts(SampledLine line) => line.Parts.Where(p => p.Where != FixedWhere).ToList();

    private static char Letter(int i) => (char)('A' + i);

    private static IEnumerable<string> PairsOf(SampledLine line)
    {
        for (int i = 0; i < line.Parts.Count; i++)
            for (int j = i + 1; j < line.Parts.Count; j++)
                yield return PairKey(line.Parts[i], line.Parts[j]);
    }

    private static string PairKey(LinePart a, LinePart b)
    {
        string ka = a.Where + "\u001f" + a.Text, kb = b.Where + "\u001f" + b.Text;
        return string.CompareOrdinal(ka, kb) <= 0 ? ka + "\u001e" + kb : kb + "\u001e" + ka;
    }

    private static string KeyOf(IReadOnlyList<LinePart> parts) => string.Join("\u001e", parts.Select(p => p.Where + "\u001f" + p.Text));

    private static string TextOf(string raw) => WriterContexts.TextOf(raw);

    private static string NameOr(string? label, string fallback) => string.IsNullOrWhiteSpace(label) ? fallback : label.Trim();

    /// <summary>카드 조각의 출처 이름(<c>묶음 › 카드</c>). 결과에서 그 카드로 갈 때, 그 사이 고쳐져 자리가 바뀌었는지 이 이름으로 본다.</summary>
    public static string CardWhere(AlternativeSlot bundle, AlternativeGroup card) =>
        $"{NameOr(bundle.Label, "장면 묶음")} › {NameOr(card.Label, "이름 없음")}";

    /// <summary>축 조각의 출처 이름(<c>축 이름 축</c>).</summary>
    public static string AxisWhere(string? label) => $"{NameOr(label, "변주")} 축";
}
