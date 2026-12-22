using System.Globalization;
using Soulcrest.Core.Combat;
using Xunit;

namespace Soulcrest.Core.Tests;

public sealed class CharacterDisplayNamedComponentRulesTests
{
    private static readonly DateTimeOffset At = new(2026, 12, 22, 12, 0, 0, TimeSpan.Zero);

    [Fact]
    public void StatusEffectRowsShowTheGeneralValueWhenTheGameSendsNoSingleValue()
    {
        var display = Project(new() { [158] = 100, [159] = 5190 });
        var chances = display.Rows.Where(row => row.Id.EndsWith("Accuracy", StringComparison.Ordinal) && row.Inputs.Any(input => input.NativeId == 158)).ToArray();
        var resists = display.Rows.Where(row => row.Inputs.Any(input => input.NativeId == 159)).ToArray();
        // Sixteen single effects and the general row, exactly like the recorded panel.
        Assert.Equal(17, chances.Length); Assert.All(chances, row => Assert.Equal(1m, row.Value));
        Assert.Equal(17, resists.Length); Assert.All(resists, row => Assert.Equal(51.9m, row.Value));
        Assert.Equal(new ushort[] { 148 }, Row(display, "StunAccuracy").Inputs.Where(input => input.IsOmittedZero).Select(input => input.NativeId));
        Assert.Equal(3.5m, Row(Project(new() { [158] = 100, [148] = 250 }), "StunAccuracy").Value);
    }

    [Theory]
    [InlineData("PvPBlock", 569, 25, "25")]
    [InlineData("AmplifyFire", 177, 2500, "25")]
    [InlineData("AddDamageWater", 164, 12, "12")]
    [InlineData("ResistEarth", 185, 150, "1.5")]
    [InlineData("WindDamageDefense", 172, 7, "7")]
    [InlineData("SprintSpeed", 241, 500, "5")]
    [InlineData("AmplifyAggro", 236, 1000, "10")]
    [InlineData("HealCostMpRate", 516, 120, "1.2")]
    [InlineData("TransBlockPierce", 423, 9, "9")]
    public void NamedComponentsReadExactlyTheirOwnNumber(string id, ushort nativeId, int raw, string expected)
    {
        var row = Row(Project(new() { [nativeId] = raw }), id);
        Assert.Equal(decimal.Parse(expected, CultureInfo.InvariantCulture), row.Value);
        Assert.Equal(nativeId, Assert.Single(row.Inputs).NativeId);
        Assert.False(row.Inputs[0].IsOmittedZero);
    }

    [Fact]
    public void AMissingStatIsZeroOnlyAfterACompleteCurrentOwnList()
    {
        Assert.Equal(0, Row(Project([]), "IntellectDamage").Value);
        Assert.Equal(0, Row(Project([]), "Intelligence").Value);
        Assert.Empty(Row(Project([]), "IntellectDamage").MissingInputIds);

        var input = Input([]);
        var partial = CharacterDisplayStatProjection.Project(input with { NativeStats = input.NativeStats! with { Status = CombatKnowledgeStatus.Partial } });
        Assert.Null(Row(partial, "IntellectDamage").Value); Assert.Equal("MissingInputs", Row(partial, "IntellectDamage").Reason);
        var undeclared = CharacterDisplayStatProjection.Project(input with { NativeStats = input.NativeStats with { OmitsZeroKeys = false } });
        Assert.Null(Row(undeclared, "IntellectDamage").Value);
        var stale = CharacterDisplayStatProjection.Project(input with { NativeStats = input.NativeStats with { IsFresh = false } });
        Assert.All(stale.Rows, row => Assert.Null(row.Value));
    }

    [Fact]
    public void HpAndMpNeverBecomeZeroButAMissingIncreaseCountsAsZero()
    {
        Assert.Null(Row(Project([]), "HPMax").Value); Assert.Null(Row(Project([]), "MPMax").Value);
        Assert.Equal(1200, Row(Project(new() { [193] = 1200 }), "HPMax").Value);
    }

    [Fact]
    public void EveryNativeNumberFeedsOneStatExceptTheGeneralStatusValues()
    {
        var own = CharacterDisplayStatProjection.Rules.Where(rule => CharacterDisplayNamedComponentRules.OutputIds.Contains(rule.OutputId)).ToArray();
        Assert.Equal(56, own.Length);
        var numbers = own.SelectMany(rule => rule.FlatInputs).Select(term => term.NativeId).Where(id => id is not (158 or 159)).ToArray();
        Assert.Equal(numbers.Length, numbers.Distinct().Count());
        var others = CharacterDisplayStatProjection.Rules.Except(own).SelectMany(rule => rule.FlatInputs).Select(term => term.NativeId);
        Assert.Empty(numbers.Intersect(others));
        Assert.All(own, rule => Assert.Null(rule.RequiredClassId));
    }

    private static CharacterDisplayStats Project(Dictionary<ushort, int> values) => CharacterDisplayStatProjection.Project(Input(values));
    private static CharacterDisplayStatsInput Input(Dictionary<ushort, int> values) => new()
    {
        ClientBuild = CharacterDisplayStatProjection.QualifiedClientBuild, ClassId = "Cleric", Generation = 1,
        NativeStats = new(values, CombatKnowledgeStatus.Complete, true, 1, At, "own-full-stat-list") { OmitsZeroKeys = true }
    };
    private static CharacterDisplayStatRow Row(CharacterDisplayStats display, string id) => Assert.Single(display.Rows, row => row.Id == id);
}
