using System.Collections.Immutable;
using System.Net;
using Soulcrest.App.Services;
using Xunit;

namespace Soulcrest.App.Tests;

public sealed partial class ExchangeLootValuationTests
{
    private const int Material = 610530001, OtherMaterial = 610530005, Gear = 210230006, BoundGear = 210230081;
    private static readonly DateTimeOffset At = new(2026, 11, 1, 12, 0, 0, TimeSpan.Zero);
    private static string Id() => Guid.NewGuid().ToString("N");
    private static ExchangeMarketProfileSettings Model(int server = 7, decimal tax = 10, decimal fee = 2) =>
        new() { ServerId = server, Region = "eu", Faction = "elyos", SalesTaxPercent = tax, RegistrationFeePercent = fee };
    private static ExchangeLootValuationEntry Pending(int item = Material, long quantity = 3) =>
        new(Id(), Id(), Id(), item, quantity, At, Model(), ExchangeLootValueStatus.Pending);
    private static ExchangeMarketQuote Quote(int item = Material, int server = 7, decimal price = 10.7m) =>
        new(server, item, price, 2, At.AddMinutes(-1), At);

    [Fact]
    public void DecimalNetFloorsOnlyAfterBothCapturedPercentageAssumptions()
    {
        var value = ExchangeLootValuation.Evaluate(Pending(), Quote(), At)!;
        Assert.Equal(32, value.GrossKina); Assert.Equal(28, value.NetKina);
        Assert.Equal(ExchangeLootValueStatus.Estimated, value.Status);
        Assert.Equal("aion2.exchange", value.Source);
        Assert.NotEqual("own-server-market", value.Source);
        Assert.Null(ExchangeLootValuation.Evaluate(Pending(), Quote(server: 8), At));
        Assert.Null(ExchangeLootValuation.Evaluate(Pending(), Quote(item: OtherMaterial), At));
    }

    [Fact]
    public void EquipmentUsesNetBaseReferenceWhileBoundIdsAndSoulsAreExcluded()
    {
        var value = ExchangeLootValuation.Evaluate(Pending(Gear, 1), Quote(Gear, price: 101), At)!;
        Assert.Equal(ExchangeLootValueStatus.ReferenceOnly, value.Status); Assert.Equal(88, value.NetKina);
        Assert.False(ExchangeLootValuation.Eligible(new("Item:" + BoundGear, "Bound", LootTrackerLootKind.Item, 1)));
        Assert.False(ExchangeLootValuation.Eligible(new("SoulCrystal:1", "Soul", LootTrackerLootKind.Soul, 1)));
    }

    [Fact]
    public void SidecarRestoresFrozenValuesNeverRepricesAndKeepsHistoricalSourceTime()
    {
        using var f = new Files(); var entry = Pending(); var store = new ExchangeLootValuationStore(f.Root);
        Assert.True(store.Put(entry)); var priced = ExchangeLootValuation.Evaluate(entry, Quote(), At)!;
        Assert.True(store.Put(priced));
        var restored = Assert.Single(new ExchangeLootValuationStore(f.Root).ReadAll());
        Assert.Equal(priced, restored); Assert.Equal(At.AddMinutes(-1), restored.SourceCapturedAt);
        Assert.Throws<InvalidDataException>(() => store.Put(priced with { NetKina = 100 }));
        Assert.Throws<InvalidDataException>(() => store.Put(entry with { Quantity = 4 }));
        Assert.Equal(priced, Assert.Single(new ExchangeLootValuationStore(f.Root).ReadAll()));
    }

    [Fact]
    public void CorruptSidecarIsUnknownWriteProtectedAndNotOverwrittenByDelete()
    {
        using var f = new Files(); var entry = Pending(); var path = Path.Combine(f.Root, entry.SessionId + ".json");
        Directory.CreateDirectory(f.Root); File.WriteAllText(path, "{broken");
        var store = new ExchangeLootValuationStore(f.Root);
        Assert.Empty(store.ReadAll()); Assert.True(store.HasIssues); Assert.False(store.Put(entry));
        store.Tombstone(entry.SessionId); Assert.Equal("{broken", File.ReadAllText(path));
    }

    [Fact]
    public void HistoricalProofUsesItsValuationTimeAndRejectsAFirstPriceAfterTenMinutes()
    {
        var entry = Pending(); var priced = ExchangeLootValuation.Evaluate(entry, Quote(), At)!;
        ExchangeLootValuationStore.ValidateEntry(priced); // No current clock may age a frozen value out.
        Assert.Throws<InvalidDataException>(() => ExchangeLootValuationStore.ValidateEntry(priced with
            { SourceCapturedAt = At.AddHours(-3) }));
        Assert.Throws<InvalidDataException>(() => ExchangeLootValuationStore.ValidateEntry(priced with
            { ValuedAt = At.AddMinutes(11) }));
    }

    [Fact]
    public void TombstonePersistsAndNeverResurrectsDeletedSession()
    {
        using var f = new Files(); var entry = Pending(); var store = new ExchangeLootValuationStore(f.Root);
        Assert.True(store.Put(entry)); store.Tombstone(entry.SessionId);
        var restart = new ExchangeLootValuationStore(f.Root);
        Assert.True(restart.IsDeleted(entry.SessionId)); Assert.False(restart.Put(entry)); Assert.Empty(restart.ReadAll());
    }

