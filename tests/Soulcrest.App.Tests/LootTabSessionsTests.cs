using System.Collections.Immutable;
using Soulcrest.App.Services;
using Xunit;

namespace Soulcrest.App.Tests;

public sealed class LootTabSessionsTests
{
    // Real catalogue items: a material, one piece of gear per grade, a bound item and gear that may not be tradeable.
    internal const int Material = 610530001, BlueGear = 110240015, GreenGear = 210550013, CommonGear = 115060025, UniqueGear = 110330020,
        BoundItem = 630670003, UnclearGear = 110130085;
    private const string Profile = "aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa";
    private static readonly DateTimeOffset At = new(2026, 12, 31, 12, 0, 0, TimeSpan.Zero);
    private static readonly ExchangeMarketProfileSettings Model = new() { ServerId = 7, Region = "eu", Faction = "elyos", SalesTaxPercent = 10, RegistrationFeePercent = 2 };

    [Fact]
    public void EveryItemGetsTheSumOfItsOwnReceipts()
    {
        var session = Session((Material, 3), (Material, 2), (UniqueGear, 1), (BoundItem, 9), (CommonGear, 4));
        var value = Values().Project(session, [Price(session, 0, 100), Price(session, 1, 200), Price(session, 2, 50_000)]);
        Assert.Equal(new(264 + 352, 0, LootValueGap.None), value.Items["Item:" + Material]);
        Assert.Equal(new(44_000, 0, LootValueGap.None), value.Items["Item:" + UniqueGear]);
        // Bound items cannot be sold and Common gear never counts: neither has a value, and neither is missing one.
        Assert.Equal(2, value.Items.Count);
    }

    [Theory]
    [InlineData(ExchangeLootValueStatus.Pending, true, Material, LootValueGap.Pending)]
    [InlineData(ExchangeLootValueStatus.Unknown, true, Material, LootValueGap.NoOffer)]
    [InlineData(ExchangeLootValueStatus.Unknown, true, UnclearGear, LootValueGap.TradeUnknown)]
    [InlineData(ExchangeLootValueStatus.Unknown, false, Material, LootValueGap.NoServer)]
    [InlineData(null, true, Material, LootValueGap.NotRecorded)]
    public void ADropWithoutAPriceNamesItsReasonAndKeepsThePricedOnes(ExchangeLootValueStatus? status, bool server, int item, LootValueGap expected)
    {
        var session = Session((item, 2), (item, 5));
        var open = status is null ? [] : new[] { Receipt(session, 1) with { Status = status.Value, Model = server ? Model : new() } };
        var value = Values().Project(session, [Price(session, 0, 100), .. open]).Items["Item:" + item];
        Assert.Equal(new(176, 5, expected), value);
    }

    [Fact]
    public void AReceiptOfAnotherDropIsNeverUsed()
    {
        var session = Session((Material, 2));
        var receipt = Price(session, 0, 100);
        foreach (var other in new[] { receipt with { Quantity = 3 }, receipt with { DroppedAt = At.AddHours(-1) }, receipt with { ProfileId = new('b', 32) } })
            Assert.Equal(new(null, 2, LootValueGap.NotRecorded), Values().Project(session, [other]).Items["Item:" + Material]);
    }

    [Fact]
    public void AJournalWithoutSingleDropsHasNoValuesInsteadOfZero()
    {
        var session = Session((Material, 2)) with { TimelineVersion = 0, TimelineEvents = [] };
        Assert.Equal(new(null, 2, LootValueGap.NotRecorded), Values().Project(session, []).Items["Item:" + Material]);
    }

