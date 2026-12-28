namespace DanbooruTagGen.Core.Workbench.Reading;

/// <summary>문장마다 고치기(설계 2026-12-27 P): 사용자가 거듭 본 "문제를 줄인 답을 받지 못했습니다 — 원래 문장을 둡니다".
/// 글 전체를 다시 쓰게 하면 고칠 곳은 하나인데 다른 문장에 새 문제가 끼거나 글이 줄어 답을 버렸다 — 문제 있는 문장만 다시 쓰게 하고(<see cref="ReadingPrompts.FixSentences"/>)
/// 나머지 문장은 글자 그대로 둔다. 문장마다 따로 받고 따로 버린다: 한 문장이 새 문제를 만들어도 다른 문장의 고친 것은 남는다.
/// 손 개수는 손을 말하는 문장들을 함께, 너무 김은 가장 긴 문장 몇 개만 줄이게 한다. 문장이 하나뿐인 글은 예전 질문(<see cref="ReadingPrompts.Fix(string, string, LineProblems, SceneLength, bool, PictureCast?, bool, Elsewhere)"/>) 그대로.</summary>
public sealed partial class SentenceReading
{
    /// <summary>다시 쓴 문장 하나가 지켜야 할 낱말 수 — 그 문장의 이만큼. 줄이라고 한 문장 · 손을 함께 고치는 문장 · 그림에 없는 것을 뺀 문장은 따지지 않는다(뺄 것이 있다).
    /// 글 전체의 하한(<see cref="Least"/>)은 따로 지킨다.</summary>
    public const double PieceShare = 0.5;

    /// <summary>너무 길 때 줄이게 할 문장의 가장 많은 수.</summary>
    private const int ShortenMost = 3;

    /// <summary>한 문장에서 줄일 수 있다고 보는 몫 — 넘는 낱말을 이만큼씩 나눠 맡을 만큼 긴 문장들을 고른다.</summary>
    private const double ShortenShare = 0.4;

    private const int ShortenFloor = 5;

    /// <summary>자동 다듬기 · 그림에 없는 것 고치기가 한 줄에 묻는 가장 많은 수(문장마다 따로 받으니 한 번에 다 못 고칠 수 있다).</summary>
    private const int MendRounds = 4;

    /// <summary>한 번의 고치기: <see cref="Measure"/>는 글의 문제(문장 하나에도 쓴다), <see cref="Least"/>는 글 전체가 지킬 낱말 수.
    /// <see cref="ShortFloor"/>: 끝내 길게 못 받으면 쓸 짧은 답의 하한(없으면 쓰지 않는다), <see cref="CutFloor"/>: 못 고친 마디를 앱이 뺄 때의 하한(없으면 빼지 않는다).
    /// <see cref="AskIssues"/>: 거짓이면 문제 낱말은 묻지 않고 늘지 않게만 본다(그림에 없는 것 고치기).</summary>
    private sealed record PatchPlan(Func<string, LineProblems> Measure, IReadOnlyList<double> Temperatures, int Rounds, int Least, bool Story, string What)
    {
        public byte[]? Jpeg { get; init; }
        public int? ShortFloor { get; init; }
        public int? CutFloor { get; init; }
        public bool AskIssues { get; init; } = true;

        /// <summary>앞 단계(남자 빼기)에서 버린 답의 못 쓰는 낱말 — 첫 질문부터 짚는다.</summary>
        public IReadOnlyList<string> Blocked { get; init; } = [];
    }

    private sealed record PatchDone(string Text, LineProblems Left, bool Took, int Asks, FixMiss Miss, IReadOnlyList<string> Blocked, int Cut);

    /// <summary>함께 받고 함께 버리는 문장들: 하나(그 문장의 문제), 또는 손을 말하는 문장들(<see cref="Hands"/>). <see cref="Shorten"/>: 줄이게 한 문장 → 바라는 낱말 수.</summary>
    private sealed record PatchUnit(List<int> Pieces, bool Hands, Dictionary<int, int> Shorten);

