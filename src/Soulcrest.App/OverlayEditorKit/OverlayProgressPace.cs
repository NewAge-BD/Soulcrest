using Soulcrest.App.Overlay;
using Soulcrest.App.Services;

namespace Soulcrest.App.OverlayEditorKit;

/// <summary>
/// Keeps a progress bar still between its steps (user decision 2027-01-01): it follows every tenth booking instead of
/// every drop. Only the display waits; sessions and totals stay exact.
/// </summary>
internal sealed class OverlayProgressPace<TScope, TShown> where TScope : struct, IEquatable<TScope>
{
    private readonly object _gate = new();
    private (TScope Scope, TShown Value, long Total, long Bookings)? _shown;

    /// <param name="scope">A change of any part is shown at once.</param>
    /// <param name="bookings">A number that grows with every booking.</param>
    /// <param name="show">Runs only when the bar moves.</param>
    /// <param name="incomplete">The shown value still waits for a part that did not exist yet.</param>
    internal TShown Next(TScope scope, long total, long bookings, DateTimeOffset bookedAt, DateTimeOffset now,
        Func<TShown> show, Func<TShown, bool>? incomplete = null)
    {
        lock (_gate)
        {
            // A lower total or a restarted source is a new authority, not progress.
            if (_shown is { } shown && shown.Scope.Equals(scope) && total >= shown.Total && bookings >= shown.Bookings
                && incomplete?.Invoke(shown.Value) != true
                && (total == shown.Total || bookings - shown.Bookings < OverlayProgressPaces.BookingsPerStep
                    && now - bookedAt < OverlayProgressPaces.Settle)) return shown.Value;
            var value = show();
            _shown = (scope, value, total, bookings);
            return value;
        }
    }
}

/// <summary>The paced bars of one presentation source.</summary>
internal sealed class OverlayProgressPaces
{
    internal const long BookingsPerStep = 10;
    /// <summary>Without a further booking for this long a bar catches up, so a pause never leaves an old value standing.</summary>
    internal static readonly TimeSpan Settle = TimeSpan.FromSeconds(LootTrackerPresentation.IdlePauseSeconds);

    internal readonly record struct DailyKina(long Total, long? Contribution);
    internal readonly record struct AbyssFarm(long Total, long? Share);
    private readonly record struct DailyScope(string ProfileId, DateOnly FarmDay, string? SessionId, bool Confirmed, bool Reached);
    private readonly record struct FarmScope(string ProfileId, string? SessionId, bool Confirmed, long Limit, bool Reached);
    private readonly record struct RankScope(string? ProfileId, long? Binding, long Continuity, bool Confirmed, long? Stage);

    private readonly OverlayProgressPace<DailyScope, DailyKina> _daily = new();
    private readonly OverlayProgressPace<FarmScope, AbyssFarm> _farm = new();
    private readonly OverlayProgressPace<RankScope, long> _rank = new();
    private readonly Changes _farmChanges = new(), _rankChanges = new();

    /// <summary>The source numbers rank and AP facts together, so only a changed total counts as a booking of its bar.</summary>
    private sealed class Changes
    {
        private readonly object _gate = new();
        private (long Total, long Count, DateTimeOffset At) _seen;

        internal (long Count, DateTimeOffset At) Next(long total, DateTimeOffset at)
        {
            lock (_gate)
            {
                if (_seen.Count == 0 || _seen.Total != total) _seen = (total, _seen.Count + 1, at);
                return (_seen.Count, _seen.At);
            }
        }
    }

    /// <summary>A reached goal counts as the limit itself, so further bookings of that day no longer move the bar.</summary>
    /// <param name="contributes">The session can have a green part. Otherwise a missing one is final and the bar keeps its pace.</param>
    internal DailyKina Daily(UnifiedLootOverlayState state, string? sessionId, bool confirmed, DateTimeOffset now, Func<long?> contribution,
        bool contributes)
    {
        const long limit = LootTrackerDailyKinaPresentation.DailyLimit;
        var saved = state.CachedDaily!;
        var total = Math.Min(saved.Total, limit);
        return _daily.Next(new(saved.ProfileId, LootFarmDay.Get(now), sessionId, confirmed, total == limit), total,
            state.Daily.Sequence, saved.ObservedAt, now, () => new(total, contribution()),
            shown => contributes && shown.Contribution is null && total < limit);
    }

    /// <summary>A reached limit rests until the game raises it; the new limit is shown at once.</summary>
    internal AbyssFarm Farm(AbyssPointLimitSnapshot limit, long farmed, string? sessionId, DateTimeOffset now)
    {
        var total = Math.Min(farmed, limit.Limit);
        var (count, at) = _farmChanges.Next(total, limit.ObservedAt ?? now);
        return _farm.Next(new(limit.ProfileId, sessionId, limit.Confirmed, limit.Limit, total == limit.Limit), total, count, at, now,
            () => new(total, limit.SessionShare));
    }

    /// <summary>A new points stage and every loss are shown at once.</summary>
    internal AbyssRankOverlaySnapshot Rank(AbyssRankOverlaySnapshot snapshot, DateTimeOffset now)
    {
        if (snapshot.RankPoints is not { } points || points < 0) return snapshot;
        var (count, at) = _rankChanges.Next(points, snapshot.RankPointsObservedAt ?? now);
        return snapshot with
        {
            RankPoints = _rank.Next(new(snapshot.ProfileId, snapshot.BindingGeneration, snapshot.RankContinuityRevision, snapshot.Confirmed,
                AbyssRankPresentation.Project(points).Current?.Threshold), points, count, at, now, () => points),
        };
    }
}