    /// <summary>User decision 2027-01-01: single drops are no longer saved, but Market and bound Kina per hour must stay the same.</summary>
    [Fact]
    public void ASessionReadFromDiskKeepsItsMarketValuesItsGapsAndItsKinaPerHour()
    {
        var session = Session((Material, 3), (Material, 2), (Material, 2), (Material, 4), (UniqueGear, 1), (UniqueGear, 2), (UnclearGear, 1), (BoundItem, 9), (CommonGear, 4))
            with { KinaUnbound = 50, KinaBound = 900 };
        ExchangeLootValuationEntry[] receipts = [Price(session, 0, 100), Price(session, 1, 200), Receipt(session, 2),
            Price(session, 4, 9_000_000), Price(session, 5, 40_000), Receipt(session, 6) with { Status = ExchangeLootValueStatus.Unknown }];
        var saved = UnifiedLootSessionStore.FinalState(session);
        foreach (var reference in new[] { null, Reference(50_000) })
        {
            var before = Values(reference).Project(session, receipts); var after = Values(reference).Project(saved, receipts);
            Assert.Equal(before.Items.OrderBy(row => row.Key), after.Items.OrderBy(row => row.Key));
            Assert.Equal((before.OldestPriceAt, before.NewestPriceAt, before.DependsOnEvidence), (after.OldestPriceAt, after.NewestPriceAt, after.DependsOnEvidence));
            var (shown, read) = (LootTabSession.From(session, before, new()), LootTabSession.From(saved, after, new()));
            Assert.Equal((shown.UnboundKina, shown.MarketKina, shown.ItemCount, shown.Gaps.Length), (read.UnboundKina, read.MarketKina, read.ItemCount, read.Gaps.Length));
            Assert.Equal(LootTrackerPresentation.PerHour(shown.UnboundKina, session.Elapsed), LootTrackerPresentation.PerHour(read.UnboundKina, saved.Elapsed));
            Assert.Equal(900 / 0.2, LootTrackerPresentation.PerHour(saved.KinaBound, saved.Elapsed)!.Value, 6);
        }
    }

    [Fact]
    public void ReceiptsNeverCountMoreThanTheSavedItemsOrThoseOfAnotherCharacter()
    {
        var session = Session((Material, 2), (Material, 3)); var saved = UnifiedLootSessionStore.FinalState(session);
        ExchangeLootValuationEntry[] receipts = [Price(session, 0, 100), Price(session, 1, 100) with { ProfileId = new('b', 32) }];
        Assert.Equal(new(176, 3, LootValueGap.NotRecorded), Values().Project(saved, receipts).Items["Item:" + Material]);
        var fewer = saved with { Loot = [Row(Material, 2)], ItemCount = 2 };
        Assert.Equal(new(176, 0, LootValueGap.None), Values().Project(fewer, [receipts[0], Price(session, 1, 100)]).Items["Item:" + Material]);
    }

    /// <summary>The stored offer of a real-money trader counts as little as in the overlays.</summary>
    [Fact]
    public void AnExpensiveOfferCountsOnlyAgainstTheUsualPrice()
    {
        var session = Session((UniqueGear, 1));
        ExchangeLootValuationEntry[] receipts = [Price(session, 0, 9_000_000)];
        var unchecked_ = Values().Project(session, receipts);
        Assert.Equal(new(null, 1, LootValueGap.Unverified), unchecked_.Items["Item:" + UniqueGear]);
        Assert.Equal(44_000, Values(Reference(50_000)).Project(session, receipts).Items["Item:" + UniqueGear].NetKina);
        Assert.Equal(7_920_000, Values(Reference(8_000_000)).Project(session, receipts).Items["Item:" + UniqueGear].NetKina);
    }

    [Fact]
    public void OnlySessionsWithNewLootReceiptsOrReferencesAreCalculatedAgain()
    {
        var calls = 0;
        ExchangeMarketReferencePrice? reference = null;
        var values = new LootSessionMarketValues((_, _) => { calls++; return reference; });
        var expensive = Session((UniqueGear, 1)); var live = Session((Material, 1)) with { Status = LootTrackerSessionStatus.Live };
        ImmutableArray<ExchangeLootValuationEntry> entries = [Price(expensive, 0, 9_000_000), Price(live, 0, 100)];
        var first = values.Read([expensive, live], entries, 0);
        Assert.Equal(1, calls);

        // The clock of the running session moves on, and a price refresh brings the same receipts in a new list.
        Assert.Same(first, values.Read([expensive, live with { Elapsed = TimeSpan.FromMinutes(13) }], [.. entries], 0));
        Assert.Equal(1, calls);

        reference = Reference(50_000);
        var second = values.Read([expensive, live], entries, 1);
        Assert.Equal(2, calls);
        Assert.Equal(44_000, second[expensive.Id].Items["Item:" + UniqueGear].NetKina);
        Assert.Same(first[live.Id], second[live.Id]);

        Assert.Equal([live.Id], values.Read([live], entries, 1).Keys);
    }

