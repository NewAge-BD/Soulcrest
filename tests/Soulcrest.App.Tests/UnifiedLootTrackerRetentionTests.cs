using System.Collections.Immutable;
using Soulcrest.App.OverlayEditorKit;
using Soulcrest.App.Services;
using Xunit;

namespace Soulcrest.App.Tests;

public sealed partial class UnifiedLootTrackerServiceTests
{
    private static readonly DateTimeOffset RetentionAt = new(2026, 10, 27, 12, 0, 0, TimeSpan.Zero);

    [Theory]
    [Trait("Category", "AutomaticRetention")]
    [InlineData(19, true)]
    [InlineData(20, false)]
    [InlineData(21, false)]
    public async Task AutomaticRetentionUsesAStrictQuantityThresholdForExistingSessions(long quantity, bool deleted)
    {
        var row = RetentionSession(quantity);
        await using var f = new RetentionFixture(seed: (store, _) => store.Save(row));
        await f.Ready();
        Assert.Equal(deleted, f.Service.Snapshot.Sessions.IsEmpty);
        Assert.Equal(deleted, !Directory.Exists(Path.Combine(f.SessionRoot, row.Id)));
        Assert.Equal(deleted ? 1 : 0, f.Service.AutomaticallyDeletedSessionCount);
        if (!deleted)
        {
            var kept = Assert.Single(f.Service.Snapshot.Sessions);
            Assert.Equal(quantity, kept.ItemCount);
            Assert.Single(kept.Loot); // One item definition with twenty units is large enough.
        }
    }

    [Fact]
    [Trait("Category", "AutomaticRetention")]
    public async Task ZeroThresholdKeepsExistingAndNewlyClosedSmallSessions()
    {
        var historical = RetentionSession(1);
        await using var f = new RetentionFixture(threshold: 0, seed: (store, _) => store.Save(historical));
        await f.Ready();
        f.Source.Drop(7, 1, 1); await f.Ready();
        f.Clock.Advance(TimeSpan.FromMinutes(2)); await f.Ready();
        Assert.Equal(2, f.Service.Snapshot.Sessions.Length);
        Assert.All(f.Service.Snapshot.Sessions, row => Assert.Equal(LootTrackerSessionStatus.Completed, row.Status));
        Assert.Equal(0, f.Service.AutomaticallyDeletedSessionCount);
    }

    [Theory]
    [Trait("Category", "AutomaticRetention")]
    [InlineData(LootTrackerSessionKind.Grind)]
    [InlineData(LootTrackerSessionKind.Dungeon)]
    [InlineData(LootTrackerSessionKind.Lifeskill)]
    public async Task ExistingLegacySessionsUseTheirOriginalDeleteDelegate(LootTrackerSessionKind kind)
    {
        var row = RetentionSession(19) with { UnifiedVersion = 0, TimelineVersion = 0, Kind = kind, TimelineEvents = [] };
        var deleted = new List<string>();
        await using var f = new RetentionFixture(legacy: [row], deleteLegacy: session =>
        { deleted.Add(session.Id); return false; });
        await f.Ready();
        Assert.Equal(new[] { row.Id }, deleted);
        Assert.Empty(f.Service.Snapshot.Sessions);
        Assert.Equal(1, f.Service.AutomaticallyDeletedSessionCount);
    }

    [Fact]
    [Trait("Category", "AutomaticRetention")]
    public async Task HistoricalAndLiveAbyssSessionsRemainOutsideAutomaticRetention()
    {
        var historical = RetentionSession(1, abyss: true);
        await using var f = new RetentionFixture(abyss: true, seed: (store, _) => store.Save(historical));
        await f.Ready();
        f.Source.Drop(7, 1, 1); await f.Ready();
        f.Clock.Advance(TimeSpan.FromMinutes(10)); await f.Ready();
        Assert.Equal(2, f.Service.Snapshot.Sessions.Length);
        Assert.Contains(f.Service.Snapshot.Sessions, row => row.Id == historical.Id);
        Assert.Single(f.Service.Snapshot.Sessions, row => row.Status == LootTrackerSessionStatus.Live);
        Assert.All(f.Service.Snapshot.Sessions, row => Assert.Equal(LootTrackerSessionKind.Abyss, row.Kind));
        Assert.Equal(0, f.Service.AutomaticallyDeletedSessionCount);
    }

