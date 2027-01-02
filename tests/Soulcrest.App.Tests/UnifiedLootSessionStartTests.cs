using Soulcrest.App.Network;
using Soulcrest.App.Services;
using Soulcrest.Core.Network;
using Xunit;

namespace Soulcrest.App.Tests;

// User decision 2027-01-01: a single find or a pass through the Abyss opens no window; a session appears after about ten seconds.
// Everything is recorded from the first moment, so no find is lost and the shown session starts at its first find.
public sealed partial class UnifiedLootTrackerServiceTests
{
    [Fact]
    public async Task ASessionIsRecordedFromTheFirstFindButAppearsOnlyAfterTenSeconds()
    {
        await using var f = new Fixture(delayedStart: true); await f.Ready();
        var committed = new List<CommittedLootFact>(); f.Service.LootFactCommitted += committed.Add;
        var first = f.Clock.GetUtcNow();
        f.Source.Drop(7, 2, 1); await f.Ready();
        AssertNotShown(f);
        var hidden = Assert.IsType<LootTrackerSession>(f.Service.Snapshot.NotShownYet);
        Assert.Equal((committed[0].CanonicalSessionId, 2), (hidden.Id, hidden.ItemCount));
        // Hints, stock and prices follow every find at once, and a crash now would lose nothing.
        Assert.Single(f.Accepted); Assert.Single(committed);
        Assert.Equal(2, Assert.Single(new UnifiedLootSessionStore(f.SessionRoot).Read().Sessions).ItemCount);
        f.Clock.Advance(TimeSpan.FromSeconds(9)); f.Source.Drop(7, 3, 2); await f.Ready();
        AssertNotShown(f);
        f.Clock.Advance(TimeSpan.FromSeconds(1)); await f.Ready();
        AssertNotShown(f); // only a find shows that it goes on

        f.Source.Kina(25, 1); await f.Ready();
        var session = Assert.Single(f.Service.Snapshot.Sessions);
        Assert.Equal((5, 25), (session.ItemCount, session.KinaBound));
        Assert.Equal((first, TimeSpan.FromSeconds(10)), (session.StartedAt, session.Elapsed));
        Assert.Equal(session.Id, f.Service.OverlayState.Session?.Id); Assert.Equal(session.Id, Assert.Single(f.Starts));
        Assert.All(committed, fact => Assert.Equal(session.Id, fact.CanonicalSessionId));
        Assert.False(f.Service.SessionStartPending); Assert.Equal("Loot-Session läuft.", f.Service.Status); Assert.Null(f.Service.Snapshot.NotShownYet);

        // Shown once, it stays so through a pause, and the next session starts hidden again.
        f.Clock.Advance(TimeSpan.FromSeconds(30)); await f.Ready();
        Assert.True(Assert.Single(f.Service.Snapshot.Sessions).IsPaused); Assert.NotNull(f.Service.OverlayState.Session);
        f.Clock.Advance(TimeSpan.FromSeconds(90)); f.Source.Drop(7, 1, 3); await f.Ready();
        Assert.Equal(LootTrackerSessionStatus.Completed, Assert.Single(f.Service.Snapshot.Sessions).Status);
        Assert.Null(f.Service.OverlayState.Session); Assert.True(f.Service.SessionStartPending); Assert.Single(f.Starts);
    }