    [Theory]
    [InlineData(true, true, true, 15, 1_000)]
    [InlineData(false, true, true, 14, 900)]
    [InlineData(true, false, true, 12, 970)]
    [InlineData(true, true, false, 11, 1_000)]
    [InlineData(false, false, false, 7, 870)]
    public void ASwitchRemovesOnlyItsGearFromItemsAndValue(bool blue, bool green, bool common, long items, long market)
    {
        var session = Session((BlueGear, 1), (GreenGear, 3), (CommonGear, 4), (UniqueGear, 2), (Material, 5)) with { ItemCount = 15, KinaUnbound = 50, KinaBound = 7 };
        LootSessionMarketValue value = new(ImmutableDictionary.CreateRange(new Dictionary<string, LootItemMarketValue>
        {
            ["Item:" + BlueGear] = new(100, 0, LootValueGap.None), ["Item:" + GreenGear] = new(30, 0, LootValueGap.None),
            ["Item:" + UniqueGear] = new(800, 0, LootValueGap.None), ["Item:" + Material] = new(70, 2, LootValueGap.NoOffer),
        }), At, At);
        var row = LootTabSession.From(session, value, new() { LegendGear = blue, RareGear = green, CommonGear = common });
        Assert.Equal(items, row.ItemCount); Assert.Equal(items, row.Items.Sum(item => item.Quantity));
        Assert.Equal(market, row.MarketKina);
        // User decision 2027-01-01: what the market pays is unbound Kina.
        Assert.Equal(market + 50, row.UnboundKina); Assert.Equal(market + 57, row.Kina);
        Assert.Equal(new LootTabGap(session.Loot[^1], 2, LootValueGap.NoOffer), Assert.Single(row.Gaps));
    }

    [Fact]
    public void UnknownStaysUnknown()
    {
        var row = LootTabSession.From(Session((Material, 1)) with { ItemCount = null }, null, new());
        Assert.Null(row.ItemCount); Assert.Null(row.MarketKina); Assert.Null(row.UnboundKina); Assert.Null(row.Kina);
    }

    [Fact]
    public void TheMinimumLengthKeepsTheRunningSessionAndAllTotals()
    {
        var filter = LootTabFilter.Normalize(new() { MinimumMinutes = 5 });
        var session = Session((Material, 1)) with { Elapsed = TimeSpan.FromMinutes(5) };
        Assert.True(filter.Lists(session)); Assert.False(filter.Lists(session with { Elapsed = TimeSpan.FromSeconds(299) }));
        Assert.True(filter.Lists(session with { Elapsed = TimeSpan.Zero, Status = LootTrackerSessionStatus.Live }));
        Assert.Equal(0, LootTabFilter.Normalize(new() { MinimumMinutes = -3 }).MinimumMinutes);
        Assert.Equal(LootTabFilter.MaximumMinutes, LootTabFilter.Normalize(new() { MinimumMinutes = int.MaxValue }).MinimumMinutes);
        Assert.Equal(new(), LootTabFilter.Normalize(null));
        var tab = new LootTabSessions();
        tab.Read(new([session with { Id = "short", Elapsed = TimeSpan.FromMinutes(1) }, session], At), null, filter);
        Assert.Equal(new(2, 2, 0), tab.ItemTotals);
    }