    [Fact]
    [Trait("Category", "AutomaticRetention")]
    public async Task ActualLegacyStoresRetainTheirDeletionAndRestartContracts()
    {
        var small = RetentionSession(19) with { UnifiedVersion = 0, TimelineVersion = 0,
            Kind = LootTrackerSessionKind.Grind, TimelineEvents = [] };
        var abyss = small with { Id = Guid.NewGuid().ToString("N"), Kind = LootTrackerSessionKind.Abyss,
            LastPresenceAt = small.EndedAt };
        await using var f = new RetentionFixture(seedLegacy: root =>
        {
            new OldFarmJournal(Path.Combine(root, "monster-sessions")).Append(small);
            new OldFarmJournal(Path.Combine(root, "abyss-sessions")).Append(abyss);
        });
        await f.Ready();
        Assert.Equal(abyss.Id, Assert.Single(f.Service.Snapshot.Sessions).Id);
        Assert.False(Directory.Exists(Path.Combine(f.Root, "legacy", "monster-sessions", small.Id)));
        var restarted = new UnifiedLootLegacyHistory(Path.Combine(f.Root, "legacy")).ReadSessions();
        Assert.False(restarted.Incomplete); Assert.Equal(abyss.Id, Assert.Single(restarted.Sessions).Id);
        Assert.Equal(1, f.Service.AutomaticallyDeletedSessionCount);
    }

    [Fact]
    [Trait("Category", "AutomaticRetention")]
    public async Task ANewSmallSessionIsKeptLiveAndPausedThenDeletedOnlyAfterItsDeadline()
    {
        await using var f = new RetentionFixture(); await f.Ready();
        var callbacks = new List<(string Id, bool DirectoryExists)>();
        f.Service.SessionDeleted += id => callbacks.Add((id, Directory.Exists(Path.Combine(f.SessionRoot, id))));
        f.Source.Drop(7, 19, 1); await f.Ready();
        var id = Assert.Single(f.Service.Snapshot.Sessions).Id;
        f.Clock.Advance(TimeSpan.FromSeconds(20)); await f.Ready();
        var paused = Assert.Single(f.Service.Snapshot.Sessions);
        Assert.Equal(id, paused.Id); Assert.Equal(LootTrackerSessionStatus.Live, paused.Status); Assert.True(paused.IsPaused);
        Assert.Equal(0, f.Service.AutomaticallyDeletedSessionCount); Assert.Empty(callbacks);
        f.Clock.Advance(TimeSpan.FromSeconds(100)); await f.Ready();
        Assert.Empty(f.Service.Snapshot.Sessions); Assert.Equal(1, f.Service.AutomaticallyDeletedSessionCount);
        var notification = Assert.Single(callbacks);
        Assert.Equal(id, notification.Id); Assert.False(notification.DirectoryExists); // Tombstone precedes callback.
        Assert.Empty(new UnifiedLootSessionStore(f.SessionRoot).Read().Sessions);
        f.Source.Drop(7, 19, 1); await f.Ready(); // Late echo cannot recreate a deleted session.
        Assert.Empty(f.Service.Snapshot.Sessions);
        f.Source.Drop(7, 20, 2); await f.Ready();
        Assert.Equal(20, Assert.Single(f.Service.Snapshot.Sessions).ItemCount);
    }

    [Fact]
    [Trait("Category", "AutomaticRetention")]
    public async Task ChangingTheThresholdSweepsAllClosedHistoryButNeverTheCurrentSession()
    {
        var smaller = RetentionSession(20); var larger = RetentionSession(100);
        await using var f = new RetentionFixture(threshold: 20, seed: (store, _) => { store.Save(smaller); store.Save(larger); });
        await f.Ready(); f.Source.Drop(7, 1, 1); await f.Ready();
        var live = Assert.Single(f.Service.Snapshot.Sessions, row => row.Status == LootTrackerSessionStatus.Live);
        f.Settings.Current.LootTrackerSmallSessionItemThreshold = 21; f.Source.Notify(); await f.Ready();
        Assert.DoesNotContain(f.Service.Snapshot.Sessions, row => row.Id == smaller.Id);
        Assert.Contains(f.Service.Snapshot.Sessions, row => row.Id == larger.Id);
        Assert.Contains(f.Service.Snapshot.Sessions, row => row.Id == live.Id);
        Assert.Equal(1, f.Service.AutomaticallyDeletedSessionCount);
    }

    [Fact]
    [Trait("Category", "AutomaticRetention")]
    public async Task DisablingAutomaticDeletionDuringABatchStopsBeforeTheNextSession()
    {
        var rows = Enumerable.Range(0, 3).Select(_ => RetentionSession(1)).ToArray();
        await using var f = new RetentionFixture(threshold: 0, seed: (store, _) =>
        { foreach (var row in rows) store.Save(row); });
        await f.Ready(); Assert.Equal(3, f.Service.Snapshot.Sessions.Length);
        f.Service.SessionDeleted += _ => f.Settings.Current.LootTrackerSmallSessionItemThreshold = 0;
        f.Settings.Current.LootTrackerSmallSessionItemThreshold = 20; f.Source.Notify(); await f.Ready();
        Assert.Equal(1, f.Service.AutomaticallyDeletedSessionCount);
        Assert.Equal(2, f.Service.Snapshot.Sessions.Length);
        f.Source.Notify(); await f.Ready();
        Assert.Equal(2, f.Service.Snapshot.Sessions.Length); Assert.False(f.Service.StatusIsError);
    }

