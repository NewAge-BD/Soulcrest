using System.Text;
using System.Text.Json;
using Soulcrest.App.Services;
using Xunit;

namespace Soulcrest.App.Tests;

/// <summary>User decision 2027-01-01: only the final state of a session stays, in one small file; a running one adds what changed.</summary>
public sealed partial class UnifiedLootSessionStoreTests
{
    [Fact]
    public void ManySavesKeepTheFileSmallAndTheEndLeavesEachItemOnce()
    {
        using var fixture = new Fixture(); var store = new UnifiedLootSessionStore(fixture.Root, WriteQuickly); var session = Session(fixture.Id); store.Save(session);
        var writes = 0L; var previous = 0L; var restarts = 0;
        for (var i = 1; i <= 800; i++)
        {
            session = session with
            {
                LastLootAt = Start.AddSeconds(i), Elapsed = TimeSpan.FromSeconds(i), ItemCount = i, Loot = [Reward(i)],
                TimelineEvents = session.TimelineEvents.Add(Fact(LootTrackerTimelineEventKind.Drop, LootTrackerActivityOrigin.Pve, i) with { Loot = [Reward(1)] })
            };
            store.Save(session);
            var length = new FileInfo(fixture.State).Length; Assert.InRange(length, 1, UnifiedLootSessionStore.MaximumRunningBytes);
            if (length < previous) restarts++; else writes += length - previous;
            previous = length;
        }
        Assert.InRange(restarts, 1, 3); Assert.InRange(writes / 800, 1, 250);
        Assert.Equal(800, Assert.Single(new UnifiedLootSessionStore(fixture.Root).Read().Sessions).ItemCount);
        store.Save(session with { Status = LootTrackerSessionStatus.Completed, EndedAt = session.LastLootAt });
        var file = Assert.Single(Directory.GetFiles(Path.Combine(fixture.Root, fixture.Id)));
        Assert.InRange(new FileInfo(file).Length, 1, 1024);
        var text = File.ReadAllText(file); Assert.Equal(text.Length - 1, text.IndexOf('\n'));
        Assert.Equal(2, text.Split("Item:410010001").Length);
        foreach (var fact in new[] { "TimelineEvents", "RouteSegments", "MinuteIncome", "CombatEvents", "GatherVisits" }) Assert.DoesNotContain(fact, text);
        Assert.Equal(800, Assert.Single(new UnifiedLootSessionStore(fixture.Root).Read().Sessions).ItemCount);
    }

    /// <summary>User order 2027-01-01: only the dropped item is written again.</summary>
    [Fact]
    public void ADropAddsOnlyItsItemAndKeepsTheRestOfTheFileUntouched()
    {
        using var fixture = new Fixture(); var session = Session(fixture.Id); fixture.Store.Save(session);
        foreach (var (item, second) in new[] { (1, 1), (2, 2), (3, 3) }) { session = Drop(session, item, 5, second); fixture.Store.Save(session); }
        var before = File.ReadAllBytes(fixture.State);
        session = Drop(session, 2, 1, 4); fixture.Store.Save(session);
        var after = File.ReadAllBytes(fixture.State); var added = Encoding.UTF8.GetString(after.AsSpan(before.Length));
        Assert.Equal(before, after[..before.Length]); Assert.InRange(added.Length, 1, 250);
        Assert.Contains("\"Item:2\"", added); Assert.Contains("\"Quantity\":6", added); Assert.Contains("\"ItemCount\":16", added);
        Assert.DoesNotContain("Item:1", added); Assert.DoesNotContain("Item:3", added); Assert.DoesNotContain("Character", added);
        // Nothing that is saved changed, so nothing is written.
        fixture.Store.Save(session with { CombatEvents = session.CombatEvents }); Assert.Equal(after, File.ReadAllBytes(fixture.State));
        SavedLootSession.AssertTotals(session, Assert.Single(new UnifiedLootSessionStore(fixture.Root).Read().Sessions));
    }

