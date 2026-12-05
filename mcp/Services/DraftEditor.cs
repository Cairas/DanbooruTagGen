using System.ComponentModel;
using System.Text.Json;
using System.Text.Json.Nodes;
using DanbooruTagGen.Core.Generation;
using DanbooruTagGen.Core.Models;

namespace DanbooruTagGen.Mcp.Services;

/// <summary>초안 조작 하나. 쓰는 칸은 Op에 따라 다르다.</summary>
public sealed record DraftOp
{
    [Description("set_meta, add_slot, remove_slot, move_slot, set_slot, add_tags, remove_tags, replace_tag, add_group, remove_group, set_group, pool_new, pool_add, pool_remove")]
    public string Op { get; init; } = "";
    [Description("슬롯 번호(0부터). slotLabel 대신")] public int? Slot { get; init; }
    [Description("슬롯 라벨(정확히)")] public string? SlotLabel { get; init; }
    [Description("alternative 그룹 번호")] public int? Group { get; init; }
    [Description("alternative 그룹 라벨(정확히)")] public string? GroupLabel { get; init; }
    [Description("add_slot: fixed, randomPool, alternative")] public string? Type { get; init; }
    [Description("새 라벨")] public string? Label { get; init; }
    public string[]? Tags { get; init; }
    [Description("replace_tag: 바꿀 문자열(적힌 그대로)")] public string? From { get; init; }
    public string? To { get; init; }
    [Description("풀 id나 이름. set_slot에서 빈 문자열이면 풀 연결 해제")] public string? PoolId { get; init; }
    [Description("추가로 합칠 풀들")] public string[]? PoolIds { get; init; }
    public int? Min { get; init; }
    public int? Max { get; init; }
    [Description("발동 확률 0~100")] public int? Chance { get; init; }
    [Description("그룹 가중치(0 이상 정수)")] public int? Weight { get; init; }
    public bool? Enabled { get; init; }
    [Description("넣을 위치(없으면 맨 뒤)")] public int? At { get; init; }
    [Description("set_meta 레시피 이름, pool_new 풀 이름")] public string? Name { get; init; }
    public string? Category { get; init; }
    public string[]? Labels { get; init; }
    public int? LineCount { get; init; }
}

/// <summary>초안을 고친다. 조작 여러 개를 한 번에 받고, 하나라도 실패하면 전부 없던 일이 된다.</summary>
public sealed class DraftEditor(Library library, DraftStore drafts, WriteGate gate)
{
    public (Draft Draft, IReadOnlyList<string> Notes) Apply(string draftId, IReadOnlyList<DraftOp> ops, IReadOnlyList<string> naturalPhrases)
    {
        if (ops.Count == 0 && naturalPhrases.Count == 0) throw new ToolError("할 조작이 없습니다.");
        using (gate.Lock())
        {
            var draft = drafts.Get(draftId);
            var edit = new Edit(draft, library.Get());
            for (int i = 0; i < ops.Count; i++)
            {
                try { edit.Run(ops[i]); }
                catch (ToolError ex) { throw new ToolError($"{i + 1}번째 조작({ops[i].Op}): {ex.Message} — 아무것도 바꾸지 않았습니다."); }
            }
            edit.Doc.ToRecipe();
            // 레시피 내용이 그대로면 글자도 그대로 둔다(다시 쓰면 손으로 쓴 서식이 바뀐다).
            var text = edit.Doc.ToText();
            if (text != draft.Doc.ToText()) draft.DocText = text;
            draft.PoolChanges = edit.Pools.Select(p => new PoolChange { Id = p.Key, BaseHash = p.Value.BaseHash, Json = p.Value.Node.ToJsonString(PoolJson) }).ToList();
            foreach (var key in naturalPhrases.SelectMany(TagKey.Split).Select(f => f.Key))
                if (!draft.NaturalPhrases.Contains(key)) draft.NaturalPhrases.Add(key);
            drafts.Save(draft);
            return (draft, edit.Notes);
        }
    }

    private static readonly JsonSerializerOptions PoolJson = new() { Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping };

    private sealed class Edit
    {
        private readonly LibrarySnapshot _lib;
        private readonly HashSet<string> _bundled;

        public Edit(Draft draft, LibrarySnapshot lib)
        {
            _lib = lib;
            Doc = draft.Doc;
            Pools = draft.PoolChanges.ToDictionary(p => p.Id, p => (p.BaseHash, p.Node));
            _bundled = [.. lib.BundledPoolIds, .. Pools.Keys];
        }

