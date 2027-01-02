using System.Diagnostics;
using Soulcrest.App.Network;
using Soulcrest.App.Services;
using Soulcrest.Core.Network;
using Soulcrest.Core.Pets;
using Xunit;

namespace Soulcrest.App.Tests;

// User order 2027-01-02: souls bought from the Black Cloud Merchant start no loot session and do not count in a running one.
// The pet collection counts them as before.
public sealed partial class UnifiedLootTrackerServiceTests
{
    [Fact]
    public async Task APurchaseStartsNoSessionAndTheNextDropDoes()
    {
        await using var f = new Fixture(); await f.Ready();
        f.ShopOpen = true;
        f.Source.Soul(1); f.Source.Soul(2); await f.Ready();
        Assert.Empty(f.Service.Snapshot.Sessions); Assert.Null(f.Service.Snapshot.NotShownYet);
        Assert.Empty(f.Journal); Assert.Empty(f.Accepted); Assert.Empty(f.Starts);
        Assert.Equal(2, f.Service.MerchantSoulGainCount);

        f.ShopOpen = false;
        f.Source.Soul(3); await f.Ready();
        Assert.Equal(1, Assert.Single(f.Service.Snapshot.Sessions).SoulCount);
        Assert.Single(f.Accepted); Assert.Single(f.Starts); Assert.Equal(2, f.Service.MerchantSoulGainCount);
    }

    [Fact]
    public async Task ARunningSessionGetsNeitherThePurchasedSoulsNorNewTimeFromThem()
    {
        await using var f = new Fixture(); await f.Ready();
        f.Source.Soul(1); await f.Ready();
        var before = Assert.Single(f.Service.Snapshot.Sessions);
        f.ShopOpen = true;
        for (var sequence = 2; sequence < 12; sequence++) { f.Clock.Advance(TimeSpan.FromSeconds(5)); f.Source.Soul(sequence); await f.Ready(); }
        var during = Assert.Single(f.Service.Snapshot.Sessions);
        Assert.Equal((before.Id, 1), (during.Id, during.SoulCount));
        Assert.True(during.IsPaused); // a purchase is no farming
        f.ShopOpen = false;
        f.Source.Soul(12); await f.Ready();
        var after = Assert.Single(f.Service.Snapshot.Sessions);
        Assert.Equal((before.Id, 2), (after.Id, after.SoulCount)); Assert.False(after.IsPaused);
    }

    [Theory]
    [InlineData(NetworkFarmDropKind.PetSoul, 7, false)]
    [InlineData(NetworkFarmDropKind.SoulCrystal, 3, false)]
    [InlineData(NetworkFarmDropKind.UniversalSoulCrystal, NetworkFarmDrop.UniversalSoulCrystalItemId, false)]
    [InlineData(NetworkFarmDropKind.Item, 7, true)]
    public async Task TheOpenShopKeepsOnlySoulsOut(NetworkFarmDropKind kind, int id, bool counts)
    {
        await using var f = new Fixture(); await f.Ready();
        f.ShopOpen = true;
        f.Source.Gain(kind, id, 1); await f.Ready();
        Assert.Equal(counts ? 1 : 0, f.Service.Snapshot.Sessions.Length);
        Assert.Equal(counts ? 0 : 1, f.Service.MerchantSoulGainCount);
        f.Source.Kina(25, 1); await f.Ready();
        Assert.Equal(25, Assert.Single(f.Service.Snapshot.Sessions).KinaBound);
    }

    /// <summary>The real message 900D on its whole way: pet collection and session get it from the same source.</summary>
    [Fact]
    public async Task ThePetCollectionCountsAPurchaseExactlyOnceWhileTheSessionIgnoresIt()
    {
        var root = Path.Combine(Path.GetTempPath(), "soulcrest-purchase-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        try
        {
            var at = new DateTimeOffset(2027, 1, 2, 12, 0, 0, TimeSpan.Zero);
            var identity = new OwnCharacterIdentity(42, 1, 4711, "Synthetic character");
            var progress = new ProgressService(Path.Combine(root, "progress.json"), new PetCatalog([
                new PetDefinition { Id = "fossa", En = "Fossa", Genus = "Fera", NumericId = "1004" }]));
            using var network = new NetworkLootService(progress) { Running = true };
            var settings = new SettingsService();
            settings.Current.LootTrackingEnabled = settings.Current.MonsterLootTrackingEnabled = true;
            var now = Stopwatch.Frequency; var shop = new MerchantShopPresence(() => now);
            INetworkFarmSource farm = network;
            await using var sessions = new UnifiedLootTrackerService(settings, farm, network, network, network,
                _ => new("aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa", "Synthetic character"),
                () => new(WorldContextStatus.Confirmed, WorldContextKind.OpenWorld, 1, null, null, null, "Synthetic map", "Synthetic map",
                    1, at, "synthetic") { BindingGeneration = farm.OwnCharacter?.Generation },
                new UnifiedLootSessionStore(Path.Combine(root, "sessions")), new ManualTime(at.AddMinutes(1)),
                dailyStore: new(Path.Combine(root, "daily.json")), startAfter: TimeSpan.Zero, merchantShopOpen: () => shop.IsOpen);
            var counted = new List<NetworkSoul>(); network.SoulGained += counted.Add;
            network.ObserveIdentity("game", identity, at, 1);
            await sessions.FlushAsync();

            shop.Observe(true, () => true);
            shop.Observe(false, () => true); // the purchase dialog covers the cards
            network.ProcessProgressMessage("game", Souls(2), at.AddSeconds(10)); await sessions.FlushAsync();
            Assert.Equal(2, progress.Souls("fossa")); Assert.Equal(2, Assert.Single(counted).Souls);
            Assert.Empty(sessions.Snapshot.Sessions); Assert.Equal(1, sessions.MerchantSoulGainCount);

            shop.Observe(false, () => false);
            network.ProcessProgressMessage("game", Souls(1), at.AddSeconds(11)); await sessions.FlushAsync();
            Assert.Equal(3, progress.Souls("fossa")); Assert.Equal(2, counted.Count);
            Assert.Equal(1, Assert.Single(sessions.Snapshot.Sessions).SoulCount);
        }
        finally { Directory.Delete(root, true); }

        static byte[] Souls(int count)
        {
            using var bytes = new MemoryStream(); using var writer = new BinaryWriter(bytes);
            writer.Write((ushort)0x900D); writer.Write((byte)1); writer.Write(1004); writer.Write(count);
            return bytes.ToArray();
        }
    }

    [Fact]
    public async Task TheSessionDiagnosisShowsTheOpenShopAndTheSoulsKeptOut()
    {
        await using var f = new Fixture(); await f.Ready();
        f.ShopOpen = true; f.Source.Soul(1); await f.Ready();
        var now = Stopwatch.Frequency; var shop = new MerchantShopPresence(() => now); shop.Observe(true, () => true);
        var facts = DiagnosticContributors.Create(new DiagnosticServiceRegistry(f.Service, f.Settings, shop))
            .Single(item => item.FeatureIds.Contains("loot-sessions")).Collect("loot-sessions").Facts;
        Assert.Equal((true, 1L), ((bool)facts["merchantShopOpen"]!, (long)facts["merchantSoulGainsNotCounted"]!));
        Assert.Equal(0, facts["sessions"]);
    }
}
