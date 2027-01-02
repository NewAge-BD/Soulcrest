namespace Soulcrest.App.Services;

/// <summary>
/// Which finished sessions the automatic cleanup removes. Zero switches a rule off. Their loot stays part of the totals.
/// </summary>
public readonly record struct LootRetentionPolicy(long ItemThreshold, int MinimumMinutes, int MaximumSessions)
{
    public const long DefaultItemThreshold = 20;
    /// <summary>User requests 2027-01-01: shorter sessions are deleted, only the newest 100 are kept (first asked for 50).</summary>
    public const int DefaultMinimumMinutes = 5, DefaultMaximumSessions = 100;
    public const int HighestMinimumMinutes = 24 * 60, HighestMaximumSessions = 10_000;

    public static long NormalizeItemThreshold(long threshold) => Math.Max(0, threshold);
    public static int NormalizeMinimumMinutes(int minutes) => Math.Clamp(minutes, 0, HighestMinimumMinutes);
    public static int NormalizeMaximumSessions(int sessions) => Math.Clamp(sessions, 0, HighestMaximumSessions);

    public bool DeletesNothing => this is { ItemThreshold: <= 0, MinimumMinutes: <= 0, MaximumSessions: <= 0 };

    /// <summary>Running and paused sessions are never part of it and do not use up a place among the newest ones.</summary>
    public IReadOnlyList<LootTrackerSession> Expired(IEnumerable<LootTrackerSession> sessions)
    {
        if (DeletesNothing) return [];
        var expired = new List<LootTrackerSession>(); var kept = new List<LootTrackerSession>();
        foreach (var session in sessions.Where(session => session.Status != LootTrackerSessionStatus.Live && !session.IsPaused))
            (IsTooShort(session) || IsBelowItemThreshold(session) ? expired : kept).Add(session);
        if (MaximumSessions > 0)
            expired.AddRange(kept.OrderByDescending(session => session.StartedAt).ThenBy(session => session.Id, StringComparer.Ordinal).Skip(MaximumSessions));
        return expired;
    }

    public bool IsTooShort(LootTrackerSession session) => MinimumMinutes > 0 && session.Elapsed < TimeSpan.FromMinutes(MinimumMinutes);

    /// <summary>User request 2026-11-09: item quantity only. Unknown quantities and Abyss stays are never guessed small.</summary>
    public bool IsBelowItemThreshold(LootTrackerSession session) =>
        session.Kind != LootTrackerSessionKind.Abyss && session.ItemCount is >= 0 and var items && items < ItemThreshold;
}
