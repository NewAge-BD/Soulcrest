using Soulcrest.App.Components;
using Soulcrest.App.Services;
using Soulcrest.Core.Combat;
using Soulcrest.Core.Network;
using Xunit;

namespace Soulcrest.App.Tests;

[Collection("Settings file")]
public sealed class GearPresentationStatTests
{
    private static readonly ushort[] KnownIds = Enumerable.Range(0, 1024).Select(id => (ushort)id)
        .Where(id => !GearPresentation.Stat(id).StartsWith("Stat #", StringComparison.Ordinal)).ToArray();

    [Theory]
    [InlineData("en")]
    [InlineData("de")]
    public void EveryBindableStatHasAnIdWhoseNameMatchesItsTargetInBothLanguages(string language)
    {
        var before = UiText.Language;
        try
        {
            UiText.Language = language;
            var names = KnownIds.Select(GearPresentation.Stat).ToHashSet();
            var bindable = SkillGear.Items.SelectMany(item => item.Attributes).Distinct().ToArray();
            Assert.NotEmpty(bindable);
            Assert.Empty(bindable.Except(names));
        }
        finally { UiText.Language = before; }
    }

    [Fact]
    public void EveryBindableStatFeedsAQualifiedStatOverviewRow()
    {
        var bindable = SkillGear.Items.SelectMany(item => item.Attributes).ToHashSet();
        var inputs = CharacterDisplayStatProjection.Rules
            .Where(rule => rule.Qualification != CharacterDisplayStatQualification.Unknown)
            .SelectMany(rule => rule.FlatInputs.Select(input => input.NativeId).Append(rule.IncreaseBasisPointsInput ?? 0)).ToHashSet();
        Assert.All(KnownIds.Where(id => bindable.Contains(GearPresentation.Stat(id))), id => Assert.Contains(id, inputs));
    }

    [Theory]
    [InlineData(200, 27, "Natural MP Regen", "27")]
    [InlineData(194, 35, "Natural HP Regen", "35")]
    [InlineData(312, 18, "Evasion", "18")]
    [InlineData(3, 11, "Intelligence", "11")]
    [InlineData(5, 10, "Precision", "10")]
    [InlineData(298, 25399, "Flight Power", "254")]
    [InlineData(41, 256, "Critical Damage Defense", "256")]
    public void ObservedSoulbindsShowTheirNameAndUnit(int id, int value, string name, string text)
    {
        Assert.Equal(name, GearPresentation.Stat((ushort)id));
        Assert.Equal(text, GearPresentation.StatValue(new((ushort)id, value)));
    }

    [Fact]
    public void RatesArePercentagesAndUnknownIdsStayVisible()
    {
        Assert.Equal($"{10.8m}%", GearPresentation.StatValue(new(44, 1080)));
        Assert.Equal("Stat #999", GearPresentation.Stat(999));
        var detail = new CharacterEquipmentDetail(0, 0, 0, 0, 0, 1, false, 1, [], 0, [], [], [new(999, 1), new(200, 2)],
            [], [], [], [new(999, 3)], [], 0);
        Assert.Equal("999", GearPresentation.UnknownStats([detail]));
    }
}