    [Fact]
    [Trait("Category", "AutomaticRetention")]
    public async Task AQueuedLootReceiptIsCommittedBeforeHistoryCleanupContinues()
    {
        var rows = Enumerable.Range(0, 3).Select(_ => RetentionSession(1)).ToArray();
        await using var f = new RetentionFixture(threshold: 0, seed: (store, _) =>
        { foreach (var row in rows) store.Save(row); });
        await f.Ready();
        var order = new List<string>();
        f.Service.SessionDeleted += _ =>
        {
            order.Add("deleted");
            if (order.Count == 1) f.Source.Drop(7, 20, 1);
        };
        f.Service.DropAccepted += _ => order.Add("booked");
        f.Settings.Current.LootTrackerSmallSessionItemThreshold = 20; f.Source.Notify();
        await f.Ready();
        await f.Ready(); // Includes the receipt enqueued by the first deletion callback.
        Assert.Equal(new[] { "deleted", "booked", "deleted", "deleted" }, order);
        Assert.Equal(3, f.Service.AutomaticallyDeletedSessionCount);
        var active = Assert.Single(f.Service.Snapshot.Sessions);
        Assert.Equal(LootTrackerSessionStatus.Live, active.Status); Assert.Equal(20, active.ItemCount);
        Assert.False(f.Service.StatusIsError);
        Assert.Equal(active.Id, Assert.Single(new UnifiedLootSessionStore(f.SessionRoot).Read().Sessions).Id);
    }

    [Fact]
    [Trait("Category", "AutomaticRetention")]
    public async Task AFailedSettingsTransactionCannotExposeItsCandidateThresholdToRetention()
    {
        var row = RetentionSession(19) with { UnifiedVersion = 0, TimelineVersion = 0,
            Kind = LootTrackerSessionKind.Grind, TimelineEvents = [] };
        var deleted = new List<string>();
        await using var f = new RetentionFixture(threshold: 0, legacy: [row], deleteLegacy: session =>
        { deleted.Add(session.Id); return false; });
        await f.Ready();
        var path = AppPaths.SettingsFile;
        var previous = File.Exists(path) ? File.ReadAllBytes(path) : null;
        File.Delete(path); Directory.CreateDirectory(path);
        using var candidate = new ManualResetEventSlim();
        using var release = new ManualResetEventSlim();
        // Holds the change open before its save, which then fails.
        var writer = Task.Run(() => Record.Exception(() => f.Settings.Update(settings =>
        {
            settings.LootTrackerSmallSessionItemThreshold = 20;
            candidate.Set();
            if (!release.Wait(TimeSpan.FromSeconds(5))) throw new TimeoutException();
        })));
        Task? drain = null;
        Exception? saveError = null;
        try
        {
            Assert.True(candidate.Wait(TimeSpan.FromSeconds(5)));
            f.Source.Notify(); drain = f.Ready();
            await Task.Delay(100);
            Assert.Empty(deleted);
        }
        finally
        {
            release.Set();
            try
            {
                saveError = await writer;
                if (drain is not null) await drain;
            }
            finally
            {
                Directory.Delete(path);
                if (previous is not null) File.WriteAllBytes(path, previous);
            }
        }
        Assert.True(saveError?.GetBaseException() is IOException or UnauthorizedAccessException);
        Assert.Equal(0, f.Settings.GetLootRetention().ItemThreshold);
        Assert.Equal(row.Id, Assert.Single(f.Service.Snapshot.Sessions).Id);
        Assert.Empty(deleted); Assert.Equal(0, f.Service.AutomaticallyDeletedSessionCount);
    }

    [Fact]
    [Trait("Category", "AutomaticRetention")]
    public async Task UnknownItemCountsAndCurrencyOrSoulAmountsDoNotBecomeGuessedItemQuantities()
    {
        var unknown = RetentionSession(null);
        var currencyOnly = RetentionSession(0) with { UnifiedVersion = 0, TimelineVersion = 0,
            Kind = LootTrackerSessionKind.Grind, TimelineEvents = [], SoulCount = 10_000, KinaUnbound = 1_000_000 };
        var deleted = new List<string>();
        await using var f = new RetentionFixture(seed: (store, _) => store.Save(unknown), legacy: [currencyOnly],
            deleteLegacy: session => { deleted.Add(session.Id); return false; });
        await f.Ready();
        Assert.Equal(unknown.Id, Assert.Single(f.Service.Snapshot.Sessions).Id);
        Assert.Equal(new[] { currencyOnly.Id }, deleted);
        Assert.Equal(1, f.Service.AutomaticallyDeletedSessionCount);
    }

