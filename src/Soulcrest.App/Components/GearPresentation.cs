using Soulcrest.Core.Combat;
using Soulcrest.Core.Network;

namespace Soulcrest.App.Components;

public static class GearPresentation
{
    public static string Piece(byte slot) => slot switch
    {
        1 => "weapon", 2 => "guard", 3 => "helm", 4 => "pauldrons", 5 => "top", 6 => "legs",
        7 => "gloves", 8 => "shoes", 10 => "necklace", 11 => "earrings1", 12 => "earrings2",
        13 => "ring1", 14 => "ring2", 19 => "cloak", _ => $"slot-{slot}"
    };

    // Equipment-only aliases. These display values are not inputs to combat score formulas.
    // Every bindable stat needs the exact English pool name here: targets are compared by name,
    // and the localized catalog fallback would never match them in the German interface.
    // 3 is the only primary stat left for jewellery beside the panel-confirmed 1 and 5.
    public static string Stat(ushort id) => id switch
    {
        1 => "Might", 2 => "Dexterity", 3 => "Intelligence", 4 => "Constitution", 5 => "Precision", 6 => "Willpower",
        38 => "Critical Attack", 41 => "Critical Damage Defense", 44 => "Critical Damage Boost",
        47 => "Critical Damage Tolerance", 70 => "Damage Tolerance", 74 => "Weapon Damage Tolerance",
        98 => "Back Attack", 99 => "Back Defense", 587 => "Front Attack", 588 => "Front Defense",
        194 => "Natural HP Regen", 200 => "Natural MP Regen", 298 => "Flight Power",
        445 => "Endurance", 449 => "Endurance Penetration", 317 => "Attack", 318 or 104 => "Accuracy", 128 => "Critical Hit",
        307 => "Defense", 205 => "Move Speed", 235 => "Incoming Heal", 425 => "Attack increase",
        426 => "Defense increase", 133 => "Critical Hit Resist", 116 or 312 => "Evasion",
        193 => "HP", 199 => "MP", 28 => "Damage Boost", 32 => "Weapon Damage Boost",
        282 => "Combat Speed", 146 => "Multi-hit Chance", 158 => "Status Effect Chance",
        159 => "Status Effect Resist", 255 => "Block", 443 => "Double Chance", 442 => "Perfect Chance", 444 => "Restoration",
        446 => "Perfect Resist", 447 => "Double Resist", 147 => "Multi-hit Resist",
        7 => "Justice [Nezekan]", 8 => "Freedom [Vaizel]", 9 => "Illusion [Kaisinel]",
        10 => "Life [Yustiel]", 11 => "Time [Siel]", 13 => "Destruction [Zikel]",
        14 => "Death [Triniel]", 15 => "Wisdom [Lumiel]", 16 => "Destiny [Marchutan]", 17 => "Space [Israphel]",
        _ => NativeStatDisplayBindings.Stats.TryGetValue(id, out var key)
            ? CombatScoreCalculatorPresentation.StatName(key) : $"Stat #{id}"
    };

    // Numeric stone amounts are only shown for confirmed item/stat/grade combinations.
    public static string StoneValue(CharacterMagicstone stone) => (stone.ItemId, stone.StatType, stone.Grade) switch
    {
        (531360003, 128, 2) => "+9",
        (531360003, 193, 3) => "+130",
        _ => $"◆{stone.Grade}"
    };

    public sealed record Roll(string Name, string Value, int Skill = 0, bool Extra = false)
    {
        public string Target => Skill > 0 ? Skill.ToString() : Name;
    }

    private static bool IsPercent(ushort id) => id is 28 or 32 or 44 or 47 or 70 or 74 or 146 or 147 or 158 or 159
        or 205 or 235 or 282 or 425 or 426 or 442 or 443 or 444 or 445 or 446 or 447 or 448 or 449 or 590;

    /// <summary>The same units as the Stat Overview: basis points for rates, hundredths for flight power.</summary>
    public static string StatValue(CharacterStatValue stat) => IsPercent(stat.StatType) ? $"{stat.Value / 100m:0.#}%"
        : stat.StatType == 298 ? $"{stat.Value / 100m:0}" : stat.Value.ToString();

    /// <summary>Anonymous stat IDs of current rolls that still lack a name.</summary>
    public static string UnknownStats(IEnumerable<CharacterEquipmentDetail> details) => string.Join(",", details
        .SelectMany(detail => detail.SubStats.Concat(detail.SoulAdditionalSubStats)).Select(stat => stat.StatType).Distinct().Order()
        .Where(id => Stat(id) == $"Stat #{id}"));

    /// <summary>Worn pieces without a bundled name, usually from a newer game update.</summary>
    public static int UnidentifiedItems(IEnumerable<CharacterEquipmentItem> items) => items.Count(item =>
        item.Detail.EquipSlot is > 0 and < 41 && SkillGear.Identify(item.ItemId) is null
        && !Services.MonsterLootItemCatalog.Default.IsGear(item.ItemId));

    public static IEnumerable<Roll> Rolls(CharacterEquipmentDetail detail)
    {
        static Roll Attribute(CharacterStatValue stat, bool extra = false) =>
            new(Stat(stat.StatType), StatValue(stat), Extra: extra);
        static Roll Skill(CharacterSkillBonus bonus, bool extra = false) =>
            new(CombatScoreCalculatorPresentation.SkillName(bonus.SkillId), $"Lv. +{bonus.Level}", bonus.SkillId, extra);
        foreach (var stat in detail.SubStats) yield return Attribute(stat);
        foreach (var skill in detail.SubSkills) yield return Skill(skill);
        foreach (var stat in detail.SoulAdditionalSubStats) yield return Attribute(stat, true);
        foreach (var skill in detail.SoulAdditionalSubSkills) yield return Skill(skill, true);
    }

    public sealed record Line(string Target, Roll? Current, bool Matched, decimal? Chance)
    {
        public bool Missing => !Matched && Target is not ("" or "-");
        public bool Retained => !Matched && !Missing && Current != null;
        public string Status => Matched ? "done" : Missing ? "pending" : Retained ? "retained" : "";
        public string Marker => Matched ? "✓" : Missing ? "↻" : Retained ? "◆" : "";
    }

    public static Line[] Compare(string type, string[] targets, CharacterEquipmentItem? item, int skillCount)
    {
        var actual = item == null ? [] : Rolls(item.Detail).ToArray();
        var available = Enumerable.Range(0, actual.Length).ToList();
        var result = new Line[targets.Length];
        // Reserve exact hits across the whole item, then allocate replacements before
        // letting free slots keep the remaining rolls. Prefer the original slot.
        for (int i = 0; i < targets.Length; i++)
        {
            int index = available.FirstOrDefault(j => actual[j].Target == targets[i], -1);
            if (index < 0) continue;
            result[i] = new(targets[i], actual[index], true, null);
            available.Remove(index);
        }
        foreach (int i in Enumerable.Range(0, targets.Length).Where(i => result[i] == null)
                     .OrderBy(i => targets[i] is "" or "-"))
        {
            int index = available.Contains(i) ? i : available.FirstOrDefault(-1);
            var current = index < 0 ? null : actual[index];
            available.Remove(index);
            var chance = targets[i] is "" or "-" ? null : SkillGear.Chance(type, targets[i],
                actual.Where((_, j) => j != index).Select(x => x.Target), skillCount);
            result[i] = new(targets[i], current, false, chance);
        }
        return result;
    }

    public static string Percent(decimal? chance) => chance.HasValue ? $"{chance:0.000}%" : "—";
}
