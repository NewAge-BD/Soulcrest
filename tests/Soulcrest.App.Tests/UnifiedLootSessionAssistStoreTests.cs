using Soulcrest.App.Services;
using Xunit;

namespace Soulcrest.App.Tests;

public sealed partial class UnifiedLootSessionStoreTests
{
    [Theory]
    [InlineData(false)] [InlineData(true)]
    public void AssistsAreCheckedWhileRecordingAndOldJournalsWithThemAreConverted(bool oldFormat)
    {
        using var fixture = new Fixture(); Action<LootTrackerSession> save = oldFormat ? session => fixture.Old.Append(session) : fixture.Store.Save;
        var first = Session(fixture.Id, abyss: true); save(first);
        save(first with
        {
            LastPresenceAt = Start.AddSeconds(3), Elapsed = TimeSpan.FromSeconds(3),
            CombatEvents = [Assist(1, estimated: false), Assist(2, estimated: true), Assist(3, false) with { Kind = LootTrackerCombatKind.Kill }]
        });
        var read = new UnifiedLootSessionStore(fixture.Root).Read();
        Assert.Empty(read.Issues); Assert.Equal(oldFormat ? 1 : 0, read.Converted);
        Assert.Equal(TimeSpan.FromSeconds(3), Assert.Single(read.Sessions).Elapsed); Assert.Empty(Assert.Single(read.Sessions).CombatEvents);
    }

    [Fact]
    public void LegacyAbyssJournalRemainsKillAndDeathOnlyWithoutReconstructingAssistHistory()
    {
        using var fixture = new Fixture();
        var session = Session(fixture.Id, abyss: true) with
        {
            UnifiedVersion = 0, TimelineVersion = 0,
            LastPresenceAt = Start.AddSeconds(2), Elapsed = TimeSpan.FromSeconds(2),
            CombatEvents = [new(Guid.NewGuid().ToString("N"), LootTrackerCombatKind.Kill, Start.AddSeconds(1), TimeSpan.FromSeconds(1)),
                new(Guid.NewGuid().ToString("N"), LootTrackerCombatKind.Death, Start.AddSeconds(2), TimeSpan.FromSeconds(2))]
        };
        new OldFarmJournal(fixture.Root).Append(session);
        var read = new FarmLootSessionStore(fixture.Root).Read();
        Assert.Empty(read.Issues);
        Assert.All(Assert.Single(read.Sessions).CombatEvents, row => Assert.False(row.IsEstimated));
        OldFarmJournal.AssertLastRefused(session, session with
        { CombatEvents = session.CombatEvents.Add(Assist(2, estimated: true) with { Origin = null, OpponentClassId = null, OpponentAbyssRankGrade = null }) });
    }

    [Theory]
    [InlineData(LootTrackerCombatKind.Kill, true)]
    [InlineData(LootTrackerCombatKind.Death, true)]
    [InlineData((LootTrackerCombatKind)99, false)]
    public void InvalidCombatKindsAndEstimatedNonAssistRecordsCannotBeCommitted(LootTrackerCombatKind kind, bool estimated)
    {
        using var fixture = new Fixture();
        var session = Session(fixture.Id, abyss: true) with
        {
            LastPresenceAt = Start.AddSeconds(1), Elapsed = TimeSpan.FromSeconds(1),
            CombatEvents = [Assist(1, estimated) with { Kind = kind }]
        };
        Assert.Throws<InvalidDataException>(() => fixture.Store.Save(session));
        Assert.False(File.Exists(fixture.State));
    }

    [Fact]
    public void EstimatedAssistCannotRewriteTheEvidenceOfAnAlreadyCommittedCombatRecord()
    {
        using var fixture = new Fixture();
        var confirmed = Assist(1, estimated: false);
        var session = Session(fixture.Id, abyss: true) with
        {
            LastPresenceAt = Start.AddSeconds(1), Elapsed = TimeSpan.FromSeconds(1), CombatEvents = [confirmed]
        };
        fixture.Store.Save(session);
        Assert.Throws<InvalidDataException>(() => fixture.Store.Save(session with
        { CombatEvents = [confirmed with { IsEstimated = true }] }));
    }

    [Theory]
    [InlineData(LootTrackerActivityOrigin.Pve)]
    [InlineData(LootTrackerActivityOrigin.Lifeskill)]
    [InlineData(null)]
    public void AssistRequiresItsAbyssOriginInThePersistedSession(LootTrackerActivityOrigin? origin)
    {
        using var fixture = new Fixture();
        var session = Session(fixture.Id, abyss: true) with
        {
            LastPresenceAt = Start.AddSeconds(1), Elapsed = TimeSpan.FromSeconds(1),
            CombatEvents = [Assist(1, estimated: true) with { Origin = origin }]
        };
        Assert.Throws<InvalidDataException>(() => fixture.Store.Save(session));
    }

    private static LootTrackerCombatEvent Assist(int seconds, bool estimated) =>
        new(Guid.NewGuid().ToString("N"), LootTrackerCombatKind.Assist, Start.AddSeconds(seconds), TimeSpan.FromSeconds(seconds))
        { Origin = LootTrackerActivityOrigin.Abyss, IsEstimated = estimated, OpponentClassId = "Ranger", OpponentAbyssRankGrade = 12 };
}
