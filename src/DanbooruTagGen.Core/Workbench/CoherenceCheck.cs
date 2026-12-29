using System.Text;
using System.Text.Json;
using DanbooruTagGen.Core.Generation;
using DanbooruTagGen.Core.Models;
using DanbooruTagGen.Core.Workbench.Reading;
using DanbooruTagGen.Core.Workbench.Writing;

namespace DanbooruTagGen.Core.Workbench;

/// <summary>물어볼 조각: 어디서 왔나(<c>묶음 › 카드</c>, <c>축 이름 축</c>)와 가중치 없는 글.
/// <paramref name="Slot"/> · <paramref name="Card"/>: 레시피 안 자리(슬롯 순번, 장면 카드면 카드 순번 — 아니면 -1). 결과에서 그 자리로 간다.</summary>
public sealed record LinePart(string Where, string Text, int Slot = -1, int Card = -1);

/// <summary>창에서 고를 수 있는 축 하나. <see cref="Suggested"/>: 처음에 골라 둘 것(체위 축, 없으면 모두).</summary>
public sealed record AxisChoice(int Slot, string Where, int Options, bool Suggested);

/// <summary>고른 축 하나와 그 후보들.</summary>
public sealed record PlanAxis(string Where, IReadOnlyList<LinePart> Options);

/// <summary>물어볼 범위: 배경(고정 줄 내용) · 장면 카드 · 고른 축. 짝은 장면 × 후보 전부.</summary>
public sealed record CoherencePlan(IReadOnlyList<string> Background, IReadOnlyList<LinePart> Scenes, IReadOnlyList<PlanAxis> Axes)
{
    public int Pairs => Scenes.Count * Axes.Sum(a => a.Options.Count);
}

/// <summary>질문 하나: 장면 하나와 한 축의 후보 몇 개(<see cref="CoherenceCheck.OptionsPerQuestion"/>까지).</summary>
public sealed record CoherenceQuestion(LinePart Scene, IReadOnlyList<LinePart> Options);

/// <summary>걸린 까닭의 갈래: <see cref="Posture"/> = 앱이 견준 두 큰 자세가 다름(<see cref="CoherenceCheck.PosturesDiffer"/>),
/// <see cref="Place"/> = 두 장소가 다름, <see cref="Other"/> = 그 밖(모델 판정 — 상태 · 표정 등).</summary>
public enum ClashKind { Other, Posture, Place }

/// <summary>한 그림에 함께 있을 수 없는 장면과 후보. <paramref name="Kind"/>: 까닭의 갈래 — 자세가 다르면 창이 [카드 문장에서 자세 빼기…]를 보인다.</summary>
public sealed record Clash(LinePart Scene, LinePart Option, string Why, ClashKind Kind = ClashKind.Other);

/// <summary>모델이 읽은 장면의 큰 자세(<see cref="CoherenceCheck.Postures"/> 중 하나 또는 none)와 장소(또는 none).</summary>
public sealed record SceneLabel(string Posture, string Place);

/// <summary>장면 읽기(<see cref="CoherenceCheck.ReadScenesAsync"/>)의 결과. <see cref="Labels"/>: 읽은 조각마다 자세 · 장소,
/// <see cref="PoseWords"/>: 자세가 정해진 조각의 근거 문구, <see cref="Unread"/>: 답을 읽지 못한 조각 수.</summary>
public sealed record SceneReading(IReadOnlyDictionary<LinePart, SceneLabel> Labels, IReadOnlyDictionary<LinePart, string> PoseWords, int Unread);

/// <summary><see cref="Checked"/>: 답을 읽은 짝 수. <see cref="Unread"/>: 읽지 못한 답 수(장면 읽기 · 후보 질문).
/// <see cref="Skipped"/>: 괜찮다고 해 두어 묻지 않은 짝 수. <see cref="Labels"/>: 읽은 장면마다 자세 · 장소(<see cref="SameScenes"/>가 쓴다).</summary>
public sealed record CoherenceResult(IReadOnlyList<Clash> Clashes, int Checked, int Unread, int Skipped)
{
    public IReadOnlyDictionary<LinePart, SceneLabel> Labels { get; init; } = new Dictionary<LinePart, SceneLabel>();

