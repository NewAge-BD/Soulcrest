using System.Text.Json;
using Soulcrest.App.Services;
using Xunit;

namespace Soulcrest.App.Tests;

public sealed class LootSessionDiagnosticsTests
{
    private static readonly DateTimeOffset At = new(2026, 11, 9, 12, 0, 0, TimeSpan.FromHours(1));

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void MissingWorldContextIsAnExplicitAnonymousFactIndependentOfAnEmptySessionList(bool waiting)
    {
        var result = DiagnosticContributors.LootSessionSnapshot(new([], At), false, false, new(20, 5), 0, false, At, true, waiting);
        Assert.Equal(DiagnosticStatus.Waiting, result.Status);
        Assert.Equal(waiting, result.Facts["waitingForWorldContext"]);
        Assert.Equal(0, result.Facts["liveSessions"]);
        Assert.Equal(0, result.Facts["pausedSessions"]);
    }

    [Fact]
    public void PausedSessionsPolicyAndRetentionAreProjectedWithoutIdentitiesOrSnapshotStrings()
    {
        const string privateText = "Synthetic private session character";
        var snapshot = new LootTrackerSnapshot([
            new() { Id = privateText, Location = privateText, Status = LootTrackerSessionStatus.Live,
                IsPaused = true, Character = new(privateText, privateText) },
            new() { Status = LootTrackerSessionStatus.Live, Kind = LootTrackerSessionKind.Abyss },
            new() { Status = LootTrackerSessionStatus.Interrupted }
        ], At);
        var result = DiagnosticContributors.LootSessionSnapshot(snapshot, true, false, new(20, 5), 7, false, At, true);
        Assert.Equal("loot-sessions", result.FeatureId);
        Assert.Equal(DiagnosticStatus.Healthy, result.Status);
        Assert.Equal(At.ToUniversalTime(), result.CheckedAt);
        Assert.Equal(3, result.Facts["sessions"]);
        Assert.Equal(2, result.Facts["liveSessions"]);
        Assert.Equal(1, result.Facts["pausedSessions"]);
        Assert.Equal(1, result.Facts["interruptedSessions"]);
        Assert.Equal(10, result.Facts["sessionStartSeconds"]);
        Assert.Null(result.Facts["sessionStartPending"]);
        Assert.Equal(20, result.Facts["idlePauseSeconds"]);
        Assert.Equal(120, result.Facts["idleCloseSeconds"]);
        Assert.Equal(20L, result.Facts["smallSessionItemThreshold"]);
        Assert.Equal(5, result.Facts["minimumSessionMinutes"]); Assert.DoesNotContain("maximumSavedSessions", result.Facts.Keys);
        Assert.Equal(true, result.Facts["automaticDeletionEnabled"]);
        Assert.Equal(7L, result.Facts["automaticallyDeletedSessions"]);
        Assert.Equal(1, result.Facts["expiredSessionsNotYetDeleted"]); // the interrupted one has no length; running ones never expire
        Assert.Equal(false, result.Facts["sessionCleanupIncomplete"]);
        Assert.Equal(true, result.Facts["abyssSessionsExcludedFromItemRule"]);
        Assert.Equal(true, result.Facts["snapshotFresh"]);
        Assert.Equal(0L, result.Facts["snapshotAgeMilliseconds"]);
        Assert.Equal(At.ToUniversalTime(), result.Facts["observedAtUtc"]);
        Assert.DoesNotContain(privateText, JsonSerializer.Serialize(result));
        Assert.All(result.Facts.Values, value => Assert.True(value is null or bool or int or long or DateTimeOffset));
    }

    [Fact]
    public void TheDiagnosisTellsARecordedButNotYetShownSessionFromNone()
    {
        var pending = DiagnosticContributors.LootSessionSnapshot(new([], At), true, false, new LootRetentionPolicy(20, 5), 0, false, At, true, startPending: true, emptyAbyssVisits: 3);
        Assert.Equal(DiagnosticStatus.Healthy, pending.Status);
        Assert.Equal(0, pending.Facts["liveSessions"]);
        Assert.Equal(true, pending.Facts["sessionStartPending"]);
        Assert.Equal(3L, pending.Facts["emptyAbyssVisitsNotKept"]);
    }

