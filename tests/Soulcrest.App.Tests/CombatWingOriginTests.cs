using System.Collections.Immutable;
using Soulcrest.App.Components;
using Soulcrest.App.Services;
using Xunit;

namespace Soulcrest.App.Tests;

[Collection("Settings file")]
public sealed class CombatWingOriginTests
{
    private const string Profile = "aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa";
    internal static readonly ExchangeMarketServer Market = new(11301, "Synthetic market", "EU", "Europe", "Elyos", true) { GameServerKey = 1301 };
    private const string Morph = "{\"kind\":\"SubstanceMorph\",\"nameDe\":\"Ort\",\"nameEn\":\"Place\",\"detailDe\":null,\"detailEn\":null,"
        + "\"price\":null,\"currencyDe\":null,\"currencyEn\":null,\"materials\":[{\"itemId\":5,\"nameDe\":\"Teil\",\"nameEn\":\"Part\",\"count\":1}]}";
    private static string Document(string routes) => "{\"schema\":1,\"metadataBuild\":26425393,\"referenceOnly\":true,"
        + "\"doesNotEstablishAvailabilityOwnershipOrCompletion\":true,\"wings\":[{\"id\":42,\"routes\":[" + routes + "]}]}";

    [Fact]
    public void EveryWingHasAnEntryAndBothFactionsShareTheSameOrigins()
    {
        var origins = CombatWingOriginCatalog.Default; var wings = CombatWingDisplayCatalog.Default;
        Assert.Equal(wings.MetadataBuild, origins.MetadataBuild);
        Assert.Equal(wings.Entries.Keys.Order(), origins.Wings.Keys.Order());
        Assert.Equal(82, origins.Wings.Values.Count(wing => wing.Routes.Count > 0));
        string[] Faction(string race) => [.. wings.Entries.Values.Where(wing => wing.Race == race)
            .Select(wing => wing.NameEn + ":" + string.Join(',', origins.Find(wing.Id)!.Routes.Select(route => route.Kind + route.Price))).Order()];
        Assert.Equal(Faction("Light"), Faction("Dark"));
    }

    [Theory] // The user's own examples, 2026-12-27.
    [InlineData(1200, "Black Fragment Wings", "Krao Cave")]
    [InlineData(400400, "Blue Wave Wings", "Draupnir")]
    [InlineData(500200, "Ancient Aullaeu Wings", "Urugugu Canyon")]
    [InlineData(201900, "Dark Veil Wings", "Ferocious Horn Den")]
    public void ConquestWingsNameTheirDungeonAndMaterials(int suffix, string wing, string dungeon)
    {
        foreach (var faction in new[] { 30_000_000, 40_000_000 })
        {
            var id = faction + (suffix == 1200 ? 101200 : suffix);
            Assert.Equal(wing, CombatWingDisplayCatalog.Default.Find(id)!.NameEn);
            var route = Assert.Single(CombatWingOriginCatalog.Default.Find(id)!.Routes);
            Assert.Equal(("SubstanceMorph", dungeon, "Conquest: Normal · Hard"), (route.Kind, route.NameEn, route.DetailEn));
            Assert.Equal([("Sealed " + wing, 1), ("Radiant Odyle", 10)], route.Materials.Select(material => (material.NameEn, material.Count)));
        }
    }

    [Fact]
    public void InvalidOriginsAreRejected()
    {
        Assert.Single(CombatWingOriginCatalog.FromJson(Document(Morph)).Find(42)!.Routes);
        foreach (var broken in new[] { Morph.Replace("SubstanceMorph", "Guess"), Morph.Replace("\"count\":1", "\"count\":0"),
            Morph.Replace("\"itemId\":5", "\"itemId\":0"), Morph.Replace("\"detailDe\":null", "\"detailDe\":\"x\""),
            Morph.Replace("\"price\":null", "\"price\":3"), Morph.Replace("\"nameDe\":\"Ort\"", "\"nameDe\":\"<b>\""),
            Morph.Replace("\"price\":null", "\"extra\":1,\"price\":null") })
            Assert.Throws<InvalidDataException>(() => CombatWingOriginCatalog.FromJson(Document(broken)));
    }

