using System.Collections.Immutable;
using System.Globalization;
using System.Net;
using System.Net.Http.Headers;
using System.Text.Json;

namespace Soulcrest.App.Services;

/// <summary>
/// User request 2026-11-01: optional anonymous GET access to the documented Exchange API only.
/// One shared application instance serializes requests; it never accesses a game/session API.
/// </summary>
public sealed class ExchangeMarketApiClient : IExchangeMarketDetailsClient, IExchangeMarketAverageClient,
    IExchangeMarketReferenceClient, IExchangeMarketScanClient, IDisposable
{
    public const string ApiBase = "https://aion2.exchange/api/";
    public static readonly TimeSpan MinimumInterval = TimeSpan.FromSeconds(5);
    public static readonly TimeSpan RequestTimeout = TimeSpan.FromSeconds(10);
    private const int MaximumResponseBytes = 8 * 1024 * 1024;
    private readonly HttpClient _http;
    private readonly TimeProvider _clock;
    private readonly SemaphoreSlim _requests = new(1, 1);
    private long? _lastRequest;
    private DateTimeOffset _blockedUntil;
    private HttpStatusCode? _blockedStatus;
    private int _failures;

    public ExchangeMarketApiClient(TimeProvider? clock = null) : this(new HttpClientHandler
    {
        AllowAutoRedirect = false, UseCookies = false, UseDefaultCredentials = false,
        AutomaticDecompression = DecompressionMethods.GZip | DecompressionMethods.Deflate | DecompressionMethods.Brotli
    }, clock) { }

    /// <summary>Injected handlers are for isolated tests; the production handler disables redirects/cookies.</summary>
    internal ExchangeMarketApiClient(HttpMessageHandler handler, TimeProvider? clock = null)
    {
        _clock = clock ?? TimeProvider.System;
        _http = new HttpClient(handler) { Timeout = Timeout.InfiniteTimeSpan };
    }

    public async Task<ImmutableArray<ExchangeMarketServer>> GetServersAsync(CancellationToken cancellationToken)
    {
        using var document = await GetAsync("servers", cancellationToken).ConfigureAwait(false);
        try
        {
            var root = document.RootElement;
            var rows = Required(root, "servers", JsonValueKind.Array);
            if (rows.GetArrayLength() > 2048) throw Invalid();
            var result = ImmutableArray.CreateBuilder<ExchangeMarketServer>();
            var seen = new HashSet<int>();
            foreach (var row in rows.EnumerateArray())
            {
                var id = PositiveInt(row, "server_id");
                if (!seen.Add(id)) throw Invalid();
                result.Add(new(id, Text(row, "name", false), Text(row, "region", true),
                    Text(row, "region_name", true), Text(row, "faction", true), Boolean(row, "has_data"))
                    { GameServerKey = OptionalPositiveInt(row, "game_server_key") });
            }
            return result.ToImmutable();
        }
        catch (Exception error) when (error is InvalidOperationException or FormatException or KeyNotFoundException)
        { throw Invalid(error); }
    }

    public async Task<ImmutableArray<ExchangeMarketQuote>> GetQuotesAsync(int serverId,
        IReadOnlyCollection<int> itemIds, CancellationToken cancellationToken) =>
        (await GetQuoteDetailsAsync(serverId, itemIds, cancellationToken).ConfigureAwait(false)).CurrentQuotes;

    public async Task<ExchangeMarketQuoteDetails> GetQuoteDetailsAsync(int serverId,
        IReadOnlyCollection<int> itemIds, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(itemIds);
        if (serverId <= 0) throw new ArgumentOutOfRangeException(nameof(serverId));
        if (itemIds.Count > 20_000 || itemIds.Any(id => id <= 0)) throw new ArgumentOutOfRangeException(nameof(itemIds));
        cancellationToken.ThrowIfCancellationRequested();
        var result = ImmutableArray.CreateBuilder<ExchangeMarketQuote>();
        var historical = ImmutableArray.CreateBuilder<ExchangeMarketHistoricalQuote>();
        foreach (var batch in itemIds.Distinct().Order().Chunk(100))
        {
            var keys = string.Join(',', batch.Select(id => id.ToString(CultureInfo.InvariantCulture)));
            if (keys.Length > 1500) throw new ArgumentOutOfRangeException(nameof(itemIds));
            using var document = await GetAsync($"items?server={serverId.ToString(CultureInfo.InvariantCulture)}&keys={keys}&limit=100", cancellationToken).ConfigureAwait(false);
            var fetchedAt = _clock.GetUtcNow();
            try
            {
                var rows = Required(document.RootElement, "items", JsonValueKind.Array);
                if (rows.GetArrayLength() > batch.Length) throw Invalid();
                var requested = batch.ToHashSet();
                var seen = new HashSet<int>();
                foreach (var row in rows.EnumerateArray())
                {
                    var id = PositiveInt(row, "item_key");
                    if (!requested.Contains(id) || !seen.Add(id)) throw Invalid();
                    var listed = Boolean(row, "listed");
                    var listings = Required(row, "listings", JsonValueKind.Number).GetInt32();
                    if (listings < 0) throw Invalid();
                    var priceElement = row.GetProperty("price");
                    decimal? price = priceElement.ValueKind == JsonValueKind.Null ? null : priceElement.GetDecimal();
                    if (price < 0) throw Invalid();
                    // Optional history is a separate basis, never a substitute current quote.
                    if (HistoricalQuote(row, serverId, id, fetchedAt) is { } previous) historical.Add(previous);
                    // A valid absence is not a zero quote; unobserved/unlisted rows may have no time.
                    if (!listed || listings == 0 || price is null or 0) continue;
                    var capturedAt = Timestamp(row, "captured_at");
                    if (capturedAt > fetchedAt + ExchangeMarketCache.FutureSkew) throw Invalid();
                    result.Add(new(serverId, id, price.Value, listings, capturedAt, fetchedAt));
                }
            }
            catch (Exception error) when (error is InvalidOperationException or FormatException or KeyNotFoundException or OverflowException)
            { throw Invalid(error); }
        }
        return new(result.ToImmutable(), historical.ToImmutable());
    }

    public async Task<ImmutableArray<ExchangeMarketAveragePrice>> GetAveragePricesAsync(int serverId,
        IReadOnlyCollection<int> itemIds, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(itemIds);
        if (serverId <= 0) throw new ArgumentOutOfRangeException(nameof(serverId));
        if (itemIds.Count > 20_000 || itemIds.Any(id => id <= 0)) throw new ArgumentOutOfRangeException(nameof(itemIds));
        cancellationToken.ThrowIfCancellationRequested();
        var result = ImmutableArray.CreateBuilder<ExchangeMarketAveragePrice>();
        foreach (var id in itemIds.Distinct().Order())
        {
            DateTimeOffset requestedStart = default, requestedEnd = default;
            using var document = await GetAsync(now =>
            {
                requestedEnd = now.ToUniversalTime();
                if (requestedEnd <= DateTimeOffset.UnixEpoch.AddDays(1)) throw Invalid();
                requestedStart = requestedEnd.AddHours(-24);
                // The history endpoint canonicalizes to an hourly UTC start without 'to'.
                // Request that URL directly: production intentionally never follows redirects.
                var transportStart = new DateTimeOffset(requestedStart.Year, requestedStart.Month, requestedStart.Day,
                    requestedStart.Hour, 0, 0, TimeSpan.Zero);
                return $"items/{id.ToString(CultureInfo.InvariantCulture)}/prices?server={serverId.ToString(CultureInfo.InvariantCulture)}"
                    + "&from=" + Uri.EscapeDataString(transportStart.ToString("yyyy-MM-dd'T'HH:mm:ss'Z'", CultureInfo.InvariantCulture))
                    + "&bucket=raw";
            }, cancellationToken, allowMissingItem: true).ConfigureAwait(false);
            if (document is null) continue;
            var fetchedAt = _clock.GetUtcNow();
            try
            {
                var root = document.RootElement;
                if (PositiveInt(root, "item_key") != id || Text(root, "bucket", false) != "raw" || Boolean(root, "auto")) throw Invalid();
                var points = Required(root, "points", JsonValueKind.Array);
                if (points.GetArrayLength() > 20_000) throw Invalid();
                var start = Timestamp(root, "range_start");
                var end = Timestamp(root, "range_end");
                var rounding = TimeSpan.FromSeconds(1);
                // The provider also caches history responses. Use its actual fresh endpoint
                // for a complete rolling day; never label missing upper coverage as current.
                var windowEnd = end < requestedEnd ? end : requestedEnd;
                var windowStart = windowEnd.AddHours(-24);
                if (start - windowStart > rounding || windowStart - start > TimeSpan.FromHours(1)
                    || end - requestedEnd > ExchangeMarketCache.FutureSkew || end <= start
                    || end - fetchedAt > ExchangeMarketCache.FutureSkew || fetchedAt - end > ExchangeMarketCache.FetchTtl
                    || fetchedAt <= DateTimeOffset.UnixEpoch) throw Invalid();
                var summary = Required(root, "summary", JsonValueKind.Object);
                var samples = Required(summary, "samples", JsonValueKind.Number).GetInt32();
                if (samples < 0) throw Invalid();
                var average = summary.GetProperty("avg");
                if (average.ValueKind == JsonValueKind.Null) continue;
                var amount = average.GetDecimal();
                if (samples == 0 || amount <= 0) throw Invalid();
                if (points.GetArrayLength() != samples) throw Invalid();
                var timestamps = new HashSet<DateTimeOffset>();
                decimal sum = 0;
                var included = 0;
                foreach (var point in points.EnumerateArray())
                {
                    var at = Timestamp(point, "ts");
                    var low = Required(point, "low", JsonValueKind.Number).GetDecimal();
                    if (!timestamps.Add(at) || at < start || at >= end || at - fetchedAt > ExchangeMarketCache.FutureSkew
                        || PositiveInt(point, "samples") != 1 || PositiveInt(point, "listings") <= 0
                        || low <= 0 || Required(point, "high", JsonValueKind.Number).GetDecimal() != low
                        || Required(point, "avg", JsonValueKind.Number).GetDecimal() != low
                        || Required(point, "close", JsonValueKind.Number).GetDecimal() != low) throw Invalid();
                    if (at < windowStart || at >= windowEnd) continue;
                    sum = checked(sum + low);
                    included++;
                }
                if (included != 0)
                    result.Add(new(serverId, id, sum / included, included, windowStart, windowEnd, fetchedAt));
            }
            catch (Exception error) when (error is InvalidOperationException or FormatException or KeyNotFoundException or OverflowException)
            { throw Invalid(error); }
        }
        return result.ToImmutable();
    }

    public async Task<ImmutableArray<ExchangeMarketHistoricalQuote>> GetServerPricesAsync(int serverId, CancellationToken cancellationToken)
    {
        const int pageSize = 1000, maximumItems = 20_000;
        if (serverId <= 0) throw new ArgumentOutOfRangeException(nameof(serverId));
        var result = new Dictionary<int, ExchangeMarketHistoricalQuote>();
        for (var offset = 0; ; offset += pageSize)
        {
            using var document = await GetAsync($"items?server={serverId.ToString(CultureInfo.InvariantCulture)}&sort=key&order=asc&limit="
                + pageSize.ToString(CultureInfo.InvariantCulture) + "&offset=" + offset.ToString(CultureInfo.InvariantCulture),
                cancellationToken).ConfigureAwait(false);
            var fetchedAt = _clock.GetUtcNow();
            try
            {
                var total = Required(document.RootElement, "total", JsonValueKind.Number).GetInt32();
                var rows = Required(document.RootElement, "items", JsonValueKind.Array);
                var count = rows.GetArrayLength();
                if (total is < 0 or > maximumItems || count > pageSize) throw Invalid();
                foreach (var row in rows.EnumerateArray())
                {
                    var id = PositiveInt(row, "item_key");
                    // The list can shift by an item between two pages; the later page simply wins.
                    if (HistoricalQuote(row, serverId, id, fetchedAt) is { } price) result[id] = price;
                }
                if (offset + count >= total) return [.. result.Values];
                if (count < pageSize) throw Invalid();
            }
            catch (Exception error) when (error is InvalidOperationException or FormatException or KeyNotFoundException or OverflowException)
            { throw Invalid(error); }
        }
    }

    public async Task<ExchangeMarketReferencePrice> GetReferencePriceAsync(int serverId, int itemId, CancellationToken cancellationToken)
    {
        if (serverId <= 0) throw new ArgumentOutOfRangeException(nameof(serverId));
        if (itemId <= 0) throw new ArgumentOutOfRangeException(nameof(itemId));
        using var document = await GetAsync(_ => $"items/{itemId.ToString(CultureInfo.InvariantCulture)}/prices?server="
            + serverId.ToString(CultureInfo.InvariantCulture) + "&range=30d&bucket=raw",
            cancellationToken, allowMissingItem: true).ConfigureAwait(false);
        var fetchedAt = _clock.GetUtcNow();
        if (document is null) return new(serverId, itemId, 0, 0, fetchedAt, 0);
        try
        {
            var root = document.RootElement;
            if (PositiveInt(root, "item_key") != itemId || Text(root, "bucket", false) != "raw") throw Invalid();
            var points = Required(root, "points", JsonValueKind.Array);
            if (points.GetArrayLength() > 20_000) throw Invalid();
            var prices = new List<decimal>(points.GetArrayLength());
            var timestamps = new HashSet<DateTimeOffset>();
            foreach (var point in points.EnumerateArray())
            {
                var at = Timestamp(point, "ts");
                var low = Required(point, "low", JsonValueKind.Number).GetDecimal();
                if (low <= 0 || !timestamps.Add(at) || at - fetchedAt > ExchangeMarketCache.FutureSkew) throw Invalid();
                prices.Add(low);
            }
            if (prices.Count == 0) return new(serverId, itemId, 0, 0, fetchedAt, 0);
            prices.Sort();
            var middle = prices.Count / 2;
            var median = prices.Count % 2 == 1 ? prices[middle] : (prices[middle - 1] + prices[middle]) / 2;
            return new(serverId, itemId, median, prices.Count, fetchedAt, prices.Distinct().Count());
        }
        catch (Exception error) when (error is InvalidOperationException or FormatException or KeyNotFoundException
            or OverflowException or ExchangeMarketApiException)
        { throw new ExchangeMarketApiException("Exchange price history is invalid.", innerException: error) { ResourceOnly = true }; }
    }

    private async Task<JsonDocument> GetAsync(string relativePath, CancellationToken cancellationToken) =>
        await GetAsync(_ => relativePath, cancellationToken, allowMissingItem: false).ConfigureAwait(false) ?? throw Invalid();

    /// <summary>Null only for the provider's explicit item absence; any other failure still throws.</summary>
    private async Task<JsonDocument?> GetAsync(Func<DateTimeOffset, string> relativePath, CancellationToken cancellationToken,
        bool allowMissingItem)
    {
        await _requests.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            var now = _clock.GetUtcNow();
            if (now < _blockedUntil)
                throw new ExchangeMarketApiException("Exchange API retry is deferred.", _blockedStatus, _blockedUntil - now);
            if (_lastRequest is { } previous)
            {
                var remaining = MinimumInterval - _clock.GetElapsedTime(previous);
                if (remaining > TimeSpan.Zero)
                    await Task.Delay(remaining, _clock, cancellationToken).ConfigureAwait(false);
            }
            cancellationToken.ThrowIfCancellationRequested();
            var path = relativePath(_clock.GetUtcNow());
            _lastRequest = _clock.GetTimestamp();
            using var deadline = new CancellationTokenSource(RequestTimeout, _clock);
            using var linked = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, deadline.Token);
            using var request = new HttpRequestMessage(HttpMethod.Get, new Uri(new Uri(ApiBase), path));
            request.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("application/json"));
            request.Headers.UserAgent.Add(new ProductInfoHeaderValue("Soulcrest", "1.0"));
            try
            {
                using var response = await _http.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, linked.Token).ConfigureAwait(false);
                if (response.RequestMessage?.RequestUri is { } finalUri &&
                    (finalUri.Scheme != "https" || finalUri.Host != "aion2.exchange" || !finalUri.IsDefaultPort)) throw Invalid();
                if (!response.IsSuccessStatusCode)
                {
                    if (allowMissingItem && response.StatusCode == HttpStatusCode.NotFound
                        && await IsMissingItemAsync(response, linked.Token).ConfigureAwait(false))
                    { _failures = 0; return null; }
                    TimeSpan? retry = null;
                    if (response.StatusCode is HttpStatusCode.TooManyRequests or HttpStatusCode.RequestTimeout || (int)response.StatusCode >= 500)
                    {
                        _failures = Math.Min(_failures + 1, 5);
                        var header = response.Headers.RetryAfter;
                        retry = header?.Delta ?? (header?.Date is { } at ? at - _clock.GetUtcNow() : null);
                        // The provider's Retry-After is a minimum, even when it exceeds our own backoff cap.
                        retry = retry is { } providerDelay && providerDelay >= TimeSpan.Zero
                            ? TimeSpan.FromSeconds(Math.Max(5, providerDelay.TotalSeconds))
                            : TimeSpan.FromSeconds(Math.Min(600, 30 * Math.Pow(2, _failures - 1)));
                        now = _clock.GetUtcNow();
                        _blockedUntil = retry.Value.Ticks > DateTimeOffset.MaxValue.UtcTicks - now.UtcTicks
                            ? DateTimeOffset.MaxValue : now + retry.Value;
                        _blockedStatus = response.StatusCode;
                    }
                    throw new ExchangeMarketApiException($"Exchange API returned HTTP {(int)response.StatusCode}.", response.StatusCode, retry);
                }
                var media = response.Content.Headers.ContentType?.MediaType;
                if (media is null || !(media.Equals("application/json", StringComparison.OrdinalIgnoreCase) || media.EndsWith("+json", StringComparison.OrdinalIgnoreCase))) throw Invalid();
                if (response.Content.Headers.ContentLength > MaximumResponseBytes) throw Invalid();
                await using var stream = await response.Content.ReadAsStreamAsync(linked.Token).ConfigureAwait(false);
                using var buffer = new MemoryStream();
                var chunk = new byte[16 * 1024];
                int length;
                while ((length = await stream.ReadAsync(chunk, linked.Token).ConfigureAwait(false)) != 0)
                {
                    if (buffer.Length + length > MaximumResponseBytes) throw Invalid();
                    buffer.Write(chunk, 0, length);
                }
                var document = JsonDocument.Parse(buffer.ToArray(), new JsonDocumentOptions { MaxDepth = 32 });
                try { NoDuplicates(document.RootElement); }
                catch { document.Dispose(); throw; }
                _failures = 0;
                return document;
            }
            catch (OperationCanceledException error) when (!cancellationToken.IsCancellationRequested)
            { throw new ExchangeMarketApiException("Exchange API request timed out.", innerException: error); }
            catch (HttpRequestException error)
            { throw new ExchangeMarketApiException("Exchange API is unavailable.", innerException: error); }
            catch (IOException error)
            { throw new ExchangeMarketApiException("Exchange API response could not be read.", innerException: error); }
            catch (JsonException error) { throw Invalid(error); }
        }
        finally { _requests.Release(); }
    }

    // An item the market never saw is a valid answer. A generic 404 (moved endpoint) stays a failure.
    private static async Task<bool> IsMissingItemAsync(HttpResponseMessage response, CancellationToken cancellationToken)
    {
        const int maximumBytes = 1024;
        if (response.Content.Headers.ContentType?.MediaType != "application/json"
            || response.Content.Headers.ContentLength > maximumBytes) return false;
        await using var stream = await response.Content.ReadAsStreamAsync(cancellationToken).ConfigureAwait(false);
        var body = new byte[maximumBytes + 1];
        var length = await stream.ReadAtLeastAsync(body, body.Length, throwOnEndOfStream: false, cancellationToken).ConfigureAwait(false);
        if (length > maximumBytes) return false;
        try
        {
            using var document = JsonDocument.Parse(body.AsMemory(0, length));
            return document.RootElement.ValueKind == JsonValueKind.Object
                && document.RootElement.TryGetProperty("detail", out var detail) && detail.ValueKind == JsonValueKind.String
                && detail.GetString() == "no market data for this item";
        }
        catch (JsonException) { return false; }
    }

    private static void NoDuplicates(JsonElement value)
    {
        if (value.ValueKind == JsonValueKind.Object)
        {
            var keys = new HashSet<string>(StringComparer.Ordinal);
            foreach (var property in value.EnumerateObject())
            {
                if (!keys.Add(property.Name)) throw Invalid();
                NoDuplicates(property.Value);
            }
        }
        else if (value.ValueKind == JsonValueKind.Array)
            foreach (var item in value.EnumerateArray()) NoDuplicates(item);
    }

    private static JsonElement Required(JsonElement value, string key, JsonValueKind kind)
    {
        var result = value.GetProperty(key);
        if (result.ValueKind != kind) throw Invalid();
        return result;
    }
    private static int PositiveInt(JsonElement value, string key)
    {
        var result = Required(value, key, JsonValueKind.Number).GetInt32();
        return result > 0 ? result : throw Invalid();
    }
    /// <summary>
    /// The native game-server key only bridges the own server to a market row. A missing, null or unusable key keeps
    /// that single row unmapped (unknown) instead of rejecting the whole catalogue and backing off price requests.
    /// </summary>
    private static int? OptionalPositiveInt(JsonElement value, string key) =>
        value.TryGetProperty(key, out var element) && element.ValueKind == JsonValueKind.Number
            && element.TryGetInt32(out var result) && result > 0 ? result : null;
    private static bool Boolean(JsonElement value, string key) => value.GetProperty(key).GetBoolean();
    private static string Text(JsonElement value, string key, bool nullable)
    {
        var element = value.GetProperty(key);
        if (nullable && element.ValueKind == JsonValueKind.Null) return "";
        var text = element.GetString();
        if (text is null || text.Length > 256 || text.Any(char.IsControl) || (!nullable && string.IsNullOrWhiteSpace(text))) throw Invalid();
        return text;
    }
    private static DateTimeOffset Timestamp(JsonElement value, string key)
    {
        var element = Required(value, key, JsonValueKind.String);
        return TryTimestamp(element, out var time) ? time : throw Invalid();
    }
    private static bool TryTimestamp(JsonElement element, out DateTimeOffset time)
    {
        time = default;
        if (element.ValueKind != JsonValueKind.String) return false;
        var text = element.GetString()!;
        if (text.Length > 40 || !(text.EndsWith('Z') || (text.Length >= 6 && text[^6] is '+' or '-' && text[^3] == ':')) ||
            !element.TryGetDateTimeOffset(out time) || time <= DateTimeOffset.UnixEpoch) return false;
        time = time.ToUniversalTime();
        return true;
    }
    private static ExchangeMarketHistoricalQuote? HistoricalQuote(JsonElement row, int serverId, int itemId, DateTimeOffset fetchedAt)
    {
        if (!row.TryGetProperty("last_price", out var price) || price.ValueKind != JsonValueKind.Number
            || !price.TryGetDecimal(out var amount) || amount <= 0
            || !row.TryGetProperty("last_seen_at", out var seen) || !TryTimestamp(seen, out var lastSeenAt)
            || lastSeenAt - fetchedAt > ExchangeMarketCache.FutureSkew) return null;
        // User request 2026-11-08: old historical observations stay explicitly dated;
        // the current quote's two-hour source limit does not apply to this DTO.
        return new(serverId, itemId, amount, lastSeenAt, fetchedAt);
    }
    private static ExchangeMarketApiException Invalid(Exception? error = null) =>
        new("Exchange API response is invalid.", innerException: error);

    public void Dispose() => _http.Dispose();
}