    /// <summary>장면마다 모델이 옮겨 적은 자세 근거 문구 — 장면 글에 있고 자세가 정해진(none 아님) 장면만.
    /// [카드 문장에서 자세 빼기…]가 카드의 어느 조각을 고칠지 고른다(<see cref="CoherenceCheck.PoseEntry"/>).</summary>
    public IReadOnlyDictionary<LinePart, string> PoseWords { get; init; } = new Dictionary<LinePart, string>();
}

/// <summary>어긋난 조합 찾기: 모순 규칙은 태그 이름으로만 맞춰서 문장끼리 부딪히는 것(누운 장면 카드 + 뒤에서 받는 체위 축)은 못 잡는다.
/// 장면 카드마다 고른 축의 후보를 빠짐없이 로컬 언어 모델에게 묻는다(사용자 승인 2026-12-11 — 예전엔 무작위 24줄만 봐서 카드×체위 짝을
/// 많아야 24개만 봤다). 두 단계다.
/// <list type="number">
/// <item>장면마다 큰 자세와 장소를 먼저 읽는다. 근거 문구를 옮겨 적게 하고, 그 문구가 장면 글에 없으면 자세는 none으로 본다 —
/// 실측: 후보 체위 10개와 같이 물으면 자세가 없는 장면("달빛이 비친다")에도 자세를 지어냈다.</item>
/// <item>후보 질문에 그 자세를 고정해 주고, 후보마다 큰 자세 · 장소 · 함께 될 수 있는지를 적게 한다.</item>
/// </list>
/// 실측(2026-12-11, 6장면 × 16후보, 진짜 모순 42개): 이 방식 41개 · 틀린 경고 0개 · 17초. 예전 방식(줄 묶음 질문 → 짝 재확인)은
/// 26~30개 · 6~7개 · 59~76초. 짝 720개는 1분 48초(예전 방식 600개 9분 10초).</summary>
public static class CoherenceCheck
{
    /// <summary>질문 하나에 넣는 후보 수 — 8B 모델이 긴 목록의 중간을 건너뛰지 않는 크기.</summary>
    public const int OptionsPerQuestion = 10;

    private const string PoseWord = "체위";
    private const double Temperature = 0.2;
    private const int SceneTokens = 120;
    private const int ReplyTokens = 900;

    /// <summary>모델이 고르는 큰 자세. 장면과 후보가 같은 낱말로 적으므로 서로 비교할 수 있다.</summary>
    public static readonly IReadOnlyList<string> Postures =
    [
        "lying on back", "lying on side", "lying on stomach", "on all fours", "kneeling",
        "standing", "sitting", "squatting", "riding on top", "held up in the air",
    ];

    public const string NoPosture = "none";

    /// <summary>카드에 보일 한 줄: 정해진 자세(한국어) · 장소(모델이 적은 말 그대로)만. 둘 다 정해지지 않았으면 null.</summary>
    public static string? LabelNote(SceneLabel label)
    {
        var parts = new List<string>(2);
        var posture = label.Posture.Trim();
        if (Stated(posture)) parts.Add("자세 " + PostureKo.GetValueOrDefault(posture, posture));
        var place = label.Place.Trim();
        if (Stated(place)) parts.Add("장소 " + place);
        return parts.Count > 0 ? string.Join(" · ", parts) : null;
    }

    /// <summary>점검 뒤 기억할 표(카드 글 → 읽은 자세 · 장소). 이번에 읽은 것으로 덮고, 못 읽은 카드는 글이 그대로면 지난 것을 둔다.
    /// 지금 어느 카드에도 없는 글(<paramref name="cardTexts"/> 밖)은 지운다. 들어온 표는 바꾸지 않고 새 표를 돌려준다.</summary>
    public static Dictionary<string, SceneLabel> MergeLabels(IReadOnlyDictionary<string, SceneLabel> kept,
        IReadOnlyDictionary<LinePart, SceneLabel> read, IReadOnlySet<string> cardTexts)
    {
        var merged = new Dictionary<string, SceneLabel>(StringComparer.Ordinal);
        foreach (var (text, label) in kept)
            if (cardTexts.Contains(text)) merged[text] = label;
        foreach (var (scene, label) in read)
            if (cardTexts.Contains(scene.Text)) merged[scene.Text] = label;
        return merged;
    }