    [Fact]
    public void PendingWithoutCapturedServerIsCorruptAndWriteProtectedOnRecovery()
    {
        using var f = new Files(); var entry = Pending(); var store = new ExchangeLootValuationStore(f.Root); Assert.True(store.Put(entry));
        var path = Path.Combine(f.Root, entry.SessionId + ".json");
        var text = File.ReadAllText(path).Replace("\"ServerId\":7", "\"ServerId\":null", StringComparison.Ordinal);
        File.WriteAllText(path, text); var restarted = new ExchangeLootValuationStore(f.Root);
        Assert.Empty(restarted.ReadAll()); Assert.True(restarted.IsBlocked(entry.SessionId)); Assert.False(restarted.Put(entry));
        Assert.Equal(text, File.ReadAllText(path));
    }

    [Fact]
    public async Task OrphanPendingExpiresWithoutHistoryWithoutRequestingOrRunningForever()
    {
        using var files = new Files(); var clock = new Clock(); var entry = Pending();
        Assert.True(new ExchangeLootValuationStore(files.Root).Put(entry)); clock.Advance(TimeSpan.FromMinutes(11));
        var client = new Client(clock); var source = new Source(clock);
        await using var service = new ExchangeLootValuationService(() => true, source, client, Cache(clock), new(files.Root), clock);
        await service.FlushAsync(); Assert.Equal(0, service.Snapshot.PendingCount); Assert.Empty(client.Requests);
        Assert.Equal(ExchangeLootValueStatus.Unknown, Assert.Single(service.Snapshot.Entries).Status);
    }

    [Fact]
    public async Task NewReceiptsFreezeDifferentPricesFeesAndServersWithoutChangingLootOrClock()
    {
        await using var f = new Fixture(); await f.Service.FlushAsync();
        var first = f.Source.Commit(Material, 2, Model()); await f.Service.FlushAsync();
        var original = f.Source.Snapshot;
        Assert.Equal(new(17, 0, LootValueGap.None), f.Value());
        Assert.Equal(2, Assert.Single(f.Source.Session.Loot).Quantity);
        f.Clock.Advance(TimeSpan.FromSeconds(5));
        f.Source.Commit(Material, 1, Model(8, tax: 20, fee: 5)); await f.Service.FlushAsync();
        Assert.Equal(new(25, 0, LootValueGap.None), f.Value()); // 17 and 1 x 11 after 20 % + 5 % fees.
        Assert.Equal(new(17, 0, LootValueGap.None), Value(f.Service, original.Sessions[0]));
        Assert.Equal(1, f.Source.Session.TimelineEvents.Count(x => x.Id == first.Fact.Id));
        Assert.Equal(At, f.Source.Session.StartedAt); Assert.Equal(3, f.Source.Session.ItemCount);
        Assert.Contains(f.Client.Requests, x => x.Server == 8);
    }

    [Fact]
    public async Task ExistingFactsDoNotBackfillAndExplicitPendingSidecarsResumeIdempotently()
    {
        using var files = new Files(); var clock = new Clock(); var source = new Source(clock);
        var fact = source.Commit(Material, 2, Model()); var client = new Client(clock); var cache = Cache(clock);
        var store = new ExchangeLootValuationStore(files.Root);
        await using (var service = new ExchangeLootValuationService(() => true, source, client, cache, store, clock))
        {
            await service.FlushAsync(); Assert.Empty(client.Requests); Assert.Equal(new(null, 2, LootValueGap.NotRecorded), Value(service, source.Session));
        }
        var pending = new ExchangeLootValuationEntry(source.Session.Id, source.ProfileId, fact.Fact.Id, Material, 2, At, Model(), ExchangeLootValueStatus.Pending);
        Assert.True(new ExchangeLootValuationStore(files.Root).Put(pending));
        await using (var resumed = new ExchangeLootValuationService(() => true, source, client, cache, new(files.Root), clock))
        {
            await resumed.FlushAsync(); Assert.Equal(17, Value(resumed, source.Session).NetKina);
            await resumed.FlushAsync(); Assert.Single(client.Requests);
        }
        clock.Advance(TimeSpan.FromDays(3));
        await using var frozen = new ExchangeLootValuationService(() => true, source, client, cache, new(files.Root), clock);
        await frozen.FlushAsync(); Assert.Equal(17, Value(frozen, source.Session).NetKina); Assert.Single(client.Requests);
    }

