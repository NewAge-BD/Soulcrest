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
        // Attack 4406.4 with the usual weapon bonus of a third of the minimum: a point of gear attack counts whole, a flat one 0.96 and weapon attack half.
        Assert.Equal(Change(("WeaponFixingDamage", 96)), Change(("FixingDamage", 100)), 6);
        Assert.Equal(Change(("WeaponFixingDamage", 10)), Change(("WeaponDamage", 20)), 6);
        Assert.Equal(Change(("WeaponFixingDamage", 50)), Change(("WeaponMinDamage", 60)), 6);
        // Once the weapon is known, its own bonus counts instead and a point of minimum attack only its half.
        var known = new Dictionary<string, decimal>(Character) { [CombatScoreFormula.WeaponBonus] = 200 };
        double Known(string stat, decimal amount) => Formula.Difference(known, new Dictionary<string, decimal>(known) { [stat] = known.GetValueOrDefault(stat) + amount }).Value;
        Assert.Equal(0, Formula.Difference(Character, known).Value, 6);
        Assert.Equal(Known("WeaponFixingDamage", 10), Known("WeaponMinDamage", 20), 6);
        Assert.Equal(Known("WeaponFixingDamage", 10), Known(CombatScoreFormula.WeaponBonus, 10), 6);
        var alone = Change(("CombatSpeed", 100)) + Change(("FixingDamage", 100));
        Assert.True(Change(("CombatSpeed", 100), ("FixingDamage", 100)) > alone);
        Assert.InRange(Change(("CombatSpeed", 100)), 4406.4 * 0.094, 4406.4 * 0.0985);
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
        // Own title test of 2026-12-29 and the preset and wing tests of 2027-01-01; before them the weight was too low.
        Assert.InRange(Change(("PvEAmplifyDamage", 100)) / Change(("AmplifyAllDamage", 100)), 0.95, 1.3);
    }

    /// <summary>
    /// Own Genus Insight preset swaps of 2027-01-01, there and back to the exact score. Before them the formula promised +397 for preset 2,
    /// because PvE accuracy, PvE boost and PvE attack counted too little and PvE resistance too much.
    /// </summary>
    [Fact]
    public void OwnGenusPresetSwapsKeepTheirSignAndSize()
    {
        var worn = new Dictionary<string, decimal>
        {
            ["Accuracy"] = 589, ["AccuracyRatio"] = 770, ["AdditionalHitRate"] = 2496, ["AmplifyAllDamage"] = 3234, ["AmplifyCriticalDamage"] = 1694,
            ["AmplifyWeaponDamage"] = 3576, ["ArmorDefense"] = 12693, ["BackAttackCriticalResist"] = 76, ["BackAttackDamage"] = 23,
            ["BossNpcAmplifyDamage"] = 400, ["BossNpcDecreaseDamage"] = 800, ["BossNpcDefense"] = 750, ["CombatSpeed"] = 5207, ["Critical"] = 925,
            ["CriticalRatio"] = 1370, ["CriticalResist"] = 383, ["CriticalResistRatio"] = 370, ["DamageRatio"] = 2680, ["DecreaseBackAttack"] = 300,
            ["DecreaseDamage"] = 1584, ["Defense"] = 2690, ["DefensePierce"] = 1600, ["DefenseRatio"] = 669, ["Evasion"] = 189, ["EvasionRatio"] = 750,
            ["FeralCriticalResist"] = 8, ["FixingDamage"] = 464, ["FrontAttackDefense"] = 197, ["HPMax"] = 19909, ["HardHit"] = 2017, ["HpHealRate"] = 10437,
            ["IgnoreIronWall"] = 920, ["IronWall"] = 1169, ["MPMax"] = 3759, ["MaxHPRatio"] = 2641, ["MaxMPRatio"] = 580, ["NatureBlock"] = 16,
            ["NatureEvasion"] = 8, ["Perfect"] = 560, ["PvEAccuracy"] = 463, ["PvEAddDamage"] = 215, ["PvEAmplifyDamage"] = 3074, ["PvEDamageDefense"] = 648,
            ["PvEDecreaseDamage"] = 1550, ["WeaponAccuracy"] = 309, ["WeaponDamage"] = 758, ["WeaponFixingDamage"] = 2555, ["WeaponMinDamage"] = 574, [CombatScoreFormula.WeaponBonus] = 228.5m
        };
        double Swap(params (string Stat, decimal Amount)[] changes)
        {
            var after = new Dictionary<string, decimal>(worn);
            foreach (var (stat, amount) in changes) after[stat] = after.GetValueOrDefault(stat) + amount;
            return Formula.Difference(worn, after).Value;
        }
        // Measured -2022.
        Assert.InRange(Swap(("Accuracy", 136), ("AdditionalHitResistRate", 117), ("AmplifyAllDamage", 532), ("BackAttackCriticalResist", -36), ("BackAttackDamage", 9),
            ("BossNpcDefense", 113), ("Critical", 85), ("CriticalResist", -33), ("DecreaseDamage", -234), ("Defense", 27), ("DefensePierce", 157), ("Evasion", 22),
            ("FeralBlock", 20), ("FeralCriticalResist", -8), ("FixingDamage", 59), ("FrontAttackDefense", -107), ("HPMax", -77), ("HardHit", -230),
            ("HpHealRate", -23), ("IgnoreIronWall", 18), ("IntellectDefense", 53), ("IronWall", -289), ("MPMax", 70), ("MaxHPRatio", -41), ("NatureAccuracy", 13),
            ("NatureBlock", -16), ("NatureEvasion", -8), ("PvEAccuracy", -118), ("PvEAddDamage", -64), ("PvEAmplifyDamage", -1224), ("PvEDamageDefense", -138),
            ("PvEDecreaseDamage", 660), ("TransBlock", 14), ("TransCriticalResist", 8), ("TransEvasion", 12), ("WeaponDamage", -69)), -2122, -1922);
        // Measured -8861.
        Assert.InRange(Swap(("Accuracy", 76), ("BackAttackCriticalResist", -14), ("Critical", -40), ("CriticalResist", -42), ("DecreaseDamage", -40), ("Evasion", 25),
            ("FeralBlock", 33), ("FeralCritical", 10), ("FeralCriticalResist", -8), ("FeralDefense", 222), ("FixingDamage", -15), ("FrontAttackDefense", -107),
            ("HPMax", -11), ("HardHit", -230), ("HpHealRate", -161), ("IntellectBlock", 18), ("IronWall", -289), ("MPMax", 85), ("MaxHPRatio", -501),
            ("NatureAccuracy", 19), ("NatureBlock", -16), ("NatureCriticalResist", 5), ("NatureEvasion", 2), ("PvEAccuracy", -144), ("PvEAddDamage", -73),
            ("PvEAmplifyDamage", -1224), ("PvEDamageDefense", -138), ("WeaponDamage", -56)), -8961, -8761);
    }

    /// <summary>Own wing swaps of 2027-01-01 on the same character, each against wings that only give 200 HP. Dramata Nest gives nothing but PvE values.</summary>
    [Fact]
    public void OwnWingSwapsStayCloseToTheirMeasurement()
    {
        var bare = new Dictionary<string, decimal>
        {
            ["WeaponFixingDamage"] = 2555, ["WeaponDamage"] = 758, ["WeaponMinDamage"] = 574, ["FixingDamage"] = 404, ["DamageRatio"] = 2680, [CombatScoreFormula.WeaponBonus] = 228.5m,
            ["AmplifyAllDamage"] = 3234, ["AmplifyWeaponDamage"] = 3576, ["AmplifyCriticalDamage"] = 1694, ["AdditionalHitRate"] = 2496, ["CombatSpeed"] = 5207,
            ["HardHit"] = 2017, ["Perfect"] = 560, ["PvEAmplifyDamage"] = 3074, ["BossNpcAmplifyDamage"] = 400, ["PvEAddDamage"] = 215, ["Accuracy"] = 554, ["WeaponAccuracy"] = 309,
            ["AccuracyRatio"] = 770, ["Critical"] = 925, ["CriticalRatio"] = 1370, ["HPMax"] = 20109, ["MaxHPRatio"] = 2641, ["MPMax"] = 3759, ["MaxMPRatio"] = 580
        };
        double Wing(params (string Stat, decimal Amount)[] gives)
        {
            var after = new Dictionary<string, decimal>(bare) { ["HPMax"] = bare["HPMax"] - 200 };
            foreach (var (stat, amount) in gives) after[stat] = after.GetValueOrDefault(stat) + amount;
            return Formula.Difference(bare, after).Value;
        }
        Assert.InRange(Wing(("PvEAddDamage", 95), ("PvEDamageDefense", 500), ("PvEAccuracy", 45), ("PvEAmplifyDamage", 350)), 3179, 3379); // 3279
        Assert.InRange(Wing(("Accuracy", 35), ("Critical", 35), ("BlockPierce", 60), ("HardHit", 300)), 2066, 2266); // 2166
        Assert.InRange(Wing(("HPMax", 500), ("MPMax", 250), ("DefensePierce", 500), ("Critical", 35)), 1309, 1509); // 1409
    }

    /// <summary>Own title swaps of 2027-01-01, each with one value against a title whose value does not count. Attack and defence as displayed then.</summary>
    [Fact]
    public void OwnSingleTitlesStayCloseToTheirMeasurement()
    {
        var bare = new Dictionary<string, decimal>
        {
            ["WeaponFixingDamage"] = 2555, ["WeaponDamage"] = 758, ["WeaponMinDamage"] = 574, ["FixingDamage"] = 430, ["DamageRatio"] = 2680, [CombatScoreFormula.WeaponBonus] = 228.5m,
            ["AmplifyAllDamage"] = 3234, ["AmplifyWeaponDamage"] = 3576, ["AmplifyCriticalDamage"] = 1694, ["AdditionalHitRate"] = 2496, ["CombatSpeed"] = 5207,
            ["HardHit"] = 2017, ["Perfect"] = 560, ["PvEAmplifyDamage"] = 2624, ["BossNpcAmplifyDamage"] = 400, ["PvEAddDamage"] = 215,
            ["ArmorDefense"] = 12693, ["Defense"] = 2370, ["DefenseRatio"] = 669
        };
        double Title(string stat, decimal amount) => Formula.Difference(bare, new Dictionary<string, decimal>(bare) { [stat] = bare.GetValueOrDefault(stat) + amount }).Value;
        foreach (var (stat, amount, measured) in new[]
        {
            ("PvEAddDamage", 24m, 426), ("PvEAccuracy", 36m, 216), ("PvEAmplifyDamage", 230m, 773), ("FixingDamage", 19m, 555), ("BossNpcAmplifyDamage", 270m, 423),
            ("BackAttackCritical", 48m, 144), ("BackAttackDamage", 29m, 145), ("BlockPierce", 38m, 152), ("AmplifyFrontAttack", 150m, 222),
            ("PvEDecreaseDamage", 290m, 558), ("PvEDamageDefense", 285m, 58), ("BossNpcDecreaseDamage", 270m, 258), ("DecreaseCriticalDamage", 190m, 180),
            ("MoveSpeed", 180m, 540), ("MPUseDecrease", 160m, 240)
        }) Assert.True(Math.Abs(Title(stat, amount) - measured) <= Math.Max(20, measured * 0.07), $"{stat}: {Title(stat, amount):0} instead of {measured}");
        // Own board nodes of the same day, taken and given back to the exact score.
        foreach (var (stat, amount, measured) in new[]
        {
            ("IronWall", 100m, 51), ("Restoration", 100m, 24), ("IgnoreIronWall", 100m, 15), ("BossNpcAddDamage", 3m, 25), ("PvEEvasion", 5m, 4), ("BossNpcDefense", 30m, 3)
        }) Assert.True(Math.Abs(Title(stat, amount) - measured) <= 4, $"{stat}: {Title(stat, amount):0} instead of {measured}");
    }

    /// <summary>
    /// Other weapons against the own one on four characters with mace, spellbook, orb and bow (2027-01-01), without the effects of their Arcana sets.
    /// Before the tier of the weapon was known the strongest missed by 13 % or the others by 8 %.
    /// </summary>
    [Fact]
    public void OwnWeaponSwapsStayCloseToTheirMeasurement()
    {
        Dictionary<string, decimal> own = [];
        void Own(params (string Stat, decimal Amount)[] stats) => own = stats.ToDictionary(stat => stat.Stat, stat => stat.Amount);
        void Swap(int measured, params (string Stat, decimal Amount)[] changes)
        {
            var after = new Dictionary<string, decimal>(own);
            foreach (var (stat, amount) in changes) after[stat] = after.GetValueOrDefault(stat) + amount;
            Assert.InRange(Formula.Difference(own, after).Value, measured * 1.02, measured * 0.98);
        }
        Own(("Accuracy", 792), ("AccuracyRatio", 770), ("AdditionalHitRate", 2496), ("AmplifyAllDamage", 3969), ("AmplifyCriticalDamage", 1694), ("AmplifyWeaponDamage", 3576),
            ("ArmorDefense", 12693), ("Block", 260), ("BlockRatio", 750), ("BossNpcAmplifyDamage", 400), ("CombatSpeed", 5207), ("CoolTimeDecrease", 1050),
            ("CoolTimeIncrease", -820), ("Critical", 1025), ("CriticalRatio", 1370), ("CriticalResist", 349), ("CriticalResistRatio", 370), ("DamageRatio", 2680),
            ("Defense", 2710), ("DefenseRatio", 669), ("Evasion", 189), ("EvasionRatio", 750), ("FPMax", 970000), ("FixingDamage", 562),
            ("HPMax", 20915), ("HardHit", 1787), ("MPMax", 3769), ("MPUseIncrease", -1610), ("MaxHPRatio", 3024), ("MaxMPRatio", 580),
            ("Perfect", 826), ("PvEAddDamage", 142), ("PvEAmplifyDamage", 2229), ("SPMax", 147800), ("WeaponAccuracy", 309), ("WeaponDamage", 709),
            ("WeaponFixingDamage", 2555), ("WeaponMinDamage", 574), (CombatScoreFormula.WeaponBonus, 228.5m));
        Swap(-40519, ("AdditionalHitRate", -964), ("AmplifyAllDamage", -500), ("AmplifyWeaponDamage", -964), ("CombatSpeed", -1298), ("Critical", -17), ("CriticalResist", -7),
            ("DamageRatio", -320), ("HpHealRate", -2980), ("MPMax", 57), ("WeaponAccuracy", -98), ("WeaponDamage", -629), ("WeaponFixingDamage", -129),
            ("WeaponMinDamage", -528), (CombatScoreFormula.WeaponBonus, -202m));
        Swap(-33079, ("AdditionalHitRate", -964), ("AmplifyAllDamage", -35), ("AmplifyWeaponDamage", -964), ("CombatSpeed", -1298), ("Critical", -17), ("CriticalResist", -7),
            ("DamageRatio", -170), ("HpHealRate", -2369), ("WeaponAccuracy", -98), ("WeaponDamage", -486), ("WeaponFixingDamage", -129), ("WeaponMinDamage", -416), (CombatScoreFormula.WeaponBonus, -140.3m));
        Swap(-35202, ("AccuracyRatio", 130), ("AdditionalHitRate", -964), ("AmplifyAllDamage", -500), ("AmplifyWeaponDamage", -964), ("CombatSpeed", -1298), ("Critical", -17),
            ("CriticalAddDamage", 60), ("CriticalRatio", 130), ("CriticalResist", -7), ("DamageRatio", -320), ("HPMax", 229), ("HpHealRate", -2441),
            ("WeaponAccuracy", -98), ("WeaponDamage", -496), ("WeaponFixingDamage", -129), ("WeaponMinDamage", -423), (CombatScoreFormula.WeaponBonus, -146.6m));
        Own(("Accuracy", 363), ("AccuracyRatio", 880), ("AdditionalHitRate", 650), ("AmplifyAllDamage", 2068), ("AmplifyCriticalDamage", 1406), ("AmplifyFrontAttack", 100),
            ("AmplifyWeaponDamage", 2073), ("ArmorDefense", 9876), ("ArmorEvasion", 30), ("Block", 192), ("BlockRatio", 730), ("BossNpcAmplifyDamage", 400),
            ("CombatSpeed", 4337), ("CoolTimeDecrease", 650), ("CoolTimeIncrease", -510), ("Critical", 950), ("CriticalRatio", 920), ("CriticalResist", 402),
            ("CriticalResistRatio", 370), ("DamageRatio", 1840), ("Defense", 1840), ("DefenseRatio", 510), ("Evasion", 158), ("EvasionRatio", 850),
            ("FPMax", 715399), ("FixingDamage", 381), ("HPMax", 16477), ("HardHit", 620), ("MPMax", 3037), ("MPUseIncrease", -390),
            ("MaxHPRatio", 1751), ("MaxMPRatio", 250), ("Perfect", 1285), ("PvEAddDamage", 155), ("PvEAmplifyDamage", 2774), ("SPMax", 147800),
            ("WeaponAccuracy", 193), ("WeaponDamage", 568), ("WeaponFixingDamage", 1739), ("WeaponMinDamage", 461), (CombatScoreFormula.WeaponBonus, 95m));
        Swap(-13443, ("AdditionalHitRate", 585), ("AmplifyAllDamage", -733), ("BackAttackDamage", 62), ("Block", -10), ("CombatSpeed", -1125), ("Critical", 44),
            ("CriticalResist", -10), ("DamageRatio", -290), ("HPMax", 250), ("WeaponDamage", -279), ("WeaponFixingDamage", -54), ("WeaponMinDamage", -263), (CombatScoreFormula.WeaponBonus, -41.1m));
        Swap(-16792, ("AmplifyAllDamage", -733), ("AmplifyWeaponDamage", 354), ("Block", -10), ("CombatSpeed", -1125), ("Critical", -7), ("CriticalResist", -10),
            ("DamageRatio", -290), ("WeaponAccuracy", 35), ("WeaponDamage", -394), ("WeaponFixingDamage", -54), ("WeaponMinDamage", -367), (CombatScoreFormula.WeaponBonus, -68.9m));
        Swap(-18410, ("AdditionalHitRate", 260), ("AmplifyAllDamage", -733), ("Block", -10), ("CombatSpeed", -1125), ("Critical", -7), ("CriticalResist", -10),
            ("DamageRatio", -290), ("WeaponDamage", -434), ("WeaponFixingDamage", -54), ("WeaponMinDamage", -402), (CombatScoreFormula.WeaponBonus, -79.5m));
        Own(("Accuracy", 252), ("AccuracyRatio", 950), ("AdditionalHitRate", 650), ("AmplifyAllDamage", 797), ("AmplifyCriticalDamage", 300), ("AmplifyWeaponDamage", 1000),
            ("ArmorDefense", 6011), ("ArmorEvasion", 48), ("Block", 188), ("BlockRatio", 870), ("CombatSpeed", 2478), ("CoolTimeDecrease", 650),
            ("CoolTimeIncrease", -70), ("Critical", 799), ("CriticalRatio", 810), ("CriticalResist", 317), ("CriticalResistRatio", 730), ("DamageRatio", 580),
            ("Defense", 1750), ("DefenseRatio", 410), ("Evasion", 188), ("EvasionRatio", 1190), ("FPMax", 590567), ("FixingDamage", 248),
            ("HPMax", 14695), ("HardHit", 621), ("MPMax", 3740), ("MPUseIncrease", -270), ("MaxHPRatio", 1121), ("MaxMPRatio", 150),
            ("Perfect", 910), ("PvEAddDamage", 85), ("PvEAmplifyDamage", 2074), ("SPMax", 147800), ("WeaponAccuracy", 177), ("WeaponDamage", 605),
            ("WeaponFixingDamage", 948), ("WeaponMinDamage", 307), (CombatScoreFormula.WeaponBonus, 114.2m));
        Swap(-6421, ("AdditionalHitRate", 520), ("Block", -13), ("CombatSpeed", -318), ("Critical", -9), ("CriticalAddDamage", -18), ("FrontAttackDamage", -74),
            ("MPMax", -23), ("WeaponDamage", -325), ("WeaponFixingDamage", -8), ("WeaponMinDamage", -201), (CombatScoreFormula.WeaponBonus, -61.4m));
        Swap(-9327, ("BackAttackDamage", 34), ("Block", -13), ("CombatSpeed", -988), ("Critical", -9), ("CriticalAddDamage", -73), ("FrontAttackDamage", -74),
            ("MPMax", -23), ("WeaponDamage", -424), ("WeaponFixingDamage", -8), ("WeaponMinDamage", -251), (CombatScoreFormula.WeaponBonus, -86.2m));
        Own(("Accuracy", 247), ("AccuracyRatio", 740), ("AdditionalHitRate", 650), ("AmplifyAllDamage", 300), ("AmplifyCriticalDamage", 300), ("AmplifyWeaponDamage", 1000),
            ("ArmorDefense", 7931), ("ArmorEvasion", 46), ("Block", 268), ("BlockRatio", 610), ("CombatSpeed", 1500), ("CoolTimeDecrease", 650),
            ("CoolTimeIncrease", -230), ("Critical", 820), ("CriticalRatio", 720), ("CriticalResist", 463), ("CriticalResistRatio", 370), ("DamageRatio", 570),
            ("Defense", 1880), ("DefenseRatio", 610), ("Evasion", 148), ("EvasionRatio", 810), ("FPMax", 610000), ("FixingDamage", 297),
            ("HPMax", 15593), ("HardHit", 482), ("MPMax", 3580), ("MPUseIncrease", -110), ("MaxHPRatio", 1161), ("MaxMPRatio", 150),
            ("Perfect", 1338), ("PvEAddDamage", 89), ("PvEAmplifyDamage", 2074), ("SPMax", 147800), ("WeaponAccuracy", 357), ("WeaponDamage", 354),
            ("WeaponFixingDamage", 1072), ("WeaponMinDamage", 236), (CombatScoreFormula.WeaponBonus, 78.1m));
        Swap(-3797, ("Block", -40), ("Critical", -16), ("CriticalResist", -12), ("DamageRatio", -40), ("MPMax", -57), ("WeaponDamage", -195),
            ("WeaponMinDamage", -165), (CombatScoreFormula.WeaponBonus, -48.2m));
        Swap(-2400, ("AmplifyWeaponDamage", 411), ("Block", -40), ("Critical", -16), ("CriticalResist", -12), ("DamageRatio", -150), ("HPMax", 164),
            ("MPMax", -57), ("WeaponDamage", -131), ("WeaponMinDamage", -113), (CombatScoreFormula.WeaponBonus, -27.8m));
    }

    /// <summary>PvE attack grows with the percentages like attack does; counted as a fixed value it missed the presets of weaker characters by 200 CP.</summary>
    [Fact]
    public void PvEAttackCountsAsAShareOfAttack()
    {
        var weak = new Dictionary<string, decimal> { ["WeaponFixingDamage"] = 1700 };
        var strong = new Dictionary<string, decimal>(weak) { ["AmplifyAllDamage"] = 3000, ["CombatSpeed"] = 5000 };
        double Gain(Dictionary<string, decimal> stats, string stat) => Formula.Difference(stats, new Dictionary<string, decimal>(stats) { [stat] = stats.GetValueOrDefault(stat) + 100 }).Value;
        Assert.True(Gain(strong, "PvEAddDamage") > Gain(weak, "PvEAddDamage") * 1.5);
        Assert.Equal(0.725, Gain(strong, "PvEAddDamage") / Gain(strong, "WeaponFixingDamage"), 3);
        Assert.Equal(0.725, Gain(weak, "PvEAddDamage") / Gain(weak, "WeaponFixingDamage"), 3);
    }

    /// <summary>309 own automatic rolls of 2027-01-01 on all Genus Insight boards: with these values at zero the error of the Natura rolls fell from 135 to 8 CP.</summary>
    [Fact]
    public void PointsAgainstOneFamilyCountNothing()
    {
        foreach (var family in new[] { "Intellect", "Feral", "Nature", "Trans" })
            foreach (var stat in new[] { "Damage", "Defense", "Accuracy", "Evasion", "Critical", "CriticalResist", "Block", "DecreaseDamage" })
            {
                Assert.True(Formula.Uses(family + stat), family + stat);
                Assert.Equal(0, Change((family + stat, 100)));
            }
    }

    [Fact]
    public void NoOtherwiseUsefulStatCostsScore()
    {
        foreach (var stat in new[] { "BackAttackCritical", "BackAttackDamage", "BossNpcAddDamage", "PvEAddDamage", "PvEAccuracy", "PvEDamageDefense", "DefensePierce", "Evasion", "Block", "FrontAttackCritical" })
            Assert.True(Change((stat, 100)) > 0, stat);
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
        // The damage boost against a family is not measured yet but must stay known.
        foreach (var stat in new[] { "AmplifyDamage" })
        {
            var cogni = Change(("Intellect" + stat, 100));
            Assert.True(Formula.Uses("Intellect" + stat) && cogni >= 0, stat);
            foreach (var family in new[] { "Feral", "Nature", "Trans" }) Assert.Equal(cogni, Change((family + stat, 100)), 6);
        }
        // Front attack boost is an estimate next to the measured back attack boost.
        Assert.InRange(Change(("AmplifyFrontAttack", 100)) / Change(("AmplifyBackAttack", 100)), 0.8, 1.2);
        Assert.True(Change(("DecreaseFrontAttack", 100)) > 0);
    }

    /// <summary>Own swaps on four characters: the unenchanted attack of every weapon type of a tier scores alike, 1.2 times the mean attack of a sword.</summary>
    [Theory]
    [InlineData(20003)]
    [InlineData(30003)]
    [InlineData(30016)]
    [InlineData(40003)]
    public void EveryWeaponTypeOfATierScoresAlike(int tier)
    {
        decimal Scored(int kind)
        {
            var start = GearStats.Default.Fixed(kind * 100000 + tier, 0)!;
            return (start["WeaponMinDamage"] + start["WeaponDamage"]) / 2m + WeaponScoreBonus.Of(kind * 100000 + tier)!.Value;
        }
        var sword = GearStats.Default.Fixed(1101 * 100000 + tier, 0)!;
        var expected = 1.2m * (sword["WeaponMinDamage"] + sword["WeaponDamage"]) / 2m;
        foreach (var kind in Enumerable.Range(1101, 9)) Assert.InRange(Scored(kind), expected * 0.99m, expected * 1.01m);
    }

    /// <summary>The first digits name the series of a weapon, the next two its type: weapons with the same values score alike in every series.</summary>
    [Fact]
    public void EverySeriesOfAWeaponTypeIsRated()
    {
        foreach (var type in Enumerable.Range(1, 9))
        {
            var (daeva, dragon) = (1000 * 100000 + type * 100000 + 30001, 1100 * 100000 + type * 100000 + 30017);
            Assert.Equal(GearStats.Default.Fixed(dragon, 0)!["WeaponMinDamage"], GearStats.Default.Fixed(daeva, 0)!["WeaponMinDamage"]);
            Assert.True(WeaponScoreBonus.Of(dragon) > 50);
            Assert.Equal(WeaponScoreBonus.Of(dragon), WeaponScoreBonus.Of(daeva));
            Assert.Equal(type, WeaponScoreBonus.Kind(1500 * 100000 + type * 100000 + 60002));
            Assert.True(WeaponScoreBonus.Of(1500 * 100000 + type * 100000 + 60002) > 0);
        }
        // A weapon of a type without a proven mean is unknown, a shield is no weapon.
        Assert.True(GearStats.Default.Fixed(118030001, 0)!.ContainsKey("WeaponMinDamage"));
        Assert.Null(WeaponScoreBonus.Of(118030001));
        Assert.Equal(0, WeaponScoreBonus.Of(115020011));
    }

    [Fact]
    public void OnlyKnownWeaponsHaveABonusAndTheCollectionRaisesIt()
    {
        Assert.Equal(210.25m, WeaponScoreBonus.Of(110720003));
        Assert.Equal(231.275m, WeaponScoreBonus.Of(110720003, 0.1m));
        Assert.Null(WeaponScoreBonus.Of(110799999));
        Assert.Equal(0, WeaponScoreBonus.Of(210720003));
        Assert.True(Formula.Uses(CombatScoreFormula.WeaponBonus));
    }
}