    [Fact]
    public void AfterEverySaveTheFileHoldsExactlyTheRecordedTotals()
    {
        using var fixture = new Fixture(); var store = new UnifiedLootSessionStore(fixture.Root, WriteQuickly);
        var random = new Random(20270101); var session = Session(fixture.Id); store.Save(session);
        for (var i = 1; i <= 250; i++)
        {
            session = random.Next(6) switch
            {
                0 => session with { IsPaused = true },
                1 => session with { Mode = LootTrackerSessionMode.LimitedKina, Location = random.Next(2) == 0 ? "" : "Synthetic place " + i, LocationApproximate = random.Next(2) == 0 },
                _ => Drop(session with { IsPaused = false }, random.Next(1, 40), random.Next(1, 9), i)
            };
            store.Save(session);
            var read = new UnifiedLootSessionStore(fixture.Root).Read(); Assert.Empty(read.Issues);
            SavedLootSession.AssertTotals(session, Assert.Single(read.Sessions));
        }
    }

    /// <summary>The app or Windows can stop at any byte of a write.</summary>
    [Fact]
    public void AWriteThatStopsAtAnyByteLeavesTheSaveBeforeItAndTheNextOneRepairsIt()
    {
        using var fixture = new Fixture(); var first = Drop(Session(fixture.Id), 1, 5, 1); fixture.Store.Save(Session(fixture.Id)); fixture.Store.Save(first);
        var before = File.ReadAllBytes(fixture.State);
        fixture.Store.Save(Drop(first, 2, 3, 2)); var after = File.ReadAllBytes(fixture.State);
        for (var length = before.Length; length <= after.Length; length++)
            foreach (var zeros in new[] { 0, 7 })
            {
                File.WriteAllBytes(fixture.State, [.. after[..length], .. new byte[length == after.Length ? 0 : zeros]]);
                var read = new UnifiedLootSessionStore(fixture.Root).Read();
                Assert.Empty(read.Issues); Assert.Equal(length == after.Length ? 8 : 5, Assert.Single(read.Sessions).ItemCount);
            }
        File.WriteAllBytes(fixture.State, after[..^9]);
        UnifiedLootSessionStore.WriteDurably(fixture.State, before.Length, after[before.Length..]);
        Assert.Equal(after, File.ReadAllBytes(fixture.State));
        File.WriteAllBytes(fixture.State, before[..^1]);
        Assert.Throws<InvalidDataException>(() => UnifiedLootSessionStore.WriteDurably(fixture.State, before.Length, after[before.Length..]));
    }

    [Theory]
    [InlineData("{")] [InlineData("7")] [InlineData("null")] [InlineData("{\"Loot\":{\"9\":{}}}")] [InlineData("{\"Loot\":{\"-1\":{}}}")]
    public void ADamagedLineKeepsTheSavesBeforeItAndMarksTheSessionAsIncomplete(string damage)
    {
        using var fixture = new Fixture(); var session = Drop(Session(fixture.Id), 1, 5, 1); fixture.Store.Save(Session(fixture.Id)); fixture.Store.Save(session);
        File.AppendAllText(fixture.State, damage + "\n{\"ItemCount\":99}\n"); var damaged = File.ReadAllBytes(fixture.State);
        var read = new UnifiedLootSessionStore(fixture.Root).Read();
        Assert.Equal(new[] { "damaged-unified-session" }, read.Issues);
        Assert.Equal((5L, true), (Assert.Single(read.Sessions).ItemCount!.Value, read.Sessions[0].CoverageLimited));
        Assert.Equal(damaged, File.ReadAllBytes(fixture.State));
    }

    /// <summary>A line can be valid JSON and still be wrong; it must not hide the saves before it (code review 2027-01-01).</summary>
    [Theory]
    [InlineData("{\"ItemCount\":99}")] [InlineData("{\"Elapsed\":5}")] [InlineData("{\"Character\":null}")] [InlineData("{\"Loot\":{\"0\":{}}}")]
    public void ALineThatDoesNotAddUpKeepsTheSavesBeforeIt(string damage)
    {
        using var fixture = new Fixture(); var session = Drop(Session(fixture.Id), 1, 5, 1); fixture.Store.Save(Session(fixture.Id)); fixture.Store.Save(session);
        File.AppendAllText(fixture.State, damage + "\n{\"HarvestCount\":3}\n"); var damaged = File.ReadAllBytes(fixture.State);
        var read = new UnifiedLootSessionStore(fixture.Root).Read();
        Assert.Equal(new[] { "damaged-unified-session" }, read.Issues); var kept = Assert.Single(read.Sessions);
        Assert.Equal((5L, true), (kept.ItemCount!.Value, kept.CoverageLimited)); Assert.NotEqual(3, kept.HarvestCount);
        Assert.Equal(damaged, File.ReadAllBytes(fixture.State));
    }