    [Fact]
    [Trait("Category", "AutomaticRetention")]
    public async Task AReadIssueProtectsOnlyTheDamagedSession()
    {
        var healthy = RetentionSession(19); var partial = RetentionSession(1);
        await using var f = new RetentionFixture(seed: (store, root) =>
        {
            store.Save(healthy);
            var old = new OldLootJournal(root); old.Append(partial); File.AppendAllText(old.Journal(partial.Id), "{ incomplete");
        });
        await f.Ready();
        // Only the damaged session is uncertain; it must not block the cleanup of all others (found 2027-01-01).
        Assert.Equal(partial.Id, Assert.Single(f.Service.Snapshot.Sessions).Id);
        Assert.True(f.Service.SessionCleanupIncomplete); Assert.True(f.Service.StatusIsError);
        Assert.Equal((1, 19), (f.Service.Snapshot.Deleted.Sessions, f.Service.Snapshot.Deleted.Items));
        f.Source.Drop(7, 1, 1); await f.Ready();
        f.Clock.Advance(TimeSpan.FromMinutes(2)); await f.Ready();
        Assert.Equal(partial.Id, Assert.Single(f.Service.Snapshot.Sessions).Id);
        Assert.Equal(2, f.Service.AutomaticallyDeletedSessionCount);
        Assert.True(File.Exists(Path.Combine(f.SessionRoot, partial.Id, "events-0001.jsonl")));
    }

    [Fact]
    [Trait("Category", "AutomaticRetention")]
    public async Task AReadOnlyLegacyHistoryIsRetainedWithAVisibleProblemRatherThanKillingTheWriter()
    {
        var legacy = RetentionSession(1) with { UnifiedVersion = 0, TimelineVersion = 0,
            Kind = LootTrackerSessionKind.Lifeskill, TimelineEvents = [] };
        await using var f = new RetentionFixture(legacy: [legacy]); await f.Ready();
        Assert.True(f.Service.SessionCleanupIncomplete); Assert.True(f.Service.StatusIsError);
        Assert.Contains(f.Service.Snapshot.Sessions, row => row.Id == legacy.Id);
        f.Source.Drop(7, 20, 1); await f.Ready();
        Assert.Equal(20, Assert.Single(f.Service.Snapshot.Sessions, row => row.Status == LootTrackerSessionStatus.Live).ItemCount);
    }

    [Fact]
    [Trait("Category", "AutomaticRetention")]
    public async Task AFailedDeleteDoesNotStopOtherCleanupOrRecordingAndRetriesOnlyOnPolicyChange()
    {
        var failed = RetentionSession(19); var deletable = RetentionSession(1); var moves = 0; var fail = true;
        await using var f = new RetentionFixture(storeFactory: root => new(root, UnifiedLootSessionStore.WriteDurably, (source, target) =>
            {
                if (Path.GetFileName(source) == failed.Id)
                { moves++; if (fail) throw new IOException("Synthetic retention move failure."); }
                Directory.Move(source, target);
            }), seed: (store, _) => { store.Save(failed); store.Save(deletable); });
        await f.Ready();
        Assert.Equal(failed.Id, Assert.Single(f.Service.Snapshot.Sessions).Id);
        Assert.Equal(1, moves); Assert.Equal(1, f.Service.AutomaticallyDeletedSessionCount);
        f.Source.Notify(); f.Clock.Advance(TimeSpan.FromSeconds(3)); await f.Ready(); Assert.Equal(1, moves);
        f.Source.Drop(7, 20, 1); await f.Ready();
        Assert.Equal(20, Assert.Single(f.Service.Snapshot.Sessions, row => row.Status == LootTrackerSessionStatus.Live).ItemCount);
        fail = false; f.Settings.Current.LootTrackerSmallSessionItemThreshold = 21; f.Source.Notify(); await f.Ready();
        Assert.Equal(2, moves); Assert.DoesNotContain(f.Service.Snapshot.Sessions, row => row.Id == failed.Id);
        Assert.Equal(2, f.Service.AutomaticallyDeletedSessionCount);
    }

    [Fact]
    [Trait("Category", "AutomaticRetention")]
    public async Task CleanupFailureAfterTombstoneNeverRestoresADeletedSession()
    {
        var row = RetentionSession(1);
        await using var f = new RetentionFixture(storeFactory: root => new(root, UnifiedLootSessionStore.WriteDurably, delete: _ => throw new IOException("Synthetic cleanup failure.")),
            seed: (store, _) => store.Save(row));
        await f.Ready();
        Assert.Empty(f.Service.Snapshot.Sessions); Assert.Equal(1, f.Service.AutomaticallyDeletedSessionCount);
        Assert.Equal("Session gelöscht; Dateibereinigung ausstehend.", f.Service.Status);
        Assert.False(Directory.Exists(Path.Combine(f.SessionRoot, row.Id)));
        Assert.Contains(Directory.EnumerateDirectories(f.SessionRoot), path => Path.GetFileName(path).StartsWith(".deleted-", StringComparison.Ordinal));
        var recovered = new UnifiedLootSessionStore(f.SessionRoot).Read();
        Assert.Empty(recovered.Sessions);
        Assert.Throws<InvalidOperationException>(() => f.Store.Save(row));
    }

    [Fact]
    [Trait("Category", "AutomaticRetention")]
    public async Task AutoDeletionAlsoRemovesPositionFilesOfFormerReplays()
    {
        var row = RetentionSession(1);
        await using var f = new RetentionFixture(seed: (store, root) =>
        { store.Save(row); File.WriteAllText(Path.Combine(root, row.Id, "positions-v1.bin"), "{}"); });
        await f.Ready();
        Assert.Empty(f.Service.Snapshot.Sessions);
        Assert.False(Directory.Exists(Path.Combine(f.SessionRoot, row.Id)));
    }

