using System.Collections.Immutable;
using Soulcrest.App.Services;
using Xunit;

namespace Soulcrest.App.Tests;

/// <summary>User request 2027-01-02: final market values are remembered, so that a start need not read about 50 KB of receipts per session.</summary>
public sealed partial class ExchangeLootValuationTests
{
    private static string OverviewOf(Files files) => Path.Combine(files.Root, "settled-values-v1.json");
    private static string ReceiptsOf(Fixture f) => Path.Combine(f.Files.Root, f.Source.Session.Id + ".json");

    /// <summary>A start with the session as it is read from disk; the former start has ended.</summary>
    private static async Task<(LootSessionMarketValue Value, ExchangeLootValuationSnapshot Snapshot)> Start(Fixture f)
    {
        await using var service = new ExchangeLootValuationService(() => f.Online, f.Source, f.Client, f.Cache, new(f.Files.Root), f.Clock);
        await service.FlushAsync();
        return (service.GetSessionValues([f.Source.Session])[f.Source.Session.Id], service.Snapshot);
    }

    private static void AssertSame(LootSessionMarketValue expected, LootSessionMarketValue actual)
    {
        Assert.Equal(expected.Items.OrderBy(item => item.Key, StringComparer.Ordinal), actual.Items.OrderBy(item => item.Key, StringComparer.Ordinal));
        Assert.Equal((expected.OldestPriceAt, expected.NewestPriceAt), (actual.OldestPriceAt, actual.NewestPriceAt));
    }

    private static async Task<Fixture> Finished(params (int Item, long Quantity)[] drops)
    {
        var f = new Fixture();
        foreach (var (item, quantity) in drops) f.Source.Commit(item, quantity, Model());
        await f.Service.FlushAsync(); await f.Service.DisposeAsync();
        f.Source.Finish(); f.Clock.Advance(TimeSpan.FromDays(2));
        return f;
    }

    [Fact]
    public async Task TheNextStartTakesAFinalValueWithoutOpeningItsReceipts()
    {
        await using var f = await Finished((Material, 3), (Material, 4));
        var first = await Start(f); Assert.Equal((2, 0), (first.Snapshot.Entries.Length, first.Snapshot.SettledSessions));
        Assert.NotNull(first.Value.Items["Item:" + Material].NetKina);
        using (new FileStream(ReceiptsOf(f), FileMode.Open, FileAccess.Read, FileShare.None))
        {
            var second = await Start(f); AssertSame(first.Value, second.Value);
            Assert.Equal((0, 1, 2), (second.Snapshot.Entries.Length, second.Snapshot.SettledSessions, second.Snapshot.SettledReceipts));
            Assert.Equal((first.Snapshot.Status, false), (second.Snapshot.Status, second.Snapshot.StatusIsError));
        }
    }

    [Fact]
    public async Task ADeletedSessionStillTakesItsFinalValueIntoTheTotals()
    {
        await using var f = await Finished((Material, 5)); var first = await Start(f); await Start(f);
        await using var service = new ExchangeLootValuationService(() => f.Online, f.Source, f.Client, f.Cache, new(f.Files.Root), f.Clock);
        await service.FlushAsync(); AssertSame(first.Value, service.FinalValue(f.Source.Session)!);
        var facts = DiagnosticContributors.Create(new Services(service)).Single(row => row.FeatureIds.Contains("loot-market")).Collect("loot-market").Facts;
        Assert.Equal((0, 1, 1), ((int)facts["entries"]!, (int)facts["sessionsWithFinalValue"]!, (int)facts["receiptsOfFinalValues"]!));

        f.Source.Delete(); await service.FlushAsync();
        Assert.Equal(0, service.Snapshot.SettledSessions); Assert.DoesNotContain(f.Source.Session.Id, File.ReadAllText(OverviewOf(f.Files)));
        Assert.True(new ExchangeLootValuationStore(f.Files.Root).IsDeleted(f.Source.Session.Id));
        // The next starts remember only that it is deleted; no value comes back.
        for (var start = 0; start < 2; start++) { var next = await Start(f); Assert.Equal((0, 0), (next.Snapshot.Entries.Length, next.Snapshot.SettledSessions)); }
        Assert.DoesNotContain("NetKina", File.ReadAllText(OverviewOf(f.Files)));
    }