    [Theory]
    [InlineData(2, true)] [InlineData(3, false)]
    public async Task ADropShortlyBeforeARestartStillGetsItsPriceAlthoughOnlyTheSessionTotalIsSaved(long receiptQuantity, bool priced)
    {
        using var files = new Files(); var clock = new Clock(); var source = new Source(clock);
        var fact = source.Commit(Material, 2, Model()); source.Restart(); var client = new Client(clock);
        Assert.True(new ExchangeLootValuationStore(files.Root).Put(new ExchangeLootValuationEntry(source.Session.Id, source.ProfileId,
            fact.Fact.Id, Material, receiptQuantity, At, Model(), ExchangeLootValueStatus.Pending)));
        await using var service = new ExchangeLootValuationService(() => true, source, client, Cache(clock), new(files.Root), clock);
        await service.FlushAsync();
        Assert.Equal(new LootItemMarketValue(priced ? 17 : null, priced ? 0 : 2, priced ? LootValueGap.None : LootValueGap.NotRecorded),
            Value(service, source.Session));
        Assert.Equal(priced ? 1 : 0, client.Requests.Count);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task UnknownTradeCategoryIsRequestedAndPricedOnlyByAnExactOffer(bool offered)
    {
        const int unclassified = int.MaxValue;
        Assert.Null(MonsterLootItemCatalog.Default.TradeFacts(unclassified).HasTradeCategory);
        await using var f = new Fixture();
        if (!offered) f.Client.Reply = (_, _, _) => Task.FromResult(ImmutableArray<ExchangeMarketQuote>.Empty);
        f.Source.Commit(unclassified, 2, Model()); await f.Service.FlushAsync();
        Assert.Equal(new[] { unclassified }, Assert.Single(f.Client.Requests).Items);
        Assert.Equal(offered ? 17L : null, f.Value(unclassified).NetKina);
        f.Clock.Advance(TimeSpan.FromMinutes(11)); await f.Service.FlushAsync();
        Assert.Equal(offered ? new(17, 0, LootValueGap.None) : new(null, 2, LootValueGap.TradeUnknown), f.Value(unclassified));
    }

    /// <summary>A session appears about ten seconds after its first find. Its prices must not wait: the app may be closed before.</summary>
    [Fact]
    public async Task ReceiptsOfASessionThatIsNotShownYetArePricedAtOnce()
    {
        await using var f = new Fixture(); f.Source.Hidden = true;
        f.Source.Commit(Material, 2, Model()); await f.Service.FlushAsync();
        Assert.Equal(0, f.Service.Snapshot.PendingCount); Assert.Single(f.Client.Requests);
        f.Clock.Advance(TimeSpan.FromSeconds(10)); f.Source.Hidden = false; f.Source.Signal(); await f.Service.FlushAsync();
        Assert.Single(f.Client.Requests);
        Assert.Equal(new(17, 0, LootValueGap.None), f.Value());
    }

    [Fact]
    public async Task MissingResponsesStayPendingUntilWindowThenUnknownAndNeverRepriceLater()
    {
        await using var f = new Fixture(); f.Client.Reply = (_, _, _) => Task.FromResult(ImmutableArray<ExchangeMarketQuote>.Empty);
        f.Source.Commit(Material, 1, Model()); await f.Service.FlushAsync();
        Assert.Equal(1, f.Service.Snapshot.PendingCount); Assert.Equal(new(null, 1, LootValueGap.Pending), f.Value());
        f.Clock.Advance(TimeSpan.FromMinutes(1)); await f.Service.FlushAsync(); Assert.Equal(2, f.Client.Requests.Count);
        f.Clock.Advance(TimeSpan.FromMinutes(10)); await f.Service.FlushAsync();
        f.Client.Reply = null; await f.Service.FlushAsync(); Assert.Equal(2, f.Client.Requests.Count);
        Assert.Equal(new(null, 1, LootValueGap.NoOffer), f.Value());
    }

    [Fact]
    public async Task OfflineKeepsUsableCacheAndExpiredCacheNeverCreatesAValue()
    {
        await using var f = new Fixture { Online = false };
        f.Cache.PutQuotes([Quote() with { CapturedAt = At.AddHours(-1), FetchedAt = At.AddMinutes(-20) }]);
        f.Source.Commit(Material, 1, Model()); await f.Service.FlushAsync();
        Assert.Equal(new(9, 0, LootValueGap.None), f.Value()); Assert.Empty(f.Client.Requests);
        f.Clock.Advance(TimeSpan.FromHours(2)); f.Source.Commit(OtherMaterial, 1, Model()); await f.Service.FlushAsync();
        Assert.Equal(1, f.Service.Snapshot.PendingCount); Assert.Empty(f.Client.Requests);
    }

    [Fact]
    public async Task ValidPriceAfterInitialMissingResponseCanFreezeOnlyInsideReceiptWindow()
    {
        await using var f = new Fixture(); f.Client.Reply = (_, _, _) => Task.FromResult(ImmutableArray<ExchangeMarketQuote>.Empty);
        f.Source.Commit(Material, 2, Model()); await f.Service.FlushAsync(); Assert.Equal(1, f.Service.Snapshot.PendingCount);
        f.Clock.Advance(TimeSpan.FromMinutes(1)); f.Client.Reply = null; await f.Service.FlushAsync();
        Assert.Equal(new(17, 0, LootValueGap.None), f.Value()); Assert.Equal(0, f.Service.Snapshot.PendingCount);
    }

    [Fact]
    public async Task CachedPriceCannotCrossAConflictingCapturedRegionOrFaction()
    {
        await using var f = new Fixture { Online = false }; f.Cache.PutQuotes([Quote()]);
        f.Source.Commit(Material, 1, Model() with { Region = "asia" }); await f.Service.FlushAsync();
        Assert.Null(f.Value().NetKina); Assert.Empty(f.Client.Requests);
    }

    [Fact]
    public async Task GearReferenceIsIncludedInNetButNotClaimedAsExactVariantAndBoundDoesNotRequest()
    {
        await using var f = new Fixture(); f.Source.Commit(Gear, 1, Model()); f.Source.Commit(BoundGear, 1, Model());
        await f.Service.FlushAsync();
        Assert.Equal(new(8, 0, LootValueGap.None), f.Value(Gear));
        Assert.DoesNotContain("Item:" + BoundGear, f.Service.GetSessionValues([f.Source.Session])[f.Source.Session.Id].Items.Keys);
        Assert.Equal(ExchangeLootValueStatus.ReferenceOnly, Assert.Single(f.Service.Snapshot.Entries).Status);
        Assert.DoesNotContain(f.Client.Requests.SelectMany(x => x.Items), x => x == BoundGear);
    }

    [Fact]
    public async Task AReceiptOfAnotherProfileOrDropTimeIsNotCounted()
    {
        await using var f = new Fixture(); f.Source.Commit(Material, 1, Model()); await f.Service.FlushAsync();
        var session = f.Source.Session;
        Assert.Equal(new(8, 0, LootValueGap.None), Value(f.Service, session));
        var notRecorded = new LootItemMarketValue(null, 1, LootValueGap.NotRecorded);
        Assert.Equal(notRecorded, Value(f.Service, session with { Character = session.Character! with { ProfileId = Id() } }));
        Assert.Equal(notRecorded, Value(f.Service, session with { TimelineEvents = [session.TimelineEvents[0] with { At = At.AddSeconds(1) }] }));
    }

    [Fact]
    public async Task DeletionDuringHttpCancelsAndLateResponseCannotResurrectSidecar()
    {
        await using var f = new Fixture(); var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var late = new TaskCompletionSource<ImmutableArray<ExchangeMarketQuote>>(TaskCreationOptions.RunContinuationsAsynchronously);
        f.Client.Reply = (_, _, _) => { entered.TrySetResult(); return late.Task; };
        f.Source.Commit(Material, 1, Model()); await entered.Task.WaitAsync(TimeSpan.FromSeconds(5));
        var sessionId = f.Source.Session.Id; f.Source.Delete(); late.SetResult([Quote()]);
        await f.Service.FlushAsync(); Assert.Empty(f.Service.Snapshot.Entries);
        Assert.True(new ExchangeLootValuationStore(f.Files.Root).IsDeleted(sessionId));
    }

    [Fact]
    public async Task OfflineCancelsTheInFlightQuoteAndQueuedServerRequestWithoutSendingASecondHttpRequest()
    {
        await using var f = new Fixture(); var quoteStarted = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var serverStarted = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var canceled = 0;
        async Task<ImmutableArray<ExchangeMarketQuote>> WaitQuotes(int _, IReadOnlyCollection<int> __, CancellationToken ct)
        { quoteStarted.TrySetResult(); try { await Task.Delay(Timeout.InfiniteTimeSpan, ct); } catch (OperationCanceledException) { Interlocked.Increment(ref canceled); throw; } return []; }
        async Task<ImmutableArray<ExchangeMarketServer>> WaitServers(CancellationToken ct)
        { serverStarted.TrySetResult(); try { await Task.Delay(Timeout.InfiniteTimeSpan, ct); } catch (OperationCanceledException) { Interlocked.Increment(ref canceled); throw; } return []; }
        f.Client.Reply = WaitQuotes; f.Client.ServerReply = WaitServers;
        f.Clock.Advance(ExchangeMarketCache.FetchTtl + TimeSpan.FromSeconds(1));
        f.Source.Commit(Material, 1, Model()); await quoteStarted.Task.WaitAsync(TimeSpan.FromSeconds(5));
        var loading = f.Service.LoadServersAsync();
        Assert.False(loading.IsCompleted); Assert.False(serverStarted.Task.IsCompleted);
        f.Online = false; f.Source.Signal(); await Assert.ThrowsAnyAsync<OperationCanceledException>(() => loading);
        await f.Service.FlushAsync(); Assert.Equal(1, canceled); Assert.False(serverStarted.Task.IsCompleted);
        Assert.Equal(1, f.Source.Session.ItemCount);
    }

    [Fact]
    public async Task NoOpRefreshDoesNotRepublishFrozenSnapshots()
    {
        await using var f = new Fixture(); f.Source.Commit(Material, 1, Model()); await f.Service.FlushAsync();
        var old = f.Service.Snapshot; var notices = 0; f.Service.Changed += () => notices++;
        await f.Service.FlushAsync(); f.Source.Signal(); await f.Service.FlushAsync();
        Assert.Same(old, f.Service.Snapshot); Assert.Equal(0, notices);
    }

    [Fact]
    public async Task RetryAfterIsRespectedAndALatePriceStillUsesTheFeesOfItsDrop()
    {
        await using var f = new Fixture();
        f.Source.Commit(Material, 2, Model()); await f.Service.FlushAsync();
        f.Client.Reply = (_, _, _) => throw new ExchangeMarketApiException("Synthetic busy", HttpStatusCode.TooManyRequests, TimeSpan.FromMinutes(5));
        f.Source.Commit(OtherMaterial, 3, Model(8, 20, 4)); await f.Service.FlushAsync();
        var calls = f.Client.Requests.Count;
        f.Clock.Advance(TimeSpan.FromMinutes(4)); await f.Service.FlushAsync(); Assert.Equal(calls, f.Client.Requests.Count);
        Assert.Equal(new(17, 0, LootValueGap.None), f.Value()); Assert.Equal(new(null, 3, LootValueGap.Pending), f.Value(OtherMaterial));
        f.Clock.Advance(TimeSpan.FromMinutes(1)); f.Client.Reply = null; await f.Service.FlushAsync();
        Assert.Equal(calls + 1, f.Client.Requests.Count);
        Assert.Equal(new(25, 0, LootValueGap.None), f.Value(OtherMaterial)); // 3 x 11 after 20 % + 4 % fees.
    }

    [Fact]
    public async Task ServerLoadCanceledByOfflineCannotPublishLateReplyAfterReenable()
    {
        await using var f = new Fixture();
        f.Clock.Advance(ExchangeMarketCache.FetchTtl + TimeSpan.FromSeconds(1));
        var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var late = new TaskCompletionSource<ImmutableArray<ExchangeMarketServer>>(TaskCreationOptions.RunContinuationsAsynchronously);
        f.Client.ServerReply = _ => { entered.TrySetResult(); return late.Task; };
        var loading = f.Service.LoadServersAsync(); await entered.Task.WaitAsync(TimeSpan.FromSeconds(5));
        f.Online = false; f.Source.Signal(); f.Online = true;
        late.SetResult([new(99, "Canceled response", "eu", "Europe", "elyos", true)]);
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => loading);
        Assert.DoesNotContain(f.Service.Servers, s => s.ServerId == 99);
    }