    /// <summary>User request 2027-01-01: what deleted sessions brought is still there after a restart.</summary>
    [Fact]
    [Trait("Category", "AutomaticRetention")]
    public async Task ShortSessionsAreDeletedWithTheirOldJournalAndStayInTheTotalsAfterARestart()
    {
        LootTrackerSession Day(int day, long items, bool abyss = false, int minutes = 1)
        {
            var row = RetentionSession(items, abyss); var at = RetentionAt.AddDays(day);
            return row with { StartedAt = at, LastLootAt = at.AddSeconds(1), EndedAt = at.AddMinutes(minutes), Elapsed = TimeSpan.FromMinutes(minutes), LastPresenceAt = abyss ? at.AddMinutes(minutes) : null,
                TimelineEvents = [row.TimelineEvents[0] with { At = at.AddSeconds(1) }, .. abyss ? new[] { new LootTrackerTimelineEvent(Guid.NewGuid().ToString("N"),
                    LootTrackerTimelineEventKind.AbyssPoints, at.AddSeconds(1), TimeSpan.FromSeconds(1)) { Origin = LootTrackerActivityOrigin.Abyss, Amount = 700 } } : []],
                AbyssPoints = abyss ? 700 : null };
        }
        var oldest = Day(1, 21); var abyss = Day(2, 22, abyss: true); var kept = new[] { Day(3, 23, minutes: 5), Day(4, 24, minutes: 30) };
        await using var f = new RetentionFixture(minimumMinutes: 5, seed: (store, root) =>
        {
            new OldLootJournal(root).Append(oldest); // Recorded before the small files; the first start converts it.
            store.Save(kept[1]); store.Save(abyss); store.Save(kept[0]);
        });
        await f.Ready();
        void Check(LootTrackerSnapshot snapshot)
        {
            Assert.Equal(kept.Select(row => row.Id).Order(), snapshot.Sessions.Select(row => row.Id).Order());
            Assert.Equal((2L, 43L, 700L), (snapshot.Deleted.Sessions, snapshot.Deleted.Items, snapshot.Deleted.AbyssPoints));
            Assert.Equal(43, Assert.Single(snapshot.Deleted.Loot).Quantity);
        }
        Check(f.Service.Snapshot); Assert.False(f.Service.StatusIsError);
        Assert.Equal(kept.Select(row => row.Id).Order(), Directory.EnumerateDirectories(f.SessionRoot).Select(path => Path.GetFileName(path)!).Order());
        await f.Service.DisposeAsync();
        await using var restarted = f.Restart(); await restarted.FlushAsync();
        Check(restarted.Snapshot); Assert.Equal(0, restarted.AutomaticallyDeletedSessionCount);
    }

    /// <summary>User request 2027-01-01: sessions under five minutes go, Abyss included; their loot still counts.</summary>
    [Fact]
    [Trait("Category", "AutomaticRetention")]
    public async Task ShortSessionsAreDeletedWhateverTheyBroughtAndANewOneAsSoonAsItEnds()
    {
        var abyss = RetentionSession(500, abyss: true);
        await using var f = new RetentionFixture(minimumMinutes: 5, seed: (store, _) => store.Save(abyss)); await f.Ready();
        Assert.Empty(f.Service.Snapshot.Sessions); Assert.Equal(500, f.Service.Snapshot.Deleted.Items);
        f.Source.Drop(7, 40, 1); await f.Ready(); Assert.Single(f.Service.Snapshot.Sessions); Assert.Equal(500, f.Service.Snapshot.Deleted.Items);
        f.Clock.Advance(TimeSpan.FromMinutes(2)); await f.Ready();
        Assert.Empty(f.Service.Snapshot.Sessions); Assert.Equal((2L, 540L), (f.Service.Snapshot.Deleted.Sessions, f.Service.Snapshot.Deleted.Items));
    }