    /// <remarks>한 번 물을 때마다 고칠 문장들을 다시 고른다(받은 것 · 남은 것으로). 문장마다 <see cref="PatchPlan.Temperatures"/>의 수만큼 못 받으면 그 문장은 더 묻지 않는다.
    /// 받은 문장은 그 문장의 온도를 처음으로 되돌린다. 묻는 온도는 고칠 문장들 가운데 가장 많이 못 받은 것을 따른다.</remarks>
    private async Task<PatchDone> PatchAsync(PageNote page, string en, LineProblems start, PatchPlan plan, CancellationToken ct)
    {
        var pieces = SentencePieces.Of(en).ToList();
        var misses = new int[pieces.Count];
        var hints = new (int Got, int Want)?[pieces.Count];
        var kinds = new List<FixMiss>();
        var blocked = plan.Blocked;
        var cast = Cast(page);
        var scene = SceneOf(page);
        var now = start;
        bool took = false;
        int asks = 0, tokens = FixTokens;
        (List<string> Pieces, LineProblems Left)? shortBest = null;   // 마지막으로 받은 뒤 문제는 줄였지만 글이 짧았던 답 가운데 가장 긴 것
        while (now.Any && asks < plan.Rounds)
        {
            // 짧은 문장이 많아 긴 문장 몇 개를 줄여서는 모자라면 예전처럼 글 전체를 줄이게 한다 — 받으면 다시 문장으로 나눈다
            if (now.TooLong && pieces.Count(p => p.Length > 0) > 1 && !Absorbs(pieces, Open(pieces, misses, plan), now, plan))
                (pieces, misses, hints) = ([SentencePieces.Join(pieces)], new int[1], new (int, int)?[1]);
            var units = Units(pieces, misses, now, plan);
            if (units.Count == 0) break;
            var targets = units.SelectMany(u => u.Pieces).Order().ToList();
            var shown = Enumerable.Range(0, pieces.Count).Where(i => pieces[i].Length > 0).ToList();
            double temperature = plan.Temperatures[Math.Min(targets.Max(t => misses[t]), plan.Temperatures.Count - 1)];
            bool whole = shown.Count == 1;
            var prompt = (whole ? WholePrompt(scene, pieces[shown[0]], now, plan, cast, hints[shown[0]]) : PiecesPrompt(scene, pieces, shown, units, now, plan, cast, hints))
                + ReadingPrompts.Avoid(blocked);
            var reply = await AskAsync(new ChatAsk(null, prompt, plan.Jpeg, temperature, tokens), ct).ConfigureAwait(false);
            asks++;
            tokens = More(reply, FixTokens);
            var got = Replies(reply.Content, whole, shown, targets);
            if (got is null)
            {
                Unreadable(plan.What, reply);
                foreach (var t in targets) misses[t]++;
                kinds.Add(FixMiss.Unreadable);
                continue;
            }
            foreach (var unit in units)
            {
                var tried = Try(unit, got, pieces, now, plan, hints);
                blocked = Join(blocked, tried.Blocked);
                if (tried.Miss == FixMiss.None)
                {
                    (pieces, now, took, shortBest) = (tried.Trial!, tried.After!, true, null);
                    foreach (var i in unit.Pieces) (misses[i], hints[i]) = (0, null);
                    if (pieces.Count == 1 && SentencePieces.Of(pieces[0]) is { Count: > 1 } split)   // 글 전체를 받았다 — 남은 것은 문장마다
                        (pieces, misses, hints) = (split.ToList(), new int[split.Count], new (int, int)?[split.Count]);
                    continue;
                }
                if (tried is { Miss: FixMiss.Short, Trial: { } shortTrial, After: { } shortAfter } && plan.ShortFloor is int floor && shortAfter.Words >= floor
                    && (shortBest is not { } best || shortAfter.Words > best.Left.Words))
                    shortBest = (shortTrial, shortAfter);
                foreach (var i in unit.Pieces) misses[i]++;
                kinds.Add(tried.Miss);
            }
        }
        if (shortBest is { } fallback)
        {
            (pieces, now, took) = (fallback.Pieces, fallback.Left, true);
            kinds.RemoveAll(k => k == FixMiss.Short);   // 짧은 답은 썼다 — 더 줄이지 못한 까닭은 다른 것
        }
        int cut = 0;
        if (plan.CutFloor is int cutFloor && now.Any)
        {
            (pieces, now, cut) = CutStuck(pieces, now, plan, cutFloor);
            took |= cut > 0;
        }
        // 더 고치지 못한 까닭: 못 쓰는 낱말이 섞였으면 그것(손쓸 수 있는 까닭), 아니면 마지막 것. 다 고쳤으면 없음
        var miss = !now.Any ? FixMiss.None : blocked.Count > 0 ? FixMiss.Blocked : kinds.LastOrDefault();
        return new PatchDone(Finish(pieces), now, took, asks, miss, blocked, cut);
    }

