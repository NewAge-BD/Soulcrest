namespace Soulcrest.App.Services;

/// <summary>
/// How much of the cumulative farm total belongs to the running session: the total now minus the total at its start, which
/// the game has sent at the world entry. The wallet stays out of it, because not all its AP is farmed. RAM only.
/// </summary>
internal sealed class AbyssFarmSessionShare
{
    /// <summary>
    /// A session is reported only after <see cref="LootTrackerPresentation.SessionStartSeconds"/>. Its base lies before its start,
    /// so the totals of these seconds must fit in here, one per gain.
    /// </summary>
    private const int Remembered = 256;
    private readonly object _gate = new();
    private readonly List<(DateTimeOffset At, long Total)> _seen = [];
    private string? _profile;
    private (string Id, DateTimeOffset StartedAt)? _session;
    private long? _base;

    /// <param name="sessionId">The live session; null without one.</param>
    /// <param name="sessionProfile">The character of that session.</param>
    internal long? Observe(AbyssProgressSnapshot progress, string? sessionId, DateTimeOffset startedAt, string? sessionProfile)
    {
        lock (_gate)
        {
            // During a loading screen nobody is known, but the Abyss session goes on and so does its base.
            if (progress.ProfileId is not { } own) return null;
            if (_profile != own) { _profile = own; _seen.Clear(); _session = null; _base = null; }
            // A saved total may miss gains, so only a confirmed one counts.
            (DateTimeOffset At, long Total)? now = progress is { FarmedAbyssPointsConfirmed: true, FarmedAbyssPoints: { } total, FarmedAbyssPointsObservedAt: { } at }
                ? (at, total) : null;
            if (now is { } fact) Remember(fact);
            if (sessionId is null || sessionProfile != own) { _session = null; _base = null; return null; }
            if (_session != (sessionId, startedAt)) { _session = (sessionId, startedAt); _base = null; }
            if (now is not { } current || _seen.Count == 0) return null;
            // The session can also be reported before the last total that precedes it.
            if (_base is null || current.At < startedAt && current == _seen[^1]) _base = Start(startedAt);
            return Math.Max(0, current.Total - _base.Value);
        }
    }

    private void Remember((DateTimeOffset At, long Total) fact)
    {
        if (_seen.Count > 0)
        {
            var last = _seen[^1];
            if (fact.At < last.At || fact == last) return; // an older snapshot read by another thread
            // A smaller total is a new season: nothing before it belongs to the same counter.
            if (fact.Total < last.Total) { _seen.Clear(); _base = null; }
        }
        _seen.Add(fact);
        if (_seen.Count > Remembered) _seen.RemoveAt(0);
    }

    /// <summary>
    /// The latest total before the start. One with the time of the start already holds the gain that started the session.
    /// Without an earlier one the first known total is a lower bound.
    /// </summary>
    private long Start(DateTimeOffset startedAt)
    {
        var index = _seen.FindLastIndex(fact => fact.At < startedAt);
        return _seen[Math.Max(0, index)].Total;
    }
}
