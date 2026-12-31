using System.Globalization;
using Soulcrest.App.Services;
using Soulcrest.Core.Combat;
using Soulcrest.Core.Daevanion;
using Soulcrest.Core.Network;

namespace Soulcrest.App.Combat;

/// <summary>Combat score of skill levels from the step table; it does not depend on any stat.</summary>
public static class CombatSkillShares
{
    /// <summary>The highest <paramref name="levels"/> levels of a skill at <paramref name="total"/>; null outside the known steps.</summary>
    public static CombatScoreShare? Last(int skillId, int? total, int levels) => total is not { } level ? null : Between(skillId, level - levels, level);

    /// <summary>Everything above <paramref name="from"/> up to <paramref name="to"/>.</summary>
    public static CombatScoreShare? Between(int skillId, int from, int to) =>
        from < 1 || to < from || DaevanionCatalog.Default.GetSkill(skillId) is not { } skill || CombatScoreWeights.SkillStepsOrEstimate(skill.Kind, from, to) is not { } steps
            ? null : new(steps.Score, 0);

    /// <summary>Adds what is known; null only when nothing is.</summary>
    public static CombatScoreShare? Sum(params IEnumerable<CombatScoreShare?> shares)
    {
        var known = shares.OfType<CombatScoreShare>().ToArray();
        return known.Length == 0 ? null : new(known.Sum(share => share.Value), Math.Sqrt(known.Sum(share => share.Deviation * share.Deviation)));
    }
}

/// <summary>Combat score of worn gear, decorations and Daevanion nodes of one character.</summary>
public static class CombatSourceScores
{
    /// <summary>The total level of an own skill; null while the skill list is not completely known.</summary>
    public static int? SkillLevel(this CharacterStatScores scores, int skillId) =>
        scores.Sources.Snapshot is { SkillStatus: Network.NetworkCombatSourceStatus.Complete } snapshot && snapshot.Skills.TryGetValue(skillId, out var skill) ? skill.TotalLevel : null;

    /// <summary>The fixed values of a piece with its enchantment and stars; null when the piece is not known.</summary>
    public static CombatScoreShare? Base(this CharacterStatScores scores, CharacterEquipmentItem item) =>
        GearStats.Default.Fixed(item) is { } stats ? scores.Removing(stats.Select(stat => (stat.Key, (decimal)stat.Value))) : null;

    /// <summary>All mana stones of a piece together; null when one of them is not known.</summary>
    public static CombatScoreShare? Stones(this CharacterStatScores scores, CharacterEquipmentItem item)
    {
        var set = item.Detail.Magicstones.Where(stone => stone.ItemId != 0).ToArray();
        return set.Any(stone => scores.Stone(stone) is null) ? null : scores.Removing(StoneStats(set));
    }

    /// <summary>All soulbinds of a piece together; null when a skill level is not known.</summary>
    public static CombatScoreShare? Rolls(this CharacterStatScores scores, CharacterEquipmentItem item)
    {
        var rolls = GearPresentation.Rolls(item.Detail).ToArray();
        return Whole(scores.Removing(Stats(rolls.Where(roll => roll.Skill == 0).Select(roll => new CharacterStatValue(roll.Stat, roll.Raw)))),
            rolls.Where(roll => roll.Skill > 0).GroupBy(roll => roll.Skill).Select(skill => CombatSkillShares.Last(skill.Key, scores.SkillLevel(skill.Key), skill.Sum(roll => roll.Raw))));
    }

    /// <summary>One mana stone; null when it is not in the client table.</summary>
    public static CombatScoreShare? Stone(this CharacterStatScores scores, CharacterMagicstone stone) =>
        CharacterStatScores.NameOf(stone.StatType) is { } name && GearStats.Default.Stone(stone, name) is not null ? scores.Removing(StoneStats([stone])) : null;

    /// <summary>One soulbind: a stat or skill levels.</summary>
    public static CombatScoreShare? Roll(this CharacterStatScores scores, GearPresentation.Roll roll) => roll.Skill > 0
        ? CombatSkillShares.Last(roll.Skill, scores.SkillLevel(roll.Skill), roll.Raw) : scores.Removing(Stats([new(roll.Stat, roll.Raw)]));

    /// <summary>Everything a piece gives except skill levels; null when its fixed values are not known.</summary>
    private static IEnumerable<(string StatId, decimal Raw)>? PieceStats(CharacterEquipmentItem item) => GearStats.Default.Fixed(item) is not { } known ? null :
        [.. known.Select(stat => (stat.Key, (decimal)stat.Value)), .. Stats([.. item.Detail.SubStats, .. item.Detail.AdditionalSubStats, .. item.Detail.SoulAdditionalSubStats]), .. StoneStats(item.Detail.Magicstones)];

