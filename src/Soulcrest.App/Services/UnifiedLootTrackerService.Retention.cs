namespace Soulcrest.App.Services;

public sealed partial class UnifiedLootTrackerService
{
    private readonly HashSet<string> _uncertainHistory = new(StringComparer.Ordinal);
    private readonly HashSet<string> _retentionFailedIds = new(StringComparer.Ordinal);
    private readonly LootLifetimeStore _lifetime;
    private readonly bool _awaitMarketValues;
    private Func<LootTrackerSession, LootSessionMarketValue?>? _finalMarketValue;
    /// <summary>The policy the whole history was last checked against; every newly finished session clears it.</summary>
    private LootRetentionPolicy? _retentionSettled;
    private LootRetentionPolicy? _retentionPolicy;
    /// <summary>A session whose price is still open waits up to a day; asking every second would be wasted work.</summary>
    private static readonly TimeSpan PriceRetryDelay = TimeSpan.FromMinutes(1);
    private DateTimeOffset _retentionWaitsUntil;
    private bool _historyComplete, _lifetimeIssue, _retentionSuspended;
    private long _automaticallyDeletedSessionCount;
    private int _retentionIncomplete;

    /// <summary>Anonymous counter of this run; no session identities or item details are exported.</summary>
    public long AutomaticallyDeletedSessionCount => Interlocked.Read(ref _automaticallyDeletedSessionCount);
    public bool SessionCleanupIncomplete => Volatile.Read(ref _retentionIncomplete) != 0;

    /// <summary>
    /// The market estimate that stays in the totals when a session is deleted; null while its prices are still open, which
    /// postpones the deletion. Set once by the valuation service, after it has read all receipts.
    /// </summary>
    public void UseFinalMarketValues(Func<LootTrackerSession, LootSessionMarketValue?> value)
    {
        Volatile.Write(ref _finalMarketValue, value);
        SourceChanged();
    }

    private void OpenLifetimeTotals()
    {
        // Without the complete history nobody can tell whether a noted session was deleted or only not read.
        if (!_historyComplete) return;
        try { _lifetime.Open(id => _history.Any(row => row.Id == id) || _store.IsSaved(id)); }
        catch (Exception error) when (StorageFailure(error))
        {
            _lifetimeIssue = true;
            LogFile.Error("Loot-Gesamtzähler", error);
        }
    }

    /// <summary>
    /// User requests 2026-11-09 and 2027-01-01: remove ended sessions that are too short, too small or older than the
    /// newest ones, Abyss included for length and number. Their loot is counted first. The single session worker owns
    /// this method and all deletion.
    /// </summary>
    private async Task SweepSessionsAsync()
    {
        // Closing must not wait for deletions, and the price service, which removes the receipts of a deleted session,
        // is stopped before this one. The next start goes on.
        if (_historyReading.IsCancellationRequested) return;
        // Existing observations/receipts take precedence over background history cleanup.
        // Otherwise a large old history could fill the recording queue while deleting files.
        if (!_lifetime.Ready || MoreReceived) return;

        var policy = _settings.GetLootRetention();
        if (_retentionPolicy != policy)
        {
            _retentionPolicy = policy;
            // Retry a previously failed deletion only on an explicit policy change or restart,
            // rather than repeating filesystem failures every one-second session tick.
            _retentionFailedIds.Clear(); _retentionSuspended = false; _retentionWaitsUntil = default;
        }
        // Waiting for a settings transaction may itself have queued new recording work.
        if (_retentionSuspended || _retentionSettled == policy || policy.DeletesNothing || _time.GetUtcNow() < _retentionWaitsUntil
            || Volatile.Read(ref _fatal) != 0 || MoreReceived) return;

        var valued = Volatile.Read(ref _finalMarketValue);
        if (valued is null && _awaitMarketValues) return;
        var ambiguous = _history.GroupBy(row => row.Id, StringComparer.Ordinal)
            .Where(group => group.Skip(1).Any()).Select(group => group.Key).ToHashSet(StringComparer.Ordinal);
        bool settled = true, waiting = false;
        foreach (var session in policy.Expired(_history))
        {
            // A settings change may arrive while a replay writer is being stopped. Finish the
            // already committed delete, then let the next command apply the new policy.
            if (MoreReceived || _historyReading.IsCancellationRequested || _settings.GetLootRetention() != policy)
            { settled = waiting = false; break; }
            if (_retentionFailedIds.Contains(session.Id)) continue;
            // A recovered beginning may lack loot: it is neither counted nor deleted.
            if (_uncertainHistory.Contains(session.Id) || ambiguous.Contains(session.Id)
                || !Guid.TryParseExact(session.Id, "N", out var id) || id == Guid.Empty
                || session.UnifiedVersion == 0 && _deleteLegacy is null)
            {
                KeepUndeletable(session.Id);
                continue;
            }
            LootSessionMarketValue? market = null;
            if (valued is not null && (market = valued(session)) is null) { settled = false; waiting = true; continue; }

            try { _lifetime.Note(session.Id, LootLifetimeTotals.Of(session, market)); }
            catch (Exception error) when (StorageFailure(error))
            {
                // Nothing may be deleted that cannot be counted.
                LogFile.Error("Loot-Gesamtzähler", error);
                _retentionSuspended = true; MarkCleanupIncomplete();
                break;
            }
            var completion = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            try
            {
                // Keep the normal replay shutdown, original-store tombstone, dependent-price
                // cancellation and SessionDeleted publication order. Never delete directories here.
                await DeleteSession(new(session.Id, completion)).ConfigureAwait(false);
                await completion.Task.ConfigureAwait(false);
                _lifetime.Count();
                Interlocked.Increment(ref _automaticallyDeletedSessionCount);
            }
            catch (Exception error) when (StorageFailure(error) || error is InvalidOperationException or KeyNotFoundException or ArgumentException)
            {
                _lifetime.Discard();
                KeepUndeletable(session.Id);
            }
        }
        try { _lifetime.Settle(); }
        catch (Exception error) when (StorageFailure(error)) { LogFile.Error("Loot-Gesamtzähler", error); }
        if (settled) _retentionSettled = policy;
        if (waiting) _retentionWaitsUntil = _time.GetUtcNow() + PriceRetryDelay;
    }

    private void KeepUndeletable(string sessionId)
    {
        _retentionFailedIds.Add(sessionId);
        MarkCleanupIncomplete();
    }

    private void MarkCleanupIncomplete()
    {
        Interlocked.Exchange(ref _retentionIncomplete, 1);
        _storageIssue = true;
    }
}
