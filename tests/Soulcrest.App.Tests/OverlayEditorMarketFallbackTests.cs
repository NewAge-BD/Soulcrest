using Soulcrest.App.OverlayEditorKit;
using Soulcrest.App.Services;
using Xunit;

namespace Soulcrest.App.Tests;

public sealed class OverlayEditorMarketFallbackTests
{
    private static readonly DateTimeOffset Now = new(2026, 11, 10, 12, 0, 0, TimeSpan.Zero);
    private const string Profile = "aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa";
    private static readonly ExchangeMarketProfileSettings Model = new() { ServerId = 7, Region = "eu", Faction = "elyos" };
    private static readonly ExchangeMarketServer Server = new(7, "Synthetic market", "eu", "Europe", "elyos", true);
    private static LootTrackerSession Session(params (int Id, int Quantity)[] rows) => new()
    {
        Id = "synthetic-current-fallback-session", Character = new(Profile, null),
        Status = LootTrackerSessionStatus.Live, StartedAt = Now.AddMinutes(-30), Elapsed = TimeSpan.FromMinutes(30),
        Loot = [.. rows.Select(row => new LootTrackerLoot("Item:" + row.Id, "Synthetic item", LootTrackerLootKind.Item, row.Quantity))],
    };
    private static ExchangeMarketQuote Quote(int id = 1) => new(7, id, 10, 2, Now, Now);
    private static ExchangeMarketAveragePrice Average(int id = 1) => new(7, id, 20, 7, Now.AddHours(-24).AddMinutes(-5), Now.AddMinutes(-5), Now);
    private static OverlayEditorMarketSnapshot Project(LootTrackerSession session, Func<int, ExchangeMarketQuote?> quote,
        Func<int, ExchangeMarketAveragePrice?> average) => OverlayEditorMarketProjection.Project(session, Model, true, Server,
            quote, average, Now, id => new(false, true, id == 2));

    [Fact]
    public void CurrentOfferWinsWithoutReadingAverageAndKeepsOnlyCurrentProvenance()
    {
        var result = Project(Session((1, 2)), _ => Quote(), _ => throw new InvalidOperationException("No average read expected."));
        Assert.Equal(17, result.NetKina);
        Assert.Equal(1, result.CurrentRows); Assert.Equal(0, result.AverageRows);
        Assert.True(result.AverageFallbackEnabled); Assert.False(result.Uses24HourAverage);
        Assert.Null(result.AverageWindowStart); Assert.Null(result.AverageWindowEnd); Assert.Equal(0, result.AverageSamples);
        Assert.Equal(Now, result.OldestObservedAt); Assert.False(result.Stale);
    }

    [Theory]
    [InlineData("missing")]
    [InlineData("wrong-server")]
    [InlineData("wrong-item")]
    [InlineData("old-source")]
    [InlineData("future-fetch")]
    [InlineData("zero")]
    [InlineData("no-listings")]
    public void AnAbsentOrUnusableCurrentPriceUsesOnlyAQualifiedAverage(string invalid)
    {
        var quote = invalid switch
        {
            "missing" => null,
            "wrong-server" => Quote() with { ServerId = 8 },
            "wrong-item" => Quote() with { ItemId = 9 },
            "old-source" => Quote() with { CapturedAt = Now - ExchangeMarketCache.MaximumAge - TimeSpan.FromTicks(1) },
            "future-fetch" => Quote() with { FetchedAt = Now + ExchangeMarketCache.FutureSkew + TimeSpan.FromTicks(1) },
            "zero" => Quote() with { UnitPrice = 0 },
            _ => Quote() with { Listings = 0 },
        };
        var result = Project(Session((1, 2)), _ => quote, _ => Average());
        Assert.Equal(35, result.NetKina);
        Assert.Equal(0, result.CurrentRows); Assert.Equal(1, result.AverageRows);
        Assert.True(result.Uses24HourAverage); Assert.Equal(7, result.AverageSamples);
        Assert.Equal(TimeSpan.FromHours(24), result.AverageWindowEnd - result.AverageWindowStart);
    }

    [Theory]
    [InlineData("missing")]
    [InlineData("wrong-server")]
    [InlineData("wrong-item")]
    [InlineData("expired")]
    public void MissingCurrentPriceCannotUseAnUnqualifiedAverage(string invalid)
    {
        var average = invalid switch
        {
            "missing" => null,
            "wrong-server" => Average() with { ServerId = 8 },
            "wrong-item" => Average() with { ItemId = 9 },
            _ => Average() with { RangeStart = Now.AddHours(-27), RangeEnd = Now.AddHours(-3) },
        };
        var result = Project(Session((1, 2)), _ => null, _ => average);
        Assert.Null(result.NetKina); Assert.Null(result.KnownEstimateNetKina);
        Assert.Equal(1, result.UnknownRows); Assert.Equal(0, result.PricedRows); Assert.Equal(0, result.AverageRows);
    }