    /// <summary>User request 2027-01-01: a deleted session is missing in the list but not in the totals, and a gear switch leaves out its gear too.</summary>
    [Fact]
    public void DeletedSessionsStayInTheTotalsAndFollowTheGearSwitches()
    {
        var saved = Session((Material, 2), (GreenGear, 1)) with { KinaUnbound = 10, KinaBound = 5 };
        var gone = Session((Material, 30), (GreenGear, 4)) with { KinaUnbound = 1_000, KinaBound = 200 };
        LootSessionMarketValue Worth(long material, long gear) => new(ImmutableDictionary<string, LootItemMarketValue>.Empty
            .Add("Item:" + Material, new(material, 0, LootValueGap.None)).Add("Item:" + GreenGear, new(gear, 0, LootValueGap.None)), At, At);
        var snapshot = new LootTrackerSnapshot([saved], At) { Deleted = LootLifetimeTotals.Of(gone, Worth(600, 70)) };
        var market = new Dictionary<string, LootSessionMarketValue> { [saved.Id] = Worth(40, 7) };
        var tab = new LootTabSessions(); tab.Read(snapshot, market, new());
        Assert.Equal(saved.Id, Assert.Single(tab.Sessions).Session.Id);
        Assert.Equal(new(37, 1, 0) { DeletedSessions = 1 }, tab.ItemTotals);
        Assert.Equal(new(10 + 47 + 1_000 + 670, 205, 0) { Market = 717 }, tab.KinaTotals);
        Assert.Equal([5L, 32L], tab.Items.Select(item => item.Quantity).Order());

        var items = tab.Items; tab.Read(snapshot with { At = At.AddSeconds(1) }, market, new()); Assert.Same(items, tab.Items);
        tab.Read(snapshot, market, new() { RareGear = false });
        Assert.Equal(32, tab.ItemTotals.Items); Assert.Equal(new(10 + 40 + 1_000 + 600, 205, 0) { Market = 640 }, tab.KinaTotals);
        Assert.Equal(32, Assert.Single(tab.Items).Quantity);
    }

    private static DateTimeOffset Noon(DateOnly day) => new(day.ToDateTime(new TimeOnly(12, 0)));

    /// <summary>User request 2027-01-02: Kina from day X to day Y, with the sessions that are deleted by now.</summary>
    [Fact]
    public void ThePeriodCountsSavedAndDeletedSessionsOfItsDaysOnly()
    {
        var today = LootLifetimeDay.Of(At);
        LootTrackerSession On(int daysAgo, long bound) => Session((Material, 2), (GreenGear, 1)) with { StartedAt = Noon(today.AddDays(-daysAgo)), KinaBound = bound };
        LootSessionMarketValue worth = new(ImmutableDictionary<string, LootItemMarketValue>.Empty
            .Add("Item:" + Material, new(100, 0, LootValueGap.None)).Add("Item:" + GreenGear, new(7, 0, LootValueGap.None)), At, At);
        LootTrackerSession[] saved = [On(0, 1), On(6, 10), On(7, 100), On(40, 1_000)];
        var deleted = new LootLifetimeTotals { Sessions = 3, KinaBound = 9_000_000 } // three sessions from the time before days were kept
            .Add(LootLifetimeTotals.Of(On(6, 20), worth)).Add(LootLifetimeTotals.Of(On(29, 200), worth)).Add(LootLifetimeTotals.Of(On(30, 2_000), worth));
        var snapshot = new LootTrackerSnapshot([.. saved], Noon(today)) { Deleted = deleted };
        var market = saved.ToDictionary(session => session.Id, _ => worth);
        var tab = new LootTabSessions();
        (long?, long?, int, long) Read(LootTabFilter filter)
        { tab.Read(snapshot, market, filter); return (tab.KinaTotals.Unbound, tab.KinaTotals.Bound, tab.PeriodSessions.Length, tab.DeletedPeriodSessions); }

        Assert.Equal((7 * 107, 9_003_331, 4, 6), Read(new()));
        var (items, totals) = (tab.Items, tab.ItemTotals);
        Assert.Equal((107, 1, 1, 0), Read(new() { KinaPeriod = LootKinaPeriod.Today }));
        Assert.Equal((3 * 107, 31, 2, 1), Read(new() { KinaPeriod = LootKinaPeriod.Week }));
        Assert.Equal((5 * 107, 331, 3, 2), Read(new() { KinaPeriod = LootKinaPeriod.Month }));
        LootTabFilter custom = new() { KinaPeriod = LootKinaPeriod.Custom, KinaFrom = today.AddDays(-30), KinaTo = today.AddDays(-7) };
        Assert.Equal((3 * 107, 2_300, 1, 2), Read(custom));
        Assert.Equal((3 * 107, 2_300, 1, 2), Read(custom with { KinaFrom = custom.KinaTo, KinaTo = custom.KinaFrom }));
        Assert.Equal((4 * 107, 3_300, 2, 2), Read(custom with { KinaFrom = null })); Assert.Equal((6 * 107, 2_331, 3, 3), Read(custom with { KinaTo = null }));
        Assert.Equal((null, null, 0, 0), Read(custom with { KinaFrom = today.AddDays(-3), KinaTo = today.AddDays(-2) })); // unknown, not zero
        Assert.Same(items, tab.Items); Assert.Equal(totals, tab.ItemTotals); // only Kina follows the period
        Assert.Equal((3 * 100, 2_300, 1, 2), Read(custom with { RareGear = false }));
    }

