using DanbooruTagGen.Core.Characters;

namespace DanbooruTagGen.Tests.Characters;

public class PersonMixerTests
{
    private static IReadOnlyList<MixKind> Defaults(PersonSex sex = PersonSex.Female) =>
        MixValues.Kinds.Where(MixValues.MixedByDefault).Select(k => new MixKind(k, MixValues.For(k, sex))).ToList();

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
    public void Defaults_AreUnique_AndPassTheGuard()
    {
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
    public void Theme_ProposesFixedValues()
    {
        var hints = ThemeHints.Find("차가운 인상의 은발 마녀");
        Assert.Equal([(TraitKind.HairColor, "silver hair"), (TraitKind.Look, "a cold, composed look")], hints.Select(h => (h.Kind, h.Value.En)));
        Assert.Equal("마녀", ThemeHints.Rest("차가운 인상의 은발 마녀", hints));
        Assert.Equal("여기사", ThemeHints.Rest("여기사", ThemeHints.Find("여기사")));
        Assert.Equal("궁수", ThemeHints.Rest("금발벽안 궁수", ThemeHints.Find("금발벽안 궁수")).Replace("벽안", "").Trim());
        Assert.Equal("엘프 궁수", ThemeHints.Rest("엘프 궁수", ThemeHints.Find("엘프 궁수")));
        Assert.Empty(ThemeHints.Find("여기사"));
    }
}
