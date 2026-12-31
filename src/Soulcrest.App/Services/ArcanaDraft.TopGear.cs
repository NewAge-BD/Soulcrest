using Soulcrest.App.Combat;
using Soulcrest.Core.Combat;
using Soulcrest.Core.Network;

namespace Soulcrest.App.Services;

/// <summary>User request 2026-12-24: gear and soulbinds as the class's strongest characters use them. Not one of the saved <see cref="PlannerPreset"/>s.</summary>
public sealed partial class ArcanaDraft
{
    private int? _topGearRevision;
    /// <summary>Null when nothing is known about this class.</summary>
    public TopGearClass? TopGear => TopGearCatalog.Default.For(ClassId);
    /// <summary>The template was taken over and nothing changed since.</summary>
    public bool TopGearApplied => _topGearRevision == Revision;
    /// <summary>The plan already holds gear that the template would replace.</summary>
    public bool TopGearReplaces => Editing.Gear.Count > 0;

    /// <summary>
    /// Sets the targets of all pieces. A chosen item stays; without a choice the worn item counts as chosen, as in the cards.
    /// The targets replace the plan only after the planner accepted them.
    /// </summary>
    public Task ApplyTopGear(IReadOnlyCollection<CharacterEquipmentItem> equipped)
    {
        var next = Editing;
        foreach (var piece in SkillGear.Active.Concat(SkillGear.Passive))
        {
            var worn = equipped.FirstOrDefault(item => GearPresentation.Piece(item.Detail.EquipSlot) == piece);
            var gear = GearPresentation.Binding(this, piece, worn);
            bool philosopher = GearTargets.PhilosopherActive(gear, GearPresentation.HasPhilosopher(GearExchange.Target(ClassId, piece, gear, worn) ?? worn));
            if (TopGearCatalog.Default.Preset(ClassId, piece, gear, philosopher) is { } preset) next = next.Bind(piece, preset);
        }
        return next == Editing ? Task.CompletedTask : Submit(next, accepted: () => _topGearRevision = Revision);
    }
}