    /// <summary>문장들을 이어 줄의 꼴로(<see cref="LineFinish.En"/> — 끝의 마침표를 뗀다). 바꾸지 않은 문장은 이미 그 꼴이라 그대로다.</summary>
    private string Finish(List<string> pieces)
    {
        var joined = SentencePieces.Join(pieces);
        return LineFinish.En(joined, Owned) ?? joined.TrimEnd('.', ' ');
    }

    /// <summary>이번에 고칠 문장들. 손이 넘으면 손을 말하는 문장들을 하나로, 문제 낱말 · 그림에 없는 곳이 든 문장은 하나씩, 너무 길면 가장 긴 문장 몇 개에 줄일 낱말 수를 붙인다.
    /// 다 못 받은(<see cref="PatchPlan.Temperatures"/>의 수만큼) 문장 · 뺀 문장은 고르지 않는다.</summary>
    private List<PatchUnit> Units(List<string> pieces, int[] misses, LineProblems now, PatchPlan plan)
    {
        var open = Open(pieces, misses, plan);
        var units = new List<PatchUnit>();
        if (now.HandsOver > 0 && open.Where(i => PictureLineCheck.Hands(pieces[i]) > 0).ToList() is { Count: > 0 } hands)
            units.Add(new PatchUnit(hands, true, []));
        foreach (var i in open)
            if (!units.Any(u => u.Pieces.Contains(i)) && Local(pieces[i], plan) > 0) units.Add(new PatchUnit([i], false, []));
        if (now.TooLong)
        {
            int excess = Excess(now, plan);
            var (chosen, sum) = Longest(pieces, open, excess);
            foreach (var i in chosen)
            {
                int words = Words(pieces[i]);
                int want = Math.Max(ShortenFloor, words - (int)Math.Ceiling((double)excess * words / sum));
                var unit = units.FirstOrDefault(u => u.Pieces.Contains(i));
                if (unit is null) units.Add(unit = new PatchUnit([i], false, []));
                unit.Shorten[i] = want;
            }
        }
        return units;
    }

    /// <summary>더 물을 문장: 비지 않았고 <see cref="PatchPlan.Temperatures"/>의 수만큼 못 받지 않았다.</summary>
    private static List<int> Open(List<string> pieces, int[] misses, PatchPlan plan) =>
        Enumerable.Range(0, pieces.Count).Where(i => pieces[i].Length > 0 && misses[i] < plan.Temperatures.Count).ToList();

    /// <summary>고른 길이(<see cref="SceneLengths.Words"/>)까지 줄일 낱말 수.</summary>
    private int Excess(LineProblems now, PatchPlan plan) => now.Words - Size.Words(plan.Story);

    /// <summary>줄이게 할 문장: 긴 것부터, 넘는 낱말을 <see cref="ShortenShare"/>씩 나눠 맡을 만큼(<see cref="ShortenMost"/>개까지). 고른 문장들의 낱말 수 합과 함께.</summary>
    private static (List<int> Chosen, int Sum) Longest(List<string> pieces, List<int> open, int excess)
    {
        var chosen = new List<int>();
        int sum = 0;
        foreach (var i in open.OrderByDescending(i => Words(pieces[i])).ThenBy(i => i))
        {
            if (chosen.Count >= ShortenMost || sum * ShortenShare >= excess) break;
            chosen.Add(i);
            sum += Words(pieces[i]);
        }
        return (chosen, sum);
    }

    /// <summary>긴 문장 몇 개를 줄여 너무 김을 풀 수 있나(<see cref="Longest"/>) — 아니면 글 전체를 줄이게 한다.</summary>
    private bool Absorbs(List<string> pieces, List<int> open, LineProblems now, PatchPlan plan)
    {
        int excess = Excess(now, plan);
        return Longest(pieces, open, excess).Sum * ShortenShare >= excess;
    }