    /// <summary>The same result as the real writer without waiting for the disk, for tests with hundreds of saves.</summary>
    private static void WriteQuickly(string path, long position, byte[] bytes)
    {
        using var stream = new FileStream(path, FileMode.OpenOrCreate);
        stream.SetLength(position); stream.Position = position; stream.Write(bytes);
    }

    private static LootTrackerSession Drop(LootTrackerSession session, int item, long quantity, int second)
    {
        var row = new LootTrackerLoot("Item:" + item, "Synthetic item " + item, LootTrackerLootKind.Item, quantity);
        var index = session.Loot.ToList().FindIndex(saved => saved.Id == row.Id);
        return session with
        {
            LastLootAt = Start.AddSeconds(second), Elapsed = TimeSpan.FromSeconds(second), ItemCount = (session.ItemCount ?? 0) + quantity,
            Loot = index < 0 ? session.Loot.Add(row) : session.Loot.SetItem(index, row with { Quantity = session.Loot[index].Quantity + quantity }),
            TimelineEvents = session.TimelineEvents.Add(Fact(LootTrackerTimelineEventKind.Drop, LootTrackerActivityOrigin.Pve, second) with { Loot = [row] })
        };
    }

    [Fact]
    public void EveryShownValueSurvivesIncludingTheDifferenceBetweenZeroAndUnknown()
    {
        using var fixture = new Fixture();
        var session = Kina(Session(fixture.Id), 90, 1_500) with
        {
            Status = LootTrackerSessionStatus.Completed, EndedAt = Start.AddSeconds(90), Location = "Synthetic place", LocationApproximate = true,
            FarmDay = LootFarmDay.Get(Start), Mode = LootTrackerSessionMode.LimitedKina, KinaBound = null, FailedHarvestCount = null, SoulCount = 0,
            Character = new("00000000-0000-0000-0000-000000000123", "Synthetic character", 1234, 56), Mobs = [new("Mob:1", "Synthetic monster", 3)], MonsterCount = 3
        };
        fixture.Store.Save(session);
        var read = Assert.Single(new UnifiedLootSessionStore(fixture.Root).Read().Sessions);
        Assert.Equal(JsonSerializer.Serialize(UnifiedLootSessionStore.FinalState(session)), JsonSerializer.Serialize(read));
        Assert.Null(read.KinaBound); Assert.Null(read.FailedHarvestCount); Assert.Equal(0, read.SoulCount);
        Assert.Equal(LootTrackerPresentation.PerHour(session.KinaUnbound, session.Elapsed), LootTrackerPresentation.PerHour(read.KinaUnbound, read.Elapsed));
    }

    /// <summary>Release 0.29.0 reads only the journal in the same data folder, so it must stay as it is (code review 2027-01-01).</summary>
    [Fact]
    public void AnOldSessionIsConvertedOnceAndKeepsTheFilesTheReleaseReads()
    {
        using var fixture = new Fixture(); var first = Session(fixture.Id); fixture.Old.Append(first);
        var last = Kina(first, 5, 700) with { Status = LootTrackerSessionStatus.Completed, EndedAt = Start.AddSeconds(5) };
        fixture.Old.Append(last); File.WriteAllText(fixture.Old.Positions(fixture.Id), "old track");
        var other = Path.Combine(fixture.Root, fixture.Id, "own-note.txt"); File.WriteAllText(other, "not ours");
        var journal = File.ReadAllBytes(fixture.Journal); var checkpoint = File.ReadAllBytes(fixture.Checkpoint);

        var converted = new UnifiedLootSessionStore(fixture.Root).Read();
        Assert.Empty(converted.Issues); Assert.Equal((1, 0), (converted.Converted, converted.OldFormat));
        Assert.Equal(new[] { other, fixture.State, fixture.Journal, fixture.Checkpoint }.Order(), Directory.GetFiles(Path.Combine(fixture.Root, fixture.Id)).Order());

        // The large journal is not even opened again.
        UnifiedLootStoreRead again;
        using (new FileStream(fixture.Journal, FileMode.Open, FileAccess.Read, FileShare.None)) again = new UnifiedLootSessionStore(fixture.Root).Read();
        Assert.Empty(again.Issues); Assert.Equal((0, 0), (again.Converted, again.OldFormat));
        Assert.Equal(journal, File.ReadAllBytes(fixture.Journal)); Assert.Equal(checkpoint, File.ReadAllBytes(fixture.Checkpoint));
        Assert.Equal(JsonSerializer.Serialize(UnifiedLootSessionStore.FinalState(last)), JsonSerializer.Serialize(Assert.Single(again.Sessions)));
        Assert.Equal(JsonSerializer.Serialize(converted.Sessions), JsonSerializer.Serialize(again.Sessions));
    }

