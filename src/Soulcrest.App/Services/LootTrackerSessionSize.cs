namespace Soulcrest.App.Services;

/// <summary>
/// Decides which finished sessions the automatic cleanup removes.
/// </summary>
public static class LootTrackerSessionSize
{
    // User request 2026-11-09: item quantity is independent of activity moments and currency.
    public const long DefaultItemThreshold = 20;
    public static long NormalizeItemThreshold(long threshold) => Math.Max(0, threshold);

    /// <summary>Unknown quantities, live/paused sessions and all Abyss history are never guessed small.</summary>
    public static bool IsBelowItemThreshold(LootTrackerSession session, long threshold) =>
        session.Kind != LootTrackerSessionKind.Abyss && session.Status != LootTrackerSessionStatus.Live && !session.IsPaused
        && session.ItemCount is >= 0 && session.ItemCount.Value < NormalizeItemThreshold(threshold);

}