    [Fact]
    public async Task NewReceiptsForTheSameUnlistedItemReuseTheSuccessfulMissingPriceLookup()
    {
        await using var f = new Fixture();
        f.Client.Reply = (_, _, _) => Task.FromResult(ImmutableArray<ExchangeMarketQuote>.Empty);
        f.Source.Commit(Material, 1, Model()); await f.Service.FlushAsync();
        for (var index = 0; index < 5; index++)
        {
            f.Source.Commit(Material, 2, Model()); await f.Service.FlushAsync();
        }
        Assert.Single(f.Client.Requests);
        Assert.Equal(11, f.Source.Session.ItemCount);
        Assert.All(f.Service.Snapshot.Entries, entry => Assert.Equal(ExchangeLootValueStatus.Pending, entry.Status));
        f.Clock.Advance(ExchangeMarketCache.FetchTtl + TimeSpan.FromSeconds(1));
        f.Source.Commit(Material, 1, Model()); await f.Service.FlushAsync();
        Assert.Equal(2, f.Client.Requests.Count);
    }

    [Fact]
    public async Task NewReceiptsCannotBypassSharedNetworkFailureBackoff()
    {
        await using var f = new Fixture();
        f.Client.Reply = (_, _, _) => throw new HttpRequestException("Synthetic provider outage");
        f.Source.Commit(Material, 1, Model()); await f.Service.FlushAsync();
        f.Source.Commit(OtherMaterial, 2, Model()); await f.Service.FlushAsync();
        f.Source.Commit(Material, 3, Model()); await f.Service.FlushAsync();
        Assert.Single(f.Client.Requests);
        Assert.Equal(6, f.Source.Session.ItemCount);
        Assert.True(f.Service.Snapshot.StatusIsError);
        Assert.Equal(new(null, 4, LootValueGap.Pending), f.Value());
    }