    [Theory]
    [InlineData("de", "Aktuelle Preiszeilen: 1", "24h-Ersatzwerte: 1")]
    [InlineData("en", "Current price rows: 1", "24h fallback rows: 1")]
    public void MixedPricesShareFeesSessionTimeAndClearlyIdentifyOnlyTheAverageFallback(string language, string current, string average)
    {
        var session = Session((1, 2), (2, 3), (3, 5));
        var result = Project(session, id => id == 1 ? Quote() : null, id => id == 2 ? Average(2) : null);
        Assert.Null(result.NetKina); Assert.Equal(69, result.PartialNetKina); Assert.Equal(69, result.KnownEstimateNetKina);
        Assert.Equal(2, result.PricedRows); Assert.Equal(1, result.CurrentRows); Assert.Equal(1, result.AverageRows);
        Assert.Equal(1, result.UnknownRows); Assert.Equal(5, result.PricedQuantity); Assert.Equal(5, result.UnknownQuantity);
        Assert.Equal(52, result.EquipmentReferenceNetKina); Assert.Equal(7, result.AverageSamples);
        Assert.Equal(Now.AddMinutes(-5), result.AverageWindowEnd);
        var view = OverlayEditorPresentation.Project(new(session, true, new(null, null, null, 0), null, false, Now),
            result, null, Now, TimeZoneInfo.Utc, language);
        Assert.Equal("69", view.Metrics["market-kina"].Value);
        Assert.Equal("138", view.Metrics["market-kina-hour"].Value);
        var tooltip = view.Metrics["market-kina"].Tooltip!;
        Assert.Contains(current, tooltip); Assert.Contains(average, tooltip);
        Assert.Contains("2026-11-10 11:55:00 UTC", tooltip);
        Assert.Equal(tooltip, view.Metrics["market-kina-hour"].Tooltip);
        Assert.Null(view.Metrics["market-kina"].HistoricalAge);
    }

    // Real 30-day medians of 2026-12-31 (server 12304): offers for money transfers, then genuinely expensive equipment.
    [Theory]
    [InlineData(10_000_123, 62_552, 625, 62_552, true)]
    [InlineData(5_000_000, 65_000, 354, 65_000, true)]
    [InlineData(66_000_000, 68_500_000, 189, 66_000_000, false)]
    [InlineData(43_999_995, 25_000_000, 486, 43_999_995, false)]
    [InlineData(300_000, 100_000, 24, 300_000, false)]
    [InlineData(300_001, 100_000, 24, 100_000, true)]
    public void EquipmentOffersAreMeasuredAgainstTheirUsualPrice(int offer, int median, int samples, int counted, bool replaced)
    {
        foreach (var average in new[] { false, true })
        {
            var result = OverlayEditorMarketProjection.Project(Session((2, 1)), Model with { SalesTaxPercent = 0, RegistrationFeePercent = 0 },
                true, Server, _ => average ? null : Quote(2) with { UnitPrice = offer }, _ => Average(2) with { UnitPrice = offer }, Now,
                _ => new(false, true, true), id => new(7, id, median, samples, Now, 4));
            Assert.Equal(counted, result.NetKina);
            Assert.Equal(replaced ? 1 : 0, result.FilteredRows);
            Assert.Equal(average ? 1 : 0, result.AverageRows); Assert.Equal(average ? 0 : 1, result.CurrentRows);
        }
    }

    [Theory]
    [InlineData(1)] // one offer listed for days
    [InlineData(3)]
    public void AnOfferNeverConfirmsItselfByStayingListed(int prices)
    {
        var result = OverlayEditorMarketProjection.Project(Session((2, 1)), Model, true, Server,
            _ => Quote(2) with { UnitPrice = 10_000_000 }, _ => null, Now, _ => new(false, true, true),
            id => new(7, id, 10_000_000, 600, Now, prices));
        Assert.Null(result.NetKina); Assert.Equal(1, result.UnverifiedRows);
    }

    [Theory]
    [InlineData("de", "Überhöhte Ausrüstungspreise durch üblichen 30-Tage-Preis ersetzt: 1", "ohne ausreichenden Verlauf nicht gezählt: 1")]
    [InlineData("en", "Inflated equipment prices replaced by the usual 30-day price: 1", "without enough price history not counted: 1")]
    public void TheTooltipNamesReplacedAndUncountedOffers(string language, string replaced, string uncounted)
    {
        var session = Session((1, 1), (2, 1), (3, 1));
        var result = OverlayEditorMarketProjection.Project(session, Model, true, Server,
            id => Quote(id) with { UnitPrice = id == 1 ? 10 : 10_000_000 }, _ => null, Now, _ => new(false, true, true),
            id => id == 2 ? new(7, id, 50_000, 100, Now, 4) : null);
        var view = OverlayEditorPresentation.Project(new(session, true, new(null, null, null, 0), null, false, Now),
            result, null, Now, TimeZoneInfo.Utc, language);
        Assert.Contains(replaced, view.Metrics["market-kina"].Tooltip!);
        Assert.Contains(uncounted, view.Metrics["market-kina"].Tooltip!);
        Assert.DoesNotContain("?", view.Metrics["market-kina"].Value); // user decision 2027-01-01
    }

