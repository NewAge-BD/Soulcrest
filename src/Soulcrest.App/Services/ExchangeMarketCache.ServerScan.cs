using System.Text.Json;

namespace Soulcrest.App.Services;

public sealed partial class ExchangeMarketCache
{
    /// <summary>User decision 2026-12-31: one full server scan per week; afterwards only live drops are looked up.</summary>
    public static readonly TimeSpan ServerScanInterval = TimeSpan.FromDays(7);
    /// <summary>An older last offer says too little about today's value.</summary>
    public static readonly TimeSpan LastKnownPriceMaximumAge = TimeSpan.FromDays(30);
    private readonly Dictionary<int, DateTimeOffset> _serverScans = [];

    public DateTimeOffset? LastServerScanAt { get { lock (_gate) return _serverScans.Count == 0 ? null : _serverScans.Values.Max(); } }

    public bool NeedsServerScan(int serverId, DateTimeOffset now)
    {
        lock (_gate) return !_serverScans.TryGetValue(serverId, out var at) || !ValidTimestamp(at, now) || now - at >= ServerScanInterval;
    }

    public static bool LastKnownIsUsable(ExchangeMarketHistoricalQuote? price, DateTimeOffset now) =>
        HistoryIsUsable(price, now) && now - price!.LastSeenAt <= LastKnownPriceMaximumAge;

    /// <summary>The provider or a previous failure currently asks for no further requests.</summary>
    public bool IsDeferred(DateTimeOffset now) { lock (_gate) return _retryAt > now; }

    /// <summary>False means nothing was requested because the shared backoff is still running.</summary>
    public async Task<bool> ScanServerAsync(IExchangeMarketScanClient client, int serverId, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(client);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(serverId);
        await _fetchGate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            if (!NeedsServerScan(serverId, _clock.GetUtcNow())) return true;
            if (IsDeferred(_clock.GetUtcNow())) return false;
            try
            {
                var prices = await client.GetServerPricesAsync(serverId, cancellationToken).ConfigureAwait(false);
                cancellationToken.ThrowIfCancellationRequested();
                if (prices.IsDefault || prices.Length > MaximumQuotes || prices.Any(price => price is null || price.ServerId != serverId))
                    throw new ExchangeMarketApiException("Invalid Exchange server scan.");
                lock (_gate)
                {
                    var now = _clock.GetUtcNow();
                    foreach (var price in prices) if (HistoryIsUsable(price, now)) PutHistoricalQuote(price);
                    Prune(now);
                    _serverScans[serverId] = now;
                    ResetFailure();
                }
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested) { throw; }
            catch (Exception error) when (FetchError(error))
            {
                cancellationToken.ThrowIfCancellationRequested();
                // The scan is optional. Only an explicit provider delay may hold back live prices as well.
                if (error is ExchangeMarketApiException { RetryAfter: not null }) throw RecordFailure(error);
                throw new ExchangeMarketApiException("Exchange server scan failed.", (error as ExchangeMarketApiException)?.StatusCode, innerException: error);
            }
            Save();
            return true;
        }
        finally { _fetchGate.Release(); }
    }

    private void LoadServerScans(JsonElement? value, DateTimeOffset now)
    {
        // Optional: an unreadable entry only causes one additional scan.
        if (value is not { ValueKind: JsonValueKind.Array } element || element.GetArrayLength() > 2048) return;
        try
        {
            foreach (var scan in element.Deserialize<ServerScan[]>() ?? [])
                if (scan is { ServerId: > 0 } && ValidTimestamp(scan.ScannedAt, now)) _serverScans[scan.ServerId] = scan.ScannedAt;
        }
        catch (JsonException) { }
    }

    private sealed record ServerScan(int ServerId, DateTimeOffset ScannedAt);
}