        public RecipeDoc Doc { get; }
        public Dictionary<string, (string? BaseHash, JsonObject Node)> Pools { get; }
        public List<string> Notes { get; } = [];

        // 조작마다 읽는 칸. 여기 없는 칸이 오면 거절한다 — 조용히 버리면 호출한 쪽은 바뀌었다고 믿는다
        // (set_group에 tags를 줬는데 오류 없이 무시된 일, 2026-12-04).
        private static readonly string[] Target = ["slot", "slotLabel"];
        private static readonly string[] GroupTarget = [.. Target, "group", "groupLabel"];
        private static readonly Dictionary<string, string[]> Fields = new()
        {
            ["set_meta"] = ["name", "category", "labels", "lineCount"],
            ["remove_slot"] = Target,
            ["move_slot"] = [.. Target, "at"],
            ["set_slot"] = [.. Target, "label", "enabled", "min", "max", "chance", "poolId", "poolIds"],
            ["add_tags"] = [.. GroupTarget, "tags"],
            ["remove_tags"] = [.. GroupTarget, "tags"],
            ["replace_tag"] = [.. GroupTarget, "from", "to"],
            ["add_group"] = [.. Target, "label", "tags", "weight", "at"],
            ["remove_group"] = GroupTarget,
            ["set_group"] = [.. GroupTarget, "label", "weight"],
            ["pool_new"] = ["name", "tags"],
            ["pool_add"] = ["poolId", "tags"],
            ["pool_remove"] = ["poolId", "tags"],
        };

        // add_slot은 종류마다 읽는 칸이 다르다.
        private static readonly string[] SlotCommon = ["type", "label", "enabled", "at"];
        private static readonly Dictionary<string, string[]> AddSlotFields = new()
        {
            ["fixed"] = [.. SlotCommon, "tags"],
            ["randomPool"] = [.. SlotCommon, "tags", "poolId", "poolIds", "min", "max", "chance"],
            ["alternative"] = SlotCommon,
        };

        private static IEnumerable<string> Given(DraftOp o)
        {
            if (o.Slot != null) yield return "slot";
            if (o.SlotLabel != null) yield return "slotLabel";
            if (o.Group != null) yield return "group";
            if (o.GroupLabel != null) yield return "groupLabel";
            if (o.Type != null) yield return "type";
            if (o.Label != null) yield return "label";
            if (o.Tags != null) yield return "tags";
            if (o.From != null) yield return "from";
            if (o.To != null) yield return "to";
            if (o.PoolId != null) yield return "poolId";
            if (o.PoolIds != null) yield return "poolIds";
            if (o.Min != null) yield return "min";
            if (o.Max != null) yield return "max";
            if (o.Chance != null) yield return "chance";
            if (o.Weight != null) yield return "weight";
            if (o.Enabled != null) yield return "enabled";
            if (o.At != null) yield return "at";
            if (o.Name != null) yield return "name";
            if (o.Category != null) yield return "category";
            if (o.Labels != null) yield return "labels";
            if (o.LineCount != null) yield return "lineCount";
        }

        private static void CheckFields(DraftOp o)
        {
            string[]? allowed = o.Op == "add_slot"
                ? AddSlotFields.GetValueOrDefault(o.Type ?? "")
                : Fields.GetValueOrDefault(o.Op);
            if (allowed is null) return; // 모르는 조작·종류는 아래에서 따로 거절한다
            var unused = Given(o).Where(f => !allowed.Contains(f)).ToList();
            if (unused.Count == 0) return;
            var what = o.Op == "add_slot" ? $"add_slot({o.Type})" : o.Op;
            var hint = o.Op is "set_group" or "set_slot" && unused.Contains("tags")
                ? " 태그는 add_tags·remove_tags·replace_tag로 바꿉니다."
                : "";
            throw new ToolError($"{what}은(는) {string.Join(", ", unused)}을(를) 쓰지 않습니다. 받는 칸: {string.Join(", ", allowed)}.{hint}");
        }