    private static readonly IReadOnlySet<string> PostureSet = new HashSet<string>(Postures, StringComparer.Ordinal);

    /// <summary>체위 태그 이름 → 받는 쪽의 큰 자세(태그 뜻풀이). 판단은 모델이 하고, 이 표는 후보 옆에 뜻만 붙인다 —
    /// 실측: 8B 모델이 missionary를 "여성이 위에 눕는 자세"로, spooning을 다른 자세로 잘못 알았다.</summary>
    private static readonly IReadOnlyDictionary<string, string> PostureOfTag = new Dictionary<string, string>(StringComparer.Ordinal)
    {
        ["missionary"] = "lying on back",
        ["mating_press"] = "lying on back",
        ["piledriver_(sex)"] = "lying on back",
        ["doggystyle"] = "on all fours",
        ["prone_bone"] = "lying on stomach",
        ["top-down_bottom-up"] = "kneeling",
        ["cowgirl_position"] = "riding on top",
        ["reverse_cowgirl_position"] = "riding on top",
        ["spooning"] = "lying on side",
        ["standing_sex"] = "standing",
        ["full_nelson"] = "held up in the air",
        ["suspended_congress"] = "held up in the air",
        ["reverse_suspended_congress"] = "held up in the air",
        ["upright_straddle"] = "sitting",
        ["reverse_upright_straddle"] = "sitting",
    };

    /// <summary>큰 자세의 한국어(<see cref="Postures"/>마다 하나) — 걸린 까닭과 카드 표시(<see cref="LabelNote"/>)가 함께 쓴다.</summary>
    public static readonly IReadOnlyDictionary<string, string> PostureKo = new Dictionary<string, string>(StringComparer.Ordinal)
    {
        ["lying on back"] = "등을 대고 누움",
        ["lying on side"] = "옆으로 누움",
        ["lying on stomach"] = "엎드려 누움",
        ["on all fours"] = "네 발로 엎드림",
        ["kneeling"] = "무릎 꿇음",
        ["standing"] = "서 있음",
        ["sitting"] = "앉음",
        ["squatting"] = "쪼그려 앉음",
        ["riding on top"] = "위에 올라탐",
        ["held up in the air"] = "들려 있음",
    };

    /// <summary>볼 수 있는 축: 켜져 있고 후보가 있는 축(전제 축은 컨셉 자체라 뺀다). 처음 고를 것은 이름에 "체위"가 들었거나
    /// 후보 대부분이 체위 분류인 축이고, 그런 축이 없으면 모든 축.</summary>
    public static IReadOnlyList<AxisChoice> Axes(Recipe recipe, IReadOnlyDictionary<string, Pool> pools, ITagLookup? lookup)
    {
        var found = new List<(int Slot, string Where, int Options, bool Pose)>();
        for (int s = 0; s < recipe.Slots.Count; s++)
        {
            if (LiveAxis(recipe, s) is not { } axis) continue;
            var options = OptionsOf(axis, s, pools);
            if (options.Count == 0) continue;
            bool pose = (axis.Label ?? "").Contains(PoseWord, StringComparison.Ordinal)
                        || (lookup is not null && AxisGroups.MajorityGroup(AxisGroups.CandidatesOf(axis, pools), lookup) == PoseWord);
            found.Add((s, AxisWhere(axis.Label), options.Count, pose));
        }
        bool any = found.Any(a => a.Pose);
        return found.Select(a => new AxisChoice(a.Slot, a.Where, a.Options, a.Pose || !any)).ToList();
    }