    [Theory]
    [InlineData("de", "Letzter bekannter Preis genutzt: 1 · Ältester Preis: 2026-11-08 12:00:00 UTC")]
    [InlineData("en", "Last known price used: 1 · Oldest price: 2026-11-08 12:00:00 UTC")]
    public void TheTooltipNamesTheAgeOfALastKnownPrice(string language, string expected)
    {
        var session = Session((1, 1));
        var result = OverlayEditorMarketProjection.Project(session, Model, true, Server, _ => null, _ => null, Now,
            _ => new(false, true, false), null, id => new(7, id, 100, Now.AddDays(-2), Now));
        Assert.Equal(88, result.NetKina); Assert.Equal(0, result.CurrentRows); Assert.Equal(0, result.AverageRows);
        var view = OverlayEditorPresentation.Project(new(session, true, new(null, null, null, 0), null, false, Now),
            result, null, Now, TimeZoneInfo.Utc, language);
        Assert.Contains(expected, view.Metrics["market-kina"].Tooltip!);
    }

    [Fact]
    public void BoundItemsWithoutTradeDataNeverLeaveTheMarketValueIncomplete()
    {
        // 503700235 is the Mysterious Odyle Bundle (Bound); its catalogue row carries no native trade data.
        var result = OverlayEditorMarketProjection.Project(Session((1, 2), (503700235, 3)), Model, true, Server,
            id => id == 1 ? Quote() : null, _ => null, Now,
            id => id == 1 ? new(false, true, false) : OverlayEditorMarketItemFacts.ForItem(id));
        Assert.Equal(17, result.NetKina);
        Assert.Equal(1, result.EligibleRows); Assert.Equal(0, result.UnknownRows);
    }

    [Theory]
    [InlineData(110860022, true)]  // Phantasm Staff: Common gear
    [InlineData(110960021, true)]  // Shade Fist: Common gear without native trade data
    [InlineData(210440008, false)] // Destruction Pauldrons: Legend gear
    [InlineData(610530001, false)] // Common material
    public void OnlyCommonGearIsLeftOutOfTheMarketValue(int id, bool excluded)
    {
        var facts = OverlayEditorMarketItemFacts.ForItem(id);
        Assert.Equal(excluded, facts.Excluded);
        var result = OverlayEditorMarketProjection.Project(Session((id, 2)), Model, true, Server, Quote, _ => null, Now,
            OverlayEditorMarketItemFacts.ForItem);
        Assert.Equal(excluded ? 0 : 17, result.NetKina);
        Assert.Equal(excluded ? 0 : 1, result.EligibleRows); Assert.Equal(0, result.UnknownRows);
    }

    [Fact]
    public void AMissingTradeCategoryAloneIsNoProofOfABoundItem()
    {
        var facts = MonsterLootItemCatalog.FromJson("""
            {"schemaVersion":1,"items":[{"id":1,"nameDe":"Truhe (Gebunden)","nameEn":"Chest (Bound)"},
            {"id":2,"nameDe":"Truhe","nameEn":"Chest"},{"id":3,"nameDe":"Truhe","nameEn":"Chest (Bound)"},
            {"id":4,"nameDe":"Truhe (Gebunden)","nameEn":"Chest (Bound)","exchangeType":4,"hasTradeCategory":true}]}
            """);
        Assert.Equal(new(LootItemExchangeType.NonExchangeable, false), facts.TradeFacts(1));
        Assert.Equal(LootItemTradeFacts.Unknown, facts.TradeFacts(2));
        Assert.Equal(LootItemTradeFacts.Unknown, facts.TradeFacts(3));
        Assert.Equal(new(LootItemExchangeType.Exchangeable, true), facts.TradeFacts(4));
    }

    [Fact]
    public void CurrentOnlyModeCannotReviveLegacyHistoricalFields()
    {
        var session = Session((1, 2), (2, 1));
        var result = Project(session, id => id == 1 ? Quote() : null, _ => null) with
        {
            HistoricalRows = 1, HistoricalQuantity = 1, KnownEstimateNetKina = 99_999,
            OldestHistoricalSeenAt = Now.AddHours(-9),
        };
        var view = OverlayEditorPresentation.Project(new(session, true, new(null, null, null, 0), null, false, Now),
            result, null, Now, TimeZoneInfo.Utc, "en");
        Assert.False(result.Uses24HourAverage);
        Assert.Equal("17", view.Metrics["market-kina"].Value);
        Assert.DoesNotContain("99,999", view.Metrics["market-kina"].Tooltip!);
        Assert.DoesNotContain("Historical", view.Metrics["market-kina"].Tooltip!);
        Assert.Contains("24h fallback rows: 0", view.Metrics["market-kina"].Tooltip!);
        Assert.Null(view.Metrics["market-kina"].HistoricalAge);
    }
}