    /// <summary>User decision 2027-01-02: the list follows the period and shows only so many of its newest sessions; the totals keep counting all.</summary>
    [Fact]
    public void TheListShowsTheNewestSessionsOfThePeriodAndHidesTheRestOnlyThere()
    {
        var today = LootLifetimeDay.Of(At);
        LootTrackerSession On(int daysAgo, double minutes = 30) => Session((Material, 2)) with { Id = "day" + daysAgo, StartedAt = Noon(today.AddDays(-daysAgo)), KinaBound = 10, Elapsed = TimeSpan.FromMinutes(minutes) };
        var tab = new LootTabSessions(); var snapshot = new LootTrackerSnapshot([On(3), On(0), On(40), On(1, 2), On(2)], Noon(today));
        string[] Listed(LootTabFilter filter) { tab.Read(snapshot, null, filter); return [.. tab.Listed.Select(row => row.Session.Id)]; }
        Assert.Equal(["day0", "day1", "day2", "day3", "day40"], Listed(new()));
        Assert.Equal(["day0", "day1"], Listed(new() { ListedSessions = 2 })); Assert.Equal((50, 10), (tab.KinaTotals.Bound, tab.ItemTotals.Items));
        LootTabFilter week = new() { KinaPeriod = LootKinaPeriod.Week };
        Assert.Equal(["day0", "day1", "day2", "day3"], Listed(week));
        Assert.Equal(["day0", "day2"], Listed(week with { MinimumMinutes = 5, ListedSessions = 2 })); Assert.Equal((40, 10), (tab.KinaTotals.Bound, tab.ItemTotals.Items));
        Assert.Equal(5, Listed(new() { ListedSessions = 0 }).Length);
    }

    [Fact]
    public void OnlyACompletePeriodIsKept()
    {
        var day = new DateOnly(2026, 12, 24);
        Assert.Equal(new(), LootTabFilter.Normalize(new() { KinaPeriod = LootKinaPeriod.Custom }));
        Assert.Equal(new(), LootTabFilter.Normalize(new() { KinaPeriod = (LootKinaPeriod)99, KinaFrom = day }));
        Assert.Equal(new() { KinaPeriod = LootKinaPeriod.Week }, LootTabFilter.Normalize(new() { KinaPeriod = LootKinaPeriod.Week, KinaTo = day }));
        LootTabFilter custom = new() { KinaPeriod = LootKinaPeriod.Custom, KinaTo = day };
        Assert.Equal(custom, LootTabFilter.Normalize(custom));
        Assert.Equal(custom, System.Text.Json.JsonSerializer.Deserialize<LootTabFilter>(System.Text.Json.JsonSerializer.Serialize(custom)));
    }

    [Fact]
    public void AClockUpdateOrAnotherMinimumLengthKeepsTheCountedItems()
    {
        var finished = Session((Material, 1)); var live = Session((GreenGear, 1)) with { Status = LootTrackerSessionStatus.Live };
        var tab = new LootTabSessions(); tab.Read(new([live, finished], At), null, new());
        var (items, rows) = (tab.Items, tab.Sessions);
        tab.Read(new([live with { Elapsed = TimeSpan.FromMinutes(20) }, finished], At.AddSeconds(1)), null, new() { MinimumMinutes = 30 });
        Assert.Same(items, tab.Items);
        Assert.Same(rows.Single(row => row.Session.Id == finished.Id), tab.Sessions.Single(row => row.Session.Id == finished.Id));
        Assert.Equal(20, tab.Sessions.Single(row => row.Session.Id == live.Id).Session.Elapsed.TotalMinutes);
        tab.Read(new([live, finished], At), null, new() { RareGear = false });
        Assert.Equal(["Item:" + Material], tab.Items.Select(item => item.Id));
    }