    /// <summary>물어볼 범위. 장면은 켜진 묶음의 켜진 카드(비중 0은 안 뽑히니 뺀다), 후보는 <paramref name="axisSlots"/>의 켜진 축.
    /// 배경은 켜진 고정 줄의 내용 그대로 — 인원 태그로 여러 명인지 안다.</summary>
    public static CoherencePlan Plan(Recipe recipe, IReadOnlyDictionary<string, Pool> pools, IEnumerable<int> axisSlots)
    {
        var background = recipe.Slots.OfType<FixedSlot>().Where(f => f.IsEnabled).SelectMany(f => f.Tags)
            .Select(TextOf).Where(t => t.Length > 0).Distinct(StringComparer.Ordinal).ToList();

        var scenes = new List<LinePart>();
        for (int s = 0; s < recipe.Slots.Count; s++)
        {
            if (recipe.Slots[s] is not AlternativeSlot { IsEnabled: true } bundle) continue;
            for (int g = 0; g < bundle.Groups.Count; g++)
            {
                var card = bundle.Groups[g];
                if (card.Weight <= 0) continue;
                var text = PairText.Card(card);
                if (text.Length > 0) scenes.Add(new LinePart(CardWhere(bundle, card), text, s, g));
            }
        }

        var axes = axisSlots.Distinct().Order()
            .Select(s => (Slot: s, Axis: LiveAxis(recipe, s)))
            .Where(x => x.Axis is not null)
            .Select(x => new PlanAxis(AxisWhere(x.Axis!.Label), OptionsOf(x.Axis, x.Slot, pools)))
            .Where(a => a.Options.Count > 0).ToList();
        return new CoherencePlan(background, scenes, axes);
    }

    /// <summary>물을 질문들: 장면마다, 축마다, 후보를 <see cref="OptionsPerQuestion"/>개씩. 괜찮다고 해 둔 짝(<see cref="OkKey"/>)은 뺀다.</summary>
    public static IReadOnlyList<CoherenceQuestion> Questions(CoherencePlan plan, IReadOnlySet<string> ok)
    {
        var questions = new List<CoherenceQuestion>();
        foreach (var scene in plan.Scenes)
            foreach (var axis in plan.Axes)
                foreach (var chunk in axis.Options.Where(o => !ok.Contains(OkKey(scene, o))).Chunk(OptionsPerQuestion))
                    questions.Add(new CoherenceQuestion(scene, chunk));
        return questions;
    }

    /// <summary>"괜찮음"으로 기억할 짝의 열쇠: 두 글. 카드 이름을 바꿔도 남고, 문장을 고치면 다시 묻는다.</summary>
    public static string OkKey(LinePart scene, LinePart option) => scene.Text + "\u001e" + option.Text;

    /// <summary>[같이 안 나오게]로 막을 짝. 글이 <see cref="OkKey"/>와 같다(<see cref="PairText"/>).</summary>
    public static PairBlock BlockOf(LinePart scene, LinePart option) => new(scene.Text, option.Text);

    /// <summary>막은 짝의 열쇠(<see cref="OkKey"/>와 같은 꼴) — 다음 점검에서 묻지 않을 짝을 고를 때 쓴다.</summary>
    public static string KeyOf(PairBlock block) => block.Card + "\u001e" + block.Option;

    private const string DifferentPeople =
        "The picture may show more than one person: body size, hair, clothes or expressions that can belong to different people are not a contradiction.";

    private static string PostureList => string.Join(", ", Postures);

    /// <summary>장면 하나의 큰 자세와 장소를 읽는 질문. 근거 문구를 먼저 옮겨 적게 한다(<see cref="Label"/>이 글에 있는지 본다).</summary>
    public static string ScenePrompt(LinePart scene) =>
        "Read one scene of an image prompt:\n" + scene.Text + "\n\n" +
        "First copy the exact words of the scene that say how the body is positioned, or write an empty string if no words say it. " +
        $"Then write that posture as one of: {PostureList}, or {NoPosture} if you copied nothing. Do not guess from what usually happens. " +
        $"Then write the place the words state, or {NoPosture}.";

    public const string SceneSchema =
        "{\"type\":\"object\",\"properties\":{\"words\":{\"type\":\"string\",\"maxLength\":80},\"pose\":{\"type\":\"string\",\"maxLength\":40}," +
        "\"place\":{\"type\":\"string\",\"maxLength\":40}},\"required\":[\"words\",\"pose\",\"place\"]}";

