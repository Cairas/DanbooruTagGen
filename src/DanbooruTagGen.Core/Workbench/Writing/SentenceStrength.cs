using System.Globalization;
using System.Text.RegularExpressions;
using DanbooruTagGen.Core.Generation;
using DanbooruTagGen.Core.Workbench.Reading;

namespace DanbooruTagGen.Core.Workbench.Writing;

/// <summary>문장의 세기(강조 가중치 <c>(문장:1.5)</c>)를 읽고 바꾼다. 자주도(<c>N::</c>)와는 다른 값이다 — 자주도는
/// 랜덤 풀에서 얼마나 자주 뽑히나, 세기는 뽑힌 문장이 그림에 얼마나 세게 먹히나.
/// 조절 대상은 원문 하나에 문장이 딱 하나인 것(동반 태그·자주도 접두는 그대로 둔다). 태그, 범위 가중치(<c>1.2~1.5</c>),
/// 문장이 여럿인 묶음은 건드리지 않는다.</summary>
public static partial class SentenceStrength
{
    public const double Min = 0.5;
    public const double Max = 2.0;
    private const double Tenth = 0.1;

    /// <summary>문장 만들기 창의 고르기 목록.</summary>
    public static IReadOnlyList<double> Choices { get; } = new[] { 1.0, 1.2, 1.3, 1.5, 1.7 };

    /// <summary>자리마다 기본 세기: 장면 1.7, 변주 축·전제 1.3, 장면 넓히기는 원래 카드의 세기.</summary>
    public static double DefaultFor(WriterTarget target) => target switch
    {
        // 장면 넓히기: 형제 카드는 원래 카드 첫 문장의 세기를 따른다
        SpreadCard spread => spread.Card.Tags.Where(BundleTags.IsSentence).Select(Of).FirstOrDefault() ?? SentenceAssembler.SceneWeight,
        WriteToCard or WriteToNewCard => SentenceAssembler.SceneWeight,
        _ => SentenceInsert.AxisWeight,
    };

    public static string Format(double weight) => weight.ToString("0.##", CultureInfo.InvariantCulture);

    /// <summary>조절할 수 있는 문장의 세기(괄호 없는 문장은 1). 조절할 수 없으면 null.</summary>
    public static double? Of(string raw) => Find(raw)?.Weight;

    /// <summary>세기만 <paramref name="weight"/>로 바꾼 원문. 1이어도 괄호를 남긴다 — 괄호가 없으면 문장 속 쉼표에서
    /// 태그로 쪼개질 수 있다. 조절할 수 없으면 null.</summary>
    public static string? With(string raw, double weight)
    {
        if (Find(raw) is not { } at) return null;
        var piece = $"({at.Text}:{Format(weight)})";
        return raw[..at.Start] + piece + raw[(at.Start + at.Length)..];
    }

    /// <summary>세기를 조절할 수 있는 문장 하나의 본문(괄호 · 세기 · 자주도를 뺀 것). 그런 문장이 아니면 null.</summary>
    public static string? TextOf(string raw) => Find(raw)?.Text;

    /// <summary>문장 본문만 <paramref name="text"/>로 바꾼 원문 — 세기 · 자주도 · 함께 든 태그는 그대로. 본문이 비거나 조절할 수 없으면 null.
    /// <paramref name="text"/>는 부르는 쪽이 다듬어 넘긴다(괄호 · 쌍점이 없게).</summary>
    public static string? WithText(string raw, string text)
    {
        if (string.IsNullOrWhiteSpace(text) || Find(raw) is not { } at) return null;
        var piece = $"({text.Trim()}:{Format(at.Weight)})";
        return raw[..at.Start] + piece + raw[(at.Start + at.Length)..];
    }

    /// <summary>0.1씩 올리거나(<paramref name="direction"/> &gt; 0) 내린다. <see cref="Min"/>~<see cref="Max"/> 밖으로는
    /// 안 나간다(끝에서는 같은 원문). 조절할 수 없으면 null.</summary>
    public static string? Step(string raw, int direction)
    {
        if (Of(raw) is not { } now) return null;
        var next = Math.Clamp(Math.Round(now + Math.Sign(direction) * Tenth, 2), Min, Max);
        return With(raw, next);
    }

    /// <summary>원문 안에서 세기를 바꿀 문장 조각: 자리(원문 기준), 길이, 가중치를 뺀 본문, 세기.</summary>
    private readonly record struct Spot(int Start, int Length, string Text, double Weight);

    /// <summary>강조 문법을 여는 괄호: 낱말 시작에서 열리고 <c>\(</c>가 아닌 것.</summary>
    [GeneratedRegex(@"(?:^|[\s,(\[{|])\(")]
    private static partial Regex OpensEmphasis();

    private static Spot? Find(string raw)
    {
        raw ??= "";
        var pick = TagKey.ParsePickWeight(raw);
        int offset = pick.Explicit ? raw.Length - pick.Body.Length : 0;
        var body = pick.Explicit ? pick.Body : raw;
        if (body.Contains(TagKey.ImpliesPrefix, StringComparison.OrdinalIgnoreCase)) return null;

        var bare = body.Trim();
        if (!OpensEmphasis().IsMatch(bare))
        {
            // 이름의 괄호(makima \(chainsaw man\), …)는 강조가 아니다. 짝이 안 맞으면(이모티콘) 감쌀 수 없다.
            if (bare.Count(c => c == '(') != bare.Count(c => c == ')')) return null;
            return BundleTags.IsSentence(bare) && TagKey.Split(bare).Count == 1 ? new Spot(offset + body.IndexOf(bare, StringComparison.Ordinal), bare.Length, bare, 1.0) : null;
        }

        var sentences = TagKey.SplitList(body).Where(BundleTags.IsSentence).ToList();
        if (sentences.Count != 1 || Wrapped(sentences[0]) is not { } inner) return null;
        int start = body.IndexOf(sentences[0], StringComparison.Ordinal);
        return start < 0 ? null : new Spot(offset + start, sentences[0].Length, inner.Text, inner.Weight);
    }

    /// <summary>조각 전체가 <c>(본문:숫자)</c> 한 겹이면 본문과 숫자.</summary>
    internal static (string Text, double Weight)? Wrapped(string piece)
    {
        if (piece.Length < 3 || piece[0] != '(' || piece[^1] != ')') return null;
        int depth = 0;
        for (int i = 0; i < piece.Length - 1; i++)
        {
            if (piece[i] == '(') depth++;
            else if (piece[i] == ')' && --depth == 0) return null;   // 첫 괄호가 끝 전에 닫힌다 — 한 겹이 아니다
        }
        var inner = piece[1..^1];
        int colon = inner.LastIndexOf(':');
        if (colon <= 0) return null;
        if (!double.TryParse(inner[(colon + 1)..].Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out var weight) || !double.IsFinite(weight)) return null;
        return (inner[..colon], weight);
    }
}