    [Fact]
    public async Task PriceAddsTheSealedWingsAndTenOdyleOfTheOwnServer()
    {
        using var f = new PriceFixture();
        Assert.Equal(CombatWingPriceStatus.Loading, f.Service.Snapshot.Status);
        await f.Service.RefreshAsync(); await f.Service.RefreshAsync();
        Assert.Equal(1, f.Client.QuoteCalls);
        Assert.Equal(Market.ServerId, f.Client.Server);
        Assert.DoesNotContain(632540011, f.Client.Requested); // bound, never sent online
        Assert.Equal(11, f.Client.Requested.Length);
        var state = f.Service.Snapshot;
        Assert.Equal((CombatWingPriceStatus.Ready, Market.Name), (state.Status, state.ServerName));
        Assert.Equal(10_709_975m, CombatWingPriceService.Total(CombatWingPriceService.Rows(Route(30201900), state)));
    }

    [Fact]
    public async Task MissingOrBoundMaterialsLeaveTheTotalUnknown()
    {
        using var f = new PriceFixture();
        f.Client.Prices = f.Client.Prices.Remove(602460006);
        await f.Service.RefreshAsync();
        var rows = CombatWingPriceService.Rows(Route(30201900), f.Service.Snapshot);
        Assert.Null(CombatWingPriceService.Total(rows));
        Assert.Equal([(true, (decimal?)null), (true, 10_229_980m)], rows.Select(row => (row.Tradable, row.Total)));
        var bound = CombatWingPriceService.Rows(Route(30500100), f.Service.Snapshot);
        Assert.False(bound[0].Tradable); Assert.Null(CombatWingPriceService.Total(bound));
    }

    [Fact]
    public async Task OtherServerDisabledPricesAndOutagesNeverShowAForeignPrice()
    {
        using var f = new PriceFixture();
        f.OwnServer = 1302;
        await f.Service.RefreshAsync();
        Assert.Equal(CombatWingPriceStatus.NoServer, f.Service.Snapshot.Status);
        f.OwnServer = 1301; f.Settings.Current.OnlineMarketPricesEnabled = false;
        await f.Service.RefreshAsync();
        Assert.Equal(CombatWingPriceStatus.Disabled, f.Service.Snapshot.Status);
        Assert.Equal(0, f.Client.QuoteCalls);
        f.Settings.Current.OnlineMarketPricesEnabled = true; f.Client.Fail = true;
        await f.Service.RefreshAsync();
        Assert.Equal(CombatWingPriceStatus.Failed, f.Service.Snapshot.Status);
        Assert.Empty(f.Service.Snapshot.Quotes);
    }

    [Fact]
    public async Task OneKnownPriceNeverTurnsTheOtherMaterialsIntoMissingOffers()
    {
        using var f = new PriceFixture();
        var now = f.Clock.GetUtcNow();
        f.Cache.SaveServers([Market]);
        f.Cache.PutQuotes([new(Market.ServerId, 610610016, 1_022_998m, 3, now, now)]);
        Assert.Equal(CombatWingPriceStatus.Loading, Shown(f, 30201900));
        f.Client.Fail = true;
        await f.Service.RefreshAsync();
        Assert.Equal(CombatWingPriceStatus.Failed, Shown(f, 30201900));
        // A wing whose materials are all priced stays readable during the outage.
        f.Cache.PutQuotes([new(Market.ServerId, 602460006, 479_995m, 3, now, now)]);
        Assert.Equal(CombatWingPriceStatus.Ready, Shown(f, 30201900));
        Assert.Equal(CombatWingPriceStatus.Failed, Shown(f, 30101200));
    }

    [Fact]
    public async Task ServerMissingFromTheListIsReportedInsteadOfLoadingForever()
    {
        using var f = new PriceFixture();
        f.Settings.Current.ExchangeMarketProfiles = new() { [Profile] = new()
            { ServerId = 11399, Region = Market.Region, Faction = Market.Faction, AutoDetectServer = false } };
        await f.Service.RefreshAsync();
        Assert.Equal(CombatWingPriceStatus.ServerNotListed, f.Service.Snapshot.Status);
        Assert.Equal(0, f.Client.QuoteCalls);
        f.Settings.Current.ExchangeMarketProfiles = new() { [Profile] = new()
            { ServerId = Market.ServerId, Region = Market.Region, Faction = Market.Faction, AutoDetectServer = false } };
        await f.Service.RefreshAsync();
        Assert.Equal(CombatWingPriceStatus.Ready, f.Service.Snapshot.Status);
    }

