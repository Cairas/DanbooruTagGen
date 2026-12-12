using DanbooruTagGen.Core.Characters;

namespace DanbooruTagGen.Tests.Characters;

public class PersonMixerTests
{
    private static IReadOnlyList<MixKind> Defaults(PersonSex sex = PersonSex.Female) =>
        MixValues.Kinds.Where(MixValues.MixedByDefault).Select(k => new MixKind(k, MixValues.For(k, sex).Where(v => !v.Rare).ToList())).ToList();

    private static MixKind Kind(TraitKind kind, params string[] values) => new(kind, values.Select(v => new MixValue(v, v)).ToList());

    [Theory]
    [InlineData(PersonSex.Female)]
    [InlineData(PersonSex.Male)]
    public void Hundred_AllDiffer_AndSpreadEvenly(PersonSex sex)
    {
        var kinds = Defaults(sex);
        var people = PersonMixer.Mix(kinds, 100, new Random(1));
        Assert.Equal(100, people.Count);
        var mixed = kinds.Select(k => k.Kind).ToList();
        for (int i = 0; i < people.Count; i++)
            for (int j = 0; j < i; j++) Assert.True(people[i].DifferenceFrom(people[j], mixed) >= 3);
        foreach (var k in kinds.Where(k => k.Kind is not (TraitKind.HairLength or TraitKind.HairStyle)))
        {
            var counts = k.Values.Select(v => people.Count(p => p.Values[k.Kind] == v)).ToList();
            Assert.True(counts.Max() - counts.Min() <= 3, $"{k.Kind}: {string.Join(',', counts)}");
        }
        Assert.DoesNotContain(people, p => p.Values[TraitKind.HairLength].En == "very short hair" && p.Values[TraitKind.HairStyle].En.Contains("braid"));
    }

    [Fact]
    public void TooFewCombinations_AreReported_NotRepeated()
    {
        var two = new[] { Kind(TraitKind.HairColor, "a", "b"), Kind(TraitKind.EyeColor, "c", "d", "e") };
        Assert.Equal(6, PersonMixer.MostPossible(two));
        Assert.Equal(6, PersonMixer.Mix(two, 30, new Random(1)).Count);

        var three = new[] { Kind(TraitKind.HairColor, "a", "b"), Kind(TraitKind.EyeColor, "c", "d", "e"), Kind(TraitKind.Body, "f", "g", "h") };
        Assert.Equal(2, PersonMixer.MostPossible(three));   // 셋이 다 달라야 한다

        var fixedOnly = new[] { Kind(TraitKind.HairColor, "a") };
        Assert.Equal(1, PersonMixer.MostPossible(fixedOnly));
        Assert.Single(PersonMixer.Mix(fixedOnly, 5, new Random(1)));
    }

    [Fact]
    public void Remix_DiffersFromTheOthers()
    {
        var kinds = Defaults();
        var people = PersonMixer.Mix(kinds, 10, new Random(2));
        var again = Assert.Single(PersonMixer.Mix(kinds, 1, new Random(3), people));
        Assert.All(people, p => Assert.True(again.DifferenceFrom(p, kinds.Select(k => k.Kind).ToList()) >= 3));
    }

    [Fact]
    public void Defaults_AreUnique_AndMany()
    {
        Assert.All(new[] { PersonSex.Female, PersonSex.Male }, sex => Assert.True(MixValues.Kinds.Sum(k => MixValues.For(k, sex).Count) > 600));
        Assert.DoesNotContain(MixValues.For(TraitKind.HairStyle, PersonSex.Male), v => v.En.Contains("twin braids"));
        Assert.DoesNotContain(MixValues.For(TraitKind.Outfit, PersonSex.Male), v => v.En.Contains("dress") && !v.En.Contains("dress shirt"));
        Assert.DoesNotContain(MixValues.For(TraitKind.Face, PersonSex.Female), v => v.En.Contains("beard"));
        foreach (var sex in new[] { PersonSex.Female, PersonSex.Male })
            foreach (var kind in MixValues.Kinds)
            {
                var values = MixValues.For(kind, sex);
                Assert.True(values.Count >= 5, kind.ToString());
                Assert.Equal(values.Count, values.Select(v => v.En).Distinct().Count());
                Assert.Equal(values.Count, values.Select(v => v.Ko).Distinct().Count());
            }
    }

    [Fact]
    public void Share_LeavesSomePeopleWithout()
    {
        var kinds = Defaults().Append(new MixKind(TraitKind.Accessory, MixValues.For(TraitKind.Accessory, PersonSex.Female), 0.5)).ToList();
        int with = PersonMixer.Mix(kinds, 100, new Random(4)).Count(p => p.Values.ContainsKey(TraitKind.Accessory));
        Assert.InRange(with, 30, 70);
    }

