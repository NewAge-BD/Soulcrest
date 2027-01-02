using Soulcrest.App.Services;
using Xunit;

namespace Soulcrest.App.Tests;

// Review finding 2027-01-01: the first start converts the whole saved history before the recorder reads its first command.
// On a slow disk that takes minutes in which the player already farms.
public sealed partial class UnifiedLootTrackerServiceTests
{
    [Fact]
    public async Task FindsDuringALongHistoryConversionAreAllCountedInOneSession()
    {
        using var history = new SlowHistory();
        await using var f = new Fixture(delayedStart: true, readLegacy: history.Read);
        f.Settings.Current.LootTrackerSmallSessionItemThreshold = 20;
        var first = f.Clock.GetUtcNow();
        for (var find = 1; find <= 30; find++)
        {
            f.Source.Drop(7, 1, find);
            // Far more states than the queue has places, over a time in which a session without finds would be closed.
            for (var state = 0; state < 300; state++) f.Source.Notify();
            if (find < 30) f.Clock.Advance(TimeSpan.FromSeconds(10));
        }
        history.Finish(); await f.Ready();
        Assert.Null(f.Service.RecordingFault); Assert.False(f.Service.StatusIsError);
        var session = Assert.Single(f.Service.Snapshot.Sessions);
        Assert.Equal((LootTrackerSessionStatus.Live, 30), (session.Status, session.ItemCount));
        Assert.Equal((first, TimeSpan.FromSeconds(290)), (session.StartedAt, session.Elapsed)); // no pause is invented either
        Assert.Equal(30, f.Accepted.Count); Assert.Single(f.Starts);

        // Afterwards everything goes on as usual.
        f.Clock.Advance(TimeSpan.FromSeconds(5)); f.Source.Drop(7, 2, 31); await f.Ready();
        Assert.Equal(32, Assert.Single(f.Service.Snapshot.Sessions).ItemCount);
        f.Clock.Advance(TimeSpan.FromMinutes(2)); await f.Ready();
        Assert.Equal(LootTrackerSessionStatus.Completed, Assert.Single(f.Service.Snapshot.Sessions).Status);
    }

    /// <summary>Two minutes without a find end a session, also when both finds wait for the conversion.</summary>
    [Fact]
    public async Task APauseBetweenWaitingFindsStillSeparatesTheirSessions()
    {
        using var history = new SlowHistory();
        await using var f = new Fixture(readLegacy: history.Read);
        f.Source.Drop(7, 1, 1); f.Clock.Advance(TimeSpan.FromMinutes(3)); f.Source.Drop(7, 2, 2);
        history.Finish(); await f.Ready();
        Assert.Equal(new long?[] { 2, 1 }, f.Service.Snapshot.Sessions.Select(session => session.ItemCount));
        Assert.Equal(new[] { LootTrackerSessionStatus.Live, LootTrackerSessionStatus.Completed }, f.Service.Snapshot.Sessions.Select(session => session.Status));
    }

    [Fact]
    public async Task RepeatedStatesDuringTheConversionAreNotWorkedOffOneByOneAndKeepTheAbyssEntry()
    {
        using var history = new SlowHistory();
        await using var f = new Fixture(abyss: true, readLegacy: history.Read);
        var entry = f.Clock.GetUtcNow();
        for (var second = 0; second < 60; second++)
        {
            f.Clock.Advance(TimeSpan.FromSeconds(1));
            for (var state = 0; state < 20; state++) f.Source.Notify();
        }
        f.Source.Points(300, 1);
        var published = 0; f.Service.Changed += () => Interlocked.Increment(ref published);
        history.Finish(); await f.Ready();
        var session = Assert.Single(f.Service.Snapshot.Sessions);
        Assert.Equal((entry, TimeSpan.FromSeconds(60)), (session.StartedAt, session.Elapsed)); Assert.Equal(300, session.AbyssPoints);
        Assert.InRange(published, 1, 4); // the first and the newest state, the gain and this test's own question
    }

    [Fact]
    public async Task ClosingAndDeletingDuringTheConversionStillWaitForTheFindsBeforeThem()
    {
        using var history = new SlowHistory();
        await using var f = new Fixture(readLegacy: history.Read);
        f.Source.Drop(7, 3, 1);
        var deleting = f.Service.DeleteSessionAsync(new string('c', 32)); // an unknown session: answered in turn, changes nothing
        var closing = f.Service.DisposeAsync().AsTask();
        Assert.False(deleting.IsCompleted); Assert.False(closing.IsCompleted);
        history.Finish();
        await deleting.WaitAsync(TimeSpan.FromSeconds(10)); await closing.WaitAsync(TimeSpan.FromSeconds(10));
        Assert.Equal(3, Assert.Single(new UnifiedLootSessionStore(f.SessionRoot).Read().Sessions).ItemCount);
    }

    private sealed class SlowHistory : IDisposable
    {
        private readonly ManualResetEventSlim _done = new();
        internal UnifiedLootLegacyRead Read()
        {
            if (!_done.Wait(TimeSpan.FromSeconds(30))) throw new TimeoutException("The synthetic history was never finished.");
            return new([], false);
        }
        internal void Finish() => _done.Set();
        public void Dispose() => _done.Set(); // the worker may still wait after a failed assertion
    }
}