        public void Run(DraftOp o)
        {
            CheckFields(o);
            switch (o.Op)
            {
                case "set_meta": SetMeta(o); break;
                case "add_slot": AddSlot(o); break;
                case "remove_slot": Slots.RemoveAt(SlotIndex(o)); break;
                case "move_slot": MoveSlot(o); break;
                case "set_slot": SetSlot(o); break;
                case "add_tags": AddTags(TagOwner(o), o.Tags); break;
                case "remove_tags": RemoveTags(TagOwner(o), o.Tags); break;
                case "replace_tag": ReplaceTag(TagOwner(o), o); break;
                case "add_group": AddGroup(o); break;
                case "remove_group": { var groups = Groups(o); groups.RemoveAt(GroupIndex(groups, o)); break; }
                case "set_group": SetGroup(o); break;
                case "pool_new": PoolNew(o); break;
                case "pool_add": AddTags(PoolNode(o), o.Tags, "candidates"); break;
                case "pool_remove": RemoveTags(PoolNode(o), o.Tags, "candidates"); break;
                default: throw new ToolError($"모르는 조작입니다: '{o.Op}'");
            }
        }

        private JsonArray Slots => Doc.Root["slots"] as JsonArray ?? throw new ToolError("slots가 없습니다.");

        private void SetMeta(DraftOp o)
        {
            if (o.Name != null) Doc.Root["name"] = NotBlank(o.Name, "이름");
            if (o.Category != null) Doc.Root["category"] = o.Category.Trim();
            if (o.Labels != null) Doc.Root["labels"] = Array(o.Labels);
            if (o.LineCount is { } n) Doc.Root["defaultLineCount"] = n > 0 ? n : throw new ToolError("줄 수는 1 이상입니다.");
        }

        private void AddSlot(DraftOp o)
        {
            var slot = new JsonObject { ["type"] = o.Type, ["label"] = o.Label ?? "" };
            switch (o.Type)
            {
                case "fixed":
                    slot["tags"] = Array(Cleaned(o.Tags ?? []));
                    break;
                case "randomPool":
                    slot["tags"] = Array(Cleaned(o.Tags ?? []));
                    if (!string.IsNullOrEmpty(o.PoolId)) slot["poolId"] = ResolvePool(o.PoolId);
                    if (o.PoolIds is { Length: > 0 }) slot["extraPoolIds"] = Array(o.PoolIds.Select(ResolvePool));
                    slot["minCount"] = o.Min ?? 1;
                    slot["maxCount"] = o.Max ?? Math.Max(1, o.Min ?? 1);
                    if (o.Chance is { } c) slot["chancePercent"] = c;
                    break;
                case "alternative":
                    slot["groups"] = new JsonArray();
                    break;
                default:
                    throw new ToolError($"슬롯 종류는 fixed, randomPool, alternative 중 하나입니다: '{o.Type}'");
            }
            slot["isEnabled"] = o.Enabled ?? true;
            Slots.Insert(Position(o.At, Slots.Count), slot);
            CheckSlot(slot);
        }

        private void MoveSlot(DraftOp o)
        {
            int from = SlotIndex(o);
            int to = o.At ?? throw new ToolError("at이 필요합니다.");
            if (to < 0 || to >= Slots.Count) throw new ToolError($"at은 0~{Slots.Count - 1}입니다: {to}");
            var slot = Slots[from]!;
            Slots.RemoveAt(from);
            Slots.Insert(to, slot);
        }

        private void SetSlot(DraftOp o)
        {
            var slot = SlotNode(o);
            if (o.Label != null) slot["label"] = o.Label;
            if (o.Enabled is { } e) slot["isEnabled"] = e;
            if (o.Min != null || o.Max != null || o.Chance != null || o.PoolId != null || o.PoolIds != null)
            {
                if (TypeOf(slot) != "randomPool") throw new ToolError("개수·확률·풀은 randomPool 슬롯에만 있습니다.");
                if (o.Min is { } min) slot["minCount"] = min;
                if (o.Max is { } max) slot["maxCount"] = max;
                if (o.Chance is { } c) slot["chancePercent"] = c;
                if (o.PoolId != null) slot["poolId"] = o.PoolId.Length == 0 ? "" : ResolvePool(o.PoolId);
                if (o.PoolIds != null) slot["extraPoolIds"] = Array(o.PoolIds.Select(ResolvePool));
            }
            CheckSlot(slot);
        }

        private void AddGroup(DraftOp o)
        {
            var groups = Groups(o);
            var group = new JsonObject { ["label"] = o.Label ?? "", ["tags"] = Array(Cleaned(o.Tags ?? [])), ["weight"] = o.Weight ?? 1 };
            if ((o.Weight ?? 1) < 0) throw new ToolError("가중치는 0 이상 정수입니다.");
            groups.Insert(Position(o.At, groups.Count), group);
        }