    /// <summary>장면 하나와 후보 몇 개를 묻는 질문. 후보는 그중 하나만 장면에 붙으므로 하나씩 따로 판단하게 한다.
    /// <paramref name="label"/>이 있으면 장면의 자세 · 장소를 정해 준다(질문마다 다시 읽다 지어내지 않게). 체위 태그에는 뜻을 붙인다.</summary>
    public static string Prompt(IReadOnlyList<string> background, LinePart scene, SceneLabel? label, IReadOnlyList<LinePart> options)
    {
        var sb = new StringBuilder();
        sb.AppendLine("You check one scene of an image prompt against options that may be added to it. " +
                      "Each picture shows the scene together with only one of the options, so judge every option on its own.");
        if (background.Count > 0)
            sb.AppendLine().AppendLine("Every picture also has these shared parts (they only tell who is in the picture): " + string.Join(", ", background));
        sb.AppendLine().AppendLine("Scene:").AppendLine(scene.Text);
        if (label is not null) sb.AppendLine($"The scene's body posture: {label.Posture}. The scene's place: {label.Place}.");
        sb.AppendLine().AppendLine("Options:");
        for (int i = 0; i < options.Count; i++)
            sb.AppendLine($"[{i + 1}] {options[i].Text}" + (TagPosture(options[i].Text) is { } hint ? $" (posture: {hint})" : ""));
        sb.AppendLine();
        sb.AppendLine($"For every option in order, write the main body posture it states as one of: {PostureList}, or {NoPosture}; " +
                      $"the place it states, or {NoPosture}; and whether it fits the scene.");
        sb.AppendLine("It does not fit when the scene and the option both state a posture and the postures differ, when both state a place and the places differ, " +
                      "or when they state opposite facts about the same thing (crying and smiling, naked and clothed, alone and with someone). " +
                      "Compare only the main posture: arms, legs and the partner's position do not matter. " +
                      $"If the scene's posture is {NoPosture}, every option's posture fits. A place, light, mood or expression alone fits any posture. " + DifferentPeople);
        return sb.ToString();
    }

    public const string Schema =
        "{\"type\":\"object\",\"properties\":{\"options\":{\"type\":\"array\",\"maxItems\":10,\"items\":{\"type\":\"object\",\"properties\":" +
        "{\"option\":{\"type\":\"integer\"},\"pose\":{\"type\":\"string\",\"maxLength\":30},\"place\":{\"type\":\"string\",\"maxLength\":30}," +
        "\"fits\":{\"type\":\"boolean\"}},\"required\":[\"option\",\"pose\",\"place\",\"fits\"]}}},\"required\":[\"options\"]}";

    /// <summary>후보 글 조각 중 뜻풀이가 있는 체위 태그의 자세. 없으면 null.</summary>
    private static string? TagPosture(string text) =>
        TagKey.Split(text).Select(f => f.Key).Where(PostureOfTag.ContainsKey).Select(k => PostureOfTag[k]).FirstOrDefault();

    /// <summary>장면마다(짝이 다 괜찮음이어도 — <see cref="SameScenes"/>가 쓴다) 자세 · 장소를 읽고(<see cref="ScenePrompt"/>), 질문마다 후보의 자세 · 장소 · 판정을 받아 모은다(<see cref="Prompt"/>).
    /// 걸리는 것: 모델이 함께 될 수 없다고 한 후보, 또는 장면과 후보의 큰 자세가 둘 다 정해져 있고 다른 후보(<see cref="PosturesDiffer"/>).
    /// 질문끼리는 서로 기대지 않아 한꺼번에 묻는다(<see cref="ChatParallel"/>). 모으는 것은 질문 순서(장면 → 축 → 후보)대로다.</summary>
    public static async Task<CoherenceResult> CheckAsync(ILlmChat chat, CoherencePlan plan, IReadOnlySet<string> ok,
        IProgress<string>? status, CancellationToken ct, Action<string>? log = null)
    {
        var questions = Questions(plan, ok);
        int skipped = plan.Pairs - questions.Sum(q => q.Options.Count);
        var (labels, poseWords, unread) = await ReadScenesAsync(chat, plan.Scenes, status, ct, log).ConfigureAwait(false);

        var asks = questions.Select(q => new ChatAsk(null, Prompt(plan.Background, q.Scene, labels.GetValueOrDefault(q.Scene), q.Options),
            null, Temperature, ReplyTokens, Schema)).ToList();
        var replies = await AskAllAsync(chat, asks, "조합 확인 중", "ask", status, log, ct).ConfigureAwait(false);

        var clashes = new List<Clash>();
        var seen = new HashSet<string>(StringComparer.Ordinal);
        int checkedPairs = 0;
        for (int i = 0; i < questions.Count; i++)
        {
            var q = questions[i];
            if (Judgments(replies[i].Content) is not { } judgments) { unread++; continue; }
            checkedPairs += q.Options.Count;
            var label = labels.GetValueOrDefault(q.Scene);
            foreach (var j in judgments.Where(j => j.Option >= 1 && j.Option <= q.Options.Count).OrderBy(j => j.Option))
            {
                bool differ = label is not null && PosturesDiffer(label.Posture, j.Posture);
                if (j.Fits && !differ) continue;
                var option = q.Options[j.Option - 1];
                if (!seen.Add(OkKey(q.Scene, option))) continue;
                var (why, kind) = Reason(label, j, differ);
                clashes.Add(new Clash(q.Scene, option, why, kind));
            }
        }
        return new CoherenceResult(clashes, checkedPairs, unread, skipped) { Labels = labels, PoseWords = poseWords };
    }

