using System.Collections.Immutable;
using System.Net.Http;
using Soulcrest.App.Components;
using Soulcrest.App.Network;
using Soulcrest.Core.Network;

namespace Soulcrest.App.Services;

public enum CombatWingPriceStatus { Disabled, NoServer, ServerNotListed, Loading, Ready, Failed }

public sealed record CombatWingPriceSnapshot(CombatWingPriceStatus Status, string? ServerName, ImmutableDictionary<int, ExchangeMarketQuote> Quotes)
{
    public static readonly CombatWingPriceSnapshot Empty = new(CombatWingPriceStatus.NoServer, null, ImmutableDictionary<int, ExchangeMarketQuote>.Empty);
}

/// <summary>One morph material at the lowest current unit price. A missing price is only a missing offer while the status is Ready.</summary>
public sealed record CombatWingPriceRow(CombatWingMaterial Material, bool Tradable, decimal? UnitPrice)
{
    public decimal? Total => UnitPrice * Material.Count;
}

/// <summary>
/// User request 2026-12-27: current market price of the wings that are morphed from tradable materials.
/// Uses the shared Exchange client and cache for the market of the own character; asks only while a price is shown.
/// </summary>
public sealed class CombatWingPriceService
{
    private readonly Func<(string? ProfileId, int? OwnServer)> _context;
    private readonly SettingsService _settings;
    private readonly IExchangeMarketClient _client;
    private readonly ExchangeMarketCache _cache;
    private readonly TimeProvider _clock;
    private volatile bool _loading, _failed;
    private volatile ServerAnswer? _answer;
    private volatile ExchangeMarketProfileSettings? _notListed;

    /// <summary>The last time the provider answered for every material of this market.</summary>
    private sealed record ServerAnswer(int ServerId, DateTimeOffset At);

    public CombatWingPriceService(SettingsService settings, IExchangeMarketClient client, ExchangeMarketCache cache,
        INetworkFarmSource source, ExplorationService profiles)
        : this(settings, client, cache, () =>
        {
            var own = source.Running ? source is NetworkLootService native ? native.OwnCharacterSnapshot : source.OwnCharacter : null;
            return Context(own, profiles);
        }) { }

    /// <summary>The logged-in character first; without a login the saved profile the character pages show.</summary>
    internal static (string? ProfileId, int? OwnServer) Context(OwnCharacterContext? own, ExplorationService profiles) =>
        own is null ? (profiles.ViewedId, null) : (profiles.TryGetBoundCharacter(own)?.ProfileId, own.Identity.ServerId);

    internal CombatWingPriceService(SettingsService settings, IExchangeMarketClient client, ExchangeMarketCache cache,
        Func<(string? ProfileId, int? OwnServer)> context, TimeProvider? clock = null)
    { _settings = settings; _client = client; _cache = cache; _context = context; _clock = clock ?? TimeProvider.System; }

    /// <summary>Every material that can be bought; bound ones are never sent to the provider.</summary>
    internal static ImmutableArray<int> MarketItems { get; } = CombatWingOriginCatalog.Default.Wings.Values
        .SelectMany(wing => wing.Routes).Where(route => route.Kind == "SubstanceMorph").SelectMany(route => route.Materials)
        .Select(material => material.ItemId).Where(Tradable).Distinct().Order().ToImmutableArray();

    internal static bool Tradable(int itemId) => !OverlayEditorMarketItemFacts.ForItem(itemId).Excluded;

    public CombatWingPriceSnapshot Snapshot
    {
        get
        {
            if (!_settings.Current.OnlineMarketPricesEnabled) return CombatWingPriceSnapshot.Empty with { Status = CombatWingPriceStatus.Disabled };
            var model = Model();
            if (!model.HasServerSelection) return CombatWingPriceSnapshot.Empty;
            if (Server(model) is not { } server)
                return CombatWingPriceSnapshot.Empty with { Status = _notListed == model ? CombatWingPriceStatus.ServerNotListed : Pending() };
            var quotes = MarketItems.Select(id => _cache.GetQuote(server.ServerId, id)).OfType<ExchangeMarketQuote>()
                .ToImmutableDictionary(quote => quote.ItemId);
            return new(Answered(server) ? CombatWingPriceStatus.Ready : Pending(), server.Name, quotes);
        }
    }

    /// <summary>
    /// One complete answer is kept for ten minutes, including missing offers: the shared cache alone would ask again
    /// for those every minute.
    /// </summary>
    public async Task RefreshAsync(CancellationToken cancellationToken = default)
    {
        var model = Model();
        if (!_settings.Current.OnlineMarketPricesEnabled || !model.HasServerSelection) return;
        if (Server(model) is { } known && Answered(known)) return;
        _loading = true;
        try
        {
            if (Server(model) is null) await _cache.GetServersAsync(_client, cancellationToken).ConfigureAwait(false);
            if (Server(model) is { } server)
            {
                await _cache.GetQuotesAsync(_client, server.ServerId, MarketItems, cancellationToken).ConfigureAwait(false);
                _answer = new(server.ServerId, _clock.GetUtcNow());
                _notListed = null;
            }
            else _notListed = model;
            _failed = false;
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested) { throw; }
        catch (Exception error) when (error is ExchangeMarketApiException or HttpRequestException or IOException or TimeoutException
            or OperationCanceledException) { _failed = true; }
        finally { _loading = false; }
    }

    internal static ImmutableArray<CombatWingPriceRow> Rows(CombatWingRoute route, CombatWingPriceSnapshot prices) =>
        route.Materials.Select(material => new CombatWingPriceRow(material, Tradable(material.ItemId),
            prices.Quotes.GetValueOrDefault(material.ItemId)?.UnitPrice)).ToImmutableArray();

    /// <summary>Known only when every material has a current price.</summary>
    internal static decimal? Total(ImmutableArray<CombatWingPriceRow> rows) =>
        rows.IsDefaultOrEmpty || rows.Any(row => row.Total is null) ? null : rows.Sum(row => row.Total);

    /// <summary>Already known prices of this wing stay visible while the other materials are still open.</summary>
    internal static CombatWingPriceStatus Status(ImmutableArray<CombatWingPriceRow> rows, CombatWingPriceSnapshot prices) =>
        prices.Status is CombatWingPriceStatus.Loading or CombatWingPriceStatus.Failed && Total(rows) is not null
            ? CombatWingPriceStatus.Ready : prices.Status;

    private bool Answered(ExchangeMarketServer server) => _answer is { } answer && answer.ServerId == server.ServerId
        && _clock.GetUtcNow() - answer.At is var age && age >= TimeSpan.Zero && age < ExchangeMarketCache.FetchTtl;

    private CombatWingPriceStatus Pending() => _failed && !_loading ? CombatWingPriceStatus.Failed : CombatWingPriceStatus.Loading;

    private ExchangeMarketProfileSettings Model()
    {
        var (profile, own) = _context();
        return own is null ? _settings.GetExchangeMarketProfile(profile) : _settings.GetExchangeMarketProfileForOwnServer(profile, own);
    }

    private ExchangeMarketServer? Server(ExchangeMarketProfileSettings model)
    {
        var matches = _cache.GetServers().Where(server => server.ServerId == model.ServerId && server.Region == model.Region
            && server.Faction == model.Faction).ToArray();
        return matches.Length == 1 ? matches[0] : null;
    }
}