        private void SetGroup(DraftOp o)
        {
            var groups = Groups(o);
            var group = groups[GroupIndex(groups, o)]!.AsObject();
            if (o.Label != null) group["label"] = o.Label;
            if (o.Weight is { } w) group["weight"] = w >= 0 ? w : throw new ToolError("가중치는 0 이상 정수입니다.");
        }

        private void PoolNew(DraftOp o)
        {
            var name = NotBlank(o.Name ?? "", "풀 이름");
            if (EffectivePools().Values.Any(p => p.Name == name)) throw new ToolError($"같은 이름의 풀이 있습니다: {name}");
            var id = Guid.NewGuid().ToString("N");
            Pools[id] = (null, new JsonObject { ["id"] = id, ["name"] = name, ["candidates"] = Array(Cleaned(o.Tags ?? [])) });
            _bundled.Add(id);
            Notes.Add($"새 풀 {name}: {id}");
        }

        private JsonObject PoolNode(DraftOp o)
        {
            var id = ResolvePool(o.PoolId ?? throw new ToolError("poolId가 필요합니다."));
            if (!Pools.TryGetValue(id, out var change))
            {
                // 초안을 뜬 시점의 풀을 기준으로 잡는다 — 반영할 때 그 사이 바뀌었는지 대조한다.
                var node = _lib.PoolNode(id) ?? throw new ToolError($"풀 '{id}'를 pools.json에서 찾을 수 없습니다.");
                change = (PoolsDoc.HashOf(node), node.DeepClone().AsObject());
                Pools[id] = change;
            }
            return change.Node;
        }

        private JsonObject TagOwner(DraftOp o)
        {
            var slot = SlotNode(o);
            if (TypeOf(slot) != "alternative")
                return o.Group != null || o.GroupLabel != null ? throw new ToolError("이 슬롯에는 그룹이 없습니다.") : slot;
            var groups = Groups(o);
            return groups[GroupIndex(groups, o)]!.AsObject();
        }

        private void AddTags(JsonObject owner, string[]? tags, string field = "tags")
        {
            var list = ListOf(owner, field);
            var have = Strings(list).ToHashSet(StringComparer.Ordinal);
            var skipped = new List<string>();
            foreach (var t in Required(tags))
            {
                if (have.Add(t)) list.Add((JsonNode)JsonValue.Create(t)!);
                else skipped.Add(t);
            }
            if (skipped.Count > 0) Notes.Add("이미 있어 건너뜀: " + string.Join(", ", skipped));
        }

        private static void RemoveTags(JsonObject owner, string[]? tags, string field = "tags")
        {
            var list = ListOf(owner, field);
            foreach (var t in Required(tags))
            {
                int i = Strings(list).ToList().IndexOf(t);
                if (i < 0) throw new ToolError($"'{t}'가 없습니다. 적힌 그대로 주세요: {TextCut.Cut(string.Join(", ", Strings(list)), 300)}");
                list.RemoveAt(i);
            }
        }

        private static void ReplaceTag(JsonObject owner, DraftOp o)
        {
            var list = ListOf(owner, "tags");
            var from = o.From ?? throw new ToolError("from이 필요합니다.");
            int i = Strings(list).ToList().IndexOf(from);
            if (i < 0) throw new ToolError($"'{from}'가 없습니다. 적힌 그대로 주세요: {TextCut.Cut(string.Join(", ", Strings(list)), 300)}");
            list[i] = NotBlank(o.To ?? "", "to");
        }

        private JsonObject SlotNode(DraftOp o) => Slots[SlotIndex(o)]!.AsObject();

        private int SlotIndex(DraftOp o)
        {
            if (o.Slot is { } index)
                return index >= 0 && index < Slots.Count ? index : throw new ToolError($"슬롯 {index}번이 없습니다(0~{Slots.Count - 1}).");
            if (o.SlotLabel is not { } label) throw new ToolError("slot이나 slotLabel이 필요합니다.");
            return Single(Slots, label, "슬롯", i => $"[{i}] {LabelOf(Slots[i])}");
        }

        private JsonArray Groups(DraftOp o)
        {
            var slot = SlotNode(o);
            if (TypeOf(slot) != "alternative") throw new ToolError("그룹은 alternative 슬롯에만 있습니다.");
            if (slot["groups"] is JsonArray g) return g;
            var created = new JsonArray();
            slot["groups"] = created;
            return created;
        }