    /// <summary>조각마다(같은 조각은 한 번) 큰 자세 · 장소를 읽는다(<see cref="ScenePrompt"/>). 옮겨 적은 근거 문구가 글에 없으면 자세는 none.
    /// [어긋난 조합 찾기]와 문장 만들기의 후보 표시(설계 2026-12-29 AH)가 함께 쓴다 — 카드든 후보든 같은 질문이라 서로 견줄 수 있다.</summary>
    /// <param name="doing">상태 줄에 끝난 수와 함께 보일 말.</param>
    /// <param name="offset">나눠 읽을 때 앞 묶음까지 읽은 수 — 상태 줄 숫자가 전체(<paramref name="total"/>)로 이어진다.</param>
    public static async Task<SceneReading> ReadScenesAsync(ILlmChat chat, IReadOnlyList<LinePart> scenes, IProgress<string>? status, CancellationToken ct,
        Action<string>? log = null, string doing = "장면 읽는 중", int offset = 0, int? total = null)
    {
        var distinct = scenes.Distinct().ToList();
        var asks = distinct.Select(sc => new ChatAsk(null, ScenePrompt(sc), null, 0, SceneTokens, SceneSchema)).ToList();
        var replies = await AskAllAsync(chat, asks, doing, "scene", status, log, ct, offset, total).ConfigureAwait(false);
        var labels = new Dictionary<LinePart, SceneLabel>();
        var poseWords = new Dictionary<LinePart, string>();
        int unread = 0;
        for (int i = 0; i < distinct.Count; i++)
        {
            if (Label(distinct[i], replies[i].Content, out var words) is { } label)
            {
                labels[distinct[i]] = label;
                if (words.Length > 0 && Stated(label.Posture)) poseWords[distinct[i]] = words;
            }
            else unread++;
        }
        return new SceneReading(labels, poseWords, unread);
    }

    /// <summary>둘 다 정해진 큰 자세(<see cref="Postures"/>)이고 서로 다른가. 모델이 적은 두 낱말을 견줄 뿐이다 —
    /// 실측: 모델이 후보 자세를 "누움"으로 바로 적어 놓고 선 장면과 "함께 된다"고 판정한 경우가 6개(이 비교를 더해 41/42, 판정만 33~35/42).</summary>
    public static bool PosturesDiffer(string scene, string option) =>
        PostureSet.Contains(scene) && PostureSet.Contains(option) && scene != option;

    /// <summary>걸린 까닭과 그 갈래(글은 앱이 쓴다 — 모델이 쓰는 이유는 영어가 섞이고 길어서 뺐다).</summary>
    private static (string Why, ClashKind Kind) Reason(SceneLabel? label, Judgment j, bool differ)
    {
        if (differ) return ($"자세가 다릅니다 — 장면: {PostureKo[label!.Posture]} · 후보: {PostureKo[j.Posture]}", ClashKind.Posture);
        if (label is { Place: var scenePlace } && Stated(scenePlace) && Stated(j.Place) && !SamePlace(scenePlace, j.Place))
            return ($"장소가 다릅니다 — 장면: {scenePlace} · 후보: {j.Place}", ClashKind.Place);
        return ("함께 그릴 수 없다고 판단했습니다(상태 · 표정 · 장소 등)", ClashKind.Other);
    }

