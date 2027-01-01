using System.Collections.Immutable;
using System.Net;

namespace Soulcrest.App.Services;

public sealed record ExchangeMarketServer(int ServerId, string Name, string Region, string RegionName,
    string Faction, bool HasData)
{
    /// <summary>Explicit provider mapping to the native own-character server key; distinct from ServerId.</summary>
    public int? GameServerKey { get; init; }
}

/// <summary>A captured lowest listed unit price, not a sale, variant appraisal or wallet transaction.</summary>
public sealed record ExchangeMarketQuote(int ServerId, int ItemId, decimal UnitPrice, int Listings,
    DateTimeOffset CapturedAt, DateTimeOffset FetchedAt);

/// <summary>A past listed unit price. It never represents a currently available offer.</summary>
public sealed record ExchangeMarketHistoricalQuote(int ServerId, int ItemId, decimal UnitPrice,
    DateTimeOffset LastSeenAt, DateTimeOffset FetchedAt);

public sealed record ExchangeMarketQuoteDetails(ImmutableArray<ExchangeMarketQuote> CurrentQuotes,
    ImmutableArray<ExchangeMarketHistoricalQuote> HistoricalQuotes);

/// <summary>Mean of provider raw cheapest-unit-price observations in one exact rolling 24-hour window.</summary>
public sealed record ExchangeMarketAveragePrice(int ServerId, int ItemId, decimal UnitPrice, int Samples,
    DateTimeOffset RangeStart, DateTimeOffset RangeEnd, DateTimeOffset FetchedAt);

public interface IExchangeMarketAverageClient
{
    Task<ImmutableArray<ExchangeMarketAveragePrice>> GetAveragePricesAsync(int serverId, IReadOnlyCollection<int> itemIds,
        CancellationToken cancellationToken);
}

/// <summary>
/// Median of the provider's raw cheapest-unit-price observations over 30 days; zero samples mean no known history.
/// Prices counts the distinct unit prices behind it.
/// </summary>
public sealed record ExchangeMarketReferencePrice(int ServerId, int ItemId, decimal MedianUnitPrice, int Samples,
    DateTimeOffset FetchedAt, int Prices);

public interface IExchangeMarketScanClient
{
    /// <summary>The last known unit price of every item one server ever listed.</summary>
    Task<ImmutableArray<ExchangeMarketHistoricalQuote>> GetServerPricesAsync(int serverId, CancellationToken cancellationToken);
}

public interface IExchangeMarketReferenceClient
{
    Task<ExchangeMarketReferencePrice> GetReferencePriceAsync(int serverId, int itemId, CancellationToken cancellationToken);
}

public interface IExchangeMarketClient
{
    Task<ImmutableArray<ExchangeMarketServer>> GetServersAsync(CancellationToken cancellationToken);
    Task<ImmutableArray<ExchangeMarketQuote>> GetQuotesAsync(int serverId, IReadOnlyCollection<int> itemIds,
        CancellationToken cancellationToken);
}

public interface IExchangeMarketDetailsClient : IExchangeMarketClient
{
    Task<ExchangeMarketQuoteDetails> GetQuoteDetailsAsync(int serverId, IReadOnlyCollection<int> itemIds,
        CancellationToken cancellationToken);
}

public sealed class ExchangeMarketApiException(string message, HttpStatusCode? statusCode = null,
    TimeSpan? retryAfter = null, Exception? innerException = null) : Exception(message, innerException)
{
    public HttpStatusCode? StatusCode { get; } = statusCode;
    public TimeSpan? RetryAfter { get; } = retryAfter;
    /// <summary>The provider answered, but this one resource is unusable; other requests need no backoff.</summary>
    public bool ResourceOnly { get; init; }
}
