using Soulcrest.Core.Network;

namespace Soulcrest.Core.Combat;

public enum ArcanaTargetState { Below, Exact, Above }

/// <summary>How much of the worn cards a plan keeps. Cards that were never observed are not counted.</summary>
public sealed record ArcanaMatch(int Cards, int Kept, int Lines, int LevelChanges);

/// <summary>One of the three Arcana sets. Occupied also counts cards whose values were not readable.</summary>
public sealed record ArcanaLoadout(int Occupied, Dictionary<ArcanaCard, ArcanaLine[]> Cards, Dictionary<ArcanaCard, string> Sets)
{
    public static bool Same(ArcanaLoadout a, ArcanaLoadout b) => a.Occupied == b.Occupied &&
        EquippedArcana.Same(a.Cards, b.Cards) && a.Sets.Count == b.Sets.Count && !a.Sets.Except(b.Sets).Any();
}

/// <summary>All three sets by number; Active is null while it is not proven which one is worn.</summary>
public sealed record ArcanaLoadouts(int? Active, Dictionary<int, ArcanaLoadout> Sets)
{
    public static bool Same(ArcanaLoadouts? a, ArcanaLoadouts? b) => ReferenceEquals(a, b) || a is not null && b is not null &&
        a.Active == b.Active && a.Sets.Count == b.Sets.Count &&
        a.Sets.All(p => b.Sets.TryGetValue(p.Key, out var other) && ArcanaLoadout.Same(p.Value, other));
}

/// <summary>
/// The worn cards of one character. Own captures show them in the equipped container on slots 41 to 46 in
/// <see cref="ArcanaCard"/> order; a skill level is its base line plus the enhancement line of the same skill.
/// </summary>
public static class EquippedArcana
{
    private const int FirstItem = 810100000;
    private const int FirstSlot = 41;

    /// <summary>A card with any unexpected value stays unknown instead of being guessed.</summary>
    public static Dictionary<ArcanaCard, ArcanaLine[]> Read(string? classId, IEnumerable<CharacterEquipmentItem> items)
    {
        var result = new Dictionary<ArcanaCard, ArcanaLine[]>();
        var pool = ArcanaPools.ForClass(classId ?? "");
        foreach (var group in items.Where(i => i.Detail.EquipSlot is >= FirstSlot and < FirstSlot + 6).GroupBy(i => i.Detail.EquipSlot))
        {
            var card = (ArcanaCard)(group.Key - FirstSlot);
            if (group.Count() != 1 || group.Single() is not { } item ||
                item.ItemId < FirstItem || (item.ItemId - FirstItem) / 100000 != (int)card) continue;
            var skills = item.Detail.SubSkills;
            var extra = item.Detail.AdditionalSubSkills;
            if (skills.IsDefaultOrEmpty || skills.Select(s => s.SkillId).Distinct().Count() != skills.Length ||
                !extra.IsDefaultOrEmpty && extra.Any(e => skills.All(s => s.SkillId != e.SkillId))) continue;
            var lines = skills.Select(s => new ArcanaLine(s.SkillId, (int)s.Level +
                (extra.IsDefaultOrEmpty ? 0 : extra.Where(e => e.SkillId == s.SkillId).Sum(e => (int)e.Level)))).ToArray();
            if (Valid(card, lines, pool)) result[card] = lines;
        }
        return result;
    }

    /// <summary>
    /// The set of each worn card. Item IDs are 810, card, grade 3 to 6, then the set number: the item names prove
    /// 1 and 2, the deity stats of own observations agree with 5 and 6. Any other number stays unknown.
    /// </summary>
    public static Dictionary<ArcanaCard, string> ReadSets(IEnumerable<CharacterEquipmentItem> items)
    {
        var result = new Dictionary<ArcanaCard, string>();
        foreach (var group in items.Where(i => i.Detail.EquipSlot is >= FirstSlot and < FirstSlot + 6).GroupBy(i => i.Detail.EquipSlot))
        {
            var card = (ArcanaCard)(group.Key - FirstSlot);
            if (group.Count() != 1) continue;
            int rest = group.Single().ItemId - FirstItem - (int)card * 100000;
            if (rest / 10000 is < 3 or > 6) continue;
            // Scale has no Vigor or Magic card.
            string? set = (rest % 10000) switch
            {
                1 when card != ArcanaCard.Scale => "vigor",
                2 when card != ArcanaCard.Scale => "magic",
                5 => "punishment", 6 => "protection", 7 => "indomitability",
                _ => null
            };
            if (set != null) result[card] = set;
        }
        return result;
    }

    /// <summary>The set is active only if its cards are exactly the worn ones.</summary>
    public static ArcanaLoadouts ReadLoadouts(string? classId, CharacterArcanaPresets presets, CharacterEquipmentState equipment)
    {
        var worn = equipment.Items.Where(i => i.Detail.EquipSlot is >= FirstSlot and < FirstSlot + 6).ToArray();
        var known = worn.Concat(equipment.StoredArcana).GroupBy(i => i.InstanceKey)
            .Where(g => g.Count() == 1).ToDictionary(g => g.Key, g => g.Single());
        var sets = new Dictionary<int, ArcanaLoadout>();
        for (byte number = 1; number <= CharacterArcanaPresetMessage.SetCount; number++)
        {
            var cards = presets.Cards(number);
            // A stored card reports slot 0; the set says where it belongs.
            var items = cards.Where(c => known.ContainsKey(c.Value))
                .Select(c => known[c.Value] with { Detail = known[c.Value].Detail with { EquipSlot = c.Key } }).ToArray();
            sets[number] = new(cards.Count, Read(classId, items), ReadSets(items));
        }
        var active = presets.Cards(presets.Active);
        bool proven = worn.Length == active.Count &&
            worn.All(i => active.TryGetValue(i.Detail.EquipSlot, out var key) && key == i.InstanceKey);
        return new(proven ? presets.Active : null, sets);
    }

    private static bool Valid(ArcanaCard card, ArcanaLine[] lines, IReadOnlyDictionary<int, ArcanaCard> pool) =>
        lines.Length <= 4 && lines.Sum(l => l.Level) <= 9 && lines.All(l => l.Level is >= 1 and <= 4 &&
            pool.TryGetValue(l.SkillId, out var own) && (own == card || card is ArcanaCard.Chalice or ArcanaCard.Scale));

    /// <summary>A target counts as reached from its level on, but only the exact level leaves no surplus.</summary>
    public static ArcanaTargetState State(int target, int current) =>
        current == target ? ArcanaTargetState.Exact : current > target ? ArcanaTargetState.Above : ArcanaTargetState.Below;

    public static bool Same(IReadOnlyDictionary<ArcanaCard, ArcanaLine[]>? a, IReadOnlyDictionary<ArcanaCard, ArcanaLine[]>? b) =>
        ReferenceEquals(a, b) || (a?.Count ?? 0) == (b?.Count ?? 0) &&
        (a is null || a.All(p => b!.TryGetValue(p.Key, out var lines) && lines.SequenceEqual(p.Value)));

    public static ArcanaMatch Compare(IReadOnlyDictionary<ArcanaCard, ArcanaLine[]> plan,
        IReadOnlyDictionary<ArcanaCard, ArcanaLine[]> worn)
    {
        int kept = 0, lines = 0, levels = 0;
        foreach (var (card, current) in worn)
            foreach (var line in plan[card])
            {
                lines++;
                int now = current.FirstOrDefault(l => l.SkillId == line.SkillId).Level;
                if (now == 0) continue;
                kept++;
                if (now != line.Level) levels++;
            }
        return new(worn.Count, kept, lines, levels);
    }
}
