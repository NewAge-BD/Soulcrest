namespace Soulcrest.App.Services;

/// <summary>Only confirmed current-farm-day PvE Bound receipts can explain a part of the daily bar.</summary>
internal static class LootTrackerDailyKinaPresentation
{
    internal const long DailyLimit = 1_000_000;

    /// <summary>Whether a receipt of this session can ever become a part of the bar; its kind never changes.</summary>
    internal static bool CanContribute(LootTrackerSession? session, bool confirmed, bool trackingAvailable) => confirmed && trackingAvailable
        && session is { Status: LootTrackerSessionStatus.Live, EndedAt: null, Kind: not (LootTrackerSessionKind.Abyss or LootTrackerSessionKind.Lifeskill) };

    internal static long? SessionContribution(LootTrackerSession? session, long? daily, bool confirmed,
        bool trackingAvailable, DateTimeOffset now)
    {
        if (session is null || !CanContribute(session, confirmed, trackingAvailable) || now == default
            || daily is not (> 0 and < DailyLimit)) return null;
        var total = 0L;
        foreach (var fact in session.TimelineEvents)
        {
            if (fact.Origin != LootTrackerActivityOrigin.Pve || fact.Kind != LootTrackerTimelineEventKind.KinaBound
                || fact.Amount is not > 0 || fact.At == default || fact.At > now
                || LootFarmDay.Get(fact.At) != LootFarmDay.Get(now)) continue;
            // Clamp before adding: a malformed or older partial counter cannot overflow or exceed the confirmed day.
            total += Math.Min(fact.Amount.Value, daily.Value - total);
            if (total == daily.Value) break;
        }
        return total > 0 ? total : null;
    }
}
