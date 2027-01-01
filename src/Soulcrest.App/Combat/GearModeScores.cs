using Soulcrest.App.Services;
using Soulcrest.Core.Combat;
using Soulcrest.Core.Daevanion;
using Soulcrest.Core.Network;

namespace Soulcrest.App.Combat;

/// <summary>User request 2027-01-01: the totals of Target and Live Gear in the switch of each tab. Null while one part of a total is not known.</summary>
public static class GearModeScores
{
    /// <summary>One piece as its card shows it; the lines are empty for a worn piece without a plan.</summary>
    /// <param name="Rolled">Live Gear: the soulbinds count as they were rolled instead of at their highest roll.</param>
    public readonly record struct Piece(CharacterEquipmentItem? Worn, CharacterEquipmentItem Item, GearPresentation.Line[] Lines, bool Rolled = false)
    {
        public bool Same(Piece other) => Worn == other.Worn && Item == other.Item && Rolled == other.Rolled && Lines.SequenceEqual(other.Lines);
    }

    public static Piece[] Worn(IEnumerable<CharacterEquipmentItem> items) => [.. items.Select(item => new Piece(item, item, [], Rolled: true))];

    /// <summary>All pieces of the target plan with their planned soulbinds; a piece without a target stays the worn one.
    /// Null while the skills of automatic slots are not calculated.</summary>
    public static Piece[]? Target(ArcanaDraft draft, IReadOnlyCollection<CharacterEquipmentItem> items, Func<CharacterEquipmentItem, string> slotOf)
    {
        var pieces = new List<Piece>();
        var solution = draft.Checking ? null : draft.Solution;
        foreach (var (keys, kind) in new[] { (SkillGear.Active, DaevanionSkillKind.Active), (SkillGear.Passive, DaevanionSkillKind.Passive) })
        {
            int skills = DaevanionCatalog.Default.Skills.Count(skill => skill.ClassId == draft.ClassId && skill.Kind == kind);
            foreach (var key in keys)
            {
                var worn = items.FirstOrDefault(item => GearPresentation.Piece(item.Detail.EquipSlot) == key);
                var gear = GearPresentation.Binding(draft, key, worn);
                if ((GearExchange.Target(draft.ClassId, key, gear, worn) ?? worn) is not { } shown) continue;
                if (solution is null && GearPresentation.Targets(gear, null).Open) return null;
                var targets = GearPresentation.Targets(gear, solution?.Gear.GetValueOrDefault(key), shown);
                pieces.Add(new(worn, shown, GearPresentation.Compare(key.TrimEnd('1', '2'), targets, shown, skills, philosopher: gear.Lines.Length)));
            }
        }
        foreach (var worn in items.Where(item => GearPresentation.Piece(item.Detail.EquipSlot).StartsWith("slot-", StringComparison.Ordinal)))
        {
            var slot = slotOf(worn);
            var shown = GearExchange.Target(draft.AccessoryGoal(slot), worn) ?? worn;
            var targets = GearPresentation.AccessoryLines(draft.AccessoryTargets($"{slot}/{shown.ItemId}"), shown);
            pieces.Add(new(worn, shown, GearPresentation.Compare(shown.Detail.EquipSlot is 15 or 16 ? "bracelet" : "accessory", targets, shown, 0)));
        }
        return [.. pieces];
    }

    /// <summary>The cards of a mode together. A skill on several pieces is rated once with all its levels, so this can be less than the cards add up to.</summary>
    public static CombatScoreShare? Gear(CharacterStatScores scores, IReadOnlyCollection<Piece> pieces) => pieces.Count == 0 ? null : scores.Together(pieces);

    /// <summary>The level scores of all skills with the Stigma skills.</summary>
    public static CombatScoreShare? Skills(ArcanaDraft draft, bool live)
    {
        var levels = live ? draft.LiveResult?.Levels : draft.Checking ? null : draft.Solution?.Levels;
        return levels is null ? null : new(DaevanionCatalog.Default.Skills.Where(skill => skill.ClassId == draft.ClassId)
            .Sum(skill => CombatScoreWeights.SkillTotal(skill.Kind, levels[skill.Id].Total).Score)
            + StigmaCatalog.Default.ForClass(draft.ClassId).Sum(skill => StigmaCatalog.Default.Score(draft.StigmaLevel(skill.Id, live))), 0);
    }

    /// <summary>The planned routes of all boards, or of one of them.</summary>
    public static CombatScoreShare? Boards(CharacterStatScores scores, DaevanionBoardPlanner planner, bool live, DaevanionBoard? only = null)
    {
        var groups = DaevanionBoardPlanner.GroupIds.Where(id => only is null || DaevanionBoardPlanner.GroupOf(only.FamilyId) == id).Select(id => planner.Finished(id, live)).ToArray();
        if (groups.Any(group => group is null) || !groups.Any(group => group!.HasInputs)) return null;
        var nodes = groups.Where(group => group!.Plan is not null).SelectMany(group => group!.Group.Boards.Where(board => only is null || board.Id == only.Id)
            .SelectMany(board => board.Nodes).Where(node => group.Plan!.NodeIds.Contains(node.Id))).ToArray();
        return nodes.Length == 0 ? new(0, 0) : scores.Nodes(nodes);
    }
}

/// <summary>Keeps a total until one of its inputs is another one; the pages are drawn many times a second in combat.</summary>
public sealed class KeptScore
{
    private object?[]? _inputs;
    private CombatScoreShare? _share;

    public CombatScoreShare? Of(Func<CombatScoreShare?> rate, params object?[] inputs)
    {
        if (_inputs is { } kept && kept.Length == inputs.Length && kept.Zip(inputs).All(pair => Same(pair.First, pair.Second))) return _share;
        (_inputs, _share) = (inputs, rate());
        return _share;
    }

    private static bool Same(object? a, object? b) => ReferenceEquals(a, b) || (a, b) switch
    {
        (GearModeScores.Piece[] x, GearModeScores.Piece[] y) => x.Length == y.Length && x.Zip(y).All(pair => pair.First.Same(pair.Second)),
        (ValueType or string, _) => a.Equals(b),
        _ => false
    };
}
