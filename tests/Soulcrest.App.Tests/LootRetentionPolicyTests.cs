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

    private static bool Small(LootTrackerSession session, long threshold) => new LootRetentionPolicy(threshold, 0, 0).Expired([session]).Count == 1;

    private static LootTrackerSession Ended(int day, double minutes, LootTrackerSessionKind kind = LootTrackerSessionKind.Mixed) => Timeline() with
    { Id = day.ToString(System.Globalization.CultureInfo.InvariantCulture), Kind = kind, StartedAt = At.AddDays(day), Elapsed = TimeSpan.FromMinutes(minutes), ItemCount = 100 };

    [Fact]
    public void ShortSessionsGoFirstAndOnlyTheNewestOthersStay()
    {
        LootTrackerSession[] history = [Ended(1, 30), Ended(6, 4.99), Ended(3, 5, LootTrackerSessionKind.Abyss), Ended(5, 60), Ended(2, 90, LootTrackerSessionKind.Abyss),
            Ended(4, 1, LootTrackerSessionKind.Abyss), Ended(7, 0) with { Status = LootTrackerSessionStatus.Live }];
        var expired = new LootRetentionPolicy(20, 5, 2).Expired(history).Select(session => session.Id);
        Assert.Equal(["1", "2", "4", "6"], expired.Order()); // 5 and 3 stay; the running one takes no place.
        Assert.Equal(["4", "6"], new LootRetentionPolicy(20, 5, 0).Expired(history).Select(session => session.Id).Order());
        Assert.Empty(new LootRetentionPolicy(0, 0, 0).Expired(history));
    }

    /// <summary>User request 2027-01-01: the newest 100 sessions stay, whatever order they are listed in.</summary>
    [Fact]
    public void TheDefaultRuleKeepsExactlyTheNewestHundred()
    {
        var policy = new LootRetentionPolicy(LootRetentionPolicy.DefaultItemThreshold, LootRetentionPolicy.DefaultMinimumMinutes, LootRetentionPolicy.DefaultMaximumSessions);
        Assert.Empty(policy.Expired(Enumerable.Range(1, 100).Select(day => Ended(day, 30))));
        Assert.Equal(["1", "2", "3"], policy.Expired(Enumerable.Range(1, 103).Select(day => Ended(day, 30))).Select(session => session.Id).Order());
    }

    [Fact]
    public void SettingsStartWithTheRequestedLimitsAndStayInRange()
    {
        var settings = new AppSettings();
        Assert.Equal((5, 100), (settings.LootTrackerMinimumSessionMinutes, settings.LootTrackerMaximumSessions));
        Assert.Equal((0, LootRetentionPolicy.HighestMaximumSessions), (LootRetentionPolicy.NormalizeMinimumMinutes(-5), LootRetentionPolicy.NormalizeMaximumSessions(int.MaxValue)));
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
