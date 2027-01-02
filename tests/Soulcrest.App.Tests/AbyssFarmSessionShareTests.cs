using Soulcrest.App.Services;
using Xunit;

namespace Soulcrest.App.Tests;

/// <summary>The green part of the limit bar: farm total now minus farm total at the start of the session, never a wallet difference.</summary>
public sealed class AbyssFarmSessionShareTests
{
    private const string Profile = "aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa", Other = "bbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbb";
    private static readonly DateTimeOffset Start = new(2026, 12, 24, 12, 0, 0, TimeSpan.Zero);
    private readonly AbyssFarmSessionShare _share = new();

    [Fact]
    public void TheLastTotalBeforeTheFirstGainIsTheBase()
    {
        Assert.Null(Observe(1_000, -60, session: null));
        Assert.Equal(0, Observe(1_000, -60));
        Assert.Equal(25, Observe(1_025, 1));
        Assert.Equal(40, Observe(1_040, 30));
        Assert.Equal(40, Observe(1_040, 30));
    }

    [Fact]
    public void ALaterTotalFromBeforeTheStartCorrectsTheBase()
    {
        Assert.Equal(0, Observe(1_000, -60));
        Assert.Equal(0, Observe(1_010, -1));
        Assert.Equal(5, Observe(1_015, 1));
    }

    /// <summary>One packet carries the gain that starts the session and the total that already holds it.</summary>
    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    public void TheGainThatStartsTheSessionBelongsToItInAnyOrderOfTheReports(int seconds)
    {
        Observe(5_000_000, -60, session: null);
        Assert.Null(Observe(5_000_300, seconds, session: null)); // the total is reported before the session
        Assert.Equal(300, Observe(5_000_300, seconds));
        Assert.Equal(450, Observe(5_000_450, 9));
        var later = new AbyssFarmSessionShare(); // the session is reported before the total
        long? Later(long total, int at, string? session) => later.Observe(Progress(total, at, true, Profile), session, Start, Profile);
        Later(5_000_000, -60, null);
        Assert.Equal(0, Later(5_000_000, -60, "session"));
        Assert.Equal(300, Later(5_000_300, seconds, "session"));
    }

    /// <summary>A session is reported only after about ten seconds; the gains of this time belong to it.</summary>
    [Fact]
    public void AllGainsBeforeTheLateReportOfTheSessionBelongToIt()
    {
        Observe(5_000_000, -60, session: null);
        for (var gain = 1; gain <= 100; gain++) Assert.Null(Observe(5_000_000 + gain * 300, gain / 10, session: null));
        Assert.Equal(30_000, Observe(5_030_000, 10));
    }

    /// <summary>A map change inside the Abyss knows no own character for a while, but the session goes on.</summary>
    [Fact]
    public void ALoadingScreenKeepsTheBaseOfTheRunningSession()
    {
        Observe(5_000_000, -1); Assert.Equal(40_000, Observe(5_040_000, 60));
        Assert.Null(_share.Observe(AbyssProgressSnapshot.Empty, "session", Start, Profile));
        Assert.Null(Observe(5_040_000, 60, confirmed: false));
        Assert.Equal(40_000, Observe(5_040_000, 60)); // the total carried over the map change
        Assert.Equal(40_500, Observe(5_040_500, 90));
        // Another character or another session starts again.
        Assert.Null(_share.Observe(Progress(7_000, 95, true, Other), "session", Start, Profile));
        Assert.Equal(0, Observe(7_000, 95, session: "next", profile: Other, start: 100));
    }

    [Fact]
    public void AnOlderSnapshotOfAnotherThreadIsNoNewSeason()
    {
        Observe(1_000, -1); Assert.Equal(50, Observe(1_050, 2));
        Assert.Equal(0, Observe(1_000, -1));
        Assert.Equal(60, Observe(1_060, 3));
    }

    [Fact]
    public void WithoutAnEarlierTotalTheFirstOneInsideTheSessionIsTheLowerBound()
    {
        Assert.Equal(0, Observe(1_025, 5));
        Assert.Equal(15, Observe(1_040, 30));
    }

    [Fact]
    public void AnUnconfirmedTotalHidesTheShareWithoutLosingTheBase()
    {
        Assert.Equal(0, Observe(1_000, -1));
        Assert.Null(Observe(1_020, 2, confirmed: false));
        Assert.Null(Observe(null, 2));
        Assert.Equal(30, Observe(1_030, 3));
    }

    [Fact]
    public void NewSessionsCharactersAndSeasonsStartAgain()
    {
        Observe(1_000, -1); Assert.Equal(50, Observe(1_050, 2));
        Assert.Equal(0, Observe(1_050, 2, session: "next", start: 3));
        Assert.Equal(7, Observe(1_057, 4, session: "next", start: 3));
        Assert.Equal(0, Observe(7_000, 3, session: "next", profile: Other));
        Assert.Equal(0, Observe(10, 4, session: "next", profile: Other));
        Assert.Equal(5, Observe(15, 5, session: "next", profile: Other));
        Assert.Null(Observe(20, 6, session: null, profile: Other));
    }

    [Fact]
    public void TheProjectedLimitNeedsACharacterAndKeepsAnUnknownTotalUnknown()
    {
        Assert.Null(AbyssRankOverlaySource.ProjectLimit(AbyssProgressSnapshot.Empty, 5));
        var progress = Progress(5_000, 1, confirmed: true, Profile) with { Cap = 7_000_000 };
        Assert.Equal(new(Profile, 5_000, true, Start.AddSeconds(1), 7_000_000, 5), AbyssRankOverlaySource.ProjectLimit(progress, 5));
        Assert.Null(AbyssRankOverlaySource.ProjectLimit(progress with { FarmedAbyssPoints = null }, null)!.Farmed);
        Assert.Null(AbyssRankOverlaySource.ProjectLimit(progress with { Cap = null }, null));
    }

    private long? Observe(long? total, int seconds, string? session = "session", string profile = Profile, bool confirmed = true, int start = 0) =>
        _share.Observe(Progress(total, seconds, confirmed, profile), session, Start.AddSeconds(start), session is null ? null : profile);

    private static AbyssProgressSnapshot Progress(long? total, int seconds, bool confirmed, string profile) => AbyssProgressSnapshot.Empty with
    {
        ProfileId = profile, FarmedAbyssPoints = total, FarmedAbyssPointsConfirmed = confirmed && total is not null,
        FarmedAbyssPointsObservedAt = total is null ? null : Start.AddSeconds(seconds),
    };
}
