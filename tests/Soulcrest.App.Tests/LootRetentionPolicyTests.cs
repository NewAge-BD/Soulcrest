using Soulcrest.App.Services;
using Xunit;

namespace Soulcrest.App.Tests;

public sealed class LootRetentionPolicyTests
{
    private static readonly DateTimeOffset At = new(2026, 10, 28, 12, 0, 0, TimeSpan.Zero);

    private static LootTrackerTimelineEvent Fact(LootTrackerTimelineEventKind kind, double seconds) =>
        new(Guid.NewGuid().ToString("N"), kind, At.AddSeconds(seconds), TimeSpan.FromSeconds(seconds));

    private static LootTrackerSession Timeline(params LootTrackerTimelineEvent[] facts) => new()
    {
        Id = "timeline", Kind = LootTrackerSessionKind.Mixed, UnifiedVersion = 1, TimelineVersion = 1,
        Status = LootTrackerSessionStatus.Completed, StartedAt = At, TimelineEvents = [.. facts]
    };

    private static bool Small(LootTrackerSession session, long threshold) => new LootRetentionPolicy(threshold, 0).Expired([session]).Count == 1;

    private static LootTrackerSession Ended(int day, double minutes, LootTrackerSessionKind kind = LootTrackerSessionKind.Mixed) => Timeline() with
    { Id = day.ToString(System.Globalization.CultureInfo.InvariantCulture), Kind = kind, StartedAt = At.AddDays(day), Elapsed = TimeSpan.FromMinutes(minutes), ItemCount = 100 };

    /// <summary>User decision 2027-01-02: only short and small sessions are deleted, never one because of its age.</summary>
    [Fact]
    public void OnlyShortAndSmallSessionsGoHoweverManyThereAre()
    {
        LootTrackerSession[] history = [Ended(1, 30), Ended(6, 4.99), Ended(3, 5, LootTrackerSessionKind.Abyss), Ended(5, 60) with { ItemCount = 19 },
            Ended(4, 1, LootTrackerSessionKind.Abyss), Ended(7, 0) with { Status = LootTrackerSessionStatus.Live }];
        Assert.Equal(["4", "5", "6"], new LootRetentionPolicy(20, 5).Expired(history).Select(session => session.Id).Order());
        Assert.Equal(["4", "6"], new LootRetentionPolicy(0, 5).Expired(history).Select(session => session.Id).Order());
        Assert.Empty(new LootRetentionPolicy(0, 0).Expired(history));
        Assert.Empty(new SettingsService().GetLootRetention().Expired(Enumerable.Range(1, 1_000).Select(day => Ended(day, 30))));
    }

    /// <summary>Builds of 2027-01-01 delete every session above this number and read zero as "keep all".</summary>
    [Fact]
    public void TheRetiredNumberIsZeroSoThatOlderBuildsDeleteNothingForIt()
    {
        var settings = new AppSettings { LootTrackerMaximumSessions = 100, LootTab = new() { ListedSessions = -1 } };
        Assert.Equal((0, 5, 100), (new AppSettings().LootTrackerMaximumSessions, new AppSettings().LootTrackerMinimumSessionMinutes, new AppSettings().LootTab.ListedSessions));
        SettingsRules.Normalize(settings);
        Assert.Equal((0, 0), (settings.LootTrackerMaximumSessions, settings.LootTab.ListedSessions));
        Assert.Equal(LootTabFilter.HighestListedSessions, LootTabFilter.Normalize(new() { ListedSessions = int.MaxValue }).ListedSessions);
        Assert.Equal(0, LootRetentionPolicy.NormalizeMinimumMinutes(-5));
    }

    [Theory]
    [InlineData(0L, true)]
    [InlineData(19L, true)]
    [InlineData(20L, false)]
    [InlineData(21L, false)]
    [InlineData(-1L, false)]
    [InlineData(null, false)]
    public void ItemThresholdUsesKnownQuantitiesAndKeepsTheExactBoundary(long? items, bool small)
    {
        var session = Timeline() with { ItemCount = items, SoulCount = 100_000, KinaUnbound = 999_999 };
        Assert.Equal(small, Small(session, 20));
        Assert.False(Small(session, 0));
        Assert.False(Small(session, -1));
    }

    [Theory]
    [InlineData(LootTrackerSessionStatus.Live)]
    [InlineData(LootTrackerSessionStatus.Completed)]
    [InlineData(LootTrackerSessionStatus.Interrupted)]
    public void AllAbyssSessionsAreExemptFromTheItemPolicy(LootTrackerSessionStatus status)
    {
        Assert.False(Small(Timeline() with { Kind = LootTrackerSessionKind.Abyss, Status = status, ItemCount = 0 }, 20));
    }

    [Fact]
    public void LiveSessionsAndTheirPausedStateRemainExemptAndLargeThresholdsAreNotClamped()
    {
        var session = Timeline() with { ItemCount = long.MaxValue - 1 };
        Assert.True(Small(session, long.MaxValue));
        Assert.False(Small(session with { ItemCount = long.MaxValue }, long.MaxValue));
        Assert.False(Small(session with { Status = LootTrackerSessionStatus.Live, ItemCount = 0 }, long.MaxValue));
        Assert.False(Small(session with { Status = LootTrackerSessionStatus.Live, IsPaused = true, ItemCount = 0 }, long.MaxValue));
        Assert.False(Small(session with { IsPaused = true, ItemCount = 0 }, long.MaxValue));
        Assert.Equal(20, LootRetentionPolicy.DefaultItemThreshold);
        Assert.Equal(0, LootRetentionPolicy.NormalizeItemThreshold(long.MinValue));
        Assert.Equal(long.MaxValue, LootRetentionPolicy.NormalizeItemThreshold(long.MaxValue));
    }

}
