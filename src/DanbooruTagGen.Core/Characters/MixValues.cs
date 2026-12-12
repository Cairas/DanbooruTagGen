namespace DanbooruTagGen.Core.Characters;

/// <summary>새 인물을 만들 때 섞을 값의 기본 목록. 창에서 골라 줄이거나 직접 더할 수 있다. 머리 모양처럼 성별에 따라 다른 것은 목록을 따로 둔다.</summary>
public static partial class MixValues
{
    /// <summary>창에 보이는 차례.</summary>
    public static readonly IReadOnlyList<TraitKind> Kinds =
    [
        TraitKind.Age, TraitKind.Ethnicity, TraitKind.Skin, TraitKind.HairColor, TraitKind.HairLength, TraitKind.HairStyle, TraitKind.EyeColor, TraitKind.EyeShape,
        TraitKind.Face, TraitKind.Look, TraitKind.Body, TraitKind.Species, TraitKind.Outfit, TraitKind.Accessory,
    ];

    /// <summary>처음에 섞는 종류. 나머지는 꺼져 있다.</summary>
    public static bool MixedByDefault(TraitKind kind) =>
        kind is not (TraitKind.Skin or TraitKind.Face or TraitKind.Species or TraitKind.Outfit or TraitKind.Accessory);

    /// <summary>처음에 켜져 있나. 튀는 값까지 다 켜면 튀는 인물만 나온다.</summary>
    public static bool OnByDefault(TraitKind kind, MixValue value) => MixedByDefault(kind) && !value.Rare;

    /// <summary>목록에 없는 값을 더할 수 있나. 나이대는 목록(모두 성인)에서만 고른다.</summary>
    public static bool CanAdd(TraitKind kind) => kind != TraitKind.Age;

    /// <summary>모두에게 붙으면 이상한 종류 — 몇 명에게만 붙일지 고른다.</summary>
    public static bool CanSkip(TraitKind kind) => kind is TraitKind.Face or TraitKind.Species or TraitKind.Accessory;

    /// <summary>처음의 몫. 표식과 장신구는 절반에게만.</summary>
    public static double DefaultShare(TraitKind kind) => kind is TraitKind.Face or TraitKind.Accessory ? 0.5 : 1;

    private static readonly Dictionary<(TraitKind Kind, bool Male), IReadOnlyList<MixValue>> Lists = Build();

    public static IReadOnlyList<MixValue> For(TraitKind kind, PersonSex sex) => Lists.GetValueOrDefault((kind, sex == PersonSex.Male), []);

    private static Dictionary<(TraitKind, bool), IReadOnlyList<MixValue>> Build()
    {
        var lists = new Dictionary<(TraitKind, bool), IReadOnlyList<MixValue>>();
        Both(TraitKind.Age, Age);
        Both(TraitKind.Ethnicity, Ethnicity);
        Both(TraitKind.Skin, Skin);
        Both(TraitKind.HairColor, HairColor);
        Both(TraitKind.HairLength, HairLength);
        Each(TraitKind.HairStyle, FemaleStyle, MaleStyle);
        Both(TraitKind.EyeColor, EyeColor);
        Each(TraitKind.EyeShape, EyeShape + FemaleEyeShape, EyeShape + MaleEyeShape);
        Each(TraitKind.Face, Face + FemaleFace, Face + MaleFace);
        Each(TraitKind.Look, Look + FemaleLook, Look + MaleLook);
        Each(TraitKind.Body, FemaleBody, MaleBody);
        Both(TraitKind.Species, Species);
        Each(TraitKind.Outfit, FemaleOutfit + Outfit, MaleOutfit + Outfit);
        Each(TraitKind.Accessory, Accessory + FemaleAccessory, Accessory + MaleAccessory);
        return lists;

        void Both(TraitKind kind, string text) => lists[(kind, false)] = lists[(kind, true)] = Parse(text);
        void Each(TraitKind kind, string female, string male) => (lists[(kind, false)], lists[(kind, true)]) = (Parse(female), Parse(male));
    }

    /// <summary>한 줄에 하나: <c>한국어 = 영어</c>. 앞의 <c>*</c>는 튀는 값, 뒤의 <c>@1-3</c>은 되는 머리 길이. 튀는 값은 뒤로 모은다.</summary>
    private static IReadOnlyList<MixValue> Parse(string text) =>
        text.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).Select(line =>
        {
            bool rare = line[0] == '*';
            var parts = line.TrimStart('*').Split(" = ");
            var en = parts[1].Split(" @");
            return en.Length == 1 ? new MixValue(parts[0], en[0], Rare: rare) : new MixValue(parts[0], en[0], en[1][0] - '0', en[1][2] - '0', rare);
        }).OrderBy(v => v.Rare).ToList();
}