    /// <summary>The hint of a rare find lasts four seconds and belongs to a shown session, so such a find does not wait.</summary>
    [Theory]
    [InlineData(false, true)]
    [InlineData(true, true)]
    [InlineData(false, false)]
    public async Task ARareFindShowsItsSessionAtOnceUnlessItsHintIsSwitchedOff(bool abyss, bool hint)
    {
        await using var f = new Fixture(abyss: abyss, delayedStart: true); await f.Ready();
        foreach (var rarity in Enum.GetValues<LootItemRarity>().Where(DropRarityAlertSettings.Supports))
            f.Settings.Current.LootDropRarityAlerts[rarity] = new(Enabled: hint);
        using var alerts = new RareDropAlertService(() => new(SoundEnabled: false) { RarityAlerts = f.Settings.Current.LootDropRarityAlerts },
            () => throw new InvalidOperationException("No audio in regression tests"), f.Clock, unifiedSource: f.Service);
        f.Source.Drop(210230006, 1, 1); await f.Ready();
        if (!hint) { AssertNotShown(f); Assert.Null(alerts.LatestVisualNotice); return; }
        var session = Assert.Single(f.Service.Snapshot.Sessions);
        Assert.Equal(session.Id, f.Service.OverlayState.Session?.Id); Assert.Equal(session.Id, Assert.Single(f.Starts));
        Assert.Equal(session.Id, alerts.LatestVisualNotice?.SessionId);
    }

    /// <summary>Pauses are no playing time. Finds that keep a session open for two minutes are farming all the same.</summary>
    [Fact]
    public async Task FindsFarApartAppearOnlyOnceTheyKeptTheSessionOpenForTwoMinutes()
    {
        await using var f = new Fixture(delayedStart: true); await f.Ready();
        for (var find = 1; find <= 5; find++)
        {
            f.Source.Drop(7, 1, find); await f.Ready();
            AssertNotShown(f);
            f.Clock.Advance(TimeSpan.FromSeconds(25)); await f.Ready();
        }
        f.Source.Drop(7, 1, 6); await f.Ready();
        Assert.Equal(6, Assert.Single(f.Service.Snapshot.Sessions).ItemCount); Assert.Single(f.Starts);
    }

    /// <summary>A failed attempt is no find, so it does not show a session either.</summary>
    [Fact]
    public async Task FailedAttemptsDoNotShowASession()
    {
        await using var f = new Fixture(delayedStart: true); await f.Ready();
        f.Source.Drop(7, 1, 1); f.Clock.Advance(TimeSpan.FromSeconds(12)); f.Source.Failed(1); await f.Ready();
        AssertNotShown(f);
        f.Source.Harvest(2, new NetworkGatheringItem(7, 1)); await f.Ready();
        Assert.Equal(1, Assert.Single(f.Service.Snapshot.Sessions).FailedHarvestCount);
    }

    /// <summary>Opening many boxes at once never shows windows, but its loot stays counted. Less than the set amount is removed as before.</summary>
    [Theory]
    [InlineData(25, true)]
    [InlineData(5, false)]
    public async Task ASessionThatEndsBeforeItAppearsIsKeptOnlyFromTheItemThresholdOn(int items, bool kept)
    {
        await using var f = new Fixture(delayedStart: true); f.Settings.Current.LootTrackerSmallSessionItemThreshold = 20; await f.Ready();
        f.Source.Drop(7, items, 1); await f.Ready();
        AssertNotShown(f);
        f.Clock.Advance(TimeSpan.FromMinutes(2)); await f.Ready();
        Assert.Equal(kept ? items : null, f.Service.Snapshot.Sessions.SingleOrDefault()?.ItemCount);
        Assert.Empty(f.Starts); Assert.Equal(kept ? 0 : 1, f.Service.AutomaticallyDeletedSessionCount);
        Assert.Equal(kept ? 0 : items, f.Service.Snapshot.Deleted.Items); // the totals keep what the deleted session brought
    }

    [Fact]
    public async Task AnAbyssVisitAppearsAfterTenSecondsWithItsEntryAsStart()
    {
        await using var f = new Fixture(abyss: true, delayedStart: true); var entry = f.Clock.GetUtcNow(); await f.Ready();
        AssertNotShown(f);
        f.Source.Points(300, 1); f.Clock.Advance(TimeSpan.FromSeconds(9)); await f.Ready();
        AssertNotShown(f);
        f.Clock.Advance(TimeSpan.FromSeconds(1)); await f.Ready(); // no further gain needed
        var session = Assert.Single(f.Service.Snapshot.Sessions);
        Assert.Equal((entry, 300), (session.StartedAt, session.AbyssPoints));
        Assert.Equal(session.Id, f.Service.OverlayState.Session?.Id); Assert.Single(f.Starts);
    }