    [Fact]
    public async Task LiveCurrentPricesReuseFrozenOfferFetchAndLeaveFrozenReceiptsUnchanged()
    {
        await using var f = new Fixture();
        var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        f.Client.Reply = async (server, ids, cancellationToken) =>
        {
            entered.TrySetResult(); await release.Task.WaitAsync(cancellationToken);
            return ids.Select(id => new ExchangeMarketQuote(server, id, 10, 2, f.Clock.GetUtcNow(), f.Clock.GetUtcNow())).ToImmutableArray();
        };
        f.Source.Commit(Material, 2, Model()); await entered.Task.WaitAsync(TimeSpan.FromSeconds(5));
        await using var editor = new OverlayEditorMarketService(
            () => new(f.Source.Session, true, new(null, null, null, 0), null, false, f.Clock.GetUtcNow()),
            _ => Model(), () => f.Online, f.Client, f.Cache, f.Clock);
        var editorWaiting = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        editor.Changed += () => { if (editor.Snapshot.Loading) editorWaiting.TrySetResult(); };
        using var lease = editor.Acquire();
        var refresh = editor.RefreshAsync();
        // The live current-price lookup waits behind the committed-offer request on the same gate.
        await editorWaiting.Task.WaitAsync(TimeSpan.FromSeconds(5));
        Assert.Empty(f.Client.AverageRequests);
        release.TrySetResult();
        await Task.WhenAll(refresh, f.Service.FlushAsync()).WaitAsync(TimeSpan.FromSeconds(5));
        Assert.Single(f.Client.Requests);
        Assert.Empty(f.Client.AverageRequests);
        Assert.Equal(17, editor.Snapshot.NetKina); // Current offer10 * quantity2 * .88, floored once.
        Assert.Equal(17, f.Value().NetKina); // Frozen offer10.
        var frozen = f.Service.Snapshot.Entries;
        f.Cache.PutQuotes([new(7, Material, 20, 2, f.Clock.GetUtcNow(), f.Clock.GetUtcNow())]);
        await editor.RefreshAsync(); await f.Service.FlushAsync();
        Assert.Equal(35, editor.Snapshot.NetKina);
        Assert.Equal(frozen, f.Service.Snapshot.Entries);
        Assert.Equal(17, f.Value().NetKina);
        Assert.Single(f.Client.Requests); Assert.Empty(f.Client.AverageRequests);
    }

    [Fact]
    public async Task AnExtremeProviderRetryDoesNotFaultTheWorkerOrMarkItsValuationStoreAsDamaged()
    {
        await using var f = new Fixture();
        f.Client.Reply = (_, _, _) => throw new ExchangeMarketApiException(
            "Synthetic long maintenance", HttpStatusCode.ServiceUnavailable, TimeSpan.MaxValue);
        f.Source.Commit(Material, 1, Model()); await f.Service.FlushAsync();
        f.Source.Commit(OtherMaterial, 2, Model()); await f.Service.FlushAsync();
        Assert.Single(f.Client.Requests);
        Assert.All(f.Service.Snapshot.Entries, entry => Assert.Equal(DateTimeOffset.MaxValue, entry.NextAttemptAt));
        Assert.True(f.Service.Snapshot.StatusIsError);
        Assert.DoesNotContain("beschädigt", f.Service.Snapshot.Status);
        Assert.Equal(3, f.Source.Session.ItemCount);
    }