    /// <summary>The app stops the price service first. A session deleted after that would leave its price receipts behind forever (found 2027-01-01).</summary>
    [Fact]
    [Trait("Category", "AutomaticRetention")]
    public async Task ClosingDeletesNothingSoThatTheNextStartAlsoRemovesThePriceReceipts()
    {
        var old = RetentionSession(21); var fact = old.TimelineEvents[0];
        await using var f = new RetentionFixture(awaitMarketValues: true, seed: (store, _) => store.Save(old));
        var receiptRoot = Path.Combine(f.Root, "receipts");
        Assert.True(new ExchangeLootValuationStore(receiptRoot).Put(new(old.Id, old.Character!.ProfileId!, fact.Id, 7, 21, fact.At, new(), ExchangeLootValueStatus.Unknown)
            { UnknownReason = "market-not-selected" }));
        ExchangeLootValuationService Prices(UnifiedLootTrackerService tracker) => new(() => false, tracker, new NoMarket(), new(f.Clock), new(receiptRoot), f.Clock);

        var prices = Prices(f.Service); await prices.FlushAsync(); await f.Ready();
        f.Clock.Advance(TimeSpan.FromHours(1)); await f.Ready();
        f.Source.Drop(7, 40, 1); await f.Ready(); Assert.Equal(2, f.Service.Snapshot.Sessions.Length);
        f.Service.StopReadingHistory(); f.Settings.SetLootTrackerSmallSessionItemThreshold(30); // Only now the old one is too small.
        await f.Ready(); await prices.DisposeAsync(); await f.Service.DisposeAsync();
        Assert.Equal(2, Directory.EnumerateDirectories(f.SessionRoot).Count());
        Assert.Contains(new ExchangeLootValuationStore(receiptRoot).ReadAll(), receipt => receipt.SessionId == old.Id);

        f.Clock.Advance(TimeSpan.FromHours(1));
        await using var restarted = f.Restart(awaitMarketValues: true); await using var restartedPrices = Prices(restarted);
        await restartedPrices.FlushAsync(); await restarted.FlushAsync(); await restartedPrices.FlushAsync();
        Assert.Equal(40, Assert.Single(restarted.Snapshot.Sessions).ItemCount);
        Assert.Equal((1L, 21L), (restarted.Snapshot.Deleted.Sessions, restarted.Snapshot.Deleted.Items));
        Assert.DoesNotContain(new ExchangeLootValuationStore(receiptRoot).ReadAll(), receipt => receipt.SessionId == old.Id);
    }

    /// <summary>The update installer waits only about 30 seconds; a long first cleanup must not hold up closing (found 2027-01-01).</summary>
    [Fact]
    [Trait("Category", "AutomaticRetention")]
    public async Task ClosingStopsARunningCleanupAndTheNextStartFinishesIt()
    {
        await using var f = new RetentionFixture(awaitMarketValues: true, seed: (store, _) =>
        { for (var index = 0; index < 6; index++) store.Save(RetentionSession(2)); });
        await f.Ready(); Assert.Equal(6, f.Service.Snapshot.Sessions.Length);
        f.Service.SessionDeleted += _ => f.Service.StopReadingHistory(); // The app is closed during the first deletion.
        f.Service.UseFinalMarketValues(_ => new(ImmutableDictionary<string, LootItemMarketValue>.Empty, null, null));
        await f.Ready(); await f.Ready(); await f.Service.DisposeAsync();
        Assert.Equal(1, f.Service.AutomaticallyDeletedSessionCount); Assert.Equal(5, Directory.EnumerateDirectories(f.SessionRoot).Count());
        Assert.False(f.Service.SessionCleanupIncomplete);

        await using var restarted = f.Restart(); await restarted.FlushAsync();
        Assert.Empty(restarted.Snapshot.Sessions); Assert.Equal((6L, 12L), (restarted.Snapshot.Deleted.Sessions, restarted.Snapshot.Deleted.Items));
    }

    private sealed class NoMarket : IExchangeMarketClient
    {
        public Task<ImmutableArray<ExchangeMarketServer>> GetServersAsync(CancellationToken cancellationToken) => throw new InvalidOperationException();
        public Task<ImmutableArray<ExchangeMarketQuote>> GetQuotesAsync(int serverId, IReadOnlyCollection<int> itemIds, CancellationToken cancellationToken) => throw new InvalidOperationException();
    }

