using Soulcrest.App.Combat;
using Soulcrest.Core.Combat;
using Soulcrest.Core.Daevanion;
using Soulcrest.Core.Network;

namespace Soulcrest.App.Overlay;

/// <summary>Later: planned, but only the target item can hold it.</summary>
internal enum SoulBindingState { Free, Kept, Replace, Later }

/// <summary>The other item a plan aims at (user request 2026-12-31).</summary>
internal sealed record SoulBindingTarget(SkillGearItem Item, string Level);

/// <param name="Target">Set for a kept or replaced row: pool name of an attribute or a decimal skill ID.</param>
internal sealed record SoulBindingStep(SoulBindingState State, string Target = "", decimal? Chance = null, bool Philosopher = false, int Slot = 0)
{
    internal int Skill => int.TryParse(Target, out int id) ? id : 0;
    internal string Name => Skill > 0 ? CombatScoreCalculatorPresentation.SkillName(Skill) : Target;
}

/// <summary>One step per shown row, followed by planned bindings that no row holds yet.</summary>
/// <param name="Rows">Number of steps that belong to a row of the game.</param>
internal sealed record SoulBindingAdvice(string Piece, SoulBindingStep[] Steps, int Rows)
{
    /// <summary>Automatic slots of this piece have no calculated target yet, so more may be planned.</summary>
    internal bool Open { get; init; }
    internal SoulBindingTarget? Target { get; init; }
    internal int Planned => Steps.Count(step => step.State != SoulBindingState.Free);
    internal int Reached => Steps.Count(step => step.State == SoulBindingState.Kept);