    [Fact]
    public async Task AnotherConsumersSuccessfulCacheRefreshClearsAnOldRequestErrorWithoutRepricingFrozenReceipts()
    {
        await using var f = new Fixture();
        f.Client.Reply = (_, _, _) => throw new HttpRequestException("Synthetic outage");
        f.Source.Commit(Material, 2, Model()); await f.Service.FlushAsync();
        Assert.True(f.Service.Snapshot.StatusIsError);
        f.Clock.Advance(TimeSpan.FromSeconds(31));
        f.Cache.PutQuotes([new(7, Material, 10, 2, f.Clock.GetUtcNow(), f.Clock.GetUtcNow())]);
        await f.Service.FlushAsync();
        Assert.False(f.Service.Snapshot.StatusIsError);
        Assert.Equal(17, f.Value().NetKina);
        Assert.Single(f.Client.Requests);
        var frozen = f.Service.Snapshot.Entries;
        f.Cache.PutQuotes([new(7, Material, 20, 2, f.Clock.GetUtcNow(), f.Clock.GetUtcNow())]);
        await f.Service.FlushAsync();
        Assert.Equal(frozen, f.Service.Snapshot.Entries);
        Assert.Equal(17, f.Value().NetKina);
    }

    /// <summary>User decision 2027-01-01: expensive gear keeps the value it had when it dropped, also without an open overlay.</summary>
    [Theory]
    [InlineData(150_000, 100_000, 132_000)] // A usual offer counts as it was.
    [InlineData(9_000_000, 200_000, 176_000)] // An absurd one counts the usual price of that day.
    public async Task ExpensiveGearKeepsTheValueOfItsDropForGood(int offer, int usual, long net)
    {
        await using var f = new Fixture(); var usualNow = (decimal)usual; f.Client.UsualPrice = () => usualNow;
        f.Client.Reply = (server, items, _) => Task.FromResult(items.Select(id => new ExchangeMarketQuote(server, id, offer, 2, f.Clock.GetUtcNow(), f.Clock.GetUtcNow())).ToImmutableArray());
        f.Source.Commit(LootTabSessionsTests.UniqueGear, 1, Model()); await f.Service.FlushAsync();
        LootItemMarketValue Shown(ExchangeLootValuationService service) => Value(service, f.Source.Session, LootTabSessionsTests.UniqueGear);
        Assert.Equal(new(net, 0, LootValueGap.None), Shown(f.Service));
        Assert.Equal((7, LootTabSessionsTests.UniqueGear), Assert.Single(f.Client.UsualPriceRequests));
        Assert.Equal(Math.Min(offer, usual * (offer > usual * 3 ? 1 : 3)), Assert.Single(f.Service.Snapshot.Entries).CheckedUnitPrice);

        // The usual price changes later and is forgotten after its maximum age; neither touches the old drop.
        usualNow = 1_000_000; f.Clock.Advance(TimeSpan.FromDays(8)); await f.Cache.GetReferencePriceAsync(f.Client, 7, LootTabSessionsTests.UniqueGear, CancellationToken.None);
        await f.Service.FlushAsync(); Assert.Equal(new(net, 0, LootValueGap.None), Shown(f.Service));
        f.Clock.Advance(TimeSpan.FromDays(60)); f.Source.Restart(); var requests = f.Client.UsualPriceRequests.Count;
        await using var later = new ExchangeLootValuationService(() => true, f.Source, f.Client, Cache(f.Clock), new(f.Files.Root), f.Clock);
        await later.FlushAsync(); Assert.Equal(new(net, 0, LootValueGap.None), Shown(later)); Assert.Equal(requests, f.Client.UsualPriceRequests.Count);
    }

    /// <summary>User request 2027-01-01: the Market-Kina of a deleted session stays counted, so it is deleted only with its final value.</summary>
    [Fact]
    public async Task ASessionHasItsFinalValueOnceNoPriceIsOpenAnyMore()
    {
        await using var f = new Fixture(); var reachable = false;
        f.Client.UsualPrice = () => reachable ? 100_000m : throw new ExchangeMarketApiException("Synthetic history failure") { ResourceOnly = true };
        f.Client.Reply = (server, items, _) => Task.FromResult(items.Select(id => new ExchangeMarketQuote(server, id, 150_000, 2, f.Clock.GetUtcNow(), f.Clock.GetUtcNow())).ToImmutableArray());
        LootItemMarketValue? Final() => f.Service.FinalValue(f.Source.Session)?.Items["Item:" + LootTabSessionsTests.UniqueGear];
        f.Source.Commit(LootTabSessionsTests.UniqueGear, 1, Model()); await f.Service.FlushAsync();
        Assert.Null(Final()); // Its offer is known, the comparison with the usual price is not.
        reachable = true; f.Clock.Advance(TimeSpan.FromHours(2)); await f.Service.FlushAsync();
        Assert.Equal(new(132_000, 0, LootValueGap.None), Final());

        f.Online = false; f.Source.Commit(Material, 3, Model()); await f.Service.FlushAsync(); Assert.Null(Final());
        f.Clock.Advance(TimeSpan.FromMinutes(11)); await f.Service.FlushAsync(); // No price came in time; waiting longer would change nothing.
        Assert.Equal(new(132_000, 0, LootValueGap.None), Final());
        Assert.Equal(new(null, 3, LootValueGap.NoOffer), f.Service.FinalValue(f.Source.Session)!.Items["Item:" + Material]);
    }

    [Fact]
    public async Task ASessionWhoseReceiptsCannotBeReadHasNoFinalValue()
    {
        await using var f = new Fixture(); f.Source.Commit(Material, 3, Model()); await f.Service.FlushAsync(); Assert.NotNull(f.Service.FinalValue(f.Source.Session));
        File.WriteAllText(Path.Combine(f.Files.Root, f.Source.Session.Id + ".json"), "{ damaged");
        await using var later = new ExchangeLootValuationService(() => true, f.Source, f.Client, Cache(f.Clock), new(f.Files.Root), f.Clock);
        await later.FlushAsync(); f.Clock.Advance(TimeSpan.FromDays(30));
        Assert.Null(later.FinalValue(f.Source.Session)); Assert.NotNull(later.FinalValue(f.Source.Session with { Id = Id() }));
    }