    [Theory]
    [InlineData("receipts")] [InlineData("build")] [InlineData("text")] [InlineData("loot")]
    public async Task AnythingThatNoLongerMatchesIsCalculatedFromTheReceipts(string difference)
    {
        await using var f = await Finished((Material, 3)); var first = await Start(f);
        var text = File.ReadAllText(OverviewOf(f.Files)); var net = first.Value.Items["Item:" + Material].NetKina;
        // A wrong remembered value shows whether it is used.
        var wrong = text.Replace("\"NetKina\":" + net, "\"NetKina\":999999"); Assert.NotEqual(text, wrong); File.WriteAllText(OverviewOf(f.Files), wrong);
        Assert.Equal(999999, (await Start(f)).Value.Items["Item:" + Material].NetKina);
        switch (difference)
        {
            case "receipts": File.SetLastWriteTimeUtc(ReceiptsOf(f), DateTime.UtcNow.AddMinutes(1)); break;
            case "build": File.WriteAllText(OverviewOf(f.Files), wrong.Replace(typeof(SettledReceiptsFile).Module.ModuleVersionId.ToString("N"), Id())); break;
            case "text": File.WriteAllText(OverviewOf(f.Files), wrong[..^5]); break;
            case "loot": f.Source.Rename(quantity: 4); break;
        }
        var value = (await Start(f)).Value.Items["Item:" + Material];
        Assert.Equal((net, difference == "loot" ? 1 : 0), (value.NetKina, value.MissingQuantity));
    }

    /// <summary>A finished session with one expensive drop whose usual price could not be read.</summary>
    private static async Task<Fixture> Uncompared()
    {
        var f = new Fixture();
        f.Client.Reply = (server, items, _) => Task.FromResult(ImmutableArray.CreateRange(
            items.Select(id => new ExchangeMarketQuote(server, id, 150_000m, 2, f.Clock.GetUtcNow(), f.Clock.GetUtcNow()))));
        f.Client.UsualPrice = () => throw new HttpRequestException("offline");
        f.Source.Commit(LootTabSessionsTests.UniqueGear, 1, Model()); await f.Service.FlushAsync(); await f.Service.DisposeAsync();
        f.Source.Finish(); return f;
    }

    private static async Task LearnUsualPrice(Fixture f)
    {
        f.Client.UsualPrice = () => 100_000m;
        await f.Cache.GetReferencePriceAsync(f.Client, 7, LootTabSessionsTests.UniqueGear, default);
    }

    [Fact]
    public async Task AnExpensiveDropStaysOpenOnItsFirstDayAndIsReadAgainWhenItsUsualPriceBecomesKnown()
    {
        await using var f = await Uncompared(); f.Clock.Advance(TimeSpan.FromHours(1));
        for (var start = 0; start < 2; start++) { var young = await Start(f); Assert.Equal((1, 0), (young.Snapshot.Entries.Length, young.Snapshot.SettledSessions)); }
        f.Clock.Advance(TimeSpan.FromDays(2)); await Start(f);
        var waiting = await Start(f); Assert.Equal((0, 1), (waiting.Snapshot.Entries.Length, waiting.Snapshot.SettledSessions));
        Assert.Equal(new LootItemMarketValue(null, 1, LootValueGap.Unverified), Assert.Single(waiting.Value.Items).Value);

        await LearnUsualPrice(f);
        var compared = await Start(f); Assert.Equal((1, 0), (compared.Snapshot.Entries.Length, compared.Snapshot.SettledSessions));
        Assert.Equal(150_000m, Assert.Single(compared.Snapshot.Entries).CheckedUnitPrice);
        Assert.Equal(new LootItemMarketValue(132_000, 0, LootValueGap.None), Assert.Single(compared.Value.Items).Value);
        await Start(f); var settled = await Start(f);
        Assert.Equal((0, 1), (settled.Snapshot.Entries.Length, settled.Snapshot.SettledSessions)); AssertSame(compared.Value, settled.Value);
    }

