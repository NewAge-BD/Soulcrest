using Soulcrest.App.Services;
using Soulcrest.Core.Combat;

namespace Soulcrest.App.Combat;

/// <summary>What points of a main stat or god attribute change on one value of the character.</summary>
/// <param name="RowId">The place of that value in the Stat Overview.</param>
/// <param name="Row">The value of the Stat Overview they raise.</param>
/// <param name="Raw">The change in hundredths of a percent.</param>
/// <param name="Base">What the percentage raises; null when the value itself is a percentage.</param>
/// <param name="Amount">The change in the unit of the value, which is the percentage itself for a percentage. Null while the base is unknown.</param>
public sealed record CharacterAttributeEffect(string StatId, string Name, string? RowId, CharacterDisplayStatRow? Row, decimal Raw, decimal? Base, decimal? Amount)
{
    public decimal Percent => Raw / 100m;
}

/// <summary>One calculation for the Stat Overview and for every tab that explains points of an attribute.</summary>
public static class CharacterAttributeEffects
{
    private static readonly CombatStatOverviewRowDefinition[] Definitions =
        [.. CombatStatOverviewCatalog.ActiveMainGroups.Concat(CombatStatOverviewCatalog.ActiveSubGroups).SelectMany(group => group.Rows)];

    /// <summary>All values the Stat Overview shows. Live values that are out of date are left out; saved ones stay and are labelled as saved.</summary>
    public static IReadOnlyDictionary<string, CharacterDisplayStatRow> Rows(CharacterCombatSnapshot snapshot, bool saved) =>
        Definitions.ToDictionary(definition => definition.Id, definition => Resolve(definition, snapshot, saved), StringComparer.Ordinal);

    private static CharacterDisplayStatRow Resolve(CombatStatOverviewRowDefinition definition, CharacterCombatSnapshot snapshot, bool saved)
    {
        var row = CombatStatOverviewCatalog.Resolve(definition, snapshot.DisplayStats);
        if (!saved && (!snapshot.IsFresh || row.Status == CombatKnowledgeStatus.Stale) && (row.Value is not null || row.ObservedAt is not null || row.Status != CombatKnowledgeStatus.Unknown))
            return row with { Value = null, UnroundedValue = null, Status = CombatKnowledgeStatus.Stale };
        return row;
    }

    /// <summary>What changes between two amounts of points. Without the current values of the character only the percentages are known.</summary>
    public static IReadOnlyList<CharacterAttributeEffect> Between(IReadOnlyDictionary<string, CharacterDisplayStatRow> rows, string attributeId, string curve, int from, int to)
    {
        var (start, end) = (Level(curve, from), Level(curve, to));
        var now = rows.GetValueOrDefault(attributeId)?.Value is { } points && points == decimal.Truncate(points) ? Level(curve, (int)points) : [];
        var effects = new List<CharacterAttributeEffect>();
        foreach (var stat in end.Keys.Union(start.Keys))
        {
            var raw = end.GetValueOrDefault(stat) - start.GetValueOrDefault(stat);
            if (raw == 0) continue;
            if (now.GetValueOrDefault(stat) is not 0 and var whole && Target(rows, attributeId, stat) is var (definition, row, parts, part))
                effects.Add(new(stat, CombatWorkspaceCatalog.StatLabel(definition), definition.Id, row, raw, parts.IsPercentValue ? null : parts.Base, parts.IsPercentValue ? raw / 100m : part.Amount * raw / whole));
            else
            {
                // Without a base only a value that is a percentage itself can say what it gains.
                var shown = Definitions.FirstOrDefault(candidate => Raises(rows[candidate.Id], stat));
                effects.Add(new(stat, CombatEffectCatalog.Default.StatLabel(stat, UiText.Language), shown?.Id, shown is null ? null : rows[shown.Id], raw, null, shown?.Unit == CombatStatUnit.Percent ? raw / 100m : null));
            }
        }
        return effects;
    }

    private static Dictionary<string, decimal> Level(string curve, int points) =>
        (CombatEffectCatalog.Default.GetPrimaryLevel(curve, points)?.Effects ?? []).ToDictionary(effect => effect.StatId, effect => (decimal)effect.RawValue, StringComparer.Ordinal);

    private static bool Raises(CharacterDisplayStatRow row, string stat) => row.Id == stat
        || row.Inputs.Any(input => (input.Role == CharacterDisplayInputRole.IncreaseBasisPoints || row.Unit == CombatStatUnit.Percent) && CharacterStatScores.NameOf(input.NativeId) == stat);

    /// <summary>The shown value an attribute raises and its part in it.</summary>
    private static (CombatStatOverviewRowDefinition Definition, CharacterDisplayStatRow Row, CharacterStatBreakdown Parts, CharacterStatIncreasePart Part)? Target(
        IReadOnlyDictionary<string, CharacterDisplayStatRow> rows, string attributeId, string stat)
    {
        foreach (var definition in Definitions)
        {
            var row = rows[definition.Id];
            if (!Raises(row, stat)) continue;
            if (CharacterStatBreakdown.Create(row, rows, CombatEffectCatalog.Default) is { } parts && parts.Increases.FirstOrDefault(part => part.AttributeId == attributeId) is { } part)
                return (definition, row, parts, part);
        }
        return null;
    }
}