    /// <summary>그 문장에만 든 문제(문제 낱말 · 그림에 없는 곳)의 수.</summary>
    private static int Local(string piece, PatchPlan plan)
    {
        var m = plan.Measure(piece);
        return (plan.AskIssues ? m.Issues.Count : 0) + m.Unseen.Count;
    }

    private string WholePrompt(string scene, string text, LineProblems now, PatchPlan plan, PictureCast cast, (int Got, int Want)? hint) =>
        ReadingPrompts.Fix(scene, text, now with { Man = false, Issues = plan.AskIssues ? now.Issues : now.Issues.Only(IssueKinds.None) }, Size, plan.Story, cast,
            plan.Jpeg is not null, Elsewhere)
        + (hint is { } h ? ReadingPrompts.Longer(h.Got, h.Want) : "");

    private string PiecesPrompt(string scene, List<string> pieces, List<int> shown, List<PatchUnit> units, LineProblems now, PatchPlan plan, PictureCast cast,
        (int Got, int Want)?[] hints)
    {
        var fixes = new List<ReadingPrompts.SentenceFix>();
        foreach (var unit in units)
        {
            foreach (var i in unit.Pieces)
            {
                var m = plan.Measure(pieces[i]);
                var lines = ReadingPrompts.ProblemLines(plan.AskIssues ? m.Issues : m.Issues.Only(IssueKinds.None), m.Unseen);
                if (unit.Shorten.TryGetValue(i, out var want)) lines.Add(ReadingPrompts.ShortenSentence(now.Words, Size.MostWords(), want));
                if (hints[i] is { } h) lines.Add(ReadingPrompts.LongerSentence(h.Got, h.Want));
                if (lines.Count > 0) fixes.Add(new ReadingPrompts.SentenceFix([shown.IndexOf(i)], lines));
            }
            if (unit.Hands)
                fixes.Add(new ReadingPrompts.SentenceFix(unit.Pieces.Select(i => shown.IndexOf(i)).ToList(), [ReadingPrompts.HandsTogether(now.Persons ?? 1, now.Hands)]));
        }
        fixes = fixes.OrderBy(f => f.Sentences[0]).ThenBy(f => f.Sentences.Count).ToList();
        return ReadingPrompts.FixSentences(scene, shown.Select(i => pieces[i]).ToList(), fixes, cast, plan.Jpeg is not null, Elsewhere);
    }

    /// <summary>답을 문장 자리 → 새 문장으로. 문장이 하나뿐인 글은 예전 꼴({"line": …})을 먼저 읽는다. 못 읽으면 null.</summary>
    private static Dictionary<int, string>? Replies(string content, bool whole, List<int> shown, List<int> targets)
    {
        if (whole && ReadingParser.Fix(content) is { } line) return new Dictionary<int, string> { [shown[0]] = line };
        var asked = targets.Select(i => shown.IndexOf(i)).ToList();
        if (ReadingParser.FixSentences(content, asked) is not { } got) return null;
        var mapped = new Dictionary<int, string>();
        foreach (var (position, text) in got)
            if (position >= 0 && position < shown.Count) mapped[shown[position]] = text;
        return mapped.Count == 0 ? null : mapped;
    }

    private sealed record Tried(FixMiss Miss, List<string>? Trial = null, LineProblems? After = null, IReadOnlyList<string>? Found = null)
    {
        public IReadOnlyList<string> Blocked => Found ?? [];
    }