    [Theory]
    [InlineData("error")] [InlineData("incomplete")] [InlineData("different")]
    public void AnOldJournalDecidesUntilItsFinalStateWasReadBackCorrectly(string failure)
    {
        using var fixture = new Fixture(); var first = Session(fixture.Id); fixture.Old.Append(first); fixture.Old.Append(Kina(first, 1, 12));
        var journal = File.ReadAllBytes(fixture.Journal);
        var store = new UnifiedLootSessionStore(fixture.Root, (path, _, state) =>
        {
            if (failure == "error") throw new IOException("Synthetic full disk.");
            if (failure == "incomplete") File.WriteAllBytes(path, state[..(state.Length / 2)]);
            else File.WriteAllText(path, Encoding.UTF8.GetString(state).Replace("\"KinaUnbound\":12", "\"KinaUnbound\":13", StringComparison.Ordinal));
        });
        var read = store.Read();
        Assert.Equal(12, Assert.Single(read.Sessions).KinaUnbound); Assert.Equal((0, 1), (read.Converted, read.OldFormat));
        Assert.Equal(journal, File.ReadAllBytes(fixture.Journal)); Assert.True(File.Exists(fixture.Checkpoint)); Assert.False(File.Exists(fixture.State));

        var later = new UnifiedLootSessionStore(fixture.Root).Read();
        Assert.Equal(12, Assert.Single(later.Sessions).KinaUnbound); Assert.Equal((1, 0), (later.Converted, later.OldFormat));
        Assert.Equal(journal, File.ReadAllBytes(fixture.Journal)); Assert.True(File.Exists(fixture.State));
    }

    [Theory]
    [InlineData("")] [InlineData("{")] [InlineData("{}\n")]
    public void AFinalStateThatCannotBeReadIsMadeAgainFromTheKeptJournal(string damage)
    {
        using var fixture = new Fixture(); var first = Session(fixture.Id); fixture.Old.Append(first); fixture.Old.Append(Kina(first, 1, 12));
        new UnifiedLootSessionStore(fixture.Root).Read(); var state = File.ReadAllBytes(fixture.State);
        File.WriteAllText(fixture.State, damage);
        var read = new UnifiedLootSessionStore(fixture.Root).Read();
        Assert.Empty(read.Issues); Assert.Equal(12, Assert.Single(read.Sessions).KinaUnbound); Assert.False(read.Sessions[0].CoverageLimited);
        Assert.Equal((1, 0), (read.Converted, read.OldFormat)); Assert.Equal(state, File.ReadAllBytes(fixture.State));
    }

    [Fact]
    public void AnOldTrackThatIsStillOpenIsRemovedAtALaterStart()
    {
        using var fixture = new Fixture(); var first = Session(fixture.Id); fixture.Old.Append(first); fixture.Old.Append(Kina(first, 1, 12));
        var track = fixture.Old.Positions(fixture.Id); File.WriteAllText(track, "old track");
        using (new FileStream(track, FileMode.Open, FileAccess.Read, FileShare.ReadWrite))
        {
            Assert.Equal(1, new UnifiedLootSessionStore(fixture.Root).Read().Converted); Assert.True(File.Exists(track));
        }
        Assert.Equal(12, Assert.Single(new UnifiedLootSessionStore(fixture.Root).Read().Sessions).KinaUnbound); Assert.False(File.Exists(track));
    }