    [Fact]
    public void Commas_AreDifferentRoles_WithTheirOwnTraits()
    {
        var plans = ThemeHints.Plans("은발 여기사, 마녀, 엘프 궁수");
        Assert.Equal(["여기사", "마녀", "엘프 궁수"], plans.Select(p => p.Role));
        Assert.Equal(["silver hair"], plans[0].Hints.Select(h => h.Value.En));
        Assert.Empty(plans[1].Hints);
        Assert.Equal([TraitKind.Species], plans[2].Hints.Select(h => h.Kind));

        var shared = ThemeHints.Plans("은발, 여기사, 금발 마녀");   // 특징만 적은 조각은 모두에게, 역할에 적은 것이 먼저
        Assert.Equal(["여기사", "마녀"], shared.Select(p => p.Role));
        Assert.Equal(["silver hair", "golden blonde hair"], shared.Select(p => Assert.Single(p.Hints).Value.En));

        Assert.Equal([""], ThemeHints.Plans("").Select(p => p.Role));
        Assert.Equal("", Assert.Single(ThemeHints.Plans(" , ")).Role);
        Assert.Equal("silver hair", Assert.Single(Assert.Single(ThemeHints.Plans("은발")).Hints).Value.En);
    }

    [Fact]
    public void Choices_AreKept_AndNewValuesStartAtTheirDefault()
    {
        const TraitKind kind = TraitKind.HairStyle;
        var all = MixValues.For(kind, PersonSex.Female);
        var old = all.Skip(3).ToList();   // 나중에 세 가지가 늘었다
        var rare = old.First(v => v.Rare);
        var mine = new MixValue("달 모양 머리", "달 모양 머리");
        var saved = KindChoice.From(kind, old, old.Select(v => (v, v == rare || (!v.Rare && v != old[0]))).Append((mine, false)).ToList(), 1);
        Assert.Equal(2, saved.Changed.Count);

        var choices = new MixChoices { Kinds = { [MixChoices.Key(PersonSex.Female, kind)] = saved } };
        var json = System.Text.Json.JsonSerializer.Serialize(choices, DanbooruTagGen.Core.Persistence.JsonStore.Options);
        var back = System.Text.Json.JsonSerializer.Deserialize<MixChoices>(json, DanbooruTagGen.Core.Persistence.JsonStore.Options)!;
        var got = back.Of(PersonSex.Female, kind).Apply(kind, all);
        Assert.Equal(all.Count + 1, got.Count);
        Assert.All(got, g => Assert.Equal(g.Value == rare || (!g.Value.Rare && g.Value != old[0] && g.Value != mine), g.On));
        Assert.True(got[^1].Added);
        // 남성 쪽은 그대로
        Assert.All(back.Of(PersonSex.Male, kind).Apply(kind, MixValues.For(kind, PersonSex.Male)), g => Assert.Equal(!g.Value.Rare, g.On));
        // 뺀 종류는 값이 늘어도 뺀 채
        var off = KindChoice.From(kind, old, old.Select(v => (v, false)).ToList(), 1);
        Assert.DoesNotContain(off.Apply(kind, all), g => g.On);
        Assert.True(KindChoice.From(TraitKind.Face, MixValues.For(TraitKind.Face, PersonSex.Male), MixValues.For(TraitKind.Face, PersonSex.Male).Select(v => (v, false)).ToList(), 0.5).IsDefault);
        Assert.DoesNotContain(new MixChoices { Kinds = null! }.Of(PersonSex.Male, TraitKind.Skin).Apply(TraitKind.Skin, MixValues.For(TraitKind.Skin, PersonSex.Male)), g => g.On);
    }

    [Fact]
    public void Theme_ProposesFixedValues()
    {
        var hints = ThemeHints.Find("차가운 인상의 은발 마녀");
        Assert.Equal([(TraitKind.HairColor, "silver hair"), (TraitKind.Look, "a cold, composed look")], hints.Select(h => (h.Kind, h.Value.En)));
        Assert.Equal("마녀", ThemeHints.Rest("차가운 인상의 은발 마녀", hints));
        Assert.Equal("여기사", ThemeHints.Rest("여기사", ThemeHints.Find("여기사")));
        Assert.Equal("궁수", ThemeHints.Rest("금발벽안 궁수", ThemeHints.Find("금발벽안 궁수")).Replace("벽안", "").Trim());
        Assert.Equal("엘프 궁수", ThemeHints.Rest("엘프 궁수", ThemeHints.Find("엘프 궁수")));
        Assert.Empty(ThemeHints.Find("여기사"));
        var aged = Assert.Single(ThemeHints.Plans("30대 초반 여기사"));
        Assert.Equal(("여기사", "thirties"), (aged.Role, Assert.Single(aged.Hints).Value.En));
        Assert.Equal(["late twenties", "mid-twenties", "forties"], ThemeHints.Plans("20대 후반의 마녀, 20대 기사, 중년 마법사").Select(p => Assert.Single(p.Hints).Value.En));
        Assert.Empty(ThemeHints.Find("10대 마녀"));
    }
}