    [Fact]
    public void TheDiagnosisTellsConvertedSessionsFromThoseStillInTheOldFormat()
    {
        var unread = DiagnosticContributors.LootSessionSnapshot(new([], At), true, false, new(20, 5), 0, false, At, true);
        Assert.Equal(false, unread.Facts["historyRead"]); Assert.Null(unread.Facts["sessionsConvertedThisStart"]); Assert.Null(unread.Facts["sessionsInOldFormat"]); Assert.Null(unread.Facts["sessionsFromOverview"]);
        var read = DiagnosticContributors.LootSessionSnapshot(new([], At), true, false, new(20, 5), 0, false, At, true, storage: new(214, 1) { FromOverview = 90 });
        Assert.Equal(true, read.Facts["historyRead"]); Assert.Equal(214, read.Facts["sessionsConvertedThisStart"]); Assert.Equal(1, read.Facts["sessionsInOldFormat"]); Assert.Equal(90, read.Facts["sessionsFromOverview"]);
        Assert.Equal(DiagnosticStatus.Healthy, read.Status);
    }

    [Fact]
    public void MissingSettingsAndObservationStayUnknownRatherThanEnablingCleanup()
    {
        var result = DiagnosticContributors.LootSessionSnapshot(LootTrackerSnapshot.Empty, false, false,
            null, 0, false, At, null);
        Assert.Equal(DiagnosticStatus.Waiting, result.Status);
        Assert.Null(result.Facts["trackingEnabled"]);
        Assert.Null(result.Facts["waitingForWorldContext"]);
        Assert.Null(result.Facts["snapshotFresh"]);
        Assert.Null(result.Facts["snapshotAgeMilliseconds"]);
        Assert.Null(result.Facts["smallSessionItemThreshold"]);
        Assert.Null(result.Facts["automaticDeletionEnabled"]);
        Assert.Null(result.Facts["observedAtUtc"]);
        Assert.Equal(false, result.Facts["sourceAvailable"]);
    }

    [Theory]
    [InlineData(-5L)]
    [InlineData(0L)]
    public void ZeroOrInvalidNegativeThresholdIsReportedDisabledAndCleanupFailureRemainsVisible(long threshold)
    {
        var result = DiagnosticContributors.LootSessionSnapshot(LootTrackerSnapshot.Empty, true, true,
            new(LootRetentionPolicy.NormalizeItemThreshold(threshold), 0), -1, true, At, true);
        Assert.Equal(DiagnosticStatus.Error, result.Status);
        Assert.Equal(0L, result.Facts["smallSessionItemThreshold"]);
        Assert.Equal(false, result.Facts["automaticDeletionEnabled"]);
        Assert.Equal(0L, result.Facts["automaticallyDeletedSessions"]);
        Assert.Equal(true, result.Facts["sessionCleanupIncomplete"]);
    }

    [Theory]
    [InlineData(false, false, DiagnosticStatus.Disabled)]
    [InlineData(true, false, DiagnosticStatus.Waiting)]
    public void DisabledOrUnavailableTrackingDoesNotReportHealthy(bool enabled, bool available, DiagnosticStatus expected)
    {
        var result = DiagnosticContributors.LootSessionSnapshot(new([], At), available, false, new(20, 5), 0, false, At, enabled);
        Assert.Equal(expected, result.Status);
        Assert.Equal(enabled, result.Facts["trackingEnabled"]);
    }

    [Theory]
    [InlineData(-6, false)]
    [InlineData(1, false)]
    [InlineData(-5, true)]
    [InlineData(0, true)]
    public void SnapshotAgeAndTimeDirectionAreCheckedEvenWhenTheCachedSourceFlagIsTrue(int observedSeconds, bool fresh)
    {
        var result = DiagnosticContributors.LootSessionSnapshot(new([], At.AddSeconds(observedSeconds)),
            true, false, new(20, 5), 0, false, At, true);
        Assert.Equal(fresh ? DiagnosticStatus.Healthy : DiagnosticStatus.Waiting, result.Status);
        Assert.Equal(fresh, result.Facts["snapshotFresh"]);
        Assert.Equal(-observedSeconds * 1_000L, result.Facts["snapshotAgeMilliseconds"]);
    }

    [Fact]
    public void TheItemTotalIsOnlyHealthyWithACompleteHistory()
    {
        Assert.Equal(DiagnosticStatus.Waiting, DiagnosticContributors.LootTotalsStatus(LootTrackerSnapshot.Empty, false));
        Assert.Equal(DiagnosticStatus.Error, DiagnosticContributors.LootTotalsStatus(new([], At), true));
        Assert.Equal(DiagnosticStatus.Healthy, DiagnosticContributors.LootTotalsStatus(new([], At), false));
    }
}
