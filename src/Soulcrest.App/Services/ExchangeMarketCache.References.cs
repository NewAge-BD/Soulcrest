using System.Text.Json;

namespace Soulcrest.App.Services;

public sealed partial class ExchangeMarketCache
{
    /// <summary>User decision 2026-12-31: stored on disk; a 30-day median is renewed weekly like the server scan.</summary>
    public static readonly TimeSpan ReferenceTtl = TimeSpan.FromDays(7);
    /// <summary>Too little history may become enough within a day.</summary>
    public static readonly TimeSpan InsufficientReferenceTtl = TimeSpan.FromDays(1);
    private readonly Dictionary<(int Server, int Item), ExchangeMarketReferencePrice> _references = [];

    /// <summary>A due median stays usable while its renewal is pending or the provider is unreachable.</summary>
    public static readonly TimeSpan ReferenceMaximumAge = TimeSpan.FromDays(30);

    private long _referenceVersion;
    /// <summary>Changes with every new reference price, so saved sessions look again only then.</summary>
    public long ReferenceVersion { get { lock (_gate) return _referenceVersion; } }

    /// <summary>Also returns a due median and a known lack of history; null only means no usable lookup.</summary>
    public ExchangeMarketReferencePrice? GetReferencePrice(int serverId, int itemId)
    {
        lock (_gate) return _references.TryGetValue((serverId, itemId), out var price)
            && ReferenceIsUsable(price, _clock.GetUtcNow()) ? price : null;
    }

    public bool IsReferencePriceFresh(int serverId, int itemId)
    {
        lock (_gate) return _references.TryGetValue((serverId, itemId), out var price) && ReferenceIsFresh(price, _clock.GetUtcNow());
    }

    public async Task<ExchangeMarketReferencePrice> GetReferencePriceAsync(IExchangeMarketReferenceClient client,
        int serverId, int itemId, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(client);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(serverId);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(itemId);
        await _fetchGate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            if (IsReferencePriceFresh(serverId, itemId) && GetReferencePrice(serverId, itemId) is { } cached) return cached;
            lock (_gate) ThrowIfDeferred(_clock.GetUtcNow());
            ExchangeMarketReferencePrice price;
            try
            {
                price = await client.GetReferencePriceAsync(serverId, itemId, cancellationToken).ConfigureAwait(false);
                cancellationToken.ThrowIfCancellationRequested();
                if (price is null || price.ServerId != serverId || price.ItemId != itemId || !ReferenceIsValid(price)
                    || !ReferenceIsFresh(price, _clock.GetUtcNow()))
                    throw new ExchangeMarketApiException("Invalid Exchange reference response.") { ResourceOnly = true };
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested) { throw; }
            // One unusable history says nothing about the provider: no shared backoff for live prices.
            catch (ExchangeMarketApiException error) when (error.ResourceOnly) { throw; }
            catch (Exception error) when (FetchError(error))
            {
                cancellationToken.ThrowIfCancellationRequested();
                throw RecordFailure(error);
            }
            lock (_gate)
            {
                var now = _clock.GetUtcNow();
                foreach (var key in _references.Where(pair => !ReferenceIsUsable(pair.Value, now)).Select(pair => pair.Key).ToArray())
                    _references.Remove(key);
                _references[(serverId, itemId)] = price;
                _referenceVersion++;
                ResetFailure();
            }
            Save();
            return price;
        }
        finally { _fetchGate.Release(); }
    }

    private static bool ReferenceIsFresh(ExchangeMarketReferencePrice price, DateTimeOffset now) =>
        ValidTimestamp(price.FetchedAt, now) && now - price.FetchedAt
            <= (ExchangeMarketOutlierFilter.Sufficient(price) ? ReferenceTtl : InsufficientReferenceTtl);

    private static bool ReferenceIsUsable(ExchangeMarketReferencePrice price, DateTimeOffset now) =>
        ValidTimestamp(price.FetchedAt, now) && now - price.FetchedAt <= ReferenceMaximumAge;

    private static bool ReferenceIsValid(ExchangeMarketReferencePrice price) => price.ServerId > 0 && price.ItemId > 0
        && price.Samples >= 0 && price.MedianUnitPrice >= 0 && price.Samples > 0 == price.MedianUnitPrice > 0
        && price.Samples > 0 == price.Prices > 0 && price.Prices <= price.Samples;

    private void LoadReferences(JsonElement? value, DateTimeOffset now)
    {
        // Optional: unreadable entries are only requested again.
        if (value is not { ValueKind: JsonValueKind.Array } element || element.GetArrayLength() > MaximumQuotes) return;
        try
        {
            foreach (var price in element.Deserialize<ExchangeMarketReferencePrice[]>() ?? [])
                if (price is not null && ReferenceIsValid(price) && ReferenceIsUsable(price, now))
                    _references[(price.ServerId, price.ItemId)] = price;
        }
        catch (JsonException) { }
    }
}