    /// <summary>[카드 문장에서 자세 빼기…](설계 2026-12-25)가 고칠 카드 조각의 순번: 근거 문구(<paramref name="words"/>)가 든 첫 조각(대소문자 무시 —
    /// 문장이든 태그든; 태그면 창이 고치지 않고 알린다), 없거나 카드에서 못 찾으면 고칠 수 있는 문장(<see cref="SentenceStrength.TextOf"/>)이
    /// 하나뿐일 때 그것. 못 고르면 -1(엉뚱한 문장을 고치지 않게).</summary>
    public static int PoseEntry(AlternativeGroup card, string? words)
    {
        if (!string.IsNullOrWhiteSpace(words))
            for (int i = 0; i < card.Tags.Count; i++)
                if (PairText.Of(card.Tags[i]).Contains(words.Trim(), StringComparison.OrdinalIgnoreCase)) return i;
        var sentences = Enumerable.Range(0, card.Tags.Count).Where(i => SentenceStrength.TextOf(card.Tags[i]) is not null).Take(2).ToList();
        return sentences.Count == 1 ? sentences[0] : -1;
    }

    /// <summary>[카드 문장에서 자세 빼기…]가 고치기 창에서 바로 시작하는 말로 고치기의 지시(문장이 영어라 영어로).
    /// 자세 · 체위는 축이 정하니 그것만 덜고 나머지는 두게 한다.</summary>
    public const string DropPoseInstruction =
        "The body pose and the sex position are chosen separately, by another part of the prompt. Take out the words that say how the woman's body is positioned " +
        "(lying, kneeling, on all fours, standing, sitting, squatting, riding on top, held up) and any named sex position; " +
        "keep every action, where the hands are, the clothing, props and the place as they are.";

    internal static bool Stated(string value) => value.Length > 0 && value != NoPosture;

    internal static bool SamePlace(string a, string b) =>
        a.Contains(b, StringComparison.OrdinalIgnoreCase) || b.Contains(a, StringComparison.OrdinalIgnoreCase);

    private sealed record Judgment(int Option, string Posture, string Place, bool Fits);

    /// <summary>장면 읽기 답. 옮겨 적은 근거 문구가 장면 글에 없으면(지어냈으면) 자세는 none. 못 읽으면 null.
    /// <paramref name="grounded"/>: 장면 글에 있는 근거 문구(없거나 지어냈으면 "").</summary>
    private static SceneLabel? Label(LinePart scene, string content, out string grounded)
    {
        grounded = "";
        if (Json(content) is not { } doc) return null;
        using (doc)
        {
            if (!doc.RootElement.TryGetProperty("pose", out var pose) || pose.ValueKind != JsonValueKind.String) return null;
            var words = Str(doc.RootElement, "words").Trim('"', '\'', '.', ' ');
            if (words.Length > 0 && scene.Text.Contains(words, StringComparison.OrdinalIgnoreCase)) grounded = words;
            var posture = Normalize(pose.GetString());
            var place = Normalize(Str(doc.RootElement, "place"));
            return new SceneLabel(grounded.Length > 0 && posture.Length > 0 ? posture : NoPosture, place.Length > 0 ? place : NoPosture);
        }
    }

    /// <summary>요청들을 한꺼번에 묻고 답을 같은 순서로 돌려준다. 상태에는 끝난 수를, 기록에는 요청 번호를 붙여 남긴다(동시에 섞여 쓰이므로).</summary>
    private static async Task<ChatReply[]> AskAllAsync(ILlmChat chat, IReadOnlyList<ChatAsk> asks, string doing, string kind,
        IProgress<string>? status, Action<string>? log, CancellationToken ct, int offset = 0, int? total = null)
    {
        var gate = new object();
        int done = offset, all = total ?? offset + asks.Count;
        if (asks.Count > 0) status?.Report($"{doing} {done}/{all}");
        return await ChatParallel.MapAsync(asks, ChatParallel.Degree(asks), async (ask, i, token) =>
        {
            log?.Invoke($"{kind} {i + 1}/{asks.Count}\n{ask.User}");
            var reply = await chat.AskAsync(ask, token).ConfigureAwait(false);
            log?.Invoke($"reply {kind} {i + 1}/{asks.Count} finish={reply.FinishReason}\n{reply.Content}");
            lock (gate) status?.Report($"{doing} {++done}/{all}");   // 잠가서 보고 순서가 숫자 순서와 같게
            return reply;
        }, ct).ConfigureAwait(false);
    }

