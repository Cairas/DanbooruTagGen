using DanbooruTagGen.Core.Models;

namespace DanbooruTagGen.Core.Generation;

/// <summary>줄 하나 안에서 막은 짝(<see cref="Recipe.PairBlocks"/>)을 지킨다(설계 2026-12-24). 뽑는 순간 뺀다: 앞에서 뽑힌 카드와 막힌 후보는
/// 뒤 풀 슬롯에서 가중치 0, 앞에서 뽑힌 후보와 막힌 카드는 뒤 묶음에서 뺀다 — 줄 전체를 다시 뽑으면 막은 짝이 많은 카드가 명목 비중보다 덜 나온다.
/// 막힌 것이 없는 회차는 예전 경로 그대로라 난수 소비가 같다. Generate 호출 하나 동안만 산다(스레드 하나 전용).</summary>
internal sealed class PairGuard
{
    private readonly Dictionary<string, HashSet<string>> _optionsOfCard = new(StringComparer.Ordinal);
    private readonly Dictionary<string, HashSet<string>> _cardsOfOption = new(StringComparer.Ordinal);
    private readonly Dictionary<AlternativeGroup, string> _cardText = new(ReferenceEqualityComparer.Instance);
    private readonly Dictionary<string, string> _optionText = new(StringComparer.Ordinal);
    private readonly List<string> _cards = new();
    private readonly List<string> _options = new();

    private PairGuard(IEnumerable<PairBlock> blocks)
    {
        foreach (var b in blocks)
        {
            Link(_optionsOfCard, b.Card, b.Option);
            Link(_cardsOfOption, b.Option, b.Card);
        }
    }

    /// <summary>막은 짝이 있으면 지킴이, 없으면 null(생성기가 예전 경로를 탄다).</summary>
    public static PairGuard? For(Recipe recipe) => recipe.PairBlocks is { Count: > 0 } blocks ? new PairGuard(blocks) : null;

    /// <summary>이번 줄에 막은 짝이 같이 들어갔는가 — 슬롯마다 정해져 있던 채우기(남은 조합), 또는 묶음 카드가 전부 막혀 그대로 뽑은 경우.
    /// 생성기는 이 줄을 버리고 다시 뽑는다.</summary>
    public bool Hit { get; private set; }

    /// <summary>새 줄(재추첨 포함)을 시작한다.</summary>
    public void BeginLine()
    {
        _cards.Clear();
        _options.Clear();
        Hit = false;
    }

    /// <summary>묶음에서 뽑힌 카드.</summary>
    public void Picked(AlternativeGroup card)
    {
        var text = CardOf(card);
        if (!Hit && _optionsOfCard.TryGetValue(text, out var blocked) && _options.Any(blocked.Contains)) Hit = true;
        _cards.Add(text);
    }

    /// <summary>풀 슬롯에서 뽑힌 후보 하나(원문).</summary>
    public void Picked(string candidate)
    {
        var text = OptionOf(candidate);
        if (!Hit && _cardsOfOption.TryGetValue(text, out var blocked) && _cards.Any(blocked.Contains)) Hit = true;
        _options.Add(text);
    }

    /// <summary>앞에서 뽑힌 카드와 막힌 후보의 가중치를 0으로 한 사본. 막힌 후보가 없으면 null — 예전 경로 그대로.</summary>
    public int[]? Mask(IReadOnlyList<string> candidates, Func<int[]> weights)
    {
        List<HashSet<string>>? sets = null;
        foreach (var card in _cards)
            if (_optionsOfCard.TryGetValue(card, out var blocked)) (sets ??= new()).Add(blocked);
        if (sets is null) return null;

        int[]? masked = null;
        for (int i = 0; i < candidates.Count; i++)
        {
            var text = OptionOf(candidates[i]);
            if (!sets.Any(s => s.Contains(text))) continue;
            masked ??= (int[])weights().Clone();
            masked[i] = 0;
        }
        return masked;
    }

    /// <summary>앞에서 뽑힌 후보와 막히지 않은 카드(비중 0 제외). 뺄 것이 없거나 전부 막혔으면 null — 전부 막혔으면 그대로 뽑고 <see cref="Hit"/>가 줄을 다시 뽑게 한다.</summary>
    public IReadOnlyList<AlternativeGroup>? Narrow(IReadOnlyList<AlternativeGroup> groups)
    {
        if (_options.Count == 0) return null;
        var viable = groups.Where(g => g.Weight > 0).ToList();
        var allowed = viable.Where(g => !Blocks(g)).ToList();
        return allowed.Count == viable.Count || allowed.Count == 0 ? null : allowed;
    }

    private bool Blocks(AlternativeGroup card) =>
        _optionsOfCard.TryGetValue(CardOf(card), out var blocked) && _options.Any(blocked.Contains);

    private string CardOf(AlternativeGroup card)
    {
        if (!_cardText.TryGetValue(card, out var text)) _cardText[card] = text = PairText.Card(card);
        return text;
    }

    private string OptionOf(string candidate)
    {
        if (!_optionText.TryGetValue(candidate, out var text)) _optionText[candidate] = text = PairText.Option(candidate);
        return text;
    }

    private static void Link(Dictionary<string, HashSet<string>> map, string from, string to)
    {
        if (!map.TryGetValue(from, out var set)) map[from] = set = new HashSet<string>(StringComparer.Ordinal);
        set.Add(to);
    }
}