    [Fact]
    public async Task AUsualPriceThatBecomesKnownWhileRunningChangesTheValueWithoutARestart()
    {
        await using var f = await Uncompared(); f.Clock.Advance(TimeSpan.FromDays(2)); await Start(f);
        await using var service = new ExchangeLootValuationService(() => f.Online, f.Source, f.Client, f.Cache, new(f.Files.Root), f.Clock);
        await service.FlushAsync(); Assert.Equal(1, service.Snapshot.SettledSessions); var session = f.Source.Session;
        Assert.Null(Assert.Single(service.FinalValue(session)!.Items).Value.NetKina);
        await LearnUsualPrice(f); await service.FlushAsync();
        Assert.Equal((0, 1), (service.Snapshot.SettledSessions, service.Snapshot.Entries.Length));
        Assert.Equal(132_000, Assert.Single(service.GetSessionValues([session])[session.Id].Items).Value.NetKina);
        Assert.Equal(132_000, Assert.Single(service.FinalValue(session)!.Items).Value.NetKina);
    }

    /// <summary>A cleanup between reading and publishing the receipts would otherwise count the session without its Market Kina for good.</summary>
    [Fact]
    public async Task TheRememberedValueStaysUntilTheReadReceiptsArePublished()
    {
        await using var f = await Uncompared(); f.Clock.Advance(TimeSpan.FromDays(2)); await Start(f);
        var store = new ExchangeLootValuationStore(f.Files.Root); var id = f.Source.Session.Id; Assert.Empty(store.ReadOpen());
        var receipt = Assert.Single(store.Reopen(id)); Assert.Empty(store.Reopen(id)); Assert.Equal(0, store.CountSettled().Sessions);
        Assert.NotNull(store.Settled(id)); Assert.True(store.Put(receipt with { CheckedUnitPrice = 90_000 })); Assert.NotNull(store.Settled(id));
        store.Tombstone(id); Assert.Null(store.Settled(id));
    }

    [Fact]
    public void DeletingOneSessionRightAfterTheValuesWereRememberedKeepsOnlyTheOthers()
    {
        using var files = new Files(); var first = new ExchangeLootValuationStore(files.Root); var sessions = new List<LootTrackerSession>();
        for (var index = 0; index < 3; index++)
        {
            var receipt = Pending(); Assert.True(first.Put(receipt with { Status = ExchangeLootValueStatus.Unknown, UnknownReason = "market-not-selected" }));
            sessions.Add(new() { Id = receipt.SessionId, StartedAt = At, Loot = [] });
        }
        var store = new ExchangeLootValuationStore(files.Root); var receipts = store.ReadOpen().ToLookup(receipt => receipt.SessionId);
        store.KeepSettled(sessions.Select(session => (session, receipts[session.Id].ToArray(), Array.Empty<AwaitedPrice>(),
            new LootSessionMarketValue(ImmutableDictionary<string, LootItemMarketValue>.Empty, null, null))));
        store.Tombstone(sessions[0].Id); store.FinishDeletions();
        var text = File.ReadAllText(OverviewOf(files)); Assert.DoesNotContain(sessions[0].Id, text);
        Assert.All(sessions.Skip(1), session => Assert.Contains(session.Id, text));
        var next = new ExchangeLootValuationStore(files.Root); Assert.Empty(next.ReadOpen()); Assert.Equal((2, 2, 2), next.CountSettled());
    }

    [Fact]
    public async Task DamagedReceiptsAreReportedAtEveryStart()
    {
        await using var f = await Finished((Material, 3)); await Start(f);
        File.WriteAllText(ReceiptsOf(f), "{}");
        for (var start = 0; start < 2; start++) Assert.True((await Start(f)).Snapshot.StatusIsError);
    }
}