    [Fact]
    public async Task AGearPriceWithoutAComparisonHoldsItsSessionForOneDayAtMost()
    {
        await using var f = new Fixture(); f.Client.UsualPrice = () => throw new ExchangeMarketApiException("Synthetic history failure") { ResourceOnly = true };
        f.Client.Reply = (server, items, _) => Task.FromResult(items.Select(id => new ExchangeMarketQuote(server, id, 150_000, 2, f.Clock.GetUtcNow(), f.Clock.GetUtcNow())).ToImmutableArray());
        f.Source.Commit(LootTabSessionsTests.UniqueGear, 1, Model()); await f.Service.FlushAsync();
        f.Clock.Advance(TimeSpan.FromHours(23)); Assert.Null(f.Service.FinalValue(f.Source.Session));
        f.Clock.Advance(TimeSpan.FromHours(2)); Assert.Equal(1, f.Service.FinalValue(f.Source.Session)!.Items.Values.Single().MissingQuantity);
    }

    [Fact]
    public async Task AUsualPriceIsAskedForOnlyOnTheDayOfTheDropAndAFailureWaits()
    {
        await using var f = new Fixture(); var reachable = false;
        f.Client.UsualPrice = () => reachable ? 100_000m : throw new ExchangeMarketApiException("Synthetic history failure") { ResourceOnly = true };
        f.Client.Reply = (server, items, _) => Task.FromResult(items.Select(id => new ExchangeMarketQuote(server, id, 150_000, 2, f.Clock.GetUtcNow(), f.Clock.GetUtcNow())).ToImmutableArray());
        f.Source.Commit(LootTabSessionsTests.UniqueGear, 1, Model()); f.Source.Commit(Material, 1, Model()); await f.Service.FlushAsync(); await f.Service.FlushAsync();
        Assert.Equal((7, LootTabSessionsTests.UniqueGear), Assert.Single(f.Client.UsualPriceRequests)); // Materials need none.
        Assert.All(f.Service.Snapshot.Entries, entry => Assert.Null(entry.CheckedUnitPrice));
        var facts = DiagnosticContributors.Create(new Services(f.Service)).Single(row => row.FeatureIds.Contains("loot-market")).Collect("loot-market").Facts;
        Assert.Equal((0, 1), ((int)facts["gearPricesFrozen"]!, (int)facts["gearPricesUnchecked"]!));
        f.Clock.Advance(TimeSpan.FromHours(2)); await f.Service.FlushAsync(); Assert.Equal(2, f.Client.UsualPriceRequests.Count);
        reachable = true; f.Clock.Advance(TimeSpan.FromHours(23)); await f.Service.FlushAsync(); Assert.Equal(2, f.Client.UsualPriceRequests.Count);
        Assert.All(f.Service.Snapshot.Entries, entry => Assert.Null(entry.CheckedUnitPrice));
    }

    [Fact]
    public void AReceiptAcceptsItsComparisonOnceAndNothingElse()
    {
        using var files = new Files(); var store = new ExchangeLootValuationStore(files.Root);
        var pending = new ExchangeLootValuationEntry(Id(), Id(), Id(), LootTabSessionsTests.UniqueGear, 1, At, Model(), ExchangeLootValueStatus.Pending);
        var priced = ExchangeLootValuation.Evaluate(pending, new(7, pending.ItemId, 150_000, 2, At, At), At)!;
        Assert.True(store.Put(pending)); Assert.True(store.Put(priced));
        Assert.DoesNotContain("CheckedUnitPrice", File.ReadAllText(Path.Combine(files.Root, pending.SessionId + ".json")));
        Assert.Throws<InvalidDataException>(() => store.Put(priced with { CheckedUnitPrice = 150_001 }));
        Assert.Throws<InvalidDataException>(() => store.Put(priced with { CheckedUnitPrice = 0 }));
        Assert.Throws<InvalidDataException>(() => store.Put(priced with { CheckedUnitPrice = 90_000, NetKina = 1 }));
        Assert.True(store.Put(priced with { CheckedUnitPrice = 90_000 }));
        Assert.Throws<InvalidDataException>(() => store.Put(priced with { CheckedUnitPrice = 80_000 })); Assert.Throws<InvalidDataException>(() => store.Put(priced));
        Assert.Equal(90_000, Assert.Single(new ExchangeLootValuationStore(files.Root).ReadAll()).CheckedUnitPrice);
    }

    /// <summary>What the loot tab shows for one item of a session.</summary>
    private static LootItemMarketValue Value(ExchangeLootValuationService service, LootTrackerSession session, int item = Material) =>
        service.GetSessionValues([session])[session.Id].Items["Item:" + item];

    private sealed class Services(ExchangeLootValuationService service) : IServiceProvider
    { public object? GetService(Type type) => type == typeof(ExchangeLootValuationService) ? service : null; }