    /// <summary>한 묶음의 답을 지금 글에 넣어 본다. 받는 답: 못 쓰는 낱말이 없고, 무엇이든 바뀌었고, 문장마다 많이 짧아지지 않았고(<see cref="PieceShare"/>),
    /// 어느 종류도 지금보다 늘지 않고(<see cref="LineProblems.NoWorseThan"/>) 문제의 합이 줄었고(줄이게 한 묶음은 글이 줄었어도), 글 전체가 하한(<see cref="PatchPlan.Least"/>)을 지킨다.
    /// 짧아 버리면 그 문장에 다음 질문에서 길게 쓰라고 한다.</summary>
    private Tried Try(PatchUnit unit, Dictionary<int, string> got, List<string> pieces, LineProblems now, PatchPlan plan, (int Got, int Want)?[] hints)
    {
        var replaced = unit.Pieces.Where(got.ContainsKey).ToList();
        if (replaced.Count == 0) return new Tried(FixMiss.Same);
        var trial = pieces.ToList();
        IReadOnlyList<string> blocked = [];
        bool unusable = false;
        foreach (var i in replaced)
        {
            if (LineFinish.En(got[i], Owned) is { } finished) trial[i] = SentencePieces.Ended(finished);
            else
            {
                unusable = true;
                blocked = Join(blocked, BlockedIn(got[i]));
            }
        }
        if (unusable) return new Tried(FixMiss.Blocked, Found: blocked);
        bool Unchanged(int i) => Same(trial[i], pieces[i]) || Same(trial[i].TrimEnd('.'), pieces[i].TrimEnd('.'));
        if (replaced.All(Unchanged)) return new Tried(FixMiss.Same);
        bool mayCut = unit.Hands || !plan.AskIssues;
        int Floor(int i) => unit.Shorten.ContainsKey(i) || mayCut || plan.Measure(pieces[i]).Unseen.Count > 0 ? 0 : (int)Math.Ceiling(Words(pieces[i]) * PieceShare);
        var tooShort = replaced.Where(i => Words(trial[i]) < Floor(i)).ToList();
        if (tooShort.Count > 0)
        {
            foreach (var i in tooShort) hints[i] = (Words(trial[i]), Words(pieces[i]));
            return new Tried(FixMiss.Short);
        }
        if (trial.All(p => p.Length == 0)) return new Tried(FixMiss.Short);
        var after = plan.Measure(SentencePieces.Join(trial));
        bool better = after.NoWorseThan(now) && (after.Count < now.Count || unit.Shorten.Count > 0 && after.Words < now.Words);
        if (after.Words < plan.Least)   // 짧으면 문제가 줄었든 아니든 길게 쓰라고 한다(예전 순서) — 줄였으면 끝내 쓸 짧은 답의 후보
        {
            foreach (var i in replaced)
            {
                int want = unit.Shorten.TryGetValue(i, out var w) ? w : Words(pieces[i]);
                if (Words(trial[i]) < want) hints[i] = (Words(trial[i]), want);
            }
            return better ? new Tried(FixMiss.Short, trial, after) : new Tried(FixMiss.Short);
        }
        return better ? new Tried(FixMiss.None, trial, after) : new Tried(FixMiss.NotFewer);
    }

    /// <summary>끝내 못 고친 문장(설계 2026-12-27 P): 그 문제 낱말 · 그림에 없다고 짚은 곳이 든 마디를 앱이 뺀다(<see cref="SentencePieces.Cut"/> — 주절에 있으면 문장째).
    /// 글이 <paramref name="floor"/>보다 짧아지거나, 다른 종류가 늘거나, 문제가 줄지 않으면 빼지 않는다. 뺀 곳의 수를 돌려준다.</summary>
    private static (List<string> Pieces, LineProblems Left, int Cut) CutStuck(List<string> pieces, LineProblems now, PatchPlan plan, int floor)
    {
        int cut = 0;
        for (int i = 0; i < pieces.Count; i++)
        {
            if (pieces[i].Length == 0) continue;
            var m = plan.Measure(pieces[i]);
            IEnumerable<string> issues = plan.AskIssues ? [.. m.Issues.Looks, .. m.Issues.Absent, .. m.Issues.Vague, .. m.Issues.Inside] : [];
            var words = issues.Concat(m.Unseen).ToList();
            if (words.Count == 0) continue;
            var trial = pieces.ToList();
            trial[i] = SentencePieces.Cut(pieces[i], words);
            if (trial[i] == pieces[i] || trial.All(p => p.Length == 0)) continue;
            var after = plan.Measure(SentencePieces.Join(trial));
            if (after.Words < floor || !after.NoWorseThan(now) || after.Count >= now.Count) continue;
            (pieces, now) = (trial, after);
            cut++;
        }
        return (pieces, now, cut);
    }

