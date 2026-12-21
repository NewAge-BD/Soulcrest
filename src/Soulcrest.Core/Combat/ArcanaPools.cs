namespace Soulcrest.Core.Combat;

public enum ArcanaCard { Chalice, Parchment, Compass, Bell, Mirror, Scale }

public static class ArcanaPools
{
    // 2026-12-19: https://aion2.fyi/guides/arcana (skill rolls), matched to local skill IDs.
    // Brawler rolls checked against AION2 Hub items 810240001, 810340002, 810440001 and 810530001.
    // https://raidrelay.com/aion-2-arcana-guide confirms Scale and Chalice cover all groups.
    private static readonly (string Class, ArcanaCard Card, int[] Skills)[] Groups =
    [
        ("Gladiator", ArcanaCard.Parchment, [11020000, 11190000, 11170000, 11200000, 11300000, 11100000]),
        ("Gladiator", ArcanaCard.Compass, [11010000, 11290000, 11360000, 11050000, 11280000, 11260000]),
        ("Gladiator", ArcanaCard.Bell, [11710000, 11730000, 11750000, 11770000, 11790000]),
        ("Gladiator", ArcanaCard.Mirror, [11720000, 11740000, 11760000, 11780000, 11800000]),
        ("Cleric", ArcanaCard.Parchment, [17010000, 17080000, 17070000, 17350000, 17120000, 17060000]),
        ("Cleric", ArcanaCard.Compass, [17040000, 17150000, 17090000, 17100000, 17370000, 17240000]),
        ("Cleric", ArcanaCard.Bell, [17710000, 17730000, 17750000, 17770000, 17790000]),
        ("Cleric", ArcanaCard.Mirror, [17720000, 17740000, 17760000, 17800000, 17780000]),
        ("Sorcerer", ArcanaCard.Parchment, [15210000, 15040000, 15050000, 15220000, 15310000, 15060000]),
        ("Sorcerer", ArcanaCard.Compass, [15090000, 15280000, 15150000, 15110000, 15010000, 15240000]),
        ("Sorcerer", ArcanaCard.Bell, [15710000, 15730000, 15750000, 15770000, 15790000]),
        ("Sorcerer", ArcanaCard.Mirror, [15720000, 15740000, 15760000, 15780000, 15800000]),
        ("Templar", ArcanaCard.Parchment, [12010000, 12130000, 12300000, 12240000, 12270000, 12090000]),
        ("Templar", ArcanaCard.Compass, [12040000, 12100000, 12430000, 12350000, 12340000, 12260000]),
        ("Templar", ArcanaCard.Bell, [12710000, 12730000, 12750000, 12770000, 12780000]),
        ("Templar", ArcanaCard.Mirror, [12720000, 12740000, 12760000, 12790000, 12800000]),
        ("Assassin", ArcanaCard.Parchment, [13010000, 13070000, 13350000, 13210000, 13220000, 13130000]),
        ("Assassin", ArcanaCard.Compass, [13060000, 13100000, 13360000, 13050000, 13340000, 13260000]),
        ("Assassin", ArcanaCard.Bell, [13710000, 13730000, 13750000, 13770000, 13790000]),
        ("Assassin", ArcanaCard.Mirror, [13720000, 13740000, 13760000, 13780000, 13800000]),
        ("Ranger", ArcanaCard.Parchment, [14020000, 14130000, 14050000, 14080000, 14170000, 14340000]),
        ("Ranger", ArcanaCard.Compass, [14010000, 14090000, 14070000, 14110000, 14330000, 14260000]),
        ("Ranger", ArcanaCard.Bell, [14710000, 14730000, 14750000, 14770000, 14790000]),
        ("Ranger", ArcanaCard.Mirror, [14720000, 14740000, 14760000, 14780000, 14800000]),
        ("Elementalist", ArcanaCard.Parchment, [16010000, 16100000, 16140000, 16130000, 16330000, 16300000]),
        ("Elementalist", ArcanaCard.Compass, [16040000, 16110000, 16070000, 16120000, 16340000, 16200000]),
        ("Elementalist", ArcanaCard.Bell, [16710000, 16730000, 16750000, 16770000, 16780000]),
        ("Elementalist", ArcanaCard.Mirror, [16720000, 16740000, 16760000, 16800000, 16790000]),
        ("Chanter", ArcanaCard.Parchment, [18010000, 18090000, 18080000, 18150000, 18100000, 18290000]),
        ("Chanter", ArcanaCard.Compass, [18040000, 18060000, 18210000, 18120000, 18300000, 18200000]),
        ("Chanter", ArcanaCard.Bell, [18710000, 18730000, 18750000, 18770000, 18790000]),
        ("Chanter", ArcanaCard.Mirror, [18720000, 18740000, 18760000, 18780000, 18800000]),
        ("Fighter", ArcanaCard.Parchment, [19010000, 19130000, 19420000, 19170000, 19200000, 19160000]),
        ("Fighter", ArcanaCard.Compass, [19040000, 19070000, 19250000, 19090000, 19230000, 19450000]),
        ("Fighter", ArcanaCard.Bell, [19730000, 19720000, 19750000, 19780000, 19790000]),
        ("Fighter", ArcanaCard.Mirror, [19710000, 19740000, 19760000, 19770000, 19800000]),
    ];

    public static IReadOnlyDictionary<int, ArcanaCard> ForClass(string classId) =>
        Groups.Where(group => group.Class == classId)
            .SelectMany(group => group.Skills.Select(id => (id, group.Card)))
            .ToDictionary(pair => pair.id, pair => pair.Card);
}