    [Theory]
    [InlineData("{")] [InlineData("{}")] [InlineData("null")] [InlineData("{\"SchemaVersion\":3,\"Session\":{}}")]
    [InlineData("items")] [InlineData("loot")] [InlineData("foreign")] [InlineData("facts")]
    public void AnUnreadableStateIsReportedNotShownAndNeverDeletedOrOverwritten(string content)
    {
        using var fixture = new Fixture();
        fixture.Store.Save(Session(fixture.Id) with
        {
            ItemCount = 2, Loot = [Reward(2)], LastLootAt = Start.AddSeconds(1), Elapsed = TimeSpan.FromSeconds(1),
            TimelineEvents = [Fact(LootTrackerTimelineEventKind.Drop, LootTrackerActivityOrigin.Pve, 1) with { Loot = [Reward(2)] }]
        });
        var saved = File.ReadAllText(fixture.State);
        var damaged = content switch
        {
            "items" => saved.Replace("\"ItemCount\":2", "\"ItemCount\":3", StringComparison.Ordinal),
            "loot" => saved.Replace("\"Loot\":[", "\"Loot\":null,\"Other\":[", StringComparison.Ordinal),
            "foreign" => saved.Replace(fixture.Id, Guid.NewGuid().ToString("N"), StringComparison.Ordinal),
            "facts" => saved.Replace("\"ItemCount\":2", "\"ItemCount\":2,\"MinuteIncome\":[{\"Minute\":1}]", StringComparison.Ordinal),
            _ => content + "\n"
        };
        Assert.NotEqual(saved, damaged); File.WriteAllText(fixture.State, damaged);
        var store = new UnifiedLootSessionStore(fixture.Root); var read = store.Read();
        Assert.Empty(read.Sessions); Assert.Equal(new[] { "unreadable-unified-session" }, read.Issues);
        Assert.Throws<InvalidDataException>(() => store.Save(Session(fixture.Id)));
        Assert.Equal(damaged, File.ReadAllText(fixture.State));
    }

    [Fact]
    public void AFieldThatOnlyAnotherBuildKnowsDoesNotHideASession()
    {
        using var fixture = new Fixture(); fixture.Store.Save(Session(fixture.Id));
        File.WriteAllText(fixture.State, File.ReadAllText(fixture.State).Replace("\"Session\":{", "\"Session\":{\"Later\":[1],", StringComparison.Ordinal));
        var read = new UnifiedLootSessionStore(fixture.Root).Read();
        Assert.Empty(read.Issues); Assert.Single(read.Sessions);
    }

    [Fact]
    public void ASessionFolderThatPointsElsewhereIsReportedAndNotRead()
    {
        using var fixture = new Fixture(); using var elsewhere = new Fixture();
        elsewhere.Store.Save(Session(elsewhere.Id)); fixture.Store.Save(Session(fixture.Id));
        var link = Path.Combine(fixture.Root, elsewhere.Id); var target = Path.Combine(elsewhere.Root, elsewhere.Id);
        using (var create = System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo("cmd.exe", $"/c mklink /J \"{link}\" \"{target}\"") { CreateNoWindow = true })!)
            create.WaitForExit();
        try
        {
            Assert.True(Directory.Exists(link));
            var read = new UnifiedLootSessionStore(fixture.Root).Read();
            Assert.Equal(fixture.Id, Assert.Single(read.Sessions).Id); Assert.Equal(new[] { "unreadable-unified-session" }, read.Issues);
        }
        finally { Directory.Delete(link); } // Removes the junction itself, not its target.
        Assert.True(File.Exists(elsewhere.State));
    }

    [Fact]
    public void ASessionReadFromDiskIsNeverContinued()
    {
        using var fixture = new Fixture(); var first = Session(fixture.Id); fixture.Store.Save(first);
        var old = Session(Guid.NewGuid().ToString("N")); fixture.Old.Append(old);
        var other = new UnifiedLootSessionStore(fixture.Root);
        Assert.Throws<InvalidDataException>(() => other.Save(Kina(first, 1, 12)));
        Assert.Throws<InvalidDataException>(() => other.Save(Kina(old, 1, 12)));
    }

    private sealed record Known(string Id);

    [Fact]
    public void AStrictReaderSkipsExactlyTheOneFieldOfTheOtherBuild()
    {
        var options = new JsonSerializerOptions { UnmappedMemberHandling = System.Text.Json.Serialization.JsonUnmappedMemberHandling.Disallow,
            TypeInfoResolver = JsonRetiredFields.Tolerate<Known>("Value") };
        Assert.Equal(new Known("a"), JsonSerializer.Deserialize<Known>("{\"Id\":\"a\",\"Value\":null}", options));
        Assert.Equal(new Known("a"), JsonSerializer.Deserialize<Known>("{\"Id\":\"a\",\"Value\":{\"Price\":1}}", options));
        Assert.Throws<JsonException>(() => JsonSerializer.Deserialize<Known>("{\"Id\":\"a\",\"Other\":1}", options));
        Assert.Equal("{\"Id\":\"a\"}", JsonSerializer.Serialize(new Known("a"), options));
    }
}