    /// <summary>User request 2027-01-02: both Market-Kina widgets follow the saved gear switches of the loot tab at once.</summary>
    [Fact]
    public async Task TheMarketWidgetsOfARunningSessionFollowTheGearSwitchesOfTheLootTab()
    {
        var saved = File.Exists(AppPaths.SettingsFile) ? File.ReadAllBytes(AppPaths.SettingsFile) : null;
        try
        {
            await using var f = new RetentionFixture(); await f.Ready();
            f.Settings.Current.LootTab = new(); f.Settings.Current.OnlineMarketPricesEnabled = true;
            f.Settings.Current.ExchangeMarketProfiles = new(StringComparer.Ordinal)
            {
                ["aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa"] = new() { AutoDetectServer = false, ServerId = 7, Region = "eu", Faction = "elyos", SalesTaxPercent = 0, RegistrationFeePercent = 0 }
            };
            f.Source.Drop(LootTabSessionsTests.Material, 10, 1); await f.Ready();
            f.Clock.Advance(TimeSpan.FromSeconds(15)); f.Source.Drop(LootTabSessionsTests.BlueGear, 1, 2); await f.Ready();
            var cache = new ExchangeMarketCache(f.Clock); var now = f.Clock.GetUtcNow();
            cache.SaveServers([new(7, "Synthetic market", "eu", "Europe", "elyos", true)]);
            cache.PutQuotes([new(7, LootTabSessionsTests.Material, 100, 2, now, now), new(7, LootTabSessionsTests.BlueGear, 1_000, 2, now, now)]);
            await using var market = new OverlayEditorMarketService(f.Settings, f.Service, new NoMarket(), cache, f.Clock);
            using var widgets = new OverlayEditorPresentationSource(() => f.Service.OverlayState, () => null, market.Capture, market.Acquire, f.Clock);
            using var lease = widgets.Acquire(market: true);
            (string, string) Shown() { var metrics = widgets.Capture(language: "en").Metrics; return (metrics["market-kina"].Value, metrics["market-kina-hour"].Value); }
            await market.RefreshAsync(); Assert.Equal(("2,000", "480,000"), Shown());

            var changed = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously); market.Changed += () => changed.TrySetResult();
            f.Settings.SetLootTab(new() { LegendGear = false });
            await changed.Task.WaitAsync(TimeSpan.FromSeconds(10)); Assert.Equal(("1,000", "240,000"), Shown());
            Assert.Contains("Gear switched off in the loot tab not counted: 1", widgets.Capture(language: "en").Metrics["market-kina-hour"].Tooltip);
            Assert.Equal(2, f.Service.OverlayState.Session!.Loot.Length); // The session itself keeps everything.
            f.Settings.SetLootTab(new()); Assert.Equal(("2,000", "480,000"), Shown());
        }
        finally { if (saved is null) File.Delete(AppPaths.SettingsFile); else File.WriteAllBytes(AppPaths.SettingsFile, saved); }
    }

    /// <summary>The Market-Kina of a deleted session must survive, so a price still being fetched comes first. Asking again costs work.</summary>
    [Fact]
    [Trait("Category", "AutomaticRetention")]
    public async Task ASessionWaitsForItsMarketValueAndIsAskedOnlyOnceAMinute()
    {
        var row = RetentionSession(1); LootSessionMarketValue? value = null; var asked = 0;
        await using var f = new RetentionFixture(awaitMarketValues: true, seed: (store, _) => store.Save(row)); await f.Ready();
        f.Clock.Advance(TimeSpan.FromMinutes(5)); await f.Ready(); Assert.Single(f.Service.Snapshot.Sessions); // The receipts are not read yet.
        f.Service.UseFinalMarketValues(_ => { asked++; return value; }); await f.Ready();
        for (var second = 0; second < 20; second++) { f.Clock.Advance(TimeSpan.FromSeconds(1)); await f.Ready(); }
        Assert.Equal(1, asked); Assert.Single(f.Service.Snapshot.Sessions); Assert.Equal(0, f.Service.Snapshot.Deleted.Sessions);
        Assert.False(f.Service.SessionCleanupIncomplete); Assert.False(f.Service.StatusIsError);
        value = new(ImmutableDictionary<string, LootItemMarketValue>.Empty.Add("Item:7", new(8_800, 0, LootValueGap.None)), null, null);
        f.Clock.Advance(TimeSpan.FromMinutes(1)); await f.Ready();
        Assert.Equal(2, asked); Assert.Empty(f.Service.Snapshot.Sessions);
        Assert.Equal(8_800, Assert.Single(f.Service.Snapshot.Deleted.Loot).MarketKina);
        for (var second = 0; second < 5; second++) { f.Clock.Advance(TimeSpan.FromMinutes(1)); await f.Ready(); }
        Assert.Equal(2, asked);
    }

    [Theory]
    [Trait("Category", "AutomaticRetention")]
    [InlineData(true)] // The counter cannot be read.
    [InlineData(false)] // The counter cannot be written.
    public async Task NothingIsDeletedWhileItCannotBeCounted(bool unreadable)
    {
        var row = RetentionSession(1);
        await using var f = new RetentionFixture(seed: (store, root) =>
        {
            store.Save(row);
            if (unreadable) File.WriteAllText(store.LifetimePath, "{ damaged"); else Directory.CreateDirectory(store.LifetimePath);
        });
        await f.Ready();
        Assert.Equal(row.Id, Assert.Single(f.Service.Snapshot.Sessions).Id);
        Assert.Equal(0, f.Service.AutomaticallyDeletedSessionCount); Assert.True(f.Service.StatusIsError);
        if (unreadable) Assert.Equal("Der Zähler gelöschter Sessions ist nicht lesbar. Es werden keine Sessions gelöscht.", f.Service.Status);
        f.Source.Drop(7, 20, 1); await f.Ready(); Assert.Equal(2, f.Service.Snapshot.Sessions.Length); // Recording goes on.
    }

    private static LootTrackerSession RetentionSession(long? quantity, bool abyss = false)
    {
        var rewards = quantity is > 0
            ? ImmutableArray.Create(new LootTrackerLoot("Item:7", "Synthetic resource", LootTrackerLootKind.Item, quantity.Value))
            : ImmutableArray<LootTrackerLoot>.Empty;
        return new()
        {
            Id = Guid.NewGuid().ToString("N"), UnifiedVersion = 1, TimelineVersion = 1,
            Kind = abyss ? LootTrackerSessionKind.Abyss : LootTrackerSessionKind.Mixed,
            Status = LootTrackerSessionStatus.Completed, StartedAt = RetentionAt, LastLootAt = RetentionAt.AddSeconds(1),
            LastPresenceAt = abyss ? RetentionAt.AddSeconds(1) : null, EndedAt = RetentionAt.AddSeconds(1),
            Elapsed = TimeSpan.FromSeconds(1), Character = new("aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa", "Synthetic character"),
            ItemCount = quantity, SoulCount = 0, Loot = rewards,
            TimelineEvents = rewards.IsEmpty ? [] : [new(Guid.NewGuid().ToString("N"), LootTrackerTimelineEventKind.Drop,
                RetentionAt.AddSeconds(1), TimeSpan.FromSeconds(1))
                { Origin = abyss ? LootTrackerActivityOrigin.Abyss : LootTrackerActivityOrigin.Pve, Loot = rewards }]
        };
    }

    private sealed class RetentionFixture : IAsyncDisposable
    {
        internal string Root { get; } = Path.Combine(Path.GetTempPath(), "soulcrest-retention-" + Guid.NewGuid().ToString("N"));
        internal string SessionRoot => Path.Combine(Root, "sessions");
        internal SettingsService Settings { get; } = new();
        internal ManualTime Clock { get; } = new(null);
        internal FakeSource Source { get; }
        internal UnifiedLootSessionStore Store { get; }
        internal UnifiedLootTrackerService Service { get; }

        internal RetentionFixture(long threshold = 20, bool abyss = false, int minimumMinutes = 0,
            IEnumerable<LootTrackerSession>? legacy = null, Func<LootTrackerSession, bool>? deleteLegacy = null,
            Action<UnifiedLootSessionStore, string>? seed = null, Func<string, UnifiedLootSessionStore>? storeFactory = null,
            Action<string>? seedLegacy = null, bool awaitMarketValues = false)
        {
            Directory.CreateDirectory(Root); Source = new(Clock) { InInstance = abyss };
            Settings.Current.LootTrackingEnabled = Settings.Current.MonsterLootTrackingEnabled = true;
            Settings.Current.AbyssTrackingEnabled = Settings.Current.LifeskillTrackingEnabled = true;
            Settings.Current.LootTrackerSmallSessionItemThreshold = threshold;
            Settings.Current.LootTrackerMinimumSessionMinutes = minimumMinutes;
            Store = storeFactory?.Invoke(SessionRoot) ?? new(SessionRoot);
            seed?.Invoke(Store, SessionRoot);
            Func<UnifiedLootLegacyRead>? readLegacy = null;
            if (seedLegacy is not null)
            {
                var legacyRoot = Path.Combine(Root, "legacy");
                seedLegacy(legacyRoot);
                var originalStores = new UnifiedLootLegacyHistory(legacyRoot);
                readLegacy = originalStores.ReadSessions;
                deleteLegacy = originalStores.Delete;
            }
            Service = Create(Store, abyss, legacy, deleteLegacy, readLegacy, awaitMarketValues);
        }

        /// <summary>The same data folder and settings in a new start of the app.</summary>
        internal UnifiedLootTrackerService Restart(bool awaitMarketValues = false) => Create(new(SessionRoot), abyss: false, awaitMarketValues: awaitMarketValues);

        private UnifiedLootTrackerService Create(UnifiedLootSessionStore store, bool abyss, IEnumerable<LootTrackerSession>? legacy = null,
            Func<LootTrackerSession, bool>? deleteLegacy = null, Func<UnifiedLootLegacyRead>? readLegacy = null, bool awaitMarketValues = false) => new(Settings, Source, Source, Source, Source,
                _ => new("aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa", "Synthetic character"),
                () => new(WorldContextStatus.Confirmed, abyss ? WorldContextKind.Instance : WorldContextKind.OpenWorld,
                    1, null, abyss ? "Abyss" : null, null, "Synthetic map", "Synthetic map", 1, Clock.GetUtcNow(), "synthetic")
                    { BindingGeneration = Source.OwnCharacter?.Generation },
                store, Clock, legacyHistory: legacy, deleteLegacy: deleteLegacy, readLegacyHistory: readLegacy,
                dailyStore: new(Path.Combine(Root, "daily.json")), awaitMarketValues: awaitMarketValues, startAfter: TimeSpan.Zero);

        internal Task Ready() => Service.FlushAsync();
        public async ValueTask DisposeAsync()
        {
            await Service.DisposeAsync();
            if (!Directory.Exists(Root)) return;
            var resolved = Path.GetFullPath(Root);
            if (!StringComparer.OrdinalIgnoreCase.Equals(Path.GetDirectoryName(resolved), Path.GetFullPath(Path.GetTempPath()).TrimEnd(Path.DirectorySeparatorChar))
                || !Path.GetFileName(resolved).StartsWith("soulcrest-retention-", StringComparison.Ordinal))
                throw new InvalidOperationException("Unexpected synthetic fixture directory.");
            Directory.Delete(resolved, recursive: true);
        }
    }
}
