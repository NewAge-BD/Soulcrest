namespace Soulcrest.App.Services;

/// <summary>
/// Which finished sessions the automatic cleanup removes. Zero switches a rule off. Their loot stays part of the totals.
/// All others stay saved, however many there are (user decision 2027-01-02).
/// </summary>
public readonly record struct LootRetentionPolicy(long ItemThreshold, int MinimumMinutes)
{
    public const long DefaultItemThreshold = 20;
    public const int DefaultMinimumMinutes = 5, HighestMinimumMinutes = 24 * 60;

    public static long NormalizeItemThreshold(long threshold) => Math.Max(0, threshold);
    public static int NormalizeMinimumMinutes(int minutes) => Math.Clamp(minutes, 0, HighestMinimumMinutes);

    public bool DeletesNothing => this is { ItemThreshold: <= 0, MinimumMinutes: <= 0 };

    /// <summary>Running and paused sessions are never part of it.</summary>
    public IReadOnlyList<LootTrackerSession> Expired(IEnumerable<LootTrackerSession> sessions)
    {
        var policy = this;
        return DeletesNothing ? [] : [.. sessions.Where(session => session.Status != LootTrackerSessionStatus.Live && !session.IsPaused
            && (policy.IsTooShort(session) || policy.IsBelowItemThreshold(session)))];
    }

    public bool IsTooShort(LootTrackerSession session) => MinimumMinutes > 0 && session.Elapsed < TimeSpan.FromMinutes(MinimumMinutes);

    /// <summary>User request 2026-11-09: item quantity only. Unknown quantities and Abyss stays are never guessed small.</summary>
    public bool IsBelowItemThreshold(LootTrackerSession session) =>
        session.Kind != LootTrackerSessionKind.Abyss && session.ItemCount is >= 0 and var items && items < ItemThreshold;
}
