using System.Text;
using Soulcrest.App.Services;
using Xunit;

namespace Soulcrest.App.Tests;

/// <summary>User request 2027-01-02: a start must not open every saved session. The overview may only ever save time, never change a number.</summary>
public sealed partial class UnifiedLootSessionStoreTests
{
    private const string Overview = "session-overview-v1.jsonl";
    private static string OverviewOf(Fixture fixture) => Path.Combine(fixture.Root, Overview);
    private static string StateOf(Fixture fixture, string id) => Path.Combine(fixture.Root, id, UnifiedLootSessionStore.StateFile);

    private static LootTrackerSession[] SaveMany(Fixture fixture, int count)
    {
        var sessions = new List<LootTrackerSession>(); var store = new UnifiedLootSessionStore(fixture.Root, WriteQuickly);
        for (var index = 0; index < count; index++)
        {
            var session = Session(Guid.NewGuid().ToString("N")); store.Save(session);
            for (var drop = 1; drop <= 3; drop++) { session = Drop(session, 1 + (index + drop) % 5, index + drop, drop); store.Save(session); }
            // Every third one was never finished, as after a crash: its file has a line for each change.
            if (index % 3 != 0) store.Save(session with { Status = LootTrackerSessionStatus.Completed, EndedAt = session.LastLootAt });
            sessions.Add(session);
        }
        return [.. sessions];
    }

    private static void AssertSame(UnifiedLootStoreRead expected, UnifiedLootStoreRead actual)
    {
        Assert.Equal(expected.Issues, actual.Issues); Assert.Equal(expected.Damaged, actual.Damaged);
        static string[] Texts(UnifiedLootStoreRead read) => [.. read.Sessions.Select(session => System.Text.Json.JsonSerializer.Serialize(session))];
        Assert.Equal(Texts(expected), Texts(actual));
    }

    [Fact]
    public void TheNextStartReadsUnchangedSessionsWithoutOpeningTheirFiles()
    {
        using var fixture = new Fixture(); var saved = SaveMany(fixture, 12);
        var first = new UnifiedLootSessionStore(fixture.Root).Read(); Assert.Equal(12, first.Sessions.Count);
        var written = File.GetLastWriteTimeUtc(OverviewOf(fixture));
        // A held file cannot be opened, so each of these sessions can only come from the overview.
        var held = saved.Select(session => new FileStream(StateOf(fixture, session.Id), FileMode.Open, FileAccess.Read, FileShare.None)).ToArray();
        try
        {
            var second = new UnifiedLootSessionStore(fixture.Root).Read(); AssertSame(first, second);
            Assert.Equal((0, 12), (first.FromOverview, second.FromOverview));
        }
        finally { foreach (var file in held) file.Dispose(); }
        Assert.Equal(written, File.GetLastWriteTimeUtc(OverviewOf(fixture))); // and nothing is written without a change
    }

    [Fact]
    public void AChangedSessionComesFromItsOwnFileAndANewOneIsAdded()
    {
        using var fixture = new Fixture(); var saved = SaveMany(fixture, 3); new UnifiedLootSessionStore(fixture.Root).Read();
        var path = StateOf(fixture, saved[1].Id); var text = File.ReadAllText(path);
        Assert.Contains("Synthetic item", text); File.WriteAllText(path, text.Replace("Synthetic item", "Synthetic thing"));
        var added = SaveMany(fixture, 1)[0];
        var read = new UnifiedLootSessionStore(fixture.Root).Read();
        Assert.Equal(4, read.Sessions.Count); Assert.Contains(read.Sessions, session => session.Id == added.Id);
        Assert.All(read.Sessions.Single(session => session.Id == saved[1].Id).Loot, item => Assert.StartsWith("Synthetic thing", item.Name));
        AssertSame(read, new UnifiedLootSessionStore(fixture.Root).Read());
    }

    [Theory]
    [InlineData("empty")] [InlineData("text")] [InlineData("cut")] [InlineData("longer")] [InlineData("foreign")]
    public void AnUnreadableOverviewCostsOnlyTime(string damage)
    {
        using var fixture = new Fixture(); SaveMany(fixture, 5); var first = new UnifiedLootSessionStore(fixture.Root).Read();
        var bytes = File.ReadAllBytes(OverviewOf(fixture));
        File.WriteAllBytes(OverviewOf(fixture), damage switch
        {
            "empty" => [], "text" => Encoding.UTF8.GetBytes("not an overview"), "cut" => bytes[..(bytes.Length / 2)], "longer" => [.. bytes, .. "{}"u8],
            // Right size and time, but the content of the session was overwritten.
            _ => Encoding.UTF8.GetBytes(Encoding.UTF8.GetString(bytes).Replace("\"Quantity\":", "\"Quantitx\":"))
        });
        AssertSame(first, new UnifiedLootSessionStore(fixture.Root).Read());
        AssertSame(first, new UnifiedLootSessionStore(fixture.Root).Read());
    }

    [Fact]
    public void NothingOfADeletedSessionStaysInTheOverview()
    {
        using var fixture = new Fixture(); var saved = SaveMany(fixture, 4); var store = new UnifiedLootSessionStore(fixture.Root); store.Read();
        store.Delete(saved[0].Id); store.Delete(saved[1].Id); store.FinishDeletions();
        var text = File.ReadAllText(OverviewOf(fixture));
        Assert.DoesNotContain(saved[0].Id, text); Assert.DoesNotContain(saved[1].Id, text); Assert.Contains(saved[2].Id, text);
        Assert.Equal(new[] { saved[2].Id, saved[3].Id }.Order(), new UnifiedLootSessionStore(fixture.Root).Read().Sessions.Select(session => session.Id).Order());

        // After a crash before the end of the cleanup the next start removes the rest.
        store.Delete(saved[2].Id); Assert.Contains(saved[2].Id, File.ReadAllText(OverviewOf(fixture)));
        Assert.Equal(saved[3].Id, Assert.Single(new UnifiedLootSessionStore(fixture.Root).Read().Sessions).Id);
        Assert.DoesNotContain(saved[2].Id, File.ReadAllText(OverviewOf(fixture)));
    }

    [Fact]
    public void ADamagedSessionIsReportedAtEveryStart()
    {
        using var fixture = new Fixture(); var saved = SaveMany(fixture, 3);
        using (var file = new FileStream(StateOf(fixture, saved[0].Id), FileMode.Append)) file.Write("{\"ItemCount\":-5}\n"u8);
        var first = new UnifiedLootSessionStore(fixture.Root).Read();
        Assert.Equal(saved[0].Id, Assert.Single(first.Damaged)); Assert.NotEmpty(first.Issues);
        AssertSame(first, new UnifiedLootSessionStore(fixture.Root).Read());
        Assert.DoesNotContain(saved[0].Id, File.ReadAllText(OverviewOf(fixture)));
    }
}
