using Soulcrest.Core.Combat;
using Soulcrest.Core.Network;
using Xunit;

namespace Soulcrest.Core.Tests;

public sealed class CharacterStatBreakdownTests
{
    [Fact]
    public void TheCurvesOfAStatAreTheOnesWithALevelThatRaisesIt()
    {
        var catalog = CombatEffectCatalog.Default;
        foreach (var stat in catalog.PrimaryStatCurves.SelectMany(curve => curve.Values).SelectMany(level => level.Effects).Select(effect => effect.StatId).Append("Unknown").Distinct())
            Assert.Equal(catalog.PrimaryStatCurves.Where(curve => curve.Values.Any(level => level.Effects.Any(effect => effect.StatId == stat))), catalog.CurvesRaising(stat));
    }

    [Fact]
    public void AttackListsBasePartsAndAddsAttributePercentagesOnce()
    {
        var parts = Breakdown("Attack", new() { [317] = 2000, [31] = 700, [33] = 500, [19] = 400, [425] = 2170, [1] = 92, [13] = 111 })!;

        Assert.Equal([("WeaponFixingDamage", 2000m), ("WeaponDamage", 350m), ("WeaponMinDamage", 250m), ("FixingDamage", 400m)],
            parts.Flat.Select(part => (part.StatId, part.Amount)));
        Assert.Equal(3000, parts.Base);
        Assert.Equal([("Might", 9.2m, 276m), ("Destruction", 11.1m, 333m), (null, 1.4m, 42m)],
            parts.Increases.Select(part => (part.AttributeId, part.Percent, part.Amount)));
        Assert.Equal(21.7m, parts.TotalPercent);
        Assert.Equal(3651, parts.Total);
        Assert.Equal(parts.Total, parts.Base + parts.Increases.Sum(part => part.Amount));
    }

    [Fact]
    public void AnUnknownAttributeStaysInTheRemainderAndIsNeverShownAsZero()
    {
        var parts = Breakdown("Attack", new() { [317] = 1000, [31] = 0, [33] = 0, [19] = 0, [425] = 500, [1] = 20 })!;

        Assert.Equal(["Might", null], parts.Increases.Select(part => part.AttributeId));
        Assert.Equal(3, parts.Increases[1].Percent);
    }

    [Fact]
    public void PercentValuesNameOnlyTheirAttributeShare()
    {
        var parts = Breakdown("CombatSpeed", new() { [282] = 4969, [11] = 76 })!;

        Assert.True(parts.IsPercentValue); Assert.Empty(parts.Flat);
        Assert.Equal([("Time", 7.6m), (null, 42.09m)], parts.Increases.Select(part => (part.AttributeId, part.Percent)));
        Assert.Equal(49.69m, parts.Total);
    }

    [Fact]
    public void KnownSourcesReplaceTheRemainderAndEveryLineStillAddsUp()
    {
        CharacterStatSource[] known = [new(CharacterStatSourceKind.Daevanion, 71, 1), new(CharacterStatSourceKind.Gear, 1, 0.4m), new(CharacterStatSourceKind.Gear, 2, 2)];
        var parts = Breakdown("Attack", new() { [317] = 2000, [31] = 0, [33] = 0, [19] = 0, [425] = 1500, [1] = 92 }, (stat, native) =>
            // The flat inputs are asked as well; only the ratio has sources here.
            (stat, native) == ("DamageRatio", (ushort)425) ? known : [])!;

        Assert.Equal([("Might", null, 9.2m), (null, CharacterStatSourceKind.Gear, 2.4m), (null, CharacterStatSourceKind.Daevanion, 1m), (null, null, 2.4m)],
            parts.Increases.Select(part => (part.AttributeId, part.Kind, part.Percent)));
        Assert.Equal([2, 1], parts.Increases[1].Sources.Select(source => source.Id));
        Assert.Equal(parts.Total, parts.Base + parts.Increases.Sum(part => part.Amount));
    }

    [Fact]
    public void GearCountsRollsStarsAndStonesOfExactlyTheAskedStat()
    {
        // Gloves with 15 enchant levels: the first star gives 0.5 % HP, the second one another 0.5 %.
        var gloves = Item(210530053, 17, [new(425, 140), new(426, 300)], [new(511351003, 28, 2)]);

        Assert.Equal(1, GearStats.Default.Of(gloves, "MaxHPRatio", 196));
        Assert.Equal(1.4m, GearStats.Default.Of(gloves, "DamageRatio", 425));
        Assert.Equal(0.3m, GearStats.Default.Of(gloves, "AmplifyAllDamage", 28));
        Assert.Equal(0, GearStats.Default.Of(Item(210530053, 15, [], []), "MaxHPRatio", 196));
        Assert.Equal(0, GearStats.Default.Of(Item(210530053, 99, [], []), "MaxHPRatio", 196));
    }