    [Fact]
    public void TheDiagnosisTellsFilteredFromMissingAndNamesNoItem()
    {
        var session = Session((GreenGear, 3), (Material, 2)) with { ItemCount = 5, Elapsed = TimeSpan.FromMinutes(2) };
        var market = new Dictionary<string, LootSessionMarketValue> { [session.Id] = Values().Project(session, [Price(session, 0, 100)]) };
        var facts = DiagnosticContributors.LootTabFacts(new([session], At) { Deleted = new LootLifetimeTotals { Sessions = 4 }.Add(LootLifetimeTotals.Of(session)) }, market,
            new() { MinimumMinutes = 5, RareGear = false, KinaPeriod = LootKinaPeriod.Month }).ToDictionary(fact => fact.Item1, fact => fact.Item2);
        Assert.Equal(5, facts["minimumLengthMinutes"]); Assert.Equal(0, facts["listedSessions"]);
        Assert.Equal(false, facts["greenGearCounted"]); Assert.Equal(true, facts["blueGearCounted"]); Assert.Equal(true, facts["commonGearCounted"]);
        Assert.Equal(2L, facts["countedItems"]); Assert.Null(facts["marketKina"]);
        Assert.Equal(1, facts["sessionsWithValueGaps"]); Assert.Equal(0, facts["sessionsWithMarketValue"]);
        Assert.Equal(1, facts["itemsWithoutValueNotRecorded"]); Assert.Equal(0, facts["itemsWithoutValueUnverified"]);
        Assert.Equal(0, facts["sessionsShowingAbyssPoints"]); Assert.Equal(0, facts["sessionsShowingRankPoints"]);
        Assert.Equal(true, facts["kinaPeriodLimited"]); Assert.Equal(1, facts["sessionsInKinaPeriod"]);
        Assert.Equal(1L, facts["deletedSessionsInKinaPeriod"]); Assert.Equal(1, facts["daysOfDeletedSessions"]); Assert.Equal(4L, facts["deletedSessionsWithoutDay"]);
        Assert.DoesNotContain(facts.Values, value => value is string);
    }

    private static LootSessionMarketValues Values(ExchangeMarketReferencePrice? reference = null) => new((_, _) => reference);
    private static ExchangeMarketReferencePrice Reference(decimal median) => new(7, UniqueGear, median, 100, At, 10);

    internal static LootTrackerSession Session(params (int Item, long Quantity)[] drops) => new()
    {
        Id = Guid.NewGuid().ToString("N"), TimelineVersion = 1, UnifiedVersion = 1, StartedAt = At, Elapsed = TimeSpan.FromMinutes(12),
        Status = LootTrackerSessionStatus.Completed, Character = new(Profile, "Synthetic profile"), ItemCount = drops.Sum(drop => drop.Quantity),
        Loot = [.. drops.GroupBy(drop => drop.Item).Select(group => Row(group.Key, group.Sum(drop => drop.Quantity)))],
        TimelineEvents = [.. drops.Select((drop, index) => new LootTrackerTimelineEvent(Guid.NewGuid().ToString("N"), LootTrackerTimelineEventKind.Drop,
            At.AddSeconds(index), TimeSpan.FromSeconds(index)) { Loot = [Row(drop.Item, drop.Quantity)] })]
    };
    private static LootTrackerLoot Row(int item, long quantity) => new("Item:" + item, "saved name", LootTrackerLootKind.Item, quantity);

    internal static ExchangeLootValuationEntry Receipt(LootTrackerSession session, int drop)
    {
        var fact = session.TimelineEvents[drop];
        LootKey.TryItem(fact.Loot[0].Id, out var item);
        return new(session.Id, Profile, fact.Id, item, fact.Loot[0].Quantity, fact.At, Model, ExchangeLootValueStatus.Pending);
    }
    internal static ExchangeLootValuationEntry Price(LootTrackerSession session, int drop, decimal price) => ExchangeLootValuation.Evaluate(Receipt(session, drop),
        new(7, Receipt(session, drop).ItemId, price, 2, At.AddMinutes(-1), At), At.AddSeconds(drop))!;
}