    /// <summary>Uses the comparison of the Gear tab, so both always name the same replacement and chance.</summary>
    internal static SoulBindingAdvice? Create(SoulBindingPanel panel, string job, IReadOnlyList<CharacterEquipmentItem> equipped,
        IReadOnlyDictionary<string, GearPresentation.PiecePlan> plan, Func<CharacterEquipmentItem, string[]?> accessory,
        SoulBindingFreshness? freshness = null, Func<string, CharacterEquipmentItem, CharacterEquipmentItem?>? target = null)
    {
        if (panel.Rows.Length == 0) return null;
        var worn = equipped.Where(item => item.Detail.EquipSlot is > 0 and < 41)
            .Select(item => (Item: item, Piece: GearPresentation.Piece(item.Detail.EquipSlot), Rolls: GearPresentation.Rolls(item.Detail).ToArray()))
            .Where(item => item.Rolls.Length == panel.Rows.Length && (panel.Types.Length == 0 || panel.Types.Contains(Type(item.Piece)) ||
                item.Piece.StartsWith("slot-", StringComparison.Ordinal))).ToArray();
        int Hits(GearPresentation.Roll[] rolls) => rolls.Where((roll, i) => panel.Rows[i].Target == roll.Target).Count();
        int unread = panel.Rows.Count(row => row.Target == null);
        // The worn item with exactly these bindings, whose data also completes an unreadable name.
        var match = worn.FirstOrDefault(item => Hits(item.Rolls) == panel.Rows.Length - unread && unread <= panel.Rows.Length / 2);
        // Right after a roll the game may already show the new binding while the equipment still holds the old one.
        if (match.Item == null && unread == 0 && panel.Rows.Length > 2 &&
            worn.Where(item => Hits(item.Rolls) == panel.Rows.Length - 1).ToArray() is [var close]) match = close;

        // Only equipment data from after the last roll may complete an unreadable name.
        if (match.Item != null && freshness?.Current(match.Item.Detail.EquipSlot, match.Rolls, panel.Rows) == false && unread > 0) return null;

        var rolls = panel.Rows.Select((row, i) => row.Target == null ? match.Rolls?[i] is { } known ? known with { Extra = row.Extra } : null : Roll(row)).ToArray();
        if (rolls.Contains(null)) return null;
        // Only another item gets a place of its own; the same one at a higher level keeps its slots.
        var goal = match.Item is { } own && target?.Invoke(match.Piece, own) is { } wanted && wanted.ItemId != own.ItemId &&
            SkillGear.Identify(wanted.ItemId) is { } next ? new SoulBindingTarget(next, GearExchange.LevelText(wanted.ItemId, wanted.Detail.EnchantLevel)) : null;
        if (match.Item != null)
        {
            if (!match.Piece.StartsWith("slot-", StringComparison.Ordinal)) return For(match.Piece);
            var targets = accessory(match.Item);
            return Advise(match.Piece, match.Item.Detail.EquipSlot is 15 or 16 ? "bracelet" : "accessory",
                targets?.Length == rolls.Length ? targets : [], 0, false);
        }
        // Not worn: the name decides the type, a cut name together with the bindings that the type allows.
        var types = panel.Types.Where(type => rolls.All(roll => roll!.Skill == 0
            ? SkillGear.Options(type).Contains(roll.Name) : Active(type) == IsActive(roll.Skill))).ToArray();
        if (types.Length != 1) return null;
        // The better fitting one of two rings or earrings.
        return SkillGear.Active.Concat(SkillGear.Passive).Where(piece => Type(piece) == types[0])
            .Select(For).OfType<SoulBindingAdvice>().OrderByDescending(advice => advice.Reached).ThenByDescending(advice => advice.Planned > 0).FirstOrDefault();

        SoulBindingAdvice? For(string piece)
        {
            var planned = plan.GetValueOrDefault(piece);
            var advice = Advise(piece, Type(piece), planned?.For([.. rolls.OfType<GearPresentation.Roll>().Where(roll => goal == null || !roll.Extra)]) ?? [], DaevanionCatalog.Default.Skills.Count(skill =>
                skill.ClassId == job && skill.Kind == DaevanionSkillKind.Active == Active(Type(piece)))) with { Open = planned?.Open == true };
            // Nothing is known yet, which is not the same as nothing planned.
            return advice is { Open: true, Planned: 0 } ? null : advice;
        }

        SoulBindingAdvice Advise(string piece, string type, string[] targets, int skills, bool philosopher = true)
        {
            // The game moves the soulbinds to the target item except the one in the Philosopher slot, so that one is rolled there.
            var last = philosopher && goal != null ? targets.LastOrDefault() : null;
            if (last != null) targets = [.. targets[..^1], "-"];
            var lines = GearPresentation.CompareRolls(type, targets, rolls!, skills, philosopher ? targets.Length - 1 : null);
            SoulBindingStep Step(GearPresentation.Line line)
            {
                bool extra = line.Current?.Extra ?? philosopher && ReferenceEquals(line, lines[^1]);
                return line.Matched ? new(SoulBindingState.Kept, line.Target, Philosopher: extra)
                    : new(SoulBindingState.Replace, line.Target, Blocked(line) ? null : line.Chance, extra);
            }
            // The Gear tab says that the binding sits in the other kind of slot. Nobody has confirmed that an item can hold
            // it twice, so the overlay names no chance unless that binding is replaced as well.
            bool Blocked(GearPresentation.Line line) => line.Misplaced && rolls.Any(roll => roll!.Target == line.Target &&
                !lines.Any(other => other.Missing && ReferenceEquals(other.Current, roll)));
            var steps = rolls.Select(roll => lines.FirstOrDefault(line => ReferenceEquals(line.Current, roll) && (line.Matched || line.Missing))
                is { } line ? Step(line) : new(SoulBindingState.Free));
            // A plan for an item with more slots must not promise a roll that the shown item has no slot for.
            int free = philosopher && match.Item != null && SkillGear.Identify(match.Item.ItemId) is { } model
                ? Math.Max(0, model.Slots - rolls.Count(roll => !roll!.Extra)) : int.MaxValue;
            var later = lines.Where(line => line.Missing && line.Current == null).Select(Step).ToArray();
            var normal = later.Where(step => !step.Philosopher).ToArray();
            int used = rolls.Count(roll => !roll!.Extra);
            // What does not fit on the shown item waits for the additional slots of the target.
            var waiting = goal == null || !philosopher ? [] : normal.Skip(free).Take(Math.Max(0, goal.Item.Slots - used - free))
                .Select((step, i) => step with { State = SoulBindingState.Later, Chance = null, Slot = used + free + i + 1 });
            SoulBindingStep[] violet = last is null or "" or "-" ? [.. later.Where(step => step.Philosopher)] : [new(SoulBindingState.Later, last, Philosopher: true)];
            return new(piece, [.. steps, .. normal.Take(free), .. waiting, .. violet], rolls.Length) { Target = goal };
        }
    }

    private static string Type(string piece) => piece.TrimEnd('1', '2');
    private static bool Active(string type) => SkillGear.Active.Any(piece => Type(piece) == type);
    private static bool IsActive(int skill) => DaevanionCatalog.Default.GetSkill(skill)?.Kind == DaevanionSkillKind.Active;
    private static GearPresentation.Roll Roll(SoulBindingRow row) => int.TryParse(row.Target, out int id)
        ? new(CombatScoreCalculatorPresentation.SkillName(id), "", id, row.Extra) : new(row.Target!, "", 0, row.Extra);
}

/// <summary>
/// The game shows a new binding before the equipment data arrives. Rows that change while the data of a worn item stays the
/// same prove a roll, and until new data comes this data must not fill in what could not be read.
/// </summary>
internal sealed class SoulBindingFreshness
{
    private readonly Dictionary<int, (string Data, SoulBindingRow[] Rows)> _seen = [];

    internal bool Current(int slot, GearPresentation.Roll[] rolls, SoulBindingRow[] rows)
    {
        var data = string.Join("|", rolls.Select(roll => roll.Target + "=" + roll.Value));
        if (!_seen.TryGetValue(slot, out var seen) || seen.Data != data || rolls.Select(roll => roll.Target).SequenceEqual(rows.Select(row => row.Target)))
        {
            _seen[slot] = (data, rows);
            return true;
        }
        return seen.Rows.AsSpan().SequenceEqual(rows);
    }
}