    private static ExchangeMarketCache Cache(Clock clock)
    {
        var cache = new ExchangeMarketCache(clock);
        cache.SaveServers([new(7, "Test A", "eu", "Europe", "elyos", true), new(8, "Test B", "eu", "Europe", "elyos", true)]);
        return cache;
    }
    private sealed class Files : IDisposable
    {
        public string Root { get; } = Path.Combine(Path.GetTempPath(), "Soulcrest-ExchangeValuationTests-" + Id());
        public void Dispose() { if (Directory.Exists(Root)) Directory.Delete(Root, true); }
    }
    private sealed class Clock : TimeProvider
    {
        private DateTimeOffset _now = At;
        public override DateTimeOffset GetUtcNow() => _now;
        public void Advance(TimeSpan elapsed) => _now += elapsed;
    }
    private sealed class Source(Clock clock) : ICommittedLootFactSource
    {
        public string ProfileId { get; } = Id();
        public LootTrackerSession Session { get; private set; } = new()
        { Id = Id(), TimelineVersion = 1, UnifiedVersion = 1, StartedAt = At, Loot = [] };
        public bool Hidden { get; set; }
        public LootTrackerSnapshot Snapshot => new(Hidden ? [] : [Session], clock.GetUtcNow()) { NotShownYet = Hidden ? Session : null };
        public event Action? Changed;
        public event Action<CommittedLootFact>? LootFactCommitted;
        public event Action<string>? SessionDeleted;
        public CommittedLootFact Commit(int item, long quantity, ExchangeMarketProfileSettings model)
        {
            var row = new LootTrackerLoot("Item:" + item, "Synthetic material", LootTrackerLootKind.Item, quantity);
            var fact = new LootTrackerTimelineEvent(Id(), LootTrackerTimelineEventKind.Drop, clock.GetUtcNow(), clock.GetUtcNow() - At) { Loot = [row], Origin = LootTrackerActivityOrigin.Pve };
            var total = Session.Loot.Where(x => x.Id != row.Id).ToImmutableArray().Add(row with { Quantity = (Session.Loot.FirstOrDefault(x => x.Id == row.Id)?.Quantity ?? 0) + quantity });
            Session = Session with { Character = new(ProfileId, "Synthetic profile"), TimelineEvents = Session.TimelineEvents.Add(fact), Loot = total,
                ItemCount = (Session.ItemCount ?? 0) + quantity, LastLootAt = fact.At };
            var committed = new CommittedLootFact(Session.Id, ProfileId, fact, model); LootFactCommitted?.Invoke(committed); Signal(); return committed;
        }
        public void Delete() => SessionDeleted?.Invoke(Session.Id);
        public void Restart() => Session = UnifiedLootSessionStore.FinalState(Session);
        /// <summary>Ended, and read from disk again at the next start.</summary>
        public void Finish() => Session = UnifiedLootSessionStore.FinalState(Session) with { Status = LootTrackerSessionStatus.Completed, EndedAt = Session.LastLootAt };
        public void Rename(long quantity) => Session = Session with { Loot = [Session.Loot[0] with { Quantity = quantity }], ItemCount = quantity };
        public void Signal() => Changed?.Invoke();
    }
    private sealed class Client(Clock clock) : IExchangeMarketClient, IExchangeMarketAverageClient, IExchangeMarketReferenceClient
    {
        public List<(int Server, int Item)> UsualPriceRequests { get; } = [];
        public Func<decimal>? UsualPrice;
        public Task<ExchangeMarketReferencePrice> GetReferencePriceAsync(int serverId, int itemId, CancellationToken cancellationToken)
        {
            UsualPriceRequests.Add((serverId, itemId));
            return Task.FromResult(new ExchangeMarketReferencePrice(serverId, itemId, UsualPrice?.Invoke() ?? 50_000m, 100, clock.GetUtcNow(), 10));
        }
        public System.Collections.Concurrent.ConcurrentQueue<(int Server, int[] Items)> AverageRequests { get; } = new();
        public Task<ImmutableArray<ExchangeMarketAveragePrice>> GetAveragePricesAsync(int server, IReadOnlyCollection<int> items, CancellationToken ct)
        {
            ct.ThrowIfCancellationRequested();
            AverageRequests.Enqueue((server, items.ToArray()));
            var now = clock.GetUtcNow();
            return Task.FromResult(items.Select(id => new ExchangeMarketAveragePrice(server, id, 5m, 24, now.AddHours(-24), now, now)).ToImmutableArray());
        }
        public List<(int Server, int[] Items)> Requests { get; } = [];
        public Func<int, IReadOnlyCollection<int>, CancellationToken, Task<ImmutableArray<ExchangeMarketQuote>>>? Reply;
        public Func<CancellationToken, Task<ImmutableArray<ExchangeMarketServer>>>? ServerReply;
        public Task<ImmutableArray<ExchangeMarketServer>> GetServersAsync(CancellationToken ct) => ServerReply?.Invoke(ct) ?? Task.FromResult(Cache(clock).GetServers());
        public Task<ImmutableArray<ExchangeMarketQuote>> GetQuotesAsync(int server, IReadOnlyCollection<int> items, CancellationToken ct)
        {
            Requests.Add((server, items.ToArray()));
            return Reply?.Invoke(server, items, ct) ?? Task.FromResult(items.Select(id => new ExchangeMarketQuote(server, id, server == 8 ? 11m : 10m, 2, clock.GetUtcNow().AddMinutes(-1), clock.GetUtcNow())).ToImmutableArray());
        }
    }
    private sealed class Fixture : IAsyncDisposable
    {
        public Files Files { get; } = new(); public Clock Clock { get; } = new(); public Source Source { get; }
        public Client Client { get; } public ExchangeMarketCache Cache { get; } public bool Online { get; set; } = true;
        public ExchangeLootValuationService Service { get; }
        public Fixture()
        {
            Source = new(Clock); Client = new(Clock); Cache = ExchangeLootValuationTests.Cache(Clock);
            Service = new(() => Online, Source, Client, Cache, new(Files.Root), Clock);
        }
        public LootItemMarketValue Value(int item = Material) => ExchangeLootValuationTests.Value(Service, Source.Session, item);
        public async ValueTask DisposeAsync() { await Service.DisposeAsync(); Files.Dispose(); }
    }
}