    [Theory]
    [InlineData(5)]
    [InlineData(100)]
    public async Task AnAbyssVisitWithoutAnyOwnFactIsNotKept(int seconds)
    {
        await using var f = new Fixture(abyss: true, delayedStart: true); await f.Ready();
        f.Clock.Advance(TimeSpan.FromSeconds(seconds)); await f.Ready();
        Assert.Equal(seconds >= 10, f.Starts.Count == 1);
        f.SetWorld(abyss: false); await f.Ready();
        Assert.Empty(f.Service.Snapshot.Sessions); Assert.Empty(new UnifiedLootSessionStore(f.SessionRoot).Read().Sessions);
        Assert.Equal(1, f.Service.EmptyAbyssVisitCount); Assert.Equal(0, f.Service.AutomaticallyDeletedSessionCount);
        Assert.Equal(0, f.Service.Snapshot.Deleted.Sessions); // it was no session, so the totals do not count one
        Assert.False(f.Service.StatusIsError); Assert.Equal("Loot-Aufzeichnung bereit.", f.Service.Status);

        f.SetWorld(abyss: true); await f.Ready(); // the next visit counts as usual
        f.Source.Points(300, 1); f.Clock.Advance(TimeSpan.FromSeconds(10)); await f.Ready();
        Assert.Equal(300, Assert.Single(f.Service.Snapshot.Sessions).AbyssPoints);
    }

    [Theory]
    [InlineData("points")] [InlineData("rank loss")] [InlineData("kina")] [InlineData("item")] [InlineData("failed")] [InlineData("death")]
    public async Task AShortAbyssVisitWithAnyOwnFactIsKept(string fact)
    {
        await using var f = new Fixture(abyss: true, delayedStart: true); await f.Ready();
        switch (fact)
        {
            case "points": f.Source.Points(300, 1); break;
            case "rank loss": f.Source.Rank(-5, 1); break;
            case "kina": f.Source.WalletKina(10, 1); break;
            case "item": f.Source.Drop(7, 1, 1); break;
            case "failed": f.Source.Failed(1); break;
            default: f.Source.Combat(NetworkAbyssCombatKind.Death, 1); break;
        }
        f.Clock.Advance(TimeSpan.FromSeconds(5)); await f.Ready();
        AssertNotShown(f);
        f.SetWorld(abyss: false); await f.Ready();
        Assert.Equal(LootTrackerSessionStatus.Completed, Assert.Single(f.Service.Snapshot.Sessions).Status);
        Assert.Single(new UnifiedLootSessionStore(f.SessionRoot).Read().Sessions);
        Assert.Equal(0, f.Service.EmptyAbyssVisitCount); Assert.Empty(f.Starts);
    }

    [Fact]
    public async Task AnEmptyAbyssVisitThatCannotBeRemovedStaysInTheList()
    {
        await using var f = new RetentionFixture(abyss: true, storeFactory: root => new(root, UnifiedLootSessionStore.WriteDurably,
            (_, _) => throw new IOException("Synthetic removal failure.")));
        await f.Ready();
        f.Settings.Current.AbyssTrackingEnabled = false; f.Source.Notify(); await f.Ready();
        Assert.Equal(LootTrackerSessionStatus.Interrupted, Assert.Single(f.Service.Snapshot.Sessions).Status);
        Assert.Equal(0, f.Service.EmptyAbyssVisitCount); Assert.Null(f.Service.RecordingFault);
    }

    private static void AssertNotShown(Fixture f)
    {
        Assert.Empty(f.Service.Snapshot.Sessions); Assert.Null(f.Service.OverlayState.Session); Assert.Empty(f.Starts);
        Assert.True(f.Service.SessionStartPending); Assert.Equal("Loot-Aufzeichnung bereit.", f.Service.Status);
        Assert.Null(f.Service.RecordingFault);
    }
}