    private static List<Judgment>? Judgments(string content)
    {
        if (Json(content) is not { } doc) return null;
        using (doc)
        {
            if (!doc.RootElement.TryGetProperty("options", out var list) || list.ValueKind != JsonValueKind.Array) return null;
            var judgments = new List<Judgment>();
            foreach (var o in list.EnumerateArray().Where(o => o.ValueKind == JsonValueKind.Object))
            {
                int n = o.TryGetProperty("option", out var v) && v.ValueKind == JsonValueKind.Number && v.TryGetInt32(out var i) ? i
                      : v.ValueKind == JsonValueKind.String && int.TryParse(v.GetString(), out var k) ? k : 0;
                bool? fits = o.TryGetProperty("fits", out var f) ? f.ValueKind switch
                {
                    JsonValueKind.True => true,
                    JsonValueKind.False => false,
                    JsonValueKind.String when bool.TryParse(f.GetString(), out var b) => b,
                    _ => null,
                } : null;
                if (fits is null) continue;   // 판정을 못 읽은 후보는 버린다(틀린 경고보다 빠뜨림이 낫다)
                judgments.Add(new Judgment(n, Normalize(Str(o, "pose")), Normalize(Str(o, "place")), fits.Value));
            }
            return judgments;
        }
    }

    private static string Normalize(string? value) => (value ?? "").Trim().Trim('.').ToLowerInvariant();

    /// <summary>답에서 JSON 객체 하나를 꺼낸다(앞뒤 말은 무시). 못 읽으면 null.</summary>
    private static JsonDocument? Json(string content)
    {
        int start = content.IndexOf('{'), end = content.LastIndexOf('}');
        if (start < 0 || end <= start) return null;
        try
        {
            var doc = JsonDocument.Parse(content.AsMemory(start, end - start + 1));
            if (doc.RootElement.ValueKind == JsonValueKind.Object) return doc;
            doc.Dispose();
            return null;
        }
        catch (JsonException) { return null; }
    }

    private static string Str(JsonElement o, string key) =>
        o.TryGetProperty(key, out var v) && v.ValueKind == JsonValueKind.String ? (v.GetString() ?? "").Trim() : "";

    /// <summary>슬롯이 볼 수 있는 축(켜진 랜덤 슬롯, 나올 확률이 있고 전제 축이 아님)이면 그 축.</summary>
    private static RandomPoolSlot? LiveAxis(Recipe recipe, int slot) =>
        slot >= 0 && slot < recipe.Slots.Count
        && recipe.Slots[slot] is RandomPoolSlot { IsEnabled: true, ChancePercent: > 0 } axis
        && axis.Label != SentenceAssembler.PremiseLabel ? axis : null;

    /// <summary>축의 후보(생성기가 보는 그대로)를 가중치 없는 글로, 같은 글은 한 번.</summary>
    private static IReadOnlyList<LinePart> OptionsOf(RandomPoolSlot axis, int slot, IReadOnlyDictionary<string, Pool> pools)
    {
        var where = AxisWhere(axis.Label);
        return AxisGroups.CandidatesOf(axis, pools)
            .Select(PairText.Option).Where(t => t.Length > 0)
            .Distinct(StringComparer.Ordinal).Select(t => new LinePart(where, t, slot)).ToList();
    }

    private static string TextOf(string raw) => WriterContexts.TextOf(raw);

    private static string NameOr(string? label, string fallback) => string.IsNullOrWhiteSpace(label) ? fallback : label.Trim();

    /// <summary>카드 조각의 출처 이름(<c>묶음 › 카드</c>). 결과에서 그 카드로 갈 때, 그 사이 고쳐져 자리가 바뀌었는지 이 이름으로 본다.</summary>
    public static string CardWhere(AlternativeSlot bundle, AlternativeGroup card) =>
        $"{NameOr(bundle.Label, "장면 묶음")} › {NameOr(card.Label, "이름 없음")}";

    /// <summary>축 조각의 출처 이름(<c>축 이름 축</c>).</summary>
    public static string AxisWhere(string? label) => $"{NameOr(label, "변주")} 축";
}
