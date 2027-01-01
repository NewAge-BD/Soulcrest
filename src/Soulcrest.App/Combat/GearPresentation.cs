using Soulcrest.Core.Combat;
using Soulcrest.Core.Network;

namespace Soulcrest.App.Combat;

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

    /// <summary>The amount from the client table; it equals every tooltip compared so far. Only the grade when the stone is not in it.</summary>
    public static string StoneValue(CharacterMagicstone stone) =>
        CharacterStatScores.NameOf(stone.StatType) is { } name && GearStats.Default.Stone(stone, name) is { } raw
            ? "+" + (CombatEffectCatalog.Default.GetStat(name)?.Unit == CombatStatUnit.Percent ? $"{raw / 100m:0.#}%" : StatValue(new(stone.StatType, raw))) : $"◆{stone.Grade}";

    /// <summary>Tooltip colour of a stone, confirmed for these grades on the same guard: green, blue, gold.</summary>
    public static string StoneRarity(CharacterMagicstone stone) => stone.Grade switch
    {
        1 => "rare", 2 => "legend", 3 => "unique", _ => ""
    };

    /// <summary>The soulbind a slot shows without being its saved target yet; null when it cannot become one.</summary>
    public static string? Confirmable(string saved, Line row, IReadOnlyCollection<string> others)
    {
        // A planned automatic skill is shown first, otherwise the worn soulbind.
        var target = saved == "" && row.Target != "" ? row.Target : row.Current?.Target;
        return target != null && target != saved && !others.Contains(target)
            && (int.TryParse(target, out _) || SkillGear.Attributes.Contains(target)) ? target : null;
    }

    public sealed record Roll(string Name, string Value, int Skill = 0, bool Extra = false)
    {
        public string Target => Skill > 0 ? Skill.ToString() : Name;
        /// <summary>Transmitted stat and amount, or the levels of a skill.</summary>
        public ushort Stat { get; init; }
        public int Raw { get; init; }
    }

    private static bool IsPercent(ushort id) => id is 28 or 32 or 44 or 47 or 70 or 74 or 146 or 147 or 158 or 159
        or 205 or 235 or 282 or 425 or 426 or 442 or 443 or 444 or 445 or 446 or 447 or 448 or 449 or 590;

    /// <summary>The same units as the Stat Overview: basis points for rates, hundredths for flight power.</summary>
    public static string StatValue(CharacterStatValue stat) => IsPercent(stat.StatType) ? $"{stat.Value / 100m:0.#}%"
        : stat.StatType == 298 ? $"{stat.Value / 100m:0}" : stat.Value.ToString();

    /// <summary>Lowest and highest amount with one unit.</summary>
    public static string RangeText(ushort id, int low, int high)
    {
        var (from, to) = (StatValue(new(id, low)), StatValue(new(id, high)));
        return from == to ? from : from.TrimEnd('%') + "–" + to;
    }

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
            new(Stat(stat.StatType), StatValue(stat), Extra: extra) { Stat = stat.StatType, Raw = stat.Value };
        static Roll Skill(CharacterSkillBonus bonus, bool extra = false) =>
            new(CombatScoreCalculatorPresentation.SkillName(bonus.SkillId), $"Lv. +{bonus.Level}", bonus.SkillId, extra) { Raw = bonus.Level };
        foreach (var stat in detail.SubStats) yield return Attribute(stat);
        foreach (var skill in detail.SubSkills) yield return Skill(skill);
        foreach (var stat in detail.SoulAdditionalSubStats) yield return Attribute(stat, true);
        foreach (var skill in detail.SoulAdditionalSubSkills) yield return Skill(skill, true);
    }

    /// <summary>
    /// The slots of a worn piece with what is bound there, empty ones last. An ID names the content, "+" the Philosopher slot, so a
    /// rerolled slot never inherits the choice made for its former soulbind.
    /// </summary>
    public static (LiveSlot Slot, Roll? Roll)[] LiveSlots(CharacterEquipmentItem item)
    {
        var used = new HashSet<string>();
        string Unique(string id) { while (!used.Add(id)) id += "#"; return id; }
        var rolls = Rolls(item.Detail).Select(roll => (new LiveSlot(Unique((roll.Extra ? "+" : "") + roll.Target), roll.Skill, roll.Skill > 0 ? roll.Raw : 0), (Roll?)roll)).ToArray();
        int empty = (SkillGear.Identify(item.ItemId)?.Slots ?? 0) - rolls.Count(r => !r.Item2!.Extra);
        return [.. rolls, .. Enumerable.Range(0, Math.Max(0, empty)).Select(i => (new LiveSlot(LiveSlot.EmptyPrefix + i, 0, 0), (Roll?)null))];
    }

    public static string SlotName(LiveSlot slot) => slot.Empty ? Services.UiText.T("Leerer Slot")
        : slot.Skill > 0 ? CombatScoreCalculatorPresentation.SkillName(slot.Skill) : slot.Id.TrimStart('+').TrimEnd('#');

    public static GearBinding Observed(SkillGearItem? item, CharacterEquipmentDetail detail)
    {
        var rolls = Rolls(detail).ToArray();
        string Target(Roll roll) => roll.Skill != 0 || SkillGear.Attributes.Contains(roll.Name) ? roll.Target : "-";
        var lines = rolls.Where(r => !r.Extra).Select(Target).ToList();
        var philosopher = rolls.FirstOrDefault(r => r.Extra) is {} extra && Target(extra) is not "-" and var known ? known : null;
        if (item == null || lines.Count > item.Slots) return new("", lines.ToArray(), philosopher);
        while (lines.Count < item.Slots) lines.Add("-");
        return new(item.Name, lines.ToArray(), philosopher);
    }

    /// <summary>Moves a plan with fewer slots to the worn item and sets the first added slot. Chosen targets stay.</summary>
    public static GearBinding Extend(GearBinding plan, SkillGearItem? worn, CharacterEquipmentDetail detail, string target)
    {
        int slots = Math.Max(plan.Lines.Length + 1, worn?.Slots ?? Rolls(detail).Count(roll => !roll.Extra));
        var lines = plan.Lines.Append(target).Concat(Enumerable.Repeat("-", slots - plan.Lines.Length - 1)).ToArray();
        return plan with { Item = worn != null && lines.Length == worn.Slots ? worn.Name : "", Lines = lines };
    }

    public static string PieceLabel(string key) => key switch
    {
        "weapon" => Services.UiText.T("Waffe"), "ring1" => "Ring I", "ring2" => "Ring II", "top" => Services.UiText.T("Brust"),
        "earrings1" => Services.UiText.T("Ohrring") + " I", "earrings2" => Services.UiText.T("Ohrring") + " II",
        "necklace" => Services.UiText.T("Halskette"), "cloak" => Services.UiText.T("Umhang"), "gloves" => Services.UiText.T("Handschuhe"),
        "legs" => Services.UiText.T("Beine"), "pauldrons" => Services.UiText.T("Schultern"), "shoes" => Services.UiText.T("Stiefel"),
        "helm" => Services.UiText.T("Helm"), _ => "Guard"
    };

    /// <summary>
    /// The planned soulbinds of a bracelet, belt, amulet or rune, one for each of its slots. Slots that hold nothing yet count as well:
    /// a bracelet that replaces one without soulbinds has nothing to take over, but its slots can still be planned (user report 2027-01-01).
    /// </summary>
    public static string[] AccessoryLines(string[]? saved, CharacterEquipmentItem item)
    {
        var rolls = Rolls(item.Detail).ToArray();
        int count = Math.Max(rolls.Length, (SkillGear.Identify(item.ItemId)?.Slots ?? 0) + rolls.Count(roll => roll.Extra));
        saved ??= [];
        // Chosen targets are kept before open slots when the item has fewer.
        if (saved.Length > count) saved = [.. saved.Where(line => line.Length > 0).Take(count)];
        return [.. saved, .. Enumerable.Repeat("", count - saved.Length)];
    }

    public static bool HasPhilosopher(CharacterEquipmentItem? item) => item != null && Rolls(item.Detail).Any(r => r.Extra);

    /// <summary>The saved targets of a piece. A worn item without a plan supplies capacity, not a set of fixed targets.</summary>
    public static GearBinding Binding(Services.ArcanaDraft draft, string key, CharacterEquipmentItem? item)
    {
        if (draft.Editing.Gear.GetValueOrDefault(key) is { } saved) return saved;
        if (item == null) return GearBinding.Empty;
        var model = SkillGear.Identify(item.ItemId);
        var observed = Observed(SkillGear.For(draft.ClassId, key).FirstOrDefault(x => x == model), item.Detail);
        return new(observed.Item, Enumerable.Repeat("-", observed.Lines.Length).ToArray());
    }

    /// <summary>
    /// Targets of all lines, the Philosopher slot last. Automatic skills are interchangeable, so the one
    /// already worn in the Philosopher slot is shown there instead of counting as misplaced.
    /// </summary>
    public static string[] Targets(GearBinding gear, int[]? computed, CharacterEquipmentItem? item) =>
        Targets(gear, computed).For(item == null ? [] : Rolls(item.Detail).ToArray());

    public sealed record Line(string Target, Roll? Current, bool Matched, decimal? Chance, bool Misplaced = false)
    {
        public bool Missing => !Matched && Target is not ("" or "-");
        public bool Retained => !Matched && !Missing && Current != null;
        public string Status => Matched ? "done" : Missing ? "pending" : Retained ? "retained" : "";
        public string Marker => Matched ? "✓" : Missing ? "↻" : Retained ? "◆" : "";
    }

    /// <summary>The planned bindings of one piece; the last line is the Philosopher slot. "-" and "" carry no target.</summary>
    public static PiecePlan Targets(GearBinding gear, int[]? computed)
    {
        // Slot decisions belong to this piece only. Automatic choices are not part of the saved pins.
        var targets = (gear with { Philosopher = gear.Philosopher ?? "-" }).All.ToArray();
        var automatic = targets.Select(line => line == "").ToArray();
        for (int i = 0; i < targets.Length; i++)
            if (computed?.ElementAtOrDefault(i) is > 0) targets[i] = computed[i].ToString();
        return new(targets, automatic) { Open = computed == null && automatic.Contains(true), Gear = gear };
    }

    /// <summary>The plan of one piece before it is compared with an item.</summary>
    public sealed record PiecePlan(string[] Lines, bool[] Automatic)
    {
        /// <summary>Automatic slots without a calculated plan; only the chosen targets are known.</summary>
        public bool Open { get; init; }
        /// <summary>The saved choice this plan comes from, with its target item.</summary>
        public GearBinding? Gear { get; init; }

        /// <summary>
        /// The planner does not care which automatic slot holds a skill. A skill that the item already carries
        /// therefore keeps its place in the normal or in the Philosopher slot. Chosen targets never move.
        /// </summary>
        public string[] For(IReadOnlyList<Roll> rolls)
        {
            var lines = Lines.ToArray();
            int last = lines.Length - 1;
            if (last < 1 || !Automatic[last]) return lines;
            bool Worn(string target, bool extra) => int.TryParse(target, out _) && rolls.Any(roll => roll.Extra == extra && roll.Target == target);
            if (Worn(lines[last], true)) return lines;
            var open = Enumerable.Range(0, last).Where(i => Automatic[i]).ToArray();
            int other = open.FirstOrDefault(i => Worn(lines[i], true), -1);
            if (other < 0 && Worn(lines[last], false)) other = open.FirstOrDefault(i => !Worn(lines[i], false), -1);
            if (other >= 0) (lines[other], lines[last]) = (lines[last], lines[other]);
            return lines;
        }
    }

    public static Line[] Compare(string type, string[] targets, CharacterEquipmentItem? item, int skillCount, int? philosopher = null) =>
        CompareRolls(type, targets, item == null ? [] : Rolls(item.Detail).ToArray(), skillCount, philosopher);

    /// <param name="philosopher">Index of the Philosopher target. Only the roll in that slot fulfils it, and that roll fulfils no other target.</param>
    public static Line[] CompareRolls(string type, string[] targets, Roll[] actual, int skillCount, int? philosopher = null)
    {
        bool Fits(int line, int roll) => philosopher == null || line == philosopher == actual[roll].Extra;
        var available = Enumerable.Range(0, actual.Length).ToList();
        var result = new Line[targets.Length];
        // Reserve exact hits across the whole item, then allocate replacements before
        // letting free slots keep the remaining rolls. Prefer the original slot.
        for (int i = 0; i < targets.Length; i++)
        {
            int index = available.FirstOrDefault(j => Fits(i, j) && actual[j].Target == targets[i], -1);
            if (index < 0) continue;
            result[i] = new(targets[i], actual[index], true, null);
            available.Remove(index);
        }
        foreach (int i in Enumerable.Range(0, targets.Length).Where(i => result[i] == null)
                     .OrderBy(i => targets[i] is "" or "-"))
        {
            int index = available.Contains(i) && Fits(i, i) ? i : available.FirstOrDefault(j => Fits(i, j), -1);
            var current = index < 0 ? null : actual[index];
            available.Remove(index);
            // A copy in the wrong slot has to go first; the chance applies once it is gone.
            bool misplaced = actual.Any(x => x.Target == targets[i]);
            var chance = targets[i] is "" or "-" ? null : SkillGear.Chance(type, targets[i],
                actual.Where((x, j) => j != index && x.Target != targets[i]).Select(x => x.Target), skillCount);
            result[i] = new(targets[i], current, false, chance, misplaced);
        }
        return result;
    }

    /// <summary>How many of the class's strongest characters wear an item, rounded as on the website.</summary>
    public static string Share(double share) => share < .01 ? "< 1%" : Math.Floor(share * 100 + .5) + "%";

    public static string Percent(decimal? chance) => chance.HasValue ? $"{chance:0.000}%" : "—";
}