    [Fact]
    public async Task MissingOffersAreAskedAgainOnlyAfterTenMinutes()
    {
        using var f = new PriceFixture();
        for (var tick = 0; tick < 39; tick++) { await f.Service.RefreshAsync(); f.Clock.Advance(TimeSpan.FromSeconds(15)); }
        Assert.Equal(1, f.Client.QuoteCalls);
        Assert.Equal(CombatWingPriceStatus.Ready, f.Service.Snapshot.Status);
        f.Clock.Advance(TimeSpan.FromSeconds(15));
        await f.Service.RefreshAsync();
        Assert.Equal(2, f.Client.QuoteCalls);
    }

    [Fact]
    public void WithoutLoginTheViewedProfileDecidesTheMarket()
    {
        var folder = Directory.CreateTempSubdirectory("soulcrest-wing-price-");
        try
        {
            var profiles = new ExplorationService(Path.Combine(folder.FullName, "exploration.json"), []);
            var first = profiles.ActiveId;
            profiles.Add("Synthetic two");
            var other = profiles.Characters.Select(row => row.Id).First(id => id != profiles.ActiveId);
            Assert.Equal((profiles.ActiveId, (int?)null), CombatWingPriceService.Context(null, profiles));
            profiles.View(other);
            Assert.NotEqual(other, profiles.ActiveId);
            Assert.Equal((other, (int?)null), CombatWingPriceService.Context(null, profiles));
            Assert.Contains(first, profiles.Characters.Select(row => row.Id));
        }
        finally { folder.Delete(true); }
    }

    private static CombatWingPriceStatus Shown(PriceFixture f, int id)
    {
        var state = f.Service.Snapshot;
        return CombatWingPriceService.Status(CombatWingPriceService.Rows(Route(id), state), state);
    }

    private static CombatWingRoute Route(int id) => Assert.Single(CombatWingOriginCatalog.Default.Find(id)!.Routes);

    internal sealed class PriceFixture : IDisposable
    {
        private readonly byte[]? _before = File.Exists(AppPaths.SettingsFile) ? File.ReadAllBytes(AppPaths.SettingsFile) : null;
        internal SettingsService Settings { get; } = new();
        internal ManualTime Clock { get; } = new();
        internal ExchangeMarketCache Cache { get; }
        internal Client Client { get; }
        internal int? OwnServer { get; set; } = 1301;
        internal CombatWingPriceService Service { get; }
        internal PriceFixture()
        {
            Settings.Current.OnlineMarketPricesEnabled = true;
            Settings.Current.ExchangeMarketProfiles = new() { [Profile] = new()
                { ServerId = Market.ServerId, Region = Market.Region, Faction = Market.Faction, GameServerKey = Market.GameServerKey } };
            Client = new(Clock); Cache = new(Clock);
            Service = new(Settings, Client, Cache, () => (Profile, OwnServer), Clock);
        }
        public void Dispose() { if (_before is null) File.Delete(AppPaths.SettingsFile); else File.WriteAllBytes(AppPaths.SettingsFile, _before); }
    }

    internal sealed class ManualTime : TimeProvider
    {
        private DateTimeOffset _now = new(2026, 12, 27, 12, 0, 0, TimeSpan.Zero);
        public override DateTimeOffset GetUtcNow() => _now;
        internal void Advance(TimeSpan by) => _now += by;
    }

    internal sealed class Client(TimeProvider clock) : IExchangeMarketClient
    {
        // The market prices the user read out for the Dark Veil Wings.
        internal ImmutableDictionary<int, decimal> Prices { get; set; } =
            ImmutableDictionary<int, decimal>.Empty.Add(602460006, 479_995m).Add(610610016, 1_022_998m);
        internal bool Fail { get; set; }
        internal int QuoteCalls, Server;
        internal int[] Requested = [];
        public Task<ImmutableArray<ExchangeMarketServer>> GetServersAsync(CancellationToken cancellationToken) =>
            Task.FromResult(ImmutableArray.Create(Market));
        public Task<ImmutableArray<ExchangeMarketQuote>> GetQuotesAsync(int serverId, IReadOnlyCollection<int> itemIds, CancellationToken cancellationToken)
        {
            QuoteCalls++; Server = serverId; Requested = [.. itemIds];
            if (Fail) throw new ExchangeMarketApiException("Synthetic outage.");
            var now = clock.GetUtcNow();
            return Task.FromResult(itemIds.Where(Prices.ContainsKey)
                .Select(id => new ExchangeMarketQuote(serverId, id, Prices[id], 3, now, now)).ToImmutableArray());
        }
    }
}
