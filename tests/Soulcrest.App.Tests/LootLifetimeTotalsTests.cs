using System.Collections.Immutable;
using Soulcrest.App.Services;
using Xunit;

namespace Soulcrest.App.Tests;

/// <summary>User requests 2027-01-01: items, Kina, Market-Kina and Abyss points of deleted sessions stay counted, each exactly once.</summary>
public sealed class LootLifetimeTotalsTests : IDisposable
{
    private const int Material = LootTabSessionsTests.Material, Gear = LootTabSessionsTests.UniqueGear;
    private readonly string _root = Path.Combine(Path.GetTempPath(), "Soulcrest-LootLifetimeTests-" + Guid.NewGuid().ToString("N"));
    private string Saved => Path.Combine(_root, "deleted-sessions-v1.json");
    public void Dispose() { if (Directory.Exists(_root)) Directory.Delete(_root, true); }

    private static LootLifetimeTotals Contribution(long material = 3) => LootLifetimeTotals.Of(
        LootTabSessionsTests.Session((Material, material)) with { KinaUnbound = 10, KinaBound = 20, AbyssPoints = 30 });
    private LootLifetimeStore Open(bool stillSaved = false)
    {
        var store = new LootLifetimeStore(Saved); store.Open(_ => stillSaved); return store;
    }

    [Fact]
    public void EveryAmountAddsUpAndUnknownNeverBecomesZero()
    {
        var first = LootTabSessionsTests.Session((Material, 3), (Gear, 1)) with { KinaUnbound = 1_000, KinaBound = 200, AbyssPoints = 40 };
        var market = new LootSessionMarketValue(ImmutableDictionary<string, LootItemMarketValue>.Empty
            .Add("Item:" + Material, new(264, 0, LootValueGap.None)).Add("Item:" + Gear, new(null, 1, LootValueGap.NoOffer)), null, null);
        var unknown = LootTabSessionsTests.Session() with { ItemCount = null };
        var totals = LootLifetimeTotals.Of(first, market).Add(LootLifetimeTotals.Of(unknown))
            .Add(LootLifetimeTotals.Of(LootTabSessionsTests.Session((Material, 7)) with { AbyssPoints = 2 }));

        Assert.Equal((3L, 11L, 1L, 2L), (totals.Sessions, totals.Items, totals.SessionsWithoutItemCount, totals.SessionsWithoutKina));
        Assert.Equal((1_000L, 200L, 42L), (totals.KinaUnbound, totals.KinaBound, totals.AbyssPoints));
        Assert.Equal((10L, 264L), (totals.Loot.Single(item => item.Id == "Item:" + Material).Quantity, totals.Loot.Single(item => item.Id == "Item:" + Material).MarketKina));
        Assert.Null(totals.Loot.Single(item => item.Id == "Item:" + Gear).MarketKina);
        var nothing = LootLifetimeTotals.Of(unknown);
        Assert.Null(nothing.KinaUnbound); Assert.Null(nothing.KinaBound); Assert.Null(nothing.AbyssPoints);
    }

    [Theory]
    [InlineData(true, 0)] // Crashed before the session was deleted: it is still there and counts as a saved one.
    [InlineData(false, 1)] // Crashed afterwards: nothing but the note is left of it.
    public void ACrashDuringADeletionNeitherLosesNorRepeatsASession(bool stillSaved, int counted)
    {
        Open().Note("session", Contribution());
        for (var start = 0; start < 3; start++) // Another crash before the cleanup must not count it again.
        {
            var store = Open(stillSaved);
            Assert.Equal((counted, counted * 3L, counted == 0 ? null : 30L), (store.Totals.Sessions, store.Totals.Items, store.Totals.AbyssPoints));
        }
        var last = Open(stillSaved); last.Settle();
        Assert.Equal(counted, Open().Totals.Sessions); // The note is gone, so the answer no longer depends on it.
    }

    [Fact]
    public void AFailedDeletionIsNotCountedAndTheNextOneStartsFromTheSameTotals()
    {
        var store = Open();
        store.Note("first", Contribution()); store.Count();
        store.Note("kept", Contribution(100)); store.Discard();
        store.Note("second", Contribution(4)); store.Count(); store.Settle();
        Assert.Equal((2L, 7L), (store.Totals.Sessions, store.Totals.Items));
        var read = Open().Totals;
        Assert.Equal((2L, 7L, 60L, 20L, 40L), (read.Sessions, read.Items, read.AbyssPoints, read.KinaUnbound, read.KinaBound));
        Assert.Equal(7, Assert.Single(read.Loot).Quantity);
    }