        private static int GroupIndex(JsonArray groups, DraftOp o)
        {
            if (o.Group is { } index)
                return index >= 0 && index < groups.Count ? index : throw new ToolError($"그룹 {index}번이 없습니다(0~{groups.Count - 1}).");
            if (o.GroupLabel is not { } label) throw new ToolError("alternative 슬롯은 group이나 groupLabel이 필요합니다.");
            return Single(groups, label, "그룹", i => $"({i}) {LabelOf(groups[i])}");
        }

        /// <summary>라벨이 하나만 맞을 때만 고른다. 겹치면 번호를 보여 주고 거절한다.</summary>
        private static int Single(JsonArray items, string label, string what, Func<int, string> show)
        {
            var hits = Enumerable.Range(0, items.Count).Where(i => LabelOf(items[i]) == label).ToList();
            return hits.Count switch
            {
                1 => hits[0],
                0 => throw new ToolError($"{what} '{label}'이 없습니다: {string.Join(" / ", Enumerable.Range(0, items.Count).Select(show))}"),
                _ => throw new ToolError($"{what} '{label}'이 {hits.Count}개입니다. 번호로 지정하세요: {string.Join(" / ", hits.Select(show))}"),
            };
        }

        private Dictionary<string, Pool> EffectivePools()
        {
            var all = new Dictionary<string, Pool>(_lib.Pools, StringComparer.Ordinal);
            foreach (var (id, change) in Pools) all[id] = new PoolChange { Id = id, Json = change.Node.ToJsonString(PoolJson) }.Pool;
            return all;
        }

        private string ResolvePool(string query)
        {
            var pools = EffectivePools();
            var matches = pools.ContainsKey(query) ? [query]
                : pools.Values.Where(p => p.Name == query).Select(p => p.Id).ToList() is { Count: > 0 } exact ? exact
                : pools.Values.Where(p => query.Length > 0 && p.Name.Contains(query, StringComparison.OrdinalIgnoreCase)).Select(p => p.Id).ToList();
            if (matches.Count == 0) throw new ToolError(Library.IsAppPool(_lib, query) ? Library.AppOnlyRefusal : $"풀 '{query}'가 없습니다.");
            if (matches.Count > 1) throw new ToolError($"풀 '{query}'가 {matches.Count}개입니다: {string.Join(" / ", matches.Select(m => RecipeText.PoolName(m, pools)))}");
            SlotRules.PoolExists(matches[0], "이 조작", pools, _bundled);
            return matches[0];
        }

        private static void CheckSlot(JsonObject slot)
        {
            // 이 슬롯만 담은 임시 레시피로 읽어 앱이 읽는 형식인지 본다(다른 슬롯에 원래 있던 문제는 따지지 않는다).
            var probe = RecipeDoc.Load(new JsonObject { ["id"] = "probe", ["slots"] = new JsonArray(slot.DeepClone()) }.ToJsonString());
            SlotRules.Numbers(probe.ToRecipe().Slots[0]);
        }

        private static int Position(int? at, int count) => at switch
        {
            null => count,
            { } i when i >= 0 && i <= count => i,
            { } i => throw new ToolError($"at은 0~{count}입니다: {i}"),
        };

        private static JsonArray ListOf(JsonObject owner, string field)
        {
            if (owner[field] is JsonArray list) return list;
            var created = new JsonArray();
            owner[field] = created;
            return created;
        }

        private static IEnumerable<string> Strings(JsonArray list) => list.Select(n => n?.GetValueKind() == JsonValueKind.String ? n.GetValue<string>() : "");
        private static string LabelOf(JsonNode? node) => node is JsonObject o && o["label"]?.GetValueKind() == JsonValueKind.String ? o["label"]!.GetValue<string>() : "";
        private static string TypeOf(JsonObject slot) => slot["type"]?.GetValueKind() == JsonValueKind.String ? slot["type"]!.GetValue<string>() : "";
        private static JsonArray Array(IEnumerable<string> items) => new(items.Select(i => (JsonNode?)JsonValue.Create(i)).ToArray());
        private static string NotBlank(string s, string what) => string.IsNullOrWhiteSpace(s) ? throw new ToolError($"{what}이 비었습니다.") : s.Trim();
        private static List<string> Cleaned(IEnumerable<string> tags) => tags.Select(t => NotBlank(t, "태그")).Distinct(StringComparer.Ordinal).ToList();
        private static List<string> Required(string[]? tags) => tags is { Length: > 0 } ? Cleaned(tags) : throw new ToolError("tags가 필요합니다.");
    }
}
