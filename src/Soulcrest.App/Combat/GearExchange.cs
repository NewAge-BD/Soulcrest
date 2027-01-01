using System.Collections.Concurrent;
using System.Collections.Immutable;
using System.Runtime.CompilerServices;
using Soulcrest.App.Services;
using Soulcrest.Core.Combat;
using Soulcrest.Core.Network;

namespace Soulcrest.App.Combat;

/// <summary>
/// User request 2026-12-31: a target item with its enchant level takes the place of the worn piece in the Target Gear view. Levels above the
/// last enchant step are stars, as in <see cref="GearStats"/>.
/// </summary>
public static class GearExchange
{
    /// <summary>
    /// The piece a plan aims at, in place of the worn one; null while the worn piece is shown. A target counts as reached once the same item is
    /// worn at its level. Only an item with a saved level is a target: older plans also name the item that was worn when a soulbind was planned.
    /// </summary>
    public static CharacterEquipmentItem? Target(string job, string key, GearBinding gear, CharacterEquipmentItem? worn)
    {
        if (gear.Item.Length == 0 || gear.Level is null && worn is not null) return null;
        if (SkillGear.For(job, key).FirstOrDefault(item => item.Name == gear.Item) is not { } model) return null;
        return Replace(model, gear.Level, worn, SlotOf(key));
    }

    /// <summary>The same for bracelets, belt, amulet and runes, whose target is saved by its item number.</summary>
    public static CharacterEquipmentItem? Target((int ItemId, int Level)? goal, CharacterEquipmentItem worn) =>
        goal is { } wanted && SkillGear.ForSlot(worn.Detail.EquipSlot).FirstOrDefault(item => item.Ids.Contains(wanted.ItemId)) is { } model
            ? Replace(model, wanted.Level, worn, worn.Detail.EquipSlot) : null;

    private static CharacterEquipmentItem? Replace(SkillGearItem model, int? wanted, CharacterEquipmentItem? worn, byte slot)
    {
        var same = worn is not null && model.Ids.Contains(worn.ItemId);
        var id = same ? worn!.ItemId : model.Ids[0];
        if (GearStats.Default.Steps(id) is not { } steps) return null;
        var level = Math.Clamp(wanted ?? steps.Enchant, 0, steps.Enchant + steps.Stars);
        if (!same)
        {
            // Every offered bracelet has a known number of slots: one without any cannot take over a soulbind.
            var kept = worn is null || model.Slots == 0 && slot is 15 or 16 ? Transfer.None : Carried.GetOrCreateValue(worn.Detail).For(worn.Detail, model.Slots);
            return new(id, Fresh with { EnchantLevel = (byte)level, ItemLevel = model.Level, EquipSlot = slot, SubStats = kept.Stats, SubSkills = kept.Skills });
        }
        // The same piece keeps everything when it is only enhanced.
        return level <= worn!.Detail.EnchantLevel ? null
            : worn with { Detail = worn.Detail with { EnchantLevel = (byte)level, SurpassEnchantLevel = 0, ItemLevel = model.Level } };
    }

    /// <summary>
    /// User information 2026-12-31: the game moves the soulbinds of a piece to its successor, except the one in the Philosopher slot. An item with
    /// fewer slots takes over as many as fit. Shortened lists are kept with the worn piece, because pieces compare their lists by reference.
    /// </summary>
    private sealed class Transfer
    {
        public static readonly (ImmutableArray<CharacterStatValue> Stats, ImmutableArray<CharacterSkillBonus> Skills) None = ([], []);
        private readonly ConcurrentDictionary<int, (ImmutableArray<CharacterStatValue> Stats, ImmutableArray<CharacterSkillBonus> Skills)> _shortened = new();

        /// <param name="slots">0 when the number of slots is not known; then everything is kept.</param>
        public (ImmutableArray<CharacterStatValue> Stats, ImmutableArray<CharacterSkillBonus> Skills) For(CharacterEquipmentDetail worn, int slots) =>
            slots == 0 || worn.SubStats.Length + worn.SubSkills.Length <= slots ? (worn.SubStats, worn.SubSkills)
                : _shortened.GetOrAdd(slots, _ => ([.. worn.SubStats.Take(slots)], [.. worn.SubSkills.Take(Math.Max(0, slots - worn.SubStats.Length))]));
    }
    private static readonly ConditionalWeakTable<CharacterEquipmentDetail, Transfer> Carried = [];