    /// <summary>The scores with target pieces in place of the worn ones, so that a target is rated as if it was worn. Unknown pieces change nothing.</summary>
    public static CharacterStatScores Wearing(this CharacterStatScores scores, IEnumerable<(CharacterEquipmentItem? Worn, CharacterEquipmentItem Target)> targets) =>
        scores.Wearing(targets.SelectMany(row => (row.Worn is null ? [] : PieceStats(row.Worn)) is { } old && PieceStats(row.Target) is { } next
            ? next.Concat(old.Select(stat => (stat.StatId, -stat.Raw))) : []));

    /// <summary>Whole pieces together. Null when one of them is not known, so a sum never looks complete without its largest part.</summary>
    public static CombatScoreShare? Gear(this CharacterStatScores scores, params IReadOnlyCollection<CharacterEquipmentItem> items)
    {
        var stats = new List<(string, decimal)>();
        var levels = new Dictionary<int, int>();
        foreach (var item in items)
        {
            if (PieceStats(item) is not { } known) return null;
            var detail = item.Detail;
            stats.AddRange(known);
            foreach (var bonus in detail.SubSkills.Concat(detail.AdditionalSubSkills).Concat(detail.SoulAdditionalSubSkills))
                levels[bonus.SkillId] = levels.GetValueOrDefault(bonus.SkillId) + bonus.Level;
        }
        return Whole(scores.Removing(stats), levels.Select(skill => CombatSkillShares.Last(skill.Key, scores.SkillLevel(skill.Key), skill.Value)));
    }

    /// <summary>
    /// Daevanion nodes that are or could be activated, compared with a board without them. Nodes that are active now are taken off first,
    /// so an active and a planned node are rated alike.
    /// </summary>
    public static CombatScoreShare? Nodes(this CharacterStatScores scores, IReadOnlyCollection<DaevanionNode> nodes)
    {
        var active = CharacterStatSources.Known(scores.Sources.Snapshot.ActivatedBoards)?.Boards.Values.SelectMany(ids => ids).ToHashSet() ?? [];
        var owned = nodes.Where(node => active.Contains(node.Id)).ToArray();
        var skills = nodes.SelectMany(node => node.Effects).Where(effect => effect.SkillId.HasValue).GroupBy(effect => effect.SkillId!.Value).Select(group =>
            scores.SkillLevel(group.Key) - owned.SelectMany(node => node.Effects).Where(effect => effect.SkillId == group.Key).Sum(effect => effect.LevelIncrement) is { } start
                ? CombatSkillShares.Between(group.Key, start, start + group.Sum(effect => effect.LevelIncrement)) : null);
        return Whole(scores.Adding(NodeStats(nodes), NodeStats(owned)), skills);
    }

    /// <summary>Stats without a contribution are left out, but one unknown skill level makes the sum unknown.</summary>
    private static CombatScoreShare? Whole(CombatScoreShare? stats, IEnumerable<CombatScoreShare?> skills)
    {
        var rows = skills.ToArray();
        return rows.Any(row => row is null) ? null : CombatSkillShares.Sum([stats, .. rows]);
    }

    private static IEnumerable<(string, decimal)> NodeStats(IEnumerable<DaevanionNode> nodes) => nodes.SelectMany(node => node.Effects)
        .Where(effect => effect.StatId is not null && decimal.TryParse(effect.Amount, NumberStyles.Number, CultureInfo.InvariantCulture, out _))
        .Select(effect => CharacterStatScores.Raw(new(CharacterStatSources.NodeStat(effect.StatId)!, "", "", decimal.Parse(effect.Amount, CultureInfo.InvariantCulture),
            effect.DisplayAmount.En.EndsWith('%') ? "Percent" : "Points")));

    private static IEnumerable<(string, decimal)> Stats(IEnumerable<CharacterStatValue> values) =>
        values.Select(value => (CharacterStatScores.NameOf(value.StatType) ?? "", (decimal)value.Value));

    private static IEnumerable<(string, decimal)> StoneStats(IEnumerable<CharacterMagicstone> stones) => stones
        .Select(stone => (Name: CharacterStatScores.NameOf(stone.StatType), stone)).Where(row => row.Name is not null)
        .Select(row => (row.Name!, (decimal)(GearStats.Default.Stone(row.stone, row.Name!) ?? 0)));
}
