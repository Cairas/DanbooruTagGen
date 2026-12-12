namespace DanbooruTagGen.Core.Characters;

/// <summary>새 인물 만들기에서 켜고 끈 값들. 앱을 껐다 켜도 남게 파일에 둔다. 여성과 남성은 따로 기억한다.</summary>
public sealed class MixChoices
{
    /// <summary>마지막에 고른 성별.</summary>
    public bool Male { get; set; }
    /// <summary>"female/HairStyle"처럼 성별과 종류.</summary>
    public Dictionary<string, KindChoice> Kinds { get; set; } = new();

    public static string Key(PersonSex sex, TraitKind kind) => $"{(sex == PersonSex.Male ? "male" : "female")}/{kind}";

    public KindChoice Of(PersonSex sex, TraitKind kind) => Kinds?.GetValueOrDefault(Key(sex, kind)) ?? new KindChoice();
}

/// <summary>종류 하나에서 처음과 달라진 것만 적는다 — 나중에 목록에 값이 늘어도 새 값은 처음 상태로 나온다.</summary>
public sealed class KindChoice
{
    /// <summary>처음과 다르게 켜거나 끈 값(영어).</summary>
    public Dictionary<string, bool> Changed { get; set; } = new();
    /// <summary>사용자가 더한 값과 켜졌는지.</summary>
    public Dictionary<string, bool> Added { get; set; } = new();
    /// <summary>다 꺼서 뺀 종류. 나중에 값이 늘어도 뺀 채로 둔다.</summary>
    public bool AllOff { get; set; }
    /// <summary>붙일 사람의 몫. 없으면 처음 값.</summary>
    public double? Share { get; set; }

    public static KindChoice From(TraitKind kind, IReadOnlyList<MixValue> known, IReadOnlyList<(MixValue Value, bool On)> values, double share)
    {
        var lists = known.ToHashSet();
        var choice = new KindChoice { AllOff = MixValues.MixedByDefault(kind) && values.All(v => !v.On), Share = share == MixValues.DefaultShare(kind) ? null : share };
        foreach (var (value, on) in values)
            if (!lists.Contains(value)) choice.Added[value.En] = on;
            else if (on != MixValues.OnByDefault(kind, value)) choice.Changed[value.En] = on;
        return choice;
    }

    /// <summary>목록의 값과 더한 값을 켜진 상태와 함께.</summary>
    public IReadOnlyList<(MixValue Value, bool On, bool Added)> Apply(TraitKind kind, IReadOnlyList<MixValue> known)
    {
        var all = known.Select(v => (v, !AllOff && (Changed?.TryGetValue(v.En, out bool on) == true ? on : MixValues.OnByDefault(kind, v)), false)).ToList();
        foreach (var (text, on) in MixValues.CanAdd(kind) ? Added ?? new() : new())
            if (text.Trim().Length > 0 && known.All(k => k.En != text)) all.Add((new MixValue(text, text), on, true));
        return all;
    }

    public bool IsDefault => Changed.Count == 0 && Added.Count == 0 && Share is null && !AllOff;
}
