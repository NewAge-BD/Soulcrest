namespace Soulcrest.App.Services;

/// <summary>
/// User request 2027-01-01: what the loot tab counts and lists. Recording, saved sessions, automatic cleanup and
/// overlays never read this; switching everything back on always restores the full numbers.
/// </summary>
public sealed record LootTabFilter
{
    public const int MaximumMinutes = 24 * 60;

    /// <summary>Shorter finished sessions are not listed; they stay saved and part of the totals.</summary>
    public int MinimumMinutes { get; init; }
    /// <summary>Blue equipment.</summary>
    public bool LegendGear { get; init; } = true;
    /// <summary>Green equipment.</summary>
    public bool RareGear { get; init; } = true;
    public bool CommonGear { get; init; } = true;

    public static LootTabFilter Normalize(LootTabFilter? value) => value is null ? new()
        : value with { MinimumMinutes = Math.Clamp(value.MinimumMinutes, 0, MaximumMinutes) };

    /// <summary>A running session stays visible as soon as it is shown at all, however small it still is.</summary>
    public bool Lists(LootTrackerSession session) => session.Status == LootTrackerSessionStatus.Live
        || session.Elapsed >= TimeSpan.FromMinutes(MinimumMinutes);

    /// <summary>Only equipment can be left out; materials and other items of the same rarity always count.</summary>
    public bool Counts(LootTrackerLoot row) => row.Kind != LootTrackerLootKind.Item
        || !MonsterLootItemCatalog.TryItemId(row.Id, out var id) || !MonsterLootItemCatalog.Default.IsGear(id)
        || MonsterLootItemCatalog.Default.Rarity(id) switch
        {
            LootItemRarity.Legend => LegendGear,
            LootItemRarity.Rare => RareGear,
            LootItemRarity.Common => CommonGear,
            _ => true
        };
}