    /// <summary>User request 2027-01-02: "from day X to day Y" also counts sessions that are deleted by now.</summary>
    [Fact]
    public void KinaOfDeletedSessionsIsKeptPerDayTheyBegan()
    {
        var first = LootTabSessionsTests.Session((Material, 1), (LootTabSessionsTests.BlueGear, 1), (LootTabSessionsTests.GreenGear, 1)) with { KinaBound = 20 };
        LootSessionMarketValue market = new(ImmutableDictionary<string, LootItemMarketValue>.Empty.Add("Item:" + Material, new(100, 0, LootValueGap.None))
            .Add("Item:" + LootTabSessionsTests.BlueGear, new(30, 0, LootValueGap.None)).Add("Item:" + LootTabSessionsTests.GreenGear, new(7, 0, LootValueGap.None)), null, null);
        var day = LootLifetimeDay.Of(first.StartedAt);
        var midnight = new DateTimeOffset(day.ToDateTime(TimeOnly.MinValue));
        var store = Open();
        foreach (var (session, value) in new[] { (first with { StartedAt = midnight.AddDays(1).AddSeconds(-1) }, market), (first with { StartedAt = midnight, KinaUnbound = 5 }, market),
            (first with { StartedAt = midnight.AddSeconds(-1), KinaBound = null }, null) })
        { store.Note("session", LootLifetimeTotals.Of(session, value)); store.Count(); }
        store.Settle();

        var read = Open().Totals;
        Assert.Equal([new LootLifetimeDay(day.AddDays(-1), 1),
            new LootLifetimeDay(day, 2) { KinaUnbound = 5, KinaBound = 40, MarketKina = 200, BlueGearMarketKina = 60, GreenGearMarketKina = 14 }], read.Days.ToArray());
        Assert.Equal((0L, 274L, 214L, 200L), (read.SessionsWithoutDay, read.Days[1].Market(new()), read.Days[1].Market(new() { LegendGear = false }), read.Days[1].Market(new() { LegendGear = false, RareGear = false })));
        Assert.Null(read.Days[0].Market(new()));
    }

    /// <summary>The counter of the first version knew no days; its sessions stay counted and belong to none.</summary>
    [Fact]
    public void ACounterWithoutDaysStaysReadable()
    {
        Directory.CreateDirectory(_root);
        File.WriteAllText(Saved, "{\"SchemaVersion\":1,\"Totals\":{\"Sessions\":149,\"Items\":900,\"KinaBound\":70,\"Loot\":[]},\"Pending\":null}");
        var store = Open(); store.Note("session", Contribution()); store.Count(); store.Settle();
        var read = Open().Totals;
        Assert.Equal((150L, 903L, 90L, 149L), (read.Sessions, read.Items, read.KinaBound, read.SessionsWithoutDay));
        Assert.Equal(20, Assert.Single(read.Days).KinaBound);
    }

    [Theory]
    [InlineData("not json")]
    [InlineData("{\"SchemaVersion\":1,\"Totals\":{\"Sessions\":1,\"Days\":null},\"Pending\":null}")]
    [InlineData("{\"SchemaVersion\":1,\"Totals\":{\"Sessions\":1,\"Days\":[{\"Day\":\"2027-01-01\",\"Sessions\":2}]},\"Pending\":null}")]
    [InlineData("{\"SchemaVersion\":1,\"Totals\":{\"Sessions\":1,\"Days\":[{\"Day\":\"2027-01-01\",\"Sessions\":1,\"KinaBound\":-1}]},\"Pending\":null}")]
    [InlineData("{\"SchemaVersion\":1,\"Totals\":{\"Sessions\":2,\"Days\":[{\"Day\":\"2027-01-01\",\"Sessions\":1},{\"Day\":\"2027-01-01\",\"Sessions\":1}]},\"Pending\":null}")]
    [InlineData("{\"SchemaVersion\":2,\"Totals\":{},\"Pending\":null}")]
    [InlineData("{\"SchemaVersion\":1,\"Totals\":{\"Sessions\":-1},\"Pending\":null}")]
    [InlineData("{\"SchemaVersion\":1,\"Totals\":null,\"Pending\":null}")]
    public void AnUnreadableCounterIsNeverReplaced(string content)
    {
        Directory.CreateDirectory(_root); File.WriteAllText(Saved, content);
        var store = new LootLifetimeStore(Saved);
        Assert.Throws<InvalidDataException>(() => store.Open(_ => false));
        Assert.False(store.Ready);
        Assert.Throws<InvalidOperationException>(() => store.Note("session", Contribution()));
        store.Settle();
        Assert.Equal(content, File.ReadAllText(Saved));
    }

    [Fact]
    public void TheFileHoldsSumsPerDayAndNoCharacterTimeOfDayOrPlace()
    {
        var store = Open(); var session = LootTabSessionsTests.Session((Material, 3)) with { Location = "Altgard" };
        store.Note(session.Id, LootLifetimeTotals.Of(session)); store.Count(); store.Settle();
        var text = File.ReadAllText(Saved);
        foreach (var removed in new[] { session.Id, session.Character!.ProfileId!, session.Character.Name!, "Altgard", "StartedAt" }) Assert.DoesNotContain(removed, text);
        Assert.Matches("\"Day\": \"\\d{4}-\\d\\d-\\d\\d\"", text); Assert.DoesNotMatch("\\d\\d:\\d\\d", text);
    }
}