    /// <summary>[남자 빼고 고치기]의 글만(뜻은 받지 않는다): 남자 말이 없고 처음 낱말 수의 <see cref="DropShare"/> 이상이면 바로 받는다. 둘 다 짧으면 남자 없는 더 긴 쪽.
    /// 받을 답이 없으면 글은 null, 까닭은 마지막 것.</summary>
    private async Task<(string? Text, int Asks, IReadOnlyList<string> Blocked, FixMiss Miss)> DropManTextAsync(PageNote page, string en, bool story, byte[]? jpeg,
        CancellationToken ct)
    {
        var prompt = ReadingPrompts.DropMan(SceneOf(page), en, Size, story, Cast(page), jpeg is not null);
        string? kept = null, longer = null;
        IReadOnlyList<string> blocked = [];
        var miss = FixMiss.None;
        int tokens = FixTokens, asks = 0;
        foreach (var temperature in FirstTemperatures)
        {
            var reply = await AskAsync(new ChatAsk(null, prompt + ReadingPrompts.Avoid(blocked) + longer, jpeg, temperature, tokens), ct).ConfigureAwait(false);
            asks++;
            tokens = More(reply, FixTokens);
            if (ReadingParser.Fix(reply.Content) is not { } raw) { Unreadable("남자 빼기", reply); miss = FixMiss.Unreadable; continue; }
            if (LineFinish.En(raw, Owned) is not { } finished) { blocked = Join(blocked, BlockedIn(raw)); miss = FixMiss.Blocked; continue; }
            if (finished.Length == 0) { miss = FixMiss.Short; continue; }
            if (Same(finished, en)) { miss = FixMiss.Same; continue; }
            if (PictureLineCheck.MentionsMan(finished)) { miss = FixMiss.NotFewer; continue; }
            if (Words(finished) >= Math.Ceiling(Words(en) * DropShare)) { kept = finished; break; }
            if (kept is null || Words(finished) > Words(kept)) kept = finished;
            longer = ReadingPrompts.Longer(Words(finished), Words(en));
            miss = FixMiss.Short;
        }
        return (kept, asks, blocked, kept is null ? miss : FixMiss.None);
    }

    /// <summary>문장마다 고치기 질문의 가장 큰 꼴(문장마다 그 문제 · 줄이기 · 길게 쓰기 줄이 다 붙고, 손 줄 · 켜진 축 넷이 다 든) — 여러 줄을 함께 보낼 때 동시 개수를 정한다.
    /// 문장이 하나뿐인 글의 예전 질문과 견줘 큰 쪽. 못 쓰는 낱말을 짚는 줄 · 답이 잘려 늘려 묻는 때까지 덮는다.</summary>
    private static int PatchCost(string scene, string en, LineProblems problems, SceneLength size, bool story, PictureCast cast, bool issues = true,
        CharacterOwned owned = default)
    {
        const Elsewhere all = Elsewhere.Expression | Elsewhere.Viewpoint | Elsewhere.Pose | Elsewhere.Position | Elsewhere.Clothing | Elsewhere.Props;
        var pieces = SentencePieces.Of(en);
        int words = Words(en), most = size.MostWords();
        var fixes = pieces.Select((p, i) => new ReadingPrompts.SentenceFix([i],
            [.. ReadingPrompts.ProblemLines(issues ? LineIssues.Of(p, owned) : LineIssues.Of(p, owned).Only(IssueKinds.None), problems.Unseen),
                ReadingPrompts.ShortenSentence(words, most, Words(p)), ReadingPrompts.LongerSentence(Words(p), Words(p))])).ToList();
        fixes.Add(new ReadingPrompts.SentenceFix([.. Enumerable.Range(0, pieces.Count)], [ReadingPrompts.HandsTogether(problems.Persons ?? 1, problems.Hands)]));
        var sentences = ReadingPrompts.FixSentences(scene, pieces, fixes, cast, seen: false, all);
        var whole = ReadingPrompts.Fix(scene, en, problems with { Man = false }, size, story, cast, seen: false, all) + ReadingPrompts.LongerReserve;
        int tokens = FixRoom(size) * 2;
        return Math.Max(ChatParallel.Cost(new ChatAsk(null, sentences + ReadingPrompts.AvoidReserve, null, 0, tokens)),
            ChatParallel.Cost(new ChatAsk(null, whole + ReadingPrompts.AvoidReserve, null, 0, tokens)));
    }

    /// <summary>자동 다듬기의 문제: 고르게 한 종류(<see cref="Mend"/>)의 문제 낱말만 — 남자 · 손 · 길이는 보지 않는다.</summary>
    private LineProblems Mended(string en) => new(LineIssues.Of(en, Owned).Only(Mend), [], false, 0, null, Words(en), int.MaxValue);
}