    /// <summary>All chosen targets. A plan without a saved level only names an item; it never counts, not even while the slot is empty.</summary>
    public static (CharacterEquipmentItem? Worn, CharacterEquipmentItem Target)[] Targets(ArcanaDraft draft, IReadOnlyCollection<CharacterEquipmentItem> worn) =>
        [.. SkillGear.Active.Concat(SkillGear.Passive).Where(key => draft.Editing.Gear.GetValueOrDefault(key)?.Level is not null).Select(key =>
        {
            var item = worn.FirstOrDefault(piece => GearPresentation.Piece(piece.Detail.EquipSlot) == key);
            return (Worn: item, Target: Target(draft.ClassId, key, draft.Editing.Gear[key], item)!);
        }).Where(row => row.Target is not null)];

    /// <summary>
    /// What an item at a level gives in place of the worn piece: base values, enchant levels and stars. Soulbinds move along; the
    /// Philosopher slot and mana stones are left out, because those of the new piece are open. Null when a side is not known.
    /// </summary>
    public static CombatScoreShare? Change(CharacterStatScores? scores, CharacterEquipmentItem? worn, int itemId, int level) =>
        worn is null || scores is null || GearStats.Default.Fixed(worn) is not { } old || GearStats.Default.Fixed(itemId, level) is not { } next ? null
            : scores.Adding(Net(next, old));

    /// <summary>The same for all targets together.</summary>
    public static CombatScoreShare? Change(CharacterStatScores scores, IEnumerable<(CharacterEquipmentItem? Worn, CharacterEquipmentItem Target)> targets)
    {
        var net = new List<(string, decimal)>();
        foreach (var (worn, target) in targets)
        {
            if (worn is null || GearStats.Default.Fixed(worn) is not { } old || GearStats.Default.Fixed(target) is not { } next) return null;
            net.AddRange(Net(next, old));
        }
        return scores.Adding(net);
    }

    /// <summary>Saves a target. The planned soulbinds move to it as far as its slots reach.</summary>
    public static GearBinding Choose(GearBinding gear, SkillGearItem item, int level) => SkillGear.Fit(gear, item) with { Level = level };

    /// <summary>Back to the worn piece; without one the plan names no item any more.</summary>
    public static GearBinding Undo(GearBinding gear, SkillGearItem? worn) =>
        (worn is null ? gear with { Item = "" } : SkillGear.Fit(gear, worn)) with { Level = null };

    /// <summary>Plans the soulbinds of the worn piece. A chosen target item stays the target.</summary>
    public static GearBinding Adopt(GearBinding gear, SkillGearItem? worn, SkillGearItem? target, CharacterEquipmentDetail detail)
    {
        var observed = GearPresentation.Observed(worn, detail);
        return target is null ? observed : Choose(observed, target, gear.Level ?? 0) with { Level = gear.Level };
    }

    /// <summary>"+15 ◆2", as the game counts it.</summary>
    public static string LevelText(int itemId, int level) => GearStats.Default.Steps(itemId) is { } steps && level > steps.Enchant
        ? $"+{steps.Enchant} ◆{level - steps.Enchant}" : $"+{level}";

    public static string Css(CombatScoreShare? change) => change is not { } known ? "" : CombatScoreShareText.Points(known) switch { > 0 => "gain", < 0 => "loss", _ => "even" };

    private static IEnumerable<(string, decimal)> Net(IReadOnlyDictionary<string, int> next, IReadOnlyDictionary<string, int> old) =>
        next.Select(stat => (stat.Key, (decimal)stat.Value)).Concat(old.Select(stat => (stat.Key, -(decimal)stat.Value)));

    private static readonly CharacterEquipmentDetail Fresh = new(0, 0, 0, 0, 0, 0, false, 0, [], 0, [], [], [], [], [], [], [], [], 0);

    private static byte SlotOf(string key) => (byte)Enumerable.Range(1, 40).First(slot => GearPresentation.Piece((byte)slot) == key);
}
