using Soulcrest.Core.Combat;
using Xunit;

namespace Soulcrest.Core.Tests;

public sealed class CombatScoreFormulaTests
{
    private static readonly CombatScoreFormula Formula = CombatScoreFormula.Default;
    private static readonly Dictionary<string, decimal> Character = new()
    {
        ["WeaponFixingDamage"] = 2000, ["WeaponDamage"] = 1000, ["WeaponMinDamage"] = 600, ["FixingDamage"] = 700, ["DamageRatio"] = 2000,
        ["Defense"] = 9000, ["ArmorDefense"] = 5000, ["DefenseRatio"] = 1000, ["HPMax"] = 18000, ["MaxHPRatio"] = 2000, ["CombatSpeed"] = 4000
    };

    private static double Change(params (string Stat, decimal Amount)[] changes)
    {
        var after = new Dictionary<string, decimal>(Character);
        foreach (var (stat, amount) in changes) after[stat] = after.GetValueOrDefault(stat) + amount;
        return Formula.Difference(Character, after).Value;
    }

    [Fact]
    public void AttackAndItsPercentagesMultiplyEachOther()
    {
        // Attack 4200; half of a weapon bound counts, a flat point counts whole.
        Assert.Equal(Change(("FixingDamage", 10)), Change(("WeaponDamage", 20)), 6);
        Assert.Equal(Change(("FixingDamage", 10)), Change(("WeaponMinDamage", 20)), 6);
        var alone = Change(("CombatSpeed", 100)) + Change(("FixingDamage", 100));
        Assert.True(Change(("CombatSpeed", 100), ("FixingDamage", 100)) > alone);
        Assert.InRange(Change(("CombatSpeed", 100)), 4200 * 0.0995, 4200 * 0.1075);
    }

    [Fact]
    public void OwnMeasuredChangesStayWithinTheirRange()
    {
        Assert.InRange(Change(("CoolTimeDecrease", 150)), 445, 455);
        Assert.InRange(Change(("HpPotionRegen", 200)), 112, 127);
        Assert.InRange(Change(("AdditionalHitResistRate", 150)), 42, 48);
        // The reduction from an attribute arrives as a negative cooldown increase.
        Assert.Equal(Change(("CoolTimeDecrease", 150)), Change(("CoolTimeIncrease", -150)), 6);
    }

    [Fact]
    public void PvEDamageBoostCountsAboutLikeTheGeneralOne()
    {
        // Own title test of 2026-12-29; before it the weight was wrongly close to zero.
        Assert.InRange(Change(("PvEAmplifyDamage", 100)) / Change(("AmplifyAllDamage", 100)), 0.75, 1.1);
    }

    [Fact]
    public void UncertaintyGrowsWithTheChangeAndUnknownStatsHaveNoName()
    {
        var one = Formula.Difference(Character, new Dictionary<string, decimal>(Character) { ["HardHit"] = 100 });
        var two = Formula.Difference(Character, new Dictionary<string, decimal>(Character) { ["HardHit"] = 200 });
        Assert.True(one.Deviation > 0);
        Assert.Equal(2 * one.Deviation, two.Deviation, 6);
        Assert.Equal(0, Formula.Difference(Character, Character).Deviation);
        Assert.Equal("CombatSpeed", Formula.NameOf(282) ?? "missing");
        Assert.Null(Formula.NameOf(65000));
        Assert.False(Formula.Uses("SPRegen"));
    }

    [Fact]
    public void ValuesRatedZeroAreKnownAndGenusFamiliesCountAlike()
    {
        foreach (var (id, name) in new (ushort, string)[] { (58, "PvPAddDamage"), (76, "PvPDecreaseDamage"), (69, "SealStoneAddDamage"), (159, "AbnormalResistance"), (153, "StunResist"), (569, "PvPBlock") })
        {
            Assert.Equal(name, Formula.NameOf(id));
            Assert.Equal(new(0, 0), Formula.Difference(Character, new Dictionary<string, decimal>(Character) { [name] = 1000 }));
        }
        foreach (var stat in new[] { "Critical", "Accuracy", "Block", "AmplifyDamage", "DecreaseDamage" })
        {
            var cogni = Change(("Intellect" + stat, 100));
            Assert.True(cogni > 0, stat);
            foreach (var family in new[] { "Feral", "Nature", "Trans" }) Assert.Equal(cogni, Change((family + stat, 100)), 6);
        }
        // Front attack boost is an estimate next to the measured back attack boost.
        Assert.InRange(Change(("AmplifyFrontAttack", 100)) / Change(("AmplifyBackAttack", 100)), 0.8, 1.2);
        Assert.True(Change(("DecreaseFrontAttack", 100)) > 0);
    }
}
