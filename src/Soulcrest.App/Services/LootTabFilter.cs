namespace Soulcrest.App.Services;

/// <summary>The days whose Kina the loot tab adds up. Every choice but the first and the last ends today.</summary>
public enum LootKinaPeriod { All, Today, Week, Month, Custom }

/// <summary>
/// User request 2027-01-01: what the loot tab counts and lists. The gear switches also apply to the overlay widgets for
/// Market-Kina (user request 2027-01-02). Recording, saved sessions, automatic cleanup and all other overlays never read
/// this; switching everything back on always restores the full numbers.
/// </summary>
public sealed record LootTabFilter
{
    public const int MaximumMinutes = 24 * 60, DefaultListedSessions = 100, HighestListedSessions = 10_000;

    /// <summary>Shorter finished sessions are not listed; they stay saved and part of the totals.</summary>
    public int MinimumMinutes { get; init; }
    /// <summary>User decision 2027-01-02: only this many of the newest sessions are listed, zero lists all. None is deleted for it.</summary>
    public int ListedSessions { get; init; } = DefaultListedSessions;
    /// <summary>Blue equipment.</summary>
    public bool LegendGear { get; init; } = true;
    /// <summary>Green equipment.</summary>
    public bool RareGear { get; init; } = true;
    public bool CommonGear { get; init; } = true;

    /// <summary>User request 2027-01-02: the Kina totals and the session list follow the period; items always show everything.</summary>
    public LootKinaPeriod KinaPeriod { get; init; }
    /// <summary>The days of the custom period; a missing one leaves that side open.</summary>
    public DateOnly? KinaFrom { get; init; }
    public DateOnly? KinaTo { get; init; }

    public static LootTabFilter Normalize(LootTabFilter? value)
    {
        if (value is null) return new();
        var custom = value.KinaPeriod == LootKinaPeriod.Custom && (value.KinaFrom ?? value.KinaTo) is not null;
        return value with
        {
            MinimumMinutes = Math.Clamp(value.MinimumMinutes, 0, MaximumMinutes),
            ListedSessions = Math.Clamp(value.ListedSessions, 0, HighestListedSessions),
            KinaPeriod = custom || value.KinaPeriod is LootKinaPeriod.Today or LootKinaPeriod.Week or LootKinaPeriod.Month ? value.KinaPeriod : LootKinaPeriod.All,
            KinaFrom = custom ? value.KinaFrom : null, KinaTo = custom ? value.KinaTo : null
        };
    }

    /// <summary>First and last counted day. Swapped dates mean the same days, so that one can be typed after the other.</summary>
    public (DateOnly? From, DateOnly? To) KinaDays(DateOnly today) => KinaPeriod switch
    {
        LootKinaPeriod.Today => (today, today),
        LootKinaPeriod.Week => (today.AddDays(-6), today),
        LootKinaPeriod.Month => (today.AddDays(-29), today),
        LootKinaPeriod.Custom => KinaFrom > KinaTo ? (KinaTo, KinaFrom) : (KinaFrom, KinaTo),
        _ => (null, null)
    };

    /// <summary>A running session stays visible as soon as it is shown at all, however small it still is.</summary>
    public bool Lists(LootTrackerSession session) => session.Status == LootTrackerSessionStatus.Live
        || session.Elapsed >= TimeSpan.FromMinutes(MinimumMinutes);

    /// <summary>Only equipment can be left out; materials and other items of the same rarity always count.</summary>
    public bool Counts(LootTrackerLoot row) => row.Kind != LootTrackerLootKind.Item
        || !LootKey.TryItem(row.Id, out var id) || Counts(id);

    public bool Counts(int id) => !MonsterLootItemCatalog.Default.IsGear(id)
        || MonsterLootItemCatalog.Default.Rarity(id) switch
        {
            LootItemRarity.Legend => LegendGear,
            LootItemRarity.Rare => RareGear,
            LootItemRarity.Common => CommonGear,
            _ => true
        };
}