    [Fact]
    public void EnhancementLevelsMatchTheItemWindowsOfTheGame()
    {
        // Own item windows, 2026-12-29: Splendent Ebony Dragon Lord Mace +15 with five stars, Ancient Spirit Helm at +17, +18, +20 and its first star.
        const int mace = 110730105, helm = 210320011;
        int At(int item, int level, string stat) => GearStats.Default.Fixed(item, level)![stat];
        Assert.Equal((15, 5), GearStats.Default.Steps(mace));
        Assert.Equal((20, 5), GearStats.Default.Steps(helm));
        Assert.Equal((368, 473), (At(mace, 0, "WeaponMinDamage"), At(mace, 0, "WeaponDamage")));
        Assert.Equal((174, 174), (At(mace, 15, "WeaponMinDamage") - 368, At(mace, 15, "WeaponDamage") - 473));
        Assert.Equal((73, 500), (At(mace, 20, "WeaponFixingDamage"), At(mace, 20, "AmplifyAllDamage")));
        Assert.Equal((100, 50, 50), (At(mace, 0, "WeaponAccuracy"), At(mace, 0, "Critical"), At(mace, 0, "Block")));
        foreach (var (level, defence, health) in new[] { (17, 1156, 714), (18, 1188, 740), (20, 1252, 792), (21, 1284, 824) })
            Assert.Equal((defence, health), (At(helm, level, "ArmorDefense"), At(helm, level, "HPMax")));
        Assert.Equal((0, 0, 50, 50), (At(helm, 20, "DecreaseDamage"), At(helm, 20, "MaxHPRatio"), At(helm, 21, "DecreaseDamage"), At(helm, 21, "MaxHPRatio")));
        Assert.Null(GearStats.Default.Steps(1)); Assert.Null(GearStats.Default.Fixed(mace, 21)); Assert.Null(GearStats.Default.Fixed(mace, -1));
    }

    private static CharacterEquipmentItem Item(int id, byte level, CharacterStatValue[] rolls, CharacterMagicstone[] stones) => new(id,
        new(level, 0, 0, 0, 0, 100, false, 7, [.. stones], 0, [], [], [.. rolls], [], [], [], [], [], 0));

    [Fact]
    public void ValuesOfTwoTransmittedStatsNameTheSourcesOfBothWithTheirSign()
    {
        // Own values of 2026-12-29: 82 Illusion lower the cooldown by 8.2 %, further 6.5 % come from bonuses.
        var parts = Breakdown("Cooldown", new() { [385] = -820, [215] = 650, [9] = 82 },
            (stat, _) => stat == "CoolTimeDecrease" ? [new(CharacterStatSourceKind.WornTitle, 1, 2.5m), new(CharacterStatSourceKind.Gear, 2, 3)] : [])!;

        Assert.Equal((true, true, -14.7m), (parts.IsSum, parts.IsPercentValue, parts.Total));
        Assert.Equal([("Illusion", null, -8.2m), (null, CharacterStatSourceKind.Gear, -3m), (null, CharacterStatSourceKind.WornTitle, -2.5m), (null, null, -1m)],
            parts.Increases.Select(part => (part.AttributeId, part.Kind, part.Percent)));
        Assert.Equal([("CoolTimeIncrease", -820m)], parts.Increases[0].Raw); Assert.Equal([("CoolTimeDecrease", 300m)], parts.Increases[1].Raw);
    }

    [Fact]
    public void PlainPointsAndFlatPartsNameTheirSourcesInShownUnits()
    {
        Func<string, ushort, IEnumerable<CharacterStatSource>> one = (stat, _) => stat is "PvPAddDamage" or "SPMax" or "FixingDamage" ? [new(CharacterStatSourceKind.OwnedTitle, 5, 19)] : [];
        var points = Breakdown("PvPAddDamage", new() { [58] = 34 }, one)!;
        Assert.False(points.IsPercentValue); Assert.Equal([19m, 15m], points.Increases.Select(part => part.Amount));
        // Stamina is transmitted in hundredths.
        var stamina = Breakdown("SPMax", new() { [242] = 147500 }, one)!;
        Assert.Equal((1475m, 1456m), (stamina.Total, stamina.Increases[^1].Amount)); Assert.Equal(1900m, stamina.Increases[0].Raw[0].Raw);
        var attack = Breakdown("Attack", new() { [317] = 2000, [31] = 700, [33] = 500, [19] = 400, [425] = 0 }, one)!;
        Assert.Equal([19m, 381m], attack.Flat[^1].Origins.Select(part => part.Amount)); Assert.Empty(attack.Flat[0].Origins);
        // A status effect adds the general value to its own one.
        Assert.Equal(27.4m, Breakdown("StunAccuracy", new() { [158] = 2740, [148] = 0 }, (stat, _) => stat == "AbnormalAccuracy" ? [new(CharacterStatSourceKind.Gear, 1, 19.9m)] : [])!.Total);
    }

    [Fact]
    public void IncompleteOrUnexplainableRowsHaveNoBreakdown()
    {
        Assert.Null(Breakdown("Attack", new() { [317] = 1000, [425] = 500, [1] = 20 }));
        Assert.Null(Breakdown("PvPAddDamage", new() { [58] = 34 }));
        Assert.Null(Breakdown("Might", new() { [1] = 20 }));
    }

    private static CharacterStatBreakdown? Breakdown(string id, Dictionary<ushort, int> values,
        Func<string, ushort, IEnumerable<CharacterStatSource>>? sources = null)
    {
        var rows = CharacterDisplayStatProjection.Project(new()
        {
            ClientBuild = CharacterDisplayStatProjection.QualifiedClientBuild, ClassId = "Cleric", Generation = 7,
            NativeStats = new(values, CombatKnowledgeStatus.Partial, true, 7, DateTimeOffset.UnixEpoch, "own-stat-update")
        }).Rows.ToDictionary(row => row.Id, StringComparer.Ordinal);
        return CharacterStatBreakdown.Create(rows[id], rows, CombatEffectCatalog.Default, sources);
    }
}
